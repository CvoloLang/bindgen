using System.Text.RegularExpressions;
using Cvolo.Bindgen.Clang.Parsing;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Metadata;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Pipeline;

namespace Cvolo.Bindgen.Clang.Preprocessor;

internal static partial class MacroCollector
{
    public static async Task<IReadOnlyList<ConstantDeclaration>> CollectAsync(
        BindingRequest request,
        BindingModel model,
        bool isCpp,
        DiagnosticBag diagnostics,
        CancellationToken cancellationToken,
        SelectedHeaderMacros? selected = null)
    {
        var sourceNames = new HashSet<string>(StringComparer.Ordinal);
        var sourceDocs = new Dictionary<string, Documentation>(StringComparer.Ordinal);
        if (selected is null)
        {
            var sourceText = await File.ReadAllTextAsync(request.InputPath, cancellationToken);
            sourceNames = GetObjectMacroNames(sourceText, isCpp);
            sourceDocs = ReadSourceDocumentation(sourceText);
            if (sourceNames.Count == 0)
                return [];
        }

        var args = BuildBaseArguments(request);
        args.AddRange(["-dM", "-E", request.InputPath]);
        var result = await ClangProcess.RunAsync(request.ClangPath, args, cancellationToken);
        ClangProcess.ThrowIfFailed(result, "collecting preprocessor macros");

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var integerConstructors = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in result.StdOut.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var match = DefineRegex().Match(line);
            if (!match.Success)
            {
                // Only the standard integer literal constructor families
                // may be invoked by a C object macro. Their definitions
                // and token-pasting implementation remain Clang's concern.
                if (!isCpp && IntegerConstructorDefineRegex().Match(line) is { Success: true } constructor)
                    integerConstructors.Add(constructor.Groups["name"].Value);

                continue;
            }

            var name = match.Groups["name"].Value;
            if (isCpp && !sourceNames.Contains(name))
                continue;

            var value = match.Groups["value"].Value.Trim();
            values[name] = value;
        }

        if (selected is not null)
        {
            // -dM is the final active table. The trace supplies candidate
            // origins; do not export a stale replacement from that trace.
            foreach (var (name, definition) in selected.Definitions)
            {
                if (values.TryGetValue(name, out var value) && value == definition.Value)
                    sourceNames.Add(name);
            }

            foreach (var file in selected.Headers)
            {
                var docs = ReadSourceDocumentation(await File.ReadAllTextAsync(file, cancellationToken));
                foreach (var (name, documentation) in docs)
                {
                    if (sourceNames.Contains(name) && selected.Definitions[name].File == file)
                        sourceDocs[name] = documentation;
                }
            }
        }

