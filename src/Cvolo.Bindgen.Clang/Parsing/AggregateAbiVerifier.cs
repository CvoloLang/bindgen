using System.Text;
using System.Text.Json;
using Cvolo.Bindgen.Clang.Preprocessor;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Metadata;
using Cvolo.Bindgen.Core.Models.Types;
using Cvolo.Bindgen.Core.Pipeline;

namespace Cvolo.Bindgen.Clang.Parsing;

/// <summary>
/// Verifies the initial aggregate ABI subset supported by Cvolo 0.0.21-alpha
/// on Linux x64. Admission requires both a supported Cvolo field shape and
/// agreement with the layout computed by the same Clang target.
/// </summary>
internal static class AggregateAbiVerifier
{
    /// <summary>
    /// Verifies function signatures and eligible foreign record storage in one syntax-only Clang probe.
    /// No target code is executed. Missing evidence leaves the existing
    /// strict/partial policy in effect.
    /// </summary>
    public static async Task VerifyAsync(BindingModel model, BindingRequest request, IReadOnlyDictionary<string, string> recordSpellings, IReadOnlySet<string> nonDefaultFunctions, IReadOnlySet<string> aggregateGlobals, DiagnosticBag diagnostics, CancellationToken cancellationToken)
    {
        var candidates = new List<(string MetadataKey, string[] Checks)>();

        foreach (var function in model.Functions)
        {
            if (!function.HasPrototype || function.IsVariadic || function.CallingConvention != CallingConvention.C ||
                nonDefaultFunctions.Contains(function.NativeName))
                continue;

            var records = new HashSet<StructDeclaration>();
            var types = function.Parameters.Select(parameter => parameter.Type).Prepend(function.ReturnType);
            if (!types.All(type => CollectRecords(type, model, records, new HashSet<string>(StringComparer.Ordinal))) || records.Count == 0)
                continue;

            var checks = new List<string>();
            var supported = true;

            foreach (var record in records)
            {
                if (!recordSpellings.TryGetValue(record.NativeName, out var spelling) ||
                    !TryBuildLayoutChecks(record, spelling, model, checks))
                {
                    supported = false;
                    break;
                }
            }

            if (supported)
            {
                candidates.Add(("abi.aggregate.verified." + function.NativeName, checks.ToArray()));
            }
        }

        foreach (var global in model.Globals.Where(global => aggregateGlobals.Contains(global.NativeName)))
        {
            if (global.Type is not NamedType named ||
                model.Find<StructDeclaration>(named.Name) is not { } record ||
                !recordSpellings.TryGetValue(record.NativeName, out var spelling))
                continue;

            var checks = new List<string>();
            if (!TryBuildLayoutChecks(record, spelling, model, checks, forCall: false))
                continue;

            checks.Add($"__builtin_types_compatible_p(__typeof__({global.NativeName}), {spelling})");
            checks.Add($"sizeof({global.NativeName}) == sizeof({spelling})");
            foreach (var field in record.Fields)
            {
                // A scalar BindingType does not encode top-level qualifiers
                // on a field. Never import such storage as a mutable record.
                var access = $"(({spelling}*)0)->{field.Name}";
                checks.Add($"!__builtin_types_compatible_p(__typeof__(&({access})), const __typeof__({access}) *)");
                checks.Add($"!__builtin_types_compatible_p(__typeof__(&({access})), volatile __typeof__({access}) *)");
            }

            candidates.Add(("abi.global.verified." + global.NativeName, checks.ToArray()));
        }

        if (candidates.Count == 0)
            return;

        var directory = Directory.CreateTempSubdirectory("cvolo-bindgen-aggregate-").FullName;
        try
        {
            var probeName = "__cvolo_bindgen_aggregate_" + Guid.NewGuid().ToString("N");
            var path = Path.Combine(directory, "aggregate.c");
            var source = new StringBuilder();
            source.AppendLine($"enum {probeName}");
            source.AppendLine("{");
            source.AppendLine("#if defined(__linux__) && defined(__x86_64__) && defined(__LP64__)");

            for (var i = 0; i < candidates.Count; i++)
            {
                var layout = string.Join(" && ", candidates[i].Checks);
                source.AppendLine($"    {probeName}_{i} = (__builtin_types_compatible_p(void (*)(void), void (__attribute__((sysv_abi)) *)(void)) && {layout}),");
            }

            source.AppendLine("#else");

            for (var i = 0; i < candidates.Count; i++)
            {
                source.AppendLine($"    {probeName}_{i} = 0,");
            }

            source.AppendLine("#endif");
            source.AppendLine("};");
            await File.WriteAllTextAsync(path, source.ToString(), cancellationToken);

            var args = MacroCollector.BuildBaseArguments(request);
            args.AddRange(["-x", "c", "-std=c11", "-include", Path.GetFullPath(request.InputPath), "-Xclang", "-ast-dump=json", "-Xclang", "-ast-dump-filter", "-Xclang", probeName, "-fsyntax-only", path]);
            var result = await ClangProcess.RunAsync(request.ClangPath, args, cancellationToken);
            if (result.ExitCode != 0)
            {
                diagnostics.Warning(DiagnosticIds.UnsupportedLayout, "Could not verify native aggregate layouts with Clang; aggregate signatures and storage remain unsupported. " + result.StdErr.Trim());
                return;
            }

            using var document = JsonDocument.Parse(result.StdOut);
            var verified = document.RootElement.GetProperty("inner").EnumerateArray()
                .Where(node => node.GetProperty("kind").GetString() == "EnumConstantDecl" &&
                    node.GetProperty("inner").EnumerateArray().Any(child =>
                        child.GetProperty("kind").GetString() == "ConstantExpr" &&
                        child.TryGetProperty("value", out var value) && value.GetString() == "1"))
                .Select(node => node.GetProperty("name").GetString())
                .ToHashSet(StringComparer.Ordinal);

            for (var i = 0; i < candidates.Count; i++)
            {
                if (verified.Contains($"{probeName}_{i}"))
                {
                    model.Metadata[candidates[i].MetadataKey] = "cvolo-0.0.21-alpha-linux-x64";
                }
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>
    /// Resolves direct record positions through typedefs. Pointer targets are
    /// not passed by value; unions, arrays and cyclic aliases are excluded.
    /// </summary>
    private static bool CollectRecords(BindingType type, BindingModel model, HashSet<StructDeclaration> records, HashSet<string> visited)
    {
        if (type is ArrayType)
            return false;

        if (type is not NamedType named)
            return true;

        if (!visited.Add(named.Name))
            return false;

        if (model.Find<StructDeclaration>(named.Name) is { } record)
        {
            records.Add(record);
            return true;
        }

        if (model.Find<UnionDeclaration>(named.Name) is not null)
            return false;

        if (model.Find<AliasDeclaration>(named.Name) is { } alias)
            return CollectRecords(alias.TargetType, model, records, visited);

        return true;
    }

    /// <summary>
    /// Computes the natural Cvolo layout for flat integer-class fields and asks
    /// Clang to verify every field offset, field size, aggregate size and
    /// alignment. The compiler's unimplemented split-register class (9..16
    /// bytes) is excluded for function calls only; globals are storage,
    /// not argument transport. Non-natural layouts are always excluded.
    /// </summary>
    private static bool TryBuildLayoutChecks(StructDeclaration record, string spelling, BindingModel model, List<string> checks, bool forCall = true)
    {
        if (record.IsOpaque || record.IsPacked || record.HasPragmaPacking || record.ExplicitAlignment is not null ||
            record.PreviewLayout is { Pack: not null } or { Align: not null } or { Size: not null } or { IsExplicit: true } ||
            record.Fields.Any(field => field.HasLayoutAttributes) ||
            record.Fields.Count == 0)
            return false;

        long offset = 0;
        var alignment = 1;

        foreach (var field in record.Fields)
        {
            if (field.IsBitField || field.BitWidth is not null)
                return false;

            // Only call transport is expanded here; foreign global admission
            // retains its existing qualifier and field-shape policy.
            var type = forCall ? ResolveFieldAlias(field.Type, model) : field.Type;
            var size = type switch
            {
                PrimitiveType { Kind: PrimitiveKind.SByte or PrimitiveKind.Byte } => 1,
                PrimitiveType { Kind: PrimitiveKind.Short or PrimitiveKind.UShort } => 2,
                PrimitiveType { Kind: PrimitiveKind.Int or PrimitiveKind.UInt } => 4,
                PrimitiveType { Kind: PrimitiveKind.Long or PrimitiveKind.ULong or PrimitiveKind.LongLong or PrimitiveKind.ULongLong } => 8,
                PointerType pointer when forCall && IsSupportedDataPointer(pointer, model) => 8,
                _ => 0
            };

            if (size == 0)
                return false;

            offset = AlignUp(offset, size);
            checks.Add($"__builtin_offsetof({spelling}, {field.Name}) == {offset}");
            checks.Add($"sizeof((({spelling}*)0)->{field.Name}) == {size}");
            if (type is PointerType)
                checks.Add($"_Alignof(__typeof__((({spelling}*)0)->{field.Name})) == {size}");

            offset += size;
            alignment = Math.Max(alignment, size);
        }

        var totalSize = AlignUp(offset, alignment);
        if (forCall && totalSize is not (1 or 2 or 4 or 8) && totalSize <= 16)
            return false;

        checks.Add($"sizeof({spelling}) == {totalSize}");
        checks.Add($"_Alignof({spelling}) == {alignment}");
        return true;
    }

    /// <summary>
    /// Resolves ordinary declared typedef chains for integer-class fields.
    /// Records, enums, callback types and unresolved external aliases are
    /// excluded. The original field spelling is retained for source emission.
    /// </summary>
    private static BindingType? ResolveFieldAlias(BindingType type, BindingModel model)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        while (type is NamedType named)
        {
            if (!visited.Add(named.Name) ||
                model.Find<StructDeclaration>(named.Name) is not null ||
                model.Find<UnionDeclaration>(named.Name) is not null ||
                model.Find<EnumDeclaration>(named.Name) is not null ||
                model.Find<CallbackDeclaration>(named.Name) is not null ||
                model.Find<AliasDeclaration>(named.Name) is not { } alias)
                return null;

            type = alias.TargetType;
        }

        return type;
    }

    /// <summary>
    /// Admits ordinary scalar/void pointers and pointers to known opaque
    /// records. Their representation is one native address on the verified
    /// Linux x64 target. Pointer targets are not transported by value.
    /// Arrays, callbacks, nested pointers and other named pointees are
    /// deliberately outside this initial field subset.
    /// </summary>
    private static bool IsSupportedDataPointer(PointerType pointer, BindingModel model)
    {
        return pointer.ElementType is PrimitiveType ||
            pointer.ElementType is NamedType named &&
            (model.Find<StructDeclaration>(named.Name) is { IsOpaque: true } ||
                model.Find<UnionDeclaration>(named.Name) is { IsOpaque: true });
    }

    private static long AlignUp(long offset, int alignment)
    {
        return (offset + alignment - 1) / alignment * alignment;
    }
}
