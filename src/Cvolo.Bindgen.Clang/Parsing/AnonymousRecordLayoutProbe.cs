using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cvolo.Bindgen.Clang.Preprocessor;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Types;
using Cvolo.Bindgen.Core.Pipeline;

namespace Cvolo.Bindgen.Clang.Parsing;

/// <summary>
/// Measures C11 anonymous members that cannot be named in sizeof or typeof.
/// Clang's simple record dump provides physical member offsets and aggregate
/// sizes; a separate constant-expression probe checks every named leaf
/// through the enclosing C type's promoted member designators.
/// </summary>
internal static class AnonymousRecordLayoutProbe
{
    private sealed record DumpLayout(long Size, long Alignment, long[] Offsets);
    private sealed record Candidate(string Name, string RootSpelling, long BaseOffset, DumpLayout Layout, IReadOnlyList<Field> Fields);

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

    public static async Task<BindingModel> ReadAsync(BindingModel model, BindingRequest request, IReadOnlyDictionary<string, string> spellings, IReadOnlySet<string> syntheticNames, IReadOnlySet<string> eligible, IReadOnlyDictionary<string, string> dumpKeys, DiagnosticBag diagnostics, CancellationToken cancellationToken)
    {
        var records = model.Declarations
            .Where(declaration => declaration is StructDeclaration { IsOpaque: false } or UnionDeclaration { IsOpaque: false })
            .Where(declaration => eligible.Contains(declaration.NativeName))
            .ToDictionary(declaration => declaration.NativeName, StringComparer.Ordinal);
        if (!records.Values.Any(record => GetFields(record).Any(field => field.IsAnonymous)))
            return model;

        var args = MacroCollector.BuildBaseArguments(request);
        args.AddRange(["-x", "c", "-std=c11", "-Xclang", "-fdump-record-layouts-simple", "-Xclang", "-fdump-record-layouts-complete",
            "-fsyntax-only", Path.GetFullPath(request.InputPath)]);
        var dump = await ClangProcess.RunAsync(request.ClangPath, args, cancellationToken);
        if (dump.ExitCode != 0)
        {
            diagnostics.Warning(DiagnosticIds.UnsupportedLayout, "Could not measure C11 anonymous members with Clang's record layout dump; they remain opaque.");
            return model;
        }

        var layouts = ReadDump(dump.StdOut);
        var nativeSpellings = NativeRecordLayoutProbe.BuildProbeSpellings(model, spellings, syntheticNames);
        var candidates = new Dictionary<string, Candidate>(StringComparer.Ordinal);
        foreach (var (name, spelling) in nativeSpellings)
        {
            if (!records.TryGetValue(name, out var record) || !GetFields(record).Any(field => field.IsAnonymous))
                continue;

            var group = new Dictionary<string, Candidate>(StringComparer.Ordinal);
            if (Collect(name, spelling, 0, group, records, dumpKeys, layouts))
            {
                foreach (var (memberName, candidate) in group)
                {
                    candidates.TryAdd(memberName, candidate);
                }
            }
        }

        if (candidates.Count == 0)
            return model;

        var measured = await ProbeLeavesAsync(candidates.Values.ToArray(), request, diagnostics, cancellationToken);
        var result = new BindingModel(model.SourceName, model.SourceKind);
        foreach (var (key, value) in model.Metadata)
        {
            result.Metadata[key] = value;
        }

        foreach (var declaration in model.Declarations)
        {
            if (!measured.TryGetValue(declaration.NativeName, out var layout))
            {
                result.Add(declaration);
                continue;
            }

            result.Add(declaration switch
            {
                StructDeclaration record => record with { NativeLayout = layout },
                UnionDeclaration union => union with { NativeLayout = layout },
                _ => declaration
            });
        }

        return result;
    }

    /// <summary>
    /// Builds an anonymous-member tree with exact physical offsets relative
    /// to a nameable C root. Every anonymous child must be independently
    /// identified and measurable; no size is inferred from the next field.
    /// </summary>
    private static bool Collect(string name, string rootSpelling, long baseOffset, Dictionary<string, Candidate> group,
        IReadOnlyDictionary<string, BindingDeclaration> records, IReadOnlyDictionary<string, string> keys, IReadOnlyDictionary<string, DumpLayout> layouts)
    {
        if (!records.TryGetValue(name, out var record) ||
            !keys.TryGetValue(name, out var key) || !layouts.TryGetValue(key, out var layout))
            return false;

        var fields = GetFields(record);
        if (fields.Count != layout.Offsets.Length ||
            !group.TryAdd(name, new Candidate(name, rootSpelling, baseOffset, layout, fields)))
            return false;

        for (var i = 0; i < fields.Count; i++)
        {
            var field = fields[i];
            var offset = layout.Offsets[i];
            if (offset < 0 || offset >= layout.Size || baseOffset > long.MaxValue - offset)
                return false;

            if (!field.IsAnonymous)
                continue;

            if (field.Type is not NamedType named ||
                !Collect(named.Name, rootSpelling, baseOffset + offset, group, records, keys, layouts) ||
                group[named.Name].Layout.Size > layout.Size - offset)
                return false;
        }

        return true;
    }

    private static IReadOnlyList<Field> GetFields(BindingDeclaration record)
    {
        return record switch
        {
            StructDeclaration structure => structure.Fields,
            UnionDeclaration union => union.Fields,
            _ => []
        };
    }