        // Resolve dependency chains: ABI tokens like APIENTRY -> __stdcall and
        // GLAPIENTRY -> APIENTRY must never be emitted as numeric constants.
        var knownIdentifiers = isCpp ? new HashSet<string>(StringComparer.Ordinal) : GetKnownExpressionIdentifiers(model);
        knownIdentifiers.UnionWith(integerConstructors);
        var valid = values.Where(pair => IsSupportedObjectExpression(pair.Value, isCpp, integerConstructors))
            .Select(pair => pair.Key).ToHashSet(StringComparer.Ordinal);
        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var name in valid.ToArray())
            {
                var identifiers = MacroIdentifiers(values[name], isCpp);
                if (identifiers.Any(id => !valid.Contains(id) &&
                    (values.ContainsKey(id) || !knownIdentifiers.Contains(id))))
                {
                    valid.Remove(name);
                    changed = true;
                }
            }
        }
        // Included and compiler-provided macros are dependencies only.
        // Do not expose their names or report diagnostics for unrelated
        // definitions in the surrounding preprocessing context.
        foreach (var name in values.Keys.Where(sourceNames.Contains).Except(valid))
            diagnostics.Warning(DiagnosticIds.UnsupportedMacro, $"Macro '{name}' skipped (not a supported constant or references an unsupported macro).");

        var declarations = values.Where(pair => sourceNames.Contains(pair.Key) && valid.Contains(pair.Key))
            .Select(pair => new ConstantDeclaration(pair.Key, pair.Value)
            {
                Documentation = sourceDocs.GetValueOrDefault(pair.Key),
                Location = selected is null ? null : new SourceLocation(selected.Definitions[pair.Key].File, 0, 0)
            }).ToArray();

        if (isCpp)
            return declarations;

        // Even a single integer literal has a target-dependent C type:
        // suffixes and the literal's radix/range determine its candidate
        // types. Let Clang resolve both the value and type uniformly.
        var kinds = declarations.ToDictionary(declaration => declaration.NativeName,
            declaration => ClassifyExpression(declaration.NativeName, values, new HashSet<string>(StringComparer.Ordinal)),
            StringComparer.Ordinal);
        var integerNames = kinds.Where(pair => pair.Value == ExpressionKind.Integer).Select(pair => pair.Key).ToArray();
        var floatingNames = kinds.Where(pair => pair.Value == ExpressionKind.Floating).Select(pair => pair.Key).ToArray();
        var evaluated = await NumericMacroProbe.EvaluateAsync(integerNames, floatingNames, request, diagnostics, cancellationToken);
        var stringNames = kinds.Where(pair => pair.Value == ExpressionKind.Other).Select(pair => pair.Key).ToArray();
        var strings = await StringMacroProbe.EvaluateAsync(stringNames, request, diagnostics, cancellationToken);

        var retained = new List<ConstantDeclaration>();
        foreach (var declaration in declarations)
        {
            if (evaluated.TryGetValue(declaration.NativeName, out var number))
            {
                retained.Add(declaration with { Type = number.Type, EvaluatedValue = number.Value });
            }
            else if (strings.TryGetValue(declaration.NativeName, out var text))
            {
                retained.Add(declaration with { EvaluatedValue = text });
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

    private static bool IsSupportedObjectExpression(string value, bool isCpp, IReadOnlySet<string> integerConstructors)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;

        // Quoted token contents are not declaration fragments, identifiers
        // or function calls. Clang validates the actual literal spelling.
        // Leave prefixes outside the mask; wide strings are not supported.
        if (!isCpp)
            value = QuotedTokenRegex().Replace(value, "0");
        if (value.Contains("##", StringComparison.Ordinal) || value.Contains('#') ||
            value.Contains('{') || value.Contains('}') || (isCpp && value.Contains("__", StringComparison.Ordinal)))
            return false;
        // sizeof and _Alignof are C operators, not function calls.
        // Only remove their names for the call-shape test; Clang still
        // evaluates the full original expression.
        var callTokens = isCpp ? value : LayoutOperatorRegex().Replace(value, " ");
        if (FunctionCallRegex().Matches(callTokens).Any(match => !integerConstructors.Contains(match.Groups["name"].Value)))
            return false;

        // Reject declaration fragments and compiler attributes. C type
        // names and enumerators are allowed only when known to the model.
        if (value.StartsWith('"') && value.EndsWith('"')) return true;
        var allowed = isCpp ? AllowedExpressionRegex() : CObjectExpressionRegex();
        if (!allowed.IsMatch(value)) return false;
        if (isCpp ? value.Contains("sizeof", StringComparison.Ordinal) || value.Contains("defined", StringComparison.Ordinal)
            : MacroIdentifiers(value, isCpp: false).Contains("defined", StringComparer.Ordinal))
            return false;
        return true;
    }

    /// <summary>
    /// Allows references to C type names and enumerators already discovered
    /// by the declaration parser. Functions and arbitrary unknown identifiers
    /// are not constant dependencies. Native typedef metadata also includes
    /// scalar types discovered in included headers.
    /// </summary>
    private static HashSet<string> GetKnownExpressionIdentifiers(BindingModel model)
    {
        var names = new HashSet<string>(StringComparer.Ordinal)
        {
            "sizeof", "_Alignof", "void", "char", "signed", "unsigned", "short",
            "int", "long", "float", "double", "const", "volatile",
            "struct", "union", "enum"
        };

        foreach (var declaration in model.Declarations)
        {
            if (declaration is StructDeclaration or UnionDeclaration or EnumDeclaration or AliasDeclaration or CallbackDeclaration)
                names.Add(declaration.NativeName);

            if (declaration is EnumDeclaration enumeration)
            {
                foreach (var value in enumeration.Values)
                {
                    names.Add(value.Name);
                }
            }

            // Before macro collection, these constants originate from
            // anonymous enumerators, rather than preprocessor definitions.
            if (declaration is ConstantDeclaration)
                names.Add(declaration.NativeName);
        }

        foreach (var key in model.Metadata.Keys)
        {
            const string prefix = "typedef.";
            const string opaquePrefix = "typedef.opaque.";
            if (key.StartsWith(opaquePrefix, StringComparison.Ordinal))
                names.Add(key[opaquePrefix.Length..]);
            else if (key.StartsWith(prefix, StringComparison.Ordinal))
                names.Add(key[prefix.Length..]);
        }

        return names;
    }

    private enum ExpressionKind
    {
        Integer,
        Floating,
        Other
    }

    /// <summary>
    /// Classifies the source tokens, following aliases without evaluating
    /// them. Numeric classification determines probe order, not result
    /// type: Clang verifies the actual type, including explicit casts.
    /// Strings are verified separately as narrow character arrays.
    /// </summary>
    private static ExpressionKind ClassifyExpression(string name, IReadOnlyDictionary<string, string> values, HashSet<string> active)
    {
        if (!active.Add(name))
            return ExpressionKind.Integer; // Clang diagnoses cyclic expansion.

        try
        {
            if (!values.TryGetValue(name, out var value))
                return ExpressionKind.Other;

            var tokens = WithoutCharacterLiterals(value);
            if (tokens.Contains('"'))
                return ExpressionKind.Other;

            var kind = FloatingLiteralRegex().IsMatch(tokens) ? ExpressionKind.Floating : ExpressionKind.Integer;
            foreach (var identifier in MacroIdentifiers(value, isCpp: false))
            {
                // The dependency filter has already checked identifiers
                // that denote native types, enumerators and layout operators.
                if (!values.ContainsKey(identifier))
                    continue;

                var dependency = ClassifyExpression(identifier, values, active);
                if (dependency == ExpressionKind.Other)
                    return dependency;

                if (dependency == ExpressionKind.Floating)
                    kind = dependency;
            }

            return kind;
        }
        finally
        {
            active.Remove(name);
        }
    }

    private static IEnumerable<string> MacroIdentifiers(string value, bool isCpp)
    {
        if (isCpp && value.StartsWith('"') && value.EndsWith('"')) return [];
        var pattern = isCpp ? LegacyNumericLiteralRegex() : NumericLiteralRegex();
        var tokens = isCpp ? value : QuotedTokenRegex().Replace(value, "0");
        var withoutNumbers = pattern.Replace(tokens, " ");
        return IdentifierTokenRegex().Matches(withoutNumbers).Select(m => m.Value);
    }

    /// <summary>
    /// Masks ordinary character tokens without changing string tokens or
    /// accepting wide/Unicode character prefixes. The original macro is
    /// still passed to Clang unchanged.
    /// </summary>
    private static string WithoutCharacterLiterals(string value)
    {
        return QuotedTokenRegex().Replace(value, match =>
            match.Value[0] == '\'' ? "0" : match.Value);
    }

    [GeneratedRegex(@"(?<![A-Za-z0-9_])'(?:\\[^\r\n]|[^'\\\r\n])+'|""(?:\\[^\r\n]|[^""\\\r\n])*""")]
    private static partial Regex QuotedTokenRegex();

    [GeneratedRegex(@"^#define\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)\s+(?<value>.+)$")]
    private static partial Regex DefineRegex();

    [GeneratedRegex(@"^\s*#\s*define\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)(?=\s|$)")]
    private static partial Regex SourceDefineRegex();

    [GeneratedRegex(@"\b(?:sizeof|_Alignof)\s*(?=\()")]
    private static partial Regex LayoutOperatorRegex();

    [GeneratedRegex(@"\b(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*\(")]
    private static partial Regex FunctionCallRegex();

    [GeneratedRegex(@"^#define\s+(?<name>(?:__)?U?INT(?:8|16|32|64|MAX)_C)\(")]
    private static partial Regex IntegerConstructorDefineRegex();

    [GeneratedRegex(@"^[A-Za-z0-9_\s\(\)\+\-\*\/\|&~<>!^%.,]+$")]
    private static partial Regex AllowedExpressionRegex();

    // Accept C conditional and comparison operators without admitting a
    // standalone assignment token. Clang still validates constantness,
    // operand types, precedence and the selected branch.
    [GeneratedRegex(@"^(?:[A-Za-z0-9_\s\(\)\+\-\*\/\|&~<>!^%.,?:]|==|!=|<=|>=)+$", RegexOptions.NonBacktracking)]
    private static partial Regex CObjectExpressionRegex();

    [GeneratedRegex(@"(?<![A-Za-z0-9_])[A-Za-z_][A-Za-z0-9_]*")]
    private static partial Regex IdentifierTokenRegex();

    private const string FloatingTokenPattern = @"(?:0[xX](?:[0-9a-fA-F]+(?:\.[0-9a-fA-F]*)?|\.[0-9a-fA-F]+)[pP][+-]?[0-9]+|(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)[eE][+-]?[0-9]+|[0-9]+\.[0-9]*|\.[0-9]+)[fFlL]?";

    [GeneratedRegex(@"(?<![A-Za-z0-9_])" + FloatingTokenPattern + @"(?![A-Za-z0-9_])")]
    private static partial Regex FloatingLiteralRegex();

    [GeneratedRegex(@"(?<![A-Za-z0-9_])(?:" + FloatingTokenPattern + @"|0[xX][0-9a-fA-F]+[uUlL]*|[0-9]+[uUlL]*)")]
    private static partial Regex NumericLiteralRegex();

    [GeneratedRegex(@"(?<![A-Za-z0-9_])(?:0[xX][0-9a-fA-F]+|[0-9]+)(?:[uUlLfF]+)?")]
    private static partial Regex LegacyNumericLiteralRegex();
}
