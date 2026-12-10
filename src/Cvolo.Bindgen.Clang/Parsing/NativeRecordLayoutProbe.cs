using System.Globalization;
using System.Text;
using System.Text.Json;
using Cvolo.Bindgen.Clang.Preprocessor;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Types;
using Cvolo.Bindgen.Core.Pipeline;

namespace Cvolo.Bindgen.Clang.Parsing;

/// <summary>
/// Collects C object storage facts independently of source emission. Clang
/// evaluates the actual header with the original target and compiler flags;
/// no layout is inferred from host sizes or Cvolo's expected representation.
/// </summary>
internal static class NativeRecordLayoutProbe
{
    private sealed record Candidate(string Name, string Spelling, IReadOnlyList<Field> Fields, bool HasFlexibleTail = false);

    /// <summary>
    /// Measures complete nameable records in one syntax-only translation unit.
    /// Missing evidence leaves the source model unchanged; these facts never
    /// establish Cvolo storage compatibility or admit by-value native calls.
    /// </summary>
    public static async Task<BindingModel> ReadAsync(BindingModel model, BindingRequest request, IReadOnlyDictionary<string, string> spellings, IReadOnlySet<string> syntheticNames, IReadOnlySet<string> eligible, DiagnosticBag diagnostics, CancellationToken cancellationToken)
    {
        var probeSpellings = BuildProbeSpellings(model, spellings, syntheticNames);
        var candidates = new List<Candidate>();
        foreach (var declaration in model.Declarations)
        {
            if (!probeSpellings.TryGetValue(declaration.NativeName, out var spelling))
                continue;

            // Incomplete and zero-length arrays are not ordinary storage
            // members, including when a typedef hides the array declarator.
            if (declaration is StructDeclaration { Fields.Count: > 1 } structure &&
                ResolveArray(structure.Fields[^1].Type, model) is { Length: null or <= 0 } tail)
            {
                if (request.MeasureLayout && tail.Length is null && structure.IsOpaque &&
                    structure.Fields.All(field => !field.IsBitField && !field.IsAnonymous && field.Name.Length > 0))
                {
                    candidates.Add(new Candidate(structure.NativeName, spelling, structure.Fields, HasFlexibleTail: true));
                }

                continue;
            }

            if (!eligible.Contains(declaration.NativeName))
                continue;

            IReadOnlyList<Field>? fields = declaration switch
            {
                StructDeclaration record when !record.IsOpaque || request.MeasureLayout && !request.PreviewLayout => record.Fields,
                UnionDeclaration union when !union.IsOpaque || request.MeasureLayout && !request.PreviewLayout => union.Fields,
                _ => null
            };

            if (fields is not null && fields.All(field => !field.IsAnonymous &&
                ResolveArray(field.Type, model) is not { Length: null or <= 0 }))
                candidates.Add(new Candidate(declaration.NativeName, spelling, fields));
        }

        if (candidates.Count == 0)
            return model;

        var directory = Directory.CreateTempSubdirectory("cvolo-bindgen-record-layout-").FullName;
        try
        {
            var probeName = "__cvolo_bindgen_record_layout_" + Guid.NewGuid().ToString("N");
            var path = Path.Combine(directory, "record-layout.c");
            await File.WriteAllTextAsync(path, BuildProbe(candidates, probeName), cancellationToken);

            var args = MacroCollector.BuildBaseArguments(request);
            args.AddRange(["-x", "c", "-std=c11", "-include", Path.GetFullPath(request.InputPath), "-Xclang", "-ast-dump=json",
                "-Xclang", "-ast-dump-filter", "-Xclang", probeName, "-fsyntax-only", path]);
            var result = await ClangProcess.RunAsync(request.ClangPath, args, cancellationToken);
            if (result.ExitCode != 0)
            {
                diagnostics.Warning(DiagnosticIds.UnsupportedLayout, "Could not collect native record storage facts with Clang. No storage evidence was recorded by this probe. " + result.StdErr.Trim());
                return model;
            }

            using var document = JsonDocument.Parse(result.StdOut);
            var values = document.RootElement.GetProperty("inner").EnumerateArray()
                .Where(node => node.GetProperty("kind").GetString() == "EnumConstantDecl")
                .ToDictionary(node => node.GetProperty("name").GetString()!, ReadConstant, StringComparer.Ordinal);

            var layouts = new Dictionary<string, NativeRecordLayout>(StringComparer.Ordinal);
            var flexibleLayouts = new Dictionary<string, NativeFlexibleArrayLayout>(StringComparer.Ordinal);
            for (var i = 0; i < candidates.Count; i++)
            {
                var candidate = candidates[i];
                var prefix = $"{probeName}_{i}";
                if (candidate.HasFlexibleTail)
                {
                    if (TryReadFlexibleLayout(candidate, prefix, values) is { } flexible)
                        flexibleLayouts.Add(candidate.Name, flexible);
                    else
                        diagnostics.Warning(DiagnosticIds.UnsupportedLayout,
                            $"Incomplete native flexible array storage facts for '{candidate.Name}'; no flexible layout evidence was recorded.");

                    continue;
                }

                if (TryReadLayout(candidate, prefix, values) is { } layout)
                {
                    layouts[candidate.Name] = layout;
                }
                else
                {
                    diagnostics.Warning(DiagnosticIds.UnsupportedLayout,
                        $"Incomplete native storage facts for '{candidate.Name}'; no layout evidence was recorded.");
                }
            }

            var measured = new BindingModel(model.SourceName, model.SourceKind);
            foreach (var (key, value) in model.Metadata)
            {
                measured.Metadata[key] = value;
            }

            foreach (var declaration in model.Declarations)
            {
                if (declaration is StructDeclaration structure &&
                    flexibleLayouts.TryGetValue(structure.NativeName, out var flexible))
                {
                    measured.Add(structure with { NativeFlexibleLayout = flexible });
                    continue;
                }

                if (!layouts.TryGetValue(declaration.NativeName, out var layout))
                {
                    measured.Add(declaration);
                    continue;
                }

                measured.Add(declaration switch
                {
                    StructDeclaration record => record with { NativeLayout = layout },
                    UnionDeclaration union => union with { NativeLayout = layout },
                    _ => declaration
                });
            }

            return measured;
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>
    /// Discovers actual C type designators for synthetic record declarations.
    /// A named field can identify its anonymous type through typeof, even
    /// when the field stores an array or pointer. Keep these designators
    /// local to the storage probe; they are not new native typedef names.
    /// </summary>
    internal static Dictionary<string, string> BuildProbeSpellings(BindingModel model, IReadOnlyDictionary<string, string> spellings, IReadOnlySet<string> syntheticNames)
    {
        var result = new Dictionary<string, string>(spellings, StringComparer.Ordinal);
        var records = model.Declarations
            .Where(declaration => declaration is StructDeclaration or UnionDeclaration)
            .ToLookup(declaration => declaration.NativeName, StringComparer.Ordinal);
        var pending = new Queue<string>(result.Keys);
        while (pending.TryDequeue(out var owner))
        {
            foreach (var record in records[owner])
            {
                var fields = record switch
                {
                    StructDeclaration structure => structure.Fields,
                    UnionDeclaration union => union.Fields,
                    _ => throw new InvalidOperationException("Expected a native record.")
                };

                foreach (var field in fields)
                {
                    if (field.IsAnonymous)
                        continue;

                    var expression = $"(({result[owner]}*)0)->{field.Name}";
                    var type = field.Type;
                    while (type is ArrayType or PointerType)
                    {
                        if (type is ArrayType array)
                        {
                            expression = $"({expression})[0]";
                            type = array.ElementType;
                        }
                        else if (type is PointerType pointer)
                        {
                            expression = $"*({expression})";
                            type = pointer.ElementType;
                        }
                    }

                    if (type is not NamedType named || !syntheticNames.Contains(named.Name))
                        continue;

                    // Repeated fields of one anonymous declaration reuse the
                    // first designator. The queue also handles deeper nesting.
                    if (result.TryAdd(named.Name, $"__typeof__({expression})"))
                        pending.Enqueue(named.Name);
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Uses evaluated constants instead of parsing textual record dumps.
    /// Offsets and field sizes are obtained from the actual C designators.
    /// </summary>
    private static string BuildProbe(IReadOnlyList<Candidate> candidates, string probeName)
    {
        var source = new StringBuilder();
        source.AppendLine($"enum {probeName}");
        source.AppendLine("{");

        for (var i = 0; i < candidates.Count; i++)
        {
            var candidate = candidates[i];
            var prefix = $"{probeName}_{i}";
            source.AppendLine($"    {prefix}_size = sizeof({candidate.Spelling}),");
            source.AppendLine($"    {prefix}_align = _Alignof({candidate.Spelling}),");

            if (candidate.HasFlexibleTail)
            {
                var name = candidate.Fields[^1].Name;
                var expression = $"(({candidate.Spelling}*)0)->{name}[0]";
                source.AppendLine($"    {prefix}_offset = __builtin_offsetof({candidate.Spelling}, {name}),");
                source.AppendLine($"    {prefix}_element_size = sizeof({expression}),");
                source.AppendLine($"    {prefix}_element_align = _Alignof(__typeof__({expression})),");
                continue;
            }

            for (var j = 0; j < candidate.Fields.Count; j++)
            {
                var field = candidate.Fields[j];
                source.AppendLine($"    {prefix}_{j}_offset = __builtin_offsetof({candidate.Spelling}, {field.Name}),");
                source.AppendLine($"    {prefix}_{j}_size = sizeof((({candidate.Spelling}*)0)->{field.Name}),");
                // Measure the type's natural alignment, not the member's
                // possibly reduced placement alignment in a packed record.
                source.AppendLine($"    {prefix}_{j}_align = _Alignof(__typeof__((({candidate.Spelling}*)0)->{field.Name})),");
            }
        }

        source.AppendLine("};");
        return source.ToString();
    }

    /// <summary>
    /// Resolves only array aliases; pointer targets are not inline members.
    /// An absent length differs from a GNU zero-length array extension.
    /// </summary>
    private static ArrayType? ResolveArray(BindingType type, BindingModel model)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        while (type is NamedType named && visited.Add(named.Name) &&
            model.Find<AliasDeclaration>(named.Name) is { } alias)
        {
            type = alias.TargetType;
        }

        return type as ArrayType;
    }

    /// <summary>
    /// Retains the independent sizeof, offsetof and element measurements.
    /// Trailing padding may make sizeof larger than the member offset.
    /// Packed placement need not satisfy the element's natural alignment.
    /// </summary>
    private static NativeFlexibleArrayLayout? TryReadFlexibleLayout(Candidate candidate, string prefix, IReadOnlyDictionary<string, long?> values)
    {
        if (!values.TryGetValue(prefix + "_size", out var sizeValue) || sizeValue is not long size || size <= 0 ||
            !values.TryGetValue(prefix + "_align", out var alignValue) || alignValue is not long alignment ||
            alignment <= 0 || (alignment & (alignment - 1)) != 0 || size % alignment != 0 ||
            !values.TryGetValue(prefix + "_offset", out var offsetValue) || offsetValue is not long offset ||
            offset < 0 || offset > size ||
            !values.TryGetValue(prefix + "_element_size", out var elementSizeValue) || elementSizeValue is not long elementSize ||
            elementSize <= 0 ||
            !values.TryGetValue(prefix + "_element_align", out var elementAlignValue) || elementAlignValue is not long elementAlignment ||
            elementAlignment <= 0 || (elementAlignment & (elementAlignment - 1)) != 0 || elementSize % elementAlignment != 0)
            return null;

        return new NativeFlexibleArrayLayout(size, alignment, candidate.Fields[^1].Name, offset, elementSize, elementAlignment);
    }

    /// <summary>
    /// Requires every measured fact and checks field bounds before retaining
    /// the evidence. In particular, an offset of zero is a valid measurement.
    /// </summary>
    private static NativeRecordLayout? TryReadLayout(Candidate candidate, string prefix, IReadOnlyDictionary<string, long?> values)
    {
        if (!values.TryGetValue(prefix + "_size", out var sizeValue) || sizeValue is not long size || size <= 0 ||
            !values.TryGetValue(prefix + "_align", out var alignmentValue) || alignmentValue is not long alignment ||
            alignment <= 0 || (alignment & (alignment - 1)) != 0 || size % alignment != 0)
            return null;

        var fields = new List<NativeFieldLayout>(candidate.Fields.Count);
        for (var j = 0; j < candidate.Fields.Count; j++)
        {
            if (!values.TryGetValue($"{prefix}_{j}_offset", out var offsetValue) || offsetValue is not long offset || offset < 0 ||
                !values.TryGetValue($"{prefix}_{j}_size", out var fieldSizeValue) || fieldSizeValue is not long fieldSize ||
                fieldSize <= 0 || offset > size || fieldSize > size - offset ||
                !values.TryGetValue($"{prefix}_{j}_align", out var fieldAlignValue) ||
                fieldAlignValue is not long fieldAlignment || fieldAlignment <= 0 ||
                (fieldAlignment & (fieldAlignment - 1)) != 0)
                return null;

            fields.Add(new NativeFieldLayout(candidate.Fields[j].Name, offset, fieldSize, fieldAlignment));
        }

        return new NativeRecordLayout(size, alignment, fields);
    }

    /// <summary>
    /// Reads the evaluated constant through any implicit casts in Clang's
    /// AST. Missing and out-of-range values remain distinct from zero.
    /// </summary>
    internal static long? ReadConstant(JsonElement node)
    {
        if (node.GetProperty("kind").GetString() == "ConstantExpr" &&
            node.TryGetProperty("value", out var value))
        {
            return long.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : null;
        }

        if (node.TryGetProperty("inner", out var children))
        {
            foreach (var child in children.EnumerateArray())
            {
                if (ReadConstant(child) is long number)
                    return number;
            }
        }

        return null;
    }
}
