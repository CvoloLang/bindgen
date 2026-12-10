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

            var records = new HashSet<BindingDeclaration>();
            var types = function.Parameters.Select(parameter => parameter.Type).Prepend(function.ReturnType);
            if (!types.All(type => CollectRecords(type, model, records, new HashSet<string>(StringComparer.Ordinal))) || records.Count == 0)
                continue;

            var checks = new List<string>();
            var supported = true;

            foreach (var record in records)
            {
                if (!recordSpellings.TryGetValue(record.NativeName, out var spelling) ||
                    !TryBuildLayoutChecks(record, spelling, model, recordSpellings, checks))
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
            if (!TryBuildLayoutChecks(record, spelling, model, recordSpellings, checks, forCall: false))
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
                var layout = CombineChecks(candidates[i].Checks, 0, candidates[i].Checks.Length);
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
    /// not passed by value; direct arrays and cyclic aliases are excluded.
    /// </summary>
    private static bool CollectRecords(BindingType type, BindingModel model, HashSet<BindingDeclaration> records, HashSet<string> visited)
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

        if (model.Find<UnionDeclaration>(named.Name) is { } union)
        {
            records.Add(union);
            return true;
        }

        if (model.Find<AliasDeclaration>(named.Name) is { } alias)
            return CollectRecords(alias.TargetType, model, records, visited);

        return true;
    }

    /// <summary>
    /// Checks natural storage recursively before classifying the actual
    /// argument or result. An embedded record does not cross the call
    /// boundary separately. A single SysV eightbyte must contain an
    /// INTEGER-class member; larger supported records use MEMORY transport.
    /// Global storage keeps the flat integer policy.
    /// </summary>
    private static bool TryBuildLayoutChecks(BindingDeclaration record, string spelling, BindingModel model, IReadOnlyDictionary<string, string> recordSpellings, List<string> checks, bool forCall = true)
    {
        var active = new HashSet<string>(StringComparer.Ordinal);
        var measured = new Dictionary<string, (long Size, int Alignment, bool HasIntegerClass)>(StringComparer.Ordinal);
        var layout = CheckRecord(record, spelling);
        if (layout is not { } value)
            return false;

        // The alpha compiler rejects ordinary Cvolo function parameters
        // and returns of large unions (CVL4116/CVL4117), including the
        // generated forwarding wrapper. Do not substitute pointer ABI.
        if (forCall && record is UnionDeclaration && value.Size > 16)
            return false;

        if (!forCall || value.Size > 16)
            return true;

        return value.Size is 1 or 2 or 4 or 8 && value.HasIntegerClass;

        // Check each nested record once per root and reject cycles by value.
        // Pointer targets are never visited as embedded storage.
        (long Size, int Alignment, bool HasIntegerClass)? CheckRecord(BindingDeclaration current, string nativeSpelling)
        {
            if (measured.TryGetValue(current.NativeName, out var cached))
                return cached;

            var fields = GetNaturalFields(current, forCall);
            if (fields is null || fields.Count == 0 ||
                fields.Any(field => field.HasLayoutAttributes || field.IsAnonymous) ||
                !active.Add(current.NativeName))
                return null;

            var isUnion = current is UnionDeclaration;

            try
            {
                long offset = 0;
                var alignment = 1;
                var hasIntegerClass = false;
                foreach (var field in fields)
                {
                    if (field.IsBitField || field.BitWidth is not null)
                        return null;

                    var access = $"(({nativeSpelling}*)0)->{field.Name}";
                    if (CheckField(field.Type, access) is not { } fieldLayout)
                        return null;

                    if (isUnion)
                    {
                        checks.Add($"__builtin_offsetof({nativeSpelling}, {field.Name}) == 0");
                        offset = Math.Max(offset, fieldLayout.Size);
                    }
                    else
                    {
                        offset = AlignUp(offset, fieldLayout.Alignment);
                        checks.Add($"__builtin_offsetof({nativeSpelling}, {field.Name}) == {offset}");
                        offset += fieldLayout.Size;
                    }

                    alignment = Math.Max(alignment, fieldLayout.Alignment);
                    hasIntegerClass |= fieldLayout.HasIntegerClass;
                    // The compiler's aggregate layout uses int sizes.
                    if (offset > int.MaxValue)
                        return null;
                }

                var totalSize = AlignUp(offset, alignment);
                if (totalSize > int.MaxValue)
                    return null;

                checks.Add($"sizeof({nativeSpelling}) == {totalSize}");
                checks.Add($"_Alignof({nativeSpelling}) == {alignment}");
                var result = (totalSize, alignment, hasIntegerClass);
                measured.Add(current.NativeName, result);
                return result;
            }
            finally
            {
                active.Remove(current.NativeName);
            }
        }

        // Array elements have the same natural storage rules as embedded
        // fields. Verify their width and alignment independently of the
        // containing array's extent; never classify an element as a call.
        (long Size, int Alignment, bool HasIntegerClass)? CheckField(BindingType fieldType, string access, bool allowArray = true)
        {
            var type = forCall ? ResolveFieldAlias(fieldType, model) : fieldType;
            if (forCall && type is NamedType enumName &&
                model.Find<EnumDeclaration>(enumName.Name) is { } enumeration)
            {
                if (enumeration.StorageType is not PrimitiveType storage ||
                    EnumStorageResolver.GetStorageSpelling(storage.Kind) is not { } storageSpelling)
                    return null;

                // The emitted field remains a nominal enum. Verify that its
                // resolved integer representation is compatible with the
                // actual native field (including an array element).
                checks.Add($"__builtin_types_compatible_p(__typeof__({access}), {storageSpelling})");
                type = storage;
            }

            string? callbackSpelling = null;
            if (forCall && type is NamedType callbackName &&
                model.Find<CallbackDeclaration>(callbackName.Name) is { } callback)
            {
                callbackSpelling = GetCallbackSpelling(callback, model);
                if (callbackSpelling is null)
                    return null;

                checks.Add($"__builtin_types_compatible_p(__typeof__({access}), {callbackSpelling})");
            }

            var size = type switch
            {
                PrimitiveType { Kind: PrimitiveKind.SByte or PrimitiveKind.Byte } => 1L,
                PrimitiveType { Kind: PrimitiveKind.Short or PrimitiveKind.UShort } => 2L,
                PrimitiveType { Kind: PrimitiveKind.Int or PrimitiveKind.UInt } => 4L,
                PrimitiveType { Kind: PrimitiveKind.Long or PrimitiveKind.ULong or PrimitiveKind.LongLong or PrimitiveKind.ULongLong } => 8L,
                PrimitiveType { Kind: PrimitiveKind.Float } when forCall => 4L,
                PrimitiveType { Kind: PrimitiveKind.Double } when forCall => 8L,
                PointerType pointer when forCall && IsSupportedDataPointer(pointer, model) => 8L,
                NamedType when callbackSpelling is not null => 8L,
                _ => 0L
            };
            var alignment = (int)size;
            var floatingPoint = type is PrimitiveType { Kind: PrimitiveKind.Float or PrimitiveKind.Double };
            var hasIntegerClass = size > 0 && !floatingPoint;
            if (forCall && floatingPoint)
            {
                var nativeType = type is PrimitiveType { Kind: PrimitiveKind.Float } ? "float" : "double";
                checks.Add($"__builtin_types_compatible_p(__typeof__({access}), {nativeType})");
            }

            if (forCall && type is NamedType named &&
                (model.Find<StructDeclaration>(named.Name) as BindingDeclaration ??
                    model.Find<UnionDeclaration>(named.Name)) is { } child)
            {
                if (!recordSpellings.TryGetValue(child.NativeName, out var childSpelling) ||
                    CheckRecord(child, childSpelling) is not { } childLayout)
                    return null;

                size = childLayout.Size;
                alignment = childLayout.Alignment;
                hasIntegerClass = childLayout.HasIntegerClass;
                checks.Add($"__builtin_types_compatible_p(__typeof__({access}), {childSpelling})");
            }
            else if (forCall && allowArray && type is ArrayType array &&
                array.Length is > 0 and <= int.MaxValue)
            {
                // Multidimensional and pointer-element arrays remain outside
                // this initial subset, including through element typedefs.
                if (ResolveFieldAlias(array.ElementType, model) is not (PrimitiveType or NamedType) ||
                    CheckField(array.ElementType, $"({access})[0]", allowArray: false) is not { } element)
                    return null;

                var length = array.Length.Value;
                if (element.Size > int.MaxValue / length)
                    return null;

                size = element.Size * length;
                alignment = element.Alignment;
                hasIntegerClass = element.HasIntegerClass;
            }

            if (size <= 0)
                return null;

            checks.Add($"sizeof({access}) == {size}");
            if (forCall)
                checks.Add($"_Alignof(__typeof__({access})) == {alignment}");

            return (size, alignment, hasIntegerClass);
        }
    }

    /// <summary>
    /// Returns fields only for naturally laid out, complete records.
    /// Raw union layout is supported for calls, not imported global storage.
    /// </summary>
    private static IReadOnlyList<Field>? GetNaturalFields(BindingDeclaration declaration, bool forCall)
    {
        return declaration switch
        {
            StructDeclaration { IsOpaque: false, IsPacked: false, HasPragmaPacking: false, ExplicitAlignment: null } record
                when IsNaturalLayout(record.PreviewLayout) => record.Fields,
            UnionDeclaration { IsOpaque: false, IsPacked: false, HasPragmaPacking: false, ExplicitAlignment: null } union
                when forCall && IsNaturalLayout(union.PreviewLayout) => union.Fields,
            _ => null
        };
    }

    /// <summary>
    /// A preview directive cannot provide native transport evidence for a
    /// custom layout, even if its measured total size happens to match.
    /// </summary>
    private static bool IsNaturalLayout(NativeLayoutDirective? layout)
    {
        return layout is not ({ Pack: not null } or { Align: not null } or { Size: not null } or { IsExplicit: true });
    }

    /// <summary>
    /// Resolves ordinary declared typedef chains for integer-class fields.
    /// Retains declared record, enum and callback types for storage checking.
    /// Unresolved external aliases remain excluded.
    /// Original field spelling is retained for source emission.
    /// </summary>
    private static BindingType? ResolveFieldAlias(BindingType type, BindingModel model)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        while (type is NamedType named)
        {
            if (model.Find<StructDeclaration>(named.Name) is not null ||
                model.Find<UnionDeclaration>(named.Name) is not null ||
                model.Find<EnumDeclaration>(named.Name) is not null ||
                model.Find<CallbackDeclaration>(named.Name) is not null)
                return type;

            if (!visited.Add(named.Name) ||
                model.Find<AliasDeclaration>(named.Name) is not { } alias)
                return null;

            type = alias.TargetType;
        }

        return type;
    }

    /// <summary>
    /// Builds the exact C pointer type for a restricted native delegate
    /// signature. Clang checks this type against the physical field, not
    /// merely its size. The independent callback validator still applies.
    /// Aggregate values, nested callbacks, unspecified prototypes and
    /// non-default conventions cannot enter this verified subset.
    /// </summary>
    private static string? GetCallbackSpelling(CallbackDeclaration callback, BindingModel model)
    {
        if (!callback.HasPrototype || callback.IsVariadic || callback.CallingConvention != CallingConvention.C)
            return null;

        var returnType = GetCallbackValueSpelling(callback.ReturnType, model, allowVoid: true);
        if (returnType is null)
            return null;

        var parameters = new List<string>();
        foreach (var parameter in callback.Parameters)
        {
            var spelling = GetCallbackValueSpelling(parameter.Type, model, allowVoid: false);
            if (spelling is null)
                return null;

            parameters.Add(spelling);
        }

        var parameterList = parameters.Count == 0 ? "void" : string.Join(", ", parameters);
        return $"{returnType} (*)({parameterList})";
    }

    /// <summary>
    /// Resolves simple scalar and immediate primitive-pointer positions.
    /// Preserves pointee constness in the native compatibility expression.
    /// Nominal enum, record, delegate and pointer-to-pointer positions are
    /// intentionally excluded until their call paths are tested separately.
    /// </summary>
    private static string? GetCallbackValueSpelling(BindingType type, BindingModel model, bool allowVoid)
    {
        var resolved = ResolveFieldAlias(type, model);
        if (resolved is PrimitiveType primitive)
        {
            return primitive.Kind switch
            {
                PrimitiveKind.Void when allowVoid => "void",
                PrimitiveKind.Float => "float",
                PrimitiveKind.Double => "double",
                _ => EnumStorageResolver.GetStorageSpelling(primitive.Kind)
            };
        }

        if (resolved is not PointerType { ElementType: PrimitiveType element } pointer)
            return null;

        var pointee = GetCallbackValueSpelling(element, model, allowVoid: true);
        if (pointee is null)
            return null;

        return $"{(pointer.IsConst ? "const " : string.Empty)}{pointee}*";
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

    /// <summary>
    /// Builds a balanced conjunction so Clang's JSON AST depth grows
    /// logarithmically rather than linearly with the number of layout facts.
    /// All checks are still required to succeed.
    /// </summary>
    private static string CombineChecks(string[] checks, int start, int count)
    {
        if (count == 0)
            return "1";

        if (count == 1)
            return $"({checks[start]})";

        var leftCount = count / 2;
        var left = CombineChecks(checks, start, leftCount);
        var right = CombineChecks(checks, start + leftCount, count - leftCount);
        return $"({left} && {right})";
    }

    private static long AlignUp(long offset, int alignment)
    {
        return (offset + alignment - 1) / alignment * alignment;
    }
}
