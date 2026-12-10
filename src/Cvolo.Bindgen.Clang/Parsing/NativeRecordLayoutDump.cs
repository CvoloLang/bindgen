using System.Globalization;
using System.Text.RegularExpressions;

namespace Cvolo.Bindgen.Clang.Parsing;

/// <summary>
/// Parses Clang's simple physical record layout dump. Size and alignment
/// are converted to bytes; field positions retain their original bit units.
/// Ambiguous identities are excluded rather than matched by guesswork.
/// </summary>
internal static class NativeRecordLayoutDump
{
    internal sealed record Layout(long Size, long Alignment, long[] BitOffsets);

    private static readonly Regex DumpPattern = new(
        @"(?m)^Type: (?<type>[^\r\n]+)\r?\n\s*Layout: <ASTRecordLayout\s+Size:(?<size>\d+)\s+(?:DataSize:\d+\s+)?Alignment:(?<align>\d+)\s+FieldOffsets: \[(?<offsets>[^\]\r\n]*)\]>",
        RegexOptions.CultureInvariant);

    private static readonly Regex AnonymousTypePattern = new(
        @"^(?<tag>struct|union) .*\((?:unnamed|anonymous)(?: struct| union)? at (?<file>.+):(?<line>\d+):(?<column>\d+)\)$",
        RegexOptions.CultureInvariant);

    internal static string LocationKey(string tag, string path, int line, int column)
    {
        var file = Path.GetFullPath(path);
        if (OperatingSystem.IsWindows())
            file = file.ToUpperInvariant();

        return $"{tag} {file}:{line}:{column}";
    }

    internal static Dictionary<string, Layout> Read(string text)
    {
        var layouts = new Dictionary<string, Layout>(StringComparer.Ordinal);
        var ambiguous = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in DumpPattern.Matches(text))
        {
            var type = match.Groups["type"].Value.Trim();
            var anonymous = AnonymousTypePattern.Match(type);
            if (anonymous.Success)
            {
                if (!int.TryParse(anonymous.Groups["line"].Value, out var line) ||
                    !int.TryParse(anonymous.Groups["column"].Value, out var column))
                    continue;

                type = LocationKey(anonymous.Groups["tag"].Value, anonymous.Groups["file"].Value, line, column);
            }

            if (!TryBytes(match.Groups["size"].Value, out var size) || size <= 0 ||
                !TryBytes(match.Groups["align"].Value, out var alignment) || alignment <= 0 ||
                (alignment & (alignment - 1)) != 0 || size % alignment != 0)
                continue;

            var offsets = new List<long>();
            var valid = true;
            foreach (var value in match.Groups["offsets"].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var offset) || offset < 0)
                {
                    valid = false;
                    break;
                }

                offsets.Add(offset);
            }

            if (!valid || ambiguous.Contains(type))
                continue;

            if (!layouts.TryAdd(type, new Layout(size, alignment, offsets.ToArray())))
            {
                layouts.Remove(type);
                ambiguous.Add(type);
            }
        }

        return layouts;
    }

    private static bool TryBytes(string value, out long bytes)
    {
        if (long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var bits) && bits % 8 == 0)
        {
            bytes = bits / 8;
            return true;
        }

        bytes = 0;
        return false;
    }

}
