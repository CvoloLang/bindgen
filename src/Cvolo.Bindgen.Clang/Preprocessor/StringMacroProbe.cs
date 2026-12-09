using System.Globalization;
using System.Text;
using System.Text.Json;
using Cvolo.Bindgen.Clang.Parsing;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Pipeline;

namespace Cvolo.Bindgen.Clang.Preprocessor;

/// <summary>
/// Resolves narrow C string macros through Clang's actual token expansion,
/// concatenation and escape decoding. Only lossless UTF-8 text with a
/// supported Cvolo literal spelling is emitted; no native pointer identity
/// or arbitrary binary storage is inferred from a string macro.
/// </summary>
internal static class StringMacroProbe
{
    private const int BatchSize = 128;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static async Task<Dictionary<string, string>> EvaluateAsync(string[] names, BindingRequest request, DiagnosticBag diagnostics, CancellationToken cancellationToken)
    {
        var evaluated = new Dictionary<string, string>(StringComparer.Ordinal);
        if (names.Length == 0)
            return evaluated;

        var directory = Directory.CreateTempSubdirectory("cvolo-bindgen-strings-").FullName;
        try
        {
            var probeName = "__cvolo_bindgen_strings_" + Guid.NewGuid().ToString("N");
            var path = Path.Combine(directory, "macro-strings.c");
            foreach (var batch in names.Chunk(BatchSize))
            {
                await EvaluateBatchAsync(batch);
            }

            return evaluated;

            async Task EvaluateBatchAsync(string[] batch)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var source = new StringBuilder("_Static_assert(__CHAR_BIT__ == 8, \"Unsupported char width\");\n");
                source.AppendLine($"static void {probeName}(void)");
                source.AppendLine("{");
                for (var i = 0; i < batch.Length; i++)
                {
                    source.AppendLine($"    static const char value_{i}[] = ({batch[i]});");
                }

                source.AppendLine("}");
                await File.WriteAllTextAsync(path, source.ToString(), cancellationToken);
                var args = MacroCollector.BuildBaseArguments(request);
                args.AddRange(["-x", "c", "-std=c11", "-include", Path.GetFullPath(request.InputPath),
                    "-Werror=unknown-escape-sequence", "-Xclang", "-ast-dump=json", "-Xclang", "-ast-dump-filter",
                    "-Xclang", probeName, "-fsyntax-only", path]);
                var result = await ClangProcess.RunAsync(request.ClangPath, args, cancellationToken);
                if (result.ExitCode != 0)
                {
                    if (batch.Length == 1)
                    {
                        ReportSkipped(batch[0], diagnostics);
                        return;
                    }

                    var middle = batch.Length / 2;
                    await EvaluateBatchAsync(batch[..middle]);
                    await EvaluateBatchAsync(batch[middle..]);
                    return;
                }

                using var document = JsonDocument.Parse(result.StdOut);
                var body = document.RootElement.GetProperty("inner").EnumerateArray()
                    .Single(node => node.GetProperty("kind").GetString() == "CompoundStmt");
                var variables = body.GetProperty("inner").EnumerateArray()
                    .Where(node => node.GetProperty("kind").GetString() == "DeclStmt")
                    .SelectMany(node => node.GetProperty("inner").EnumerateArray())
                    .Where(node => node.GetProperty("kind").GetString() == "VarDecl")
                    .ToDictionary(node => node.GetProperty("name").GetString()!, StringComparer.Ordinal);
                for (var i = 0; i < batch.Length; i++)
                {
                    if (variables.TryGetValue($"value_{i}", out var variable) && ReadLiteral(variable) is { } text)
                        evaluated.Add(batch[i], text);
                    else
                        ReportSkipped(batch[i], diagnostics);
                }
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>
    /// Accepts only a direct string initializer, possibly parenthesized.
    /// A string nested inside an arbitrary expression is not its result.
    /// The array extent independently checks the decoded byte count.
    /// </summary>
    private static string? ReadLiteral(JsonElement variable)
    {
        var type = variable.GetProperty("type").GetProperty("qualType").GetString();
        const string prefix = "const char[";
        if (type is null || !type.StartsWith(prefix, StringComparison.Ordinal) || !type.EndsWith(']') ||
            !int.TryParse(type.AsSpan(prefix.Length, type.Length - prefix.Length - 1), NumberStyles.None,
                CultureInfo.InvariantCulture, out var extent) || extent <= 0)
            return null;

        var node = variable;
        while (node.GetProperty("kind").GetString() is "VarDecl" or "ParenExpr")
        {
            if (!node.TryGetProperty("inner", out var children) || children.GetArrayLength() != 1)
                return null;

            node = children[0];
        }

        if (node.GetProperty("kind").GetString() != "StringLiteral" ||
            !node.TryGetProperty("value", out var value) ||
            value.GetString() is not { } spelling ||
            !TryDecodeBytes(spelling, out var bytes) || bytes.Length != extent - 1)
            return null;

        string text;
        try
        {
            text = StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }

        // The existing Cvolo string grammar supports these escapes. Do
        // not use embedded NUL or unsupported control characters to stand
        // in for arbitrary C byte arrays, even when they are valid UTF-8.
        if (text.Any(character => char.IsControl(character) && character is not ('\n' or '\r' or '\t')))
            return null;

        return "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal) + "\"";
    }

    /// <summary>
    /// Decodes Clang's canonical ASCII string-literal AST representation.
    /// Non-ASCII bytes are printed as octal escapes, not Unicode scalars.
    /// Refuse unknown spellings rather than interpreting source C escapes
    /// ourselves; the input header has already been evaluated by Clang.
    /// </summary>
    private static bool TryDecodeBytes(string spelling, out byte[] bytes)
    {
        bytes = [];
        if (spelling.Length < 2 || spelling[0] != '"' || spelling[^1] != '"')
            return false;

        var result = new List<byte>();
        for (var i = 1; i < spelling.Length - 1; i++)
        {
            var character = spelling[i];
            if (character == '\\')
            {
                if (++i >= spelling.Length - 1)
                    return false;

                character = spelling[i];
                if (character is >= '0' and <= '7')
                {
                    var number = character - '0';
                    for (var digit = 1; digit < 3 && i + 1 < spelling.Length - 1 && spelling[i + 1] is >= '0' and <= '7'; digit++)
                    {
                        number = number * 8 + spelling[++i] - '0';
                    }

                    if (number > byte.MaxValue)
                        return false;

                    result.Add((byte)number);
                    continue;
                }

                character = character switch
                {
                    'a' => '\a',
                    'b' => '\b',
                    'f' => '\f',
                    'n' => '\n',
                    'r' => '\r',
                    't' => '\t',
                    'v' => '\v',
                    '\\' => '\\',
                    '"' => '"',
                    '\'' => '\'',
                    '?' => '?',
                    _ => '\uffff'
                };
            }
            else if (character == '"')
            {
                return false;
            }

            if (character > 127)
                return false;

            result.Add((byte)character);
        }

        bytes = result.ToArray();
        return true;
    }

    private static void ReportSkipped(string name, DiagnosticBag diagnostics)
    {
        diagnostics.Warning(DiagnosticIds.UnsupportedMacro,
            $"Macro '{name}' skipped (Clang could not verify a narrow string representable as Cvolo UTF-8 text).");
    }
}
