using System.Text.RegularExpressions;
using Cvolo.Bindgen.Clang.Parsing;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Metadata;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Pipeline;

namespace Cvolo.Bindgen.Clang.Preprocessor;

internal static partial class MacroCollector
{
    public static async Task<IReadOnlyList<ConstantDeclaration>> CollectAsync(
        BindingRequest request,
        bool isCpp,
        DiagnosticBag diagnostics,
        CancellationToken cancellationToken)
    {
        var sourceText = await File.ReadAllTextAsync(request.InputPath, cancellationToken);
        var sourceNames = GetObjectMacroNames(sourceText, isCpp);
        var sourceDocs = ReadSourceDocumentation(sourceText);
        if (sourceNames.Count == 0)
            return [];

        var args = BuildBaseArguments(request);
        args.AddRange(["-dM", "-E", request.InputPath]);
        var result = await ClangProcess.RunAsync(request.ClangPath, args, cancellationToken);
        ClangProcess.ThrowIfFailed(result, "collecting preprocessor macros");

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in result.StdOut.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var match = DefineRegex().Match(line);
            if (!match.Success)
                continue;

            var name = match.Groups["name"].Value;
            if (!sourceNames.Contains(name))
                continue;

            var value = match.Groups["value"].Value.Trim();
            values[name] = value;
        }