    /// <summary>
    /// Parses only the simple Clang dump's physical offsets, size and
    /// alignment. Reject duplicate identities and non-byte measurements.
    /// </summary>
    private static Dictionary<string, DumpLayout> ReadDump(string text)
    {
        var layouts = new Dictionary<string, DumpLayout>(StringComparer.Ordinal);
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
                if (!TryBytes(value, out var offset))
                {
                    valid = false;
                    break;
                }

                offsets.Add(offset);
            }

            if (!valid || ambiguous.Contains(type))
                continue;

            if (!layouts.TryAdd(type, new DumpLayout(size, alignment, offsets.ToArray())))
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

    /// <summary>
    /// Confirms the named fields' sizes, natural type alignments and absolute
    /// offsets with C expressions. Anonymous fields themselves take their
    /// size/alignment from the independently identified child dump.
    /// </summary>
    private static async Task<Dictionary<string, NativeRecordLayout>> ProbeLeavesAsync(Candidate[] candidates, BindingRequest request, DiagnosticBag diagnostics, CancellationToken cancellationToken)
    {
        var measured = new Dictionary<string, NativeRecordLayout>(StringComparer.Ordinal);
        var directory = Directory.CreateTempSubdirectory("cvolo-bindgen-anonymous-layout-").FullName;
        try
        {
            var name = "__cvolo_bindgen_anonymous_" + Guid.NewGuid().ToString("N");
            var source = new StringBuilder($"enum {name}\n{{\n");
            for (var i = 0; i < candidates.Length; i++)
            {
                var candidate = candidates[i];
                for (var j = 0; j < candidate.Fields.Count; j++)
                {
                    var field = candidate.Fields[j];
                    if (field.IsAnonymous)
                        continue;

                    var prefix = $"{name}_{i}_{j}";
                    var expression = $"(({candidate.RootSpelling}*)0)->{field.Name}";
                    source.AppendLine($"    {prefix}_offset = __builtin_offsetof({candidate.RootSpelling}, {field.Name}),");
                    source.AppendLine($"    {prefix}_size = sizeof({expression}),");
                    source.AppendLine($"    {prefix}_align = _Alignof(__typeof__({expression})),");
                }
            }

            source.AppendLine("};");
            var path = Path.Combine(directory, "anonymous-layout.c");
            await File.WriteAllTextAsync(path, source.ToString(), cancellationToken);
            var args = MacroCollector.BuildBaseArguments(request);
            args.AddRange(["-x", "c", "-std=c11", "-include", Path.GetFullPath(request.InputPath),
                "-Xclang", "-ast-dump=json", "-Xclang", "-ast-dump-filter", "-Xclang", name, "-fsyntax-only", path]);
            var result = await ClangProcess.RunAsync(request.ClangPath, args, cancellationToken);
            if (result.ExitCode != 0)
            {
                diagnostics.Warning(DiagnosticIds.UnsupportedLayout, "Could not confirm named fields of C11 anonymous members; they remain opaque.");
                return measured;
            }

            using var document = JsonDocument.Parse(result.StdOut);
            var values = document.RootElement.GetProperty("inner").EnumerateArray()
                .Where(node => node.GetProperty("kind").GetString() == "EnumConstantDecl")
                .ToDictionary(node => node.GetProperty("name").GetString()!, NativeRecordLayoutProbe.ReadConstant, StringComparer.Ordinal);
            var byName = candidates.ToDictionary(candidate => candidate.Name, StringComparer.Ordinal);
            for (var i = 0; i < candidates.Length; i++)
            {
                var candidate = candidates[i];
                var fields = new List<NativeFieldLayout>();
                for (var j = 0; j < candidate.Fields.Count; j++)
                {
                    var field = candidate.Fields[j];
                    var offset = candidate.Layout.Offsets[j];
                    long size;
                    long alignment;
                    if (field.IsAnonymous && field.Type is NamedType named && byName.TryGetValue(named.Name, out var child))
                    {
                        size = child.Layout.Size;
                        alignment = child.Layout.Alignment;
                    }
                    else
                    {
                        var prefix = $"{name}_{i}_{j}";
                        if (!values.TryGetValue(prefix + "_offset", out var absolute) || absolute != candidate.BaseOffset + offset ||
                            !values.TryGetValue(prefix + "_size", out var fieldSize) || fieldSize is not long measuredSize ||
                            !values.TryGetValue(prefix + "_align", out var fieldAlign) || fieldAlign is not long measuredAlignment)
                            break;

                        size = measuredSize;
                        alignment = measuredAlignment;
                    }

                    if (size <= 0 || size > candidate.Layout.Size - offset ||
                        alignment <= 0 || (alignment & (alignment - 1)) != 0)
                        break;

                    fields.Add(new NativeFieldLayout(field.Name, offset, size, alignment));
                }

                if (fields.Count == candidate.Fields.Count)
                    measured.Add(candidate.Name, new NativeRecordLayout(candidate.Layout.Size, candidate.Layout.Alignment, fields));
                else
                    diagnostics.Warning(DiagnosticIds.UnsupportedLayout, $"Incomplete anonymous record layout facts for '{candidate.Name}'.");
            }

            return measured;
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
