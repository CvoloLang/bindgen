using System.Text.RegularExpressions;
using Cvolo.Bindgen.Clang.Parsing;
using Cvolo.Bindgen.Core.Pipeline;

namespace Cvolo.Bindgen.Clang.Preprocessor;

/// <summary>
/// Collects active macro definition candidates and validates explicit header
/// selection using Clang's preprocessor trace. Files containing only macros
/// participate even though they have no declaration AST nodes.
/// </summary>
internal sealed partial class SelectedHeaderMacros
{
    public required IReadOnlySet<string> Headers { get; init; }
    public required IReadOnlyDictionary<string, Definition> Definitions { get; init; }

    /// <summary>
    /// Uses physical include transitions, not a recursive directory scan.
    /// The caller must still compare replacements against the final -dM table.
    /// </summary>
    public static async Task<SelectedHeaderMacros> ReadAsync(BindingRequest request, CancellationToken cancellationToken)
    {
        var input = Path.GetFullPath(request.InputPath);
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var headers = new HashSet<string>(comparer) { input };
        var entries = request.IncludeHeaders!.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (entries.Length == 0)
            throw new InvalidOperationException("--include-headers requires at least one included header path.");

        foreach (var entry in entries)
        {
            var path = Path.GetFullPath(entry, Path.GetDirectoryName(input)!);
            if (!File.Exists(path))
                throw new FileNotFoundException($"Included declaration header '{path}' was not found.", path);

            headers.Add(path);
        }

        var args = MacroCollector.BuildBaseArguments(request);
        args.AddRange(["-E", "-dD", input]);
        var result = await ClangProcess.RunAsync(request.ClangPath, args, cancellationToken);
        ClangProcess.ThrowIfFailed(result, "collecting selected header macro origins");

        var seen = new HashSet<string>(comparer);
        var definitions = new Dictionary<string, Definition>(StringComparer.Ordinal);
        var files = new Stack<string?>();
        string? currentFile = null;
        using var reader = new StringReader(result.StdOut);
        while (reader.ReadLine() is { } line)
        {
            var marker = LineMarkerRegex().Match(line);
            if (marker.Success)
            {
                var flags = marker.Groups["flags"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var file = DecodePath(marker.Groups["file"].Value);
                if (flags.Contains("1", StringComparer.Ordinal))
                {
                    files.Push(currentFile);
                    currentFile = file;
                }
                else if (flags.Contains("2", StringComparer.Ordinal))
                {
                    currentFile = files.Count > 0 ? files.Pop() : file;
                }
                else if (currentFile is null && comparer.Equals(file, input))
                {
                    currentFile = input;
                }

                if (currentFile is not null)
                    seen.Add(currentFile);

                continue;
            }

            var directive = DirectiveRegex().Match(line);
            if (!directive.Success)
                continue;

            var name = directive.Groups["name"].Value;
            definitions.Remove(name);
            // Any new definition (including function-like or empty) replaces
            // the previous origin. Only ordinary object macros are candidates.
            if (directive.Groups["action"].Value == "define" && currentFile is not null &&
                headers.Contains(currentFile) && directive.Groups["value"].Success)
            {
                var value = directive.Groups["value"].Value.Trim();
                if (value.Length > 0)
                    definitions[name] = new Definition(currentFile, value);
            }
        }

        if (!seen.Contains(input))
            throw new InvalidOperationException("Clang preprocessor output does not contain entry header line markers; --include-headers requires them.");

        var missing = headers.Where(path => !seen.Contains(path)).OrderBy(path => path, StringComparer.Ordinal).ToArray();
        if (missing.Length > 0)
            throw new InvalidOperationException($"Included headers not present in the Clang preprocessor trace: {string.Join(", ", missing)}.");

        return new SelectedHeaderMacros { Headers = headers, Definitions = definitions };
    }

    /// <summary>
    /// Decodes the quoted path syntax emitted in Clang line markers.
    /// Pseudo-files such as built-in and command line are not source headers.
    /// </summary>
    private static string? DecodePath(string text)
    {
        if (text.StartsWith('<'))
            return null;

        var path = text.Replace("\\\"", "\"", StringComparison.Ordinal).Replace("\\\\", "\\", StringComparison.Ordinal);
        return Path.GetFullPath(path);
    }

    [GeneratedRegex(@"^#\s+\d+\s+""(?<file>(?:\\.|[^""\\])*)""(?<flags>(?:\s+\d+)*)\s*$")]
    private static partial Regex LineMarkerRegex();

    [GeneratedRegex(@"^#(?<action>define|undef)\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)(?=\s|\(|$)(?:\s+(?<value>.*))?")]
    private static partial Regex DirectiveRegex();

    internal sealed record Definition(string File, string Value);
}