        // Resolve dependency chains: ABI tokens like APIENTRY -> __stdcall and
        // GLAPIENTRY -> APIENTRY must never be emitted as numeric constants.
        var valid = values.Where(pair => IsSupportedObjectExpression(pair.Value))
            .Select(pair => pair.Key).ToHashSet(StringComparer.Ordinal);
        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var name in valid.ToArray())
            {
                var identifiers = MacroIdentifiers(values[name]);
                if (identifiers.Any(id => !valid.Contains(id)))
                {
                    valid.Remove(name);
                    changed = true;
                }
            }
        }
        foreach (var name in values.Keys.Except(valid))
            diagnostics.Warning(DiagnosticIds.UnsupportedMacro, $"Macro '{name}' skipped (not an integer/string constant or references an unsupported macro).");
        var declarations = values.Where(pair => valid.Contains(pair.Key))
            .Select(pair => new ConstantDeclaration(pair.Key, pair.Value)
            {
                Documentation = sourceDocs.GetValueOrDefault(pair.Key)
            }).ToArray();

        if (isCpp)
            return declarations;

        // Keep simple literal spelling and the established public constant
        // types. Integer expressions must instead use Clang's expansion and
        // evaluation, including target-specific integer promotions.
        var integerNames = declarations.Where(declaration =>
            IsIntegerExpression(declaration.NativeName, values, new HashSet<string>(StringComparer.Ordinal)) &&
            !SimpleIntegerLiteralRegex().IsMatch(declaration.Value))
            .Select(declaration => declaration.NativeName).ToArray();
        var evaluated = await IntegerMacroProbe.EvaluateAsync(integerNames, request, diagnostics, cancellationToken);
        var candidates = integerNames.ToHashSet(StringComparer.Ordinal);
        var retained = new List<ConstantDeclaration>();
        foreach (var declaration in declarations)
        {
            if (evaluated.TryGetValue(declaration.NativeName, out var integer))
            {
                retained.Add(declaration with { Type = integer.Type, EvaluatedValue = integer.Value });
            }
            else if (!candidates.Contains(declaration.NativeName))
            {
                // Parenthesized noninteger expressions are not part of this
                // integer feature. Preserve the existing literal subset.
                if (declaration.Value.StartsWith('('))
                    diagnostics.Warning(DiagnosticIds.UnsupportedMacro, $"Macro '{declaration.NativeName}' skipped (unsupported noninteger expression).");
                else
                    retained.Add(declaration);
            }
        }

        return retained;
    }

    public static async Task<IReadOnlyDictionary<string, string>> ReadCompilerMacrosAsync(
        BindingRequest request,
        CancellationToken cancellationToken)
    {
        var args = BuildBaseArguments(request);
        args.AddRange(["-dM", "-E", request.InputPath]);
        var result = await ClangProcess.RunAsync(request.ClangPath, args, cancellationToken);
        ClangProcess.ThrowIfFailed(result, "querying target macros");

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in result.StdOut.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var match = DefineRegex().Match(line);
            if (match.Success)
                values[match.Groups["name"].Value] = match.Groups["value"].Value.Trim();
        }
        return values;
    }

    internal static List<string> BuildBaseArguments(BindingRequest request)
    {
        var args = new List<string>();
        if (!string.IsNullOrWhiteSpace(request.Target))
            args.Add("--target=" + request.Target);
        args.AddRange(request.ClangArgumentList);
        return args;
    }

    private static HashSet<string> GetObjectMacroNames(string sourceText, bool isCpp)
    {
        var logical = sourceText.Replace("\\\r\n", "", StringComparison.Ordinal)
            .Replace("\\\n", "", StringComparison.Ordinal);
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in logical.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var match = SourceDefineRegex().Match(line);
            if (!match.Success)
                continue;

            // Only an immediately adjacent '(' makes a function-like macro.
            // Keep the previous C++ expression subset until it has its own
            // typed evaluation path.
            if (isCpp && line[match.Length..].TrimStart().StartsWith('('))
                continue;

            names.Add(match.Groups["name"].Value);
        }
        return names;
    }

    /// <summary>
    /// A macro is absent from Clang's declaration AST, so its Doxygen comment must
    /// be read from the original header. Only a block directly above #define is used.
    /// </summary>
    private static Dictionary<string, Documentation> ReadSourceDocumentation(string sourceText)
    {
        var lines = sourceText.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var docs = new Dictionary<string, Documentation>(StringComparer.Ordinal);
        for (var i = 0; i < lines.Length; i++)
        {
            var match = SourceDefineRegex().Match(lines[i]);
            if (!match.Success) continue;
            var end = i - 1;
            while (end >= 0 && string.IsNullOrWhiteSpace(lines[end])) end--;
            if (end < 0 || !lines[end].Contains("*/", StringComparison.Ordinal)) continue;
            var begin = end;
            // Bound the scan: a doc block hundreds of lines away isn't attached.
            for (; begin >= 0 && begin > end - 120; begin--)
            {
                if (lines[begin].Contains("/*!", StringComparison.Ordinal) ||
                    lines[begin].Contains("/**", StringComparison.Ordinal))
                    break;
                if (begin != end && lines[begin].Contains("*/", StringComparison.Ordinal))
                    break;
            }
            if (begin < 0 || begin <= end - 120 ||
                !(lines[begin].Contains("/*!", StringComparison.Ordinal) ||
                  lines[begin].Contains("/**", StringComparison.Ordinal))) continue;
            var doc = ParseComment(lines, begin, end);
            if (doc is not null) docs[match.Groups["name"].Value] = doc;
        }
        return docs;
    }

    private static Documentation? ParseComment(string[] lines, int begin, int end)
    {
        var contents = new List<string>();
        for (var i = begin; i <= end; i++)
        {
            var text = lines[i].Trim();
            text = text.Replace("/*!", "", StringComparison.Ordinal)
                .Replace("/**", "", StringComparison.Ordinal)
                .Replace("*/", "", StringComparison.Ordinal).Trim();
            if (text.StartsWith('*')) text = text[1..].Trim();
            contents.Add(text);
        }
        var brief = contents.FindIndex(line => line.StartsWith("@brief ", StringComparison.Ordinal));
        if (brief < 0) return null;
        var summaryParts = new List<string> { contents[brief]["@brief ".Length..] };
        var index = brief + 1;
        for (; index < contents.Count; index++)
        {
            var line = contents[index];
            if (line.Length == 0 || line.StartsWith('@')) break;
            summaryParts.Add(line);
        }
        var summary = string.Join(" ", summaryParts).Trim();
        if (summary.Length == 0) return null;
        // Remarks consist of the original descriptive text, excluding Doxygen
        // navigation tags and metadata that are not useful in XML doc comments.
        var remarks = new List<string>();
        for (var j = index; j < contents.Count; j++)
        {
            var text = contents[j];
            if (text.StartsWith('@') || text.StartsWith("\\@", StringComparison.Ordinal)) continue;
            if (text.Length > 0 && !text.Equals("@{", StringComparison.Ordinal)) remarks.Add(text);
        }
        return new Documentation(summary, remarks.Count == 0 ? null : string.Join(" ", remarks));
    }

    private static bool IsSupportedObjectExpression(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        if (value.Contains("##", StringComparison.Ordinal) || value.Contains('#') ||
            value.Contains('{') || value.Contains('}') || value.Contains("__", StringComparison.Ordinal))
            return false;
        if (FunctionCallRegex().IsMatch(value)) return false;
        // Reject declaration fragments, compiler attributes, casts and character escapes.
        // String constants and hex literals are supported; expression identifiers
        // are permitted only when their referenced macros also pass this filter.
        if (value.StartsWith('"') && value.EndsWith('"')) return true;
        if (!AllowedExpressionRegex().IsMatch(value)) return false;
        if (value.Contains("sizeof", StringComparison.Ordinal) || value.Contains("defined", StringComparison.Ordinal))
            return false;
        return true;
    }

    /// <summary>
    /// Separates the existing string/floating literal subset from integer
    /// expressions, following object-like macro references without evaluating
    /// them. Cyclic integer references are sent to Clang and rejected there.
    /// </summary>
    private static bool IsIntegerExpression(string name, IReadOnlyDictionary<string, string> values, HashSet<string> active)
    {
        if (!active.Add(name))
            return true;

        try
        {
            if (!values.TryGetValue(name, out var value) || value.Contains('"') || value.Contains('.'))
                return false;

            return MacroIdentifiers(value).All(identifier => IsIntegerExpression(identifier, values, active));
        }
        finally
        {
            active.Remove(name);
        }
    }

    private static IEnumerable<string> MacroIdentifiers(string value)
    {
        // Hex literals (0x...) should not create bogus 'x...' identifier references.
        if (value.StartsWith('"') && value.EndsWith('"')) return [];
        var withoutNumbers = NumericLiteralRegex().Replace(value, " ");
        return IdentifierTokenRegex().Matches(withoutNumbers).Select(m => m.Value);
    }

    [GeneratedRegex(@"^#define\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)\s+(?<value>.+)$")]
    private static partial Regex DefineRegex();

    [GeneratedRegex(@"^\s*#\s*define\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)(?=\s|$)")]
    private static partial Regex SourceDefineRegex();

    [GeneratedRegex(@"\b[A-Za-z_][A-Za-z0-9_]*\s*\(")]
    private static partial Regex FunctionCallRegex();

    [GeneratedRegex(@"^[A-Za-z0-9_\s\(\)\+\-\*\/\|&~<>!^%.,]+$")]
    private static partial Regex AllowedExpressionRegex();

    [GeneratedRegex(@"(?<![A-Za-z0-9_])[A-Za-z_][A-Za-z0-9_]*")]
    private static partial Regex IdentifierTokenRegex();

    [GeneratedRegex(@"(?<![A-Za-z0-9_])(?:0[xX][0-9a-fA-F]+|[0-9]+)(?:[uUlLfF]+)?")]
    private static partial Regex NumericLiteralRegex();

    [GeneratedRegex(@"^[+-]?(?:0[xX][0-9a-fA-F]+|[0-9]+)[uUlL]*$")]
    private static partial Regex SimpleIntegerLiteralRegex();
}
