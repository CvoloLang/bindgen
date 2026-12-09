using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Types;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Naming;

namespace Cvolo.Bindgen.Core.Mapping;

public sealed class CAbiTypeMapper(INamingPolicy? naming = null) : ITypeMapper
{
    private readonly INamingPolicy _naming = naming ?? new DefaultNamingPolicy();
    private static readonly Dictionary<string, string> StandardNames = new(StringComparer.Ordinal)
    {
        ["size_t"] = "nuint",
        ["ptrdiff_t"] = "nint",
        ["intptr_t"] = "nint",
        ["uintptr_t"] = "nuint",
        ["int8_t"] = "sbyte",
        ["uint8_t"] = "byte",
        ["int16_t"] = "short",
        ["uint16_t"] = "ushort",
        ["int32_t"] = "int",
        ["uint32_t"] = "uint",
        ["int64_t"] = "long",
        ["uint64_t"] = "ulong",
        ["int_least8_t"] = "sbyte",
        ["uint_least8_t"] = "byte",
        ["int_least16_t"] = "short",
        ["uint_least16_t"] = "ushort",
        ["int_least32_t"] = "int",
        ["uint_least32_t"] = "uint",
        ["int_least64_t"] = "long",
        ["uint_least64_t"] = "ulong"
    };

    public CvoloType Map(BindingType type, BindingModel model, TypeUsage usage, DiagnosticBag diagnostics)
        => MapCore(type, model, usage, diagnostics, new HashSet<string>(StringComparer.Ordinal));

    private CvoloType MapCore(
        BindingType type,
        BindingModel model,
        TypeUsage usage,
        DiagnosticBag diagnostics,
        HashSet<string> resolving)
    {
        switch (type)
        {
            case PrimitiveType primitive:
                return MapPrimitive(primitive.Kind, model, diagnostics);

            case PointerType pointer:
            {
                // Pointer-to-pointer is still one native address at the FFI boundary.
                // Cvolo's current raw-pointer syntax does not support T** reliably.
                // An nint* gives callers an addressable array of pointer-sized slots
                // without emitting an invalid nested pointer type such as void**.
                // Keep the full native pointer graph in BindingModel for future typed lowering.
                if (NativePointerShape.IsNestedPointer(pointer, model))
                {
                    return new CvoloType("nint*", RequiresUnsafe: true, IsPointerLike: true);
                }

                if (pointer.ElementType is PrimitiveType { Kind: PrimitiveKind.Void })
                    return new CvoloType("void*", RequiresUnsafe: true, IsPointerLike: true);

                // An incomplete or zero-length C array typedef cannot be
                // emitted as a fixed array or silently turned into a pointer
                // alias. Preserve only its address at the FFI boundary.
                if (model.SourceKind == "clang" && OpaqueTypeResolver.ReferencesOpaqueByValue(pointer.ElementType, model))
                    return new CvoloType("void*", RequiresUnsafe: true, IsPointerLike: true);

                if (pointer.ElementType is NamedType named &&
                    (IsOpaque(named.Name, model) || IsNativeFileHandle(named.Name)))
                    return new CvoloType("void*", RequiresUnsafe: true, IsPointerLike: true);

                // Names originating from unimported system headers are not
                // defined in the generated Cvolo package. At a pointer
                // boundary their address is ABI-safe as void*, whereas an
                // invented named type would make the generated files invalid.
                if (pointer.ElementType is NamedType external && !IsKnownName(external.Name, model))
                {
                    diagnostics.Warning(DiagnosticIds.UnsupportedType,
                        $"Native pointer target '{external.Name}' has no declaration in this binding. Using void* rather than emitting an unresolved Cvolo type.");
                    return new CvoloType("void*", RequiresUnsafe: true, IsPointerLike: true);
                }

                var element = MapCore(pointer.ElementType, model, TypeUsage.Field, diagnostics, resolving);
                if (element.Text == "void")
                    return new CvoloType("void*", true, true);

                return new CvoloType(element.Text + "*", RequiresUnsafe: true, IsPointerLike: true);
            }

            case ArrayType array:
            {
                var element = MapCore(array.ElementType, model, TypeUsage.Field, diagnostics, resolving);
                if (array.Length is null)
                    return new CvoloType(element.Text + "*", RequiresUnsafe: true, IsPointerLike: true);
                return new CvoloType($"{element.Text}[{array.Length.Value}]", element.RequiresUnsafe, element.IsPointerLike);
            }

            case FunctionPointerType functionPointer:
            {
                var ret = MapCore(functionPointer.ReturnType, model, TypeUsage.Return, diagnostics, resolving);
                var args = functionPointer.Parameters
                    .Select(p => MapCore(p.Type, model, TypeUsage.Parameter, diagnostics, resolving).Text)
                    .ToArray();
                return new CvoloType($"fn*({string.Join(", ", args)}) -> {ret.Text}", RequiresUnsafe: true, IsPointerLike: true);
            }

            case NamedType named:
                return MapNamed(named, model, usage, diagnostics, resolving);

            default:
                diagnostics.Error(DiagnosticIds.UnsupportedType, $"Unsupported binding type '{type.GetType().Name}'.");
                return new CvoloType("void*", true, true);
        }
    }

    private static CvoloType MapPrimitive(PrimitiveKind kind, BindingModel model, DiagnosticBag diagnostics)
    {
        var text = kind switch
        {
            PrimitiveKind.Void => "void",
            PrimitiveKind.Bool => "bool",
            PrimitiveKind.SByte => "sbyte",
            PrimitiveKind.Byte => "byte",
            PrimitiveKind.Short => "short",
            PrimitiveKind.UShort => "ushort",
            PrimitiveKind.Int => "int",
            PrimitiveKind.UInt => "uint",
            PrimitiveKind.Long => GetLongType(model, diagnostics, signed: true),
            PrimitiveKind.ULong => GetLongType(model, diagnostics, signed: false),
            PrimitiveKind.LongLong => "long",
            PrimitiveKind.ULongLong => "ulong",
            PrimitiveKind.Float => "float",
            PrimitiveKind.Double => "double",
            // TODO(INC 10): switch plain C char to nchar only when the SDK
            // supports the new nominal type and its target-specific ABI.
            // The current alpha uses an eight-bit char; the future char is
            // a 32-bit Unicode scalar. Byte and SByte mappings stay unchanged.
            PrimitiveKind.Char => "char",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        return new CvoloType(text);
    }

    private CvoloType MapNamed(
        NamedType named,
        BindingModel model,
        TypeUsage usage,
        DiagnosticBag diagnostics,
        HashSet<string> resolving)
    {
        if (StandardNames.TryGetValue(named.Name, out var standard))
            return new CvoloType(standard);

        if (IsFastInteger(named.Name))
        {
            if (model.Metadata.TryGetValue("typedef." + named.Name, out var spelling) &&
                Enum.TryParse<PrimitiveKind>(spelling, out var kind) &&
                kind is PrimitiveKind.SByte or PrimitiveKind.Byte or PrimitiveKind.Short or PrimitiveKind.UShort or
                    PrimitiveKind.Int or PrimitiveKind.UInt or PrimitiveKind.Long or PrimitiveKind.ULong or
                    PrimitiveKind.LongLong or PrimitiveKind.ULongLong)
            {
                return MapPrimitive(kind, model, diagnostics);
            }

            diagnostics.Error(DiagnosticIds.UnsupportedType, $"Native type '{named.Name}' has no verified target typedef.");
            return new CvoloType("void*", true, true);
        }

        if (named.Name == "wchar_t" &&
            model.Metadata.TryGetValue("sizeof.wchar", out var wcharSizeText) &&
            int.TryParse(wcharSizeText, out var wcharSize) &&
            model.Metadata.TryGetValue("wchar.type", out var wcharType))
        {
            var unsigned = wcharType.Contains("unsigned", StringComparison.Ordinal);
            if (wcharSize is 2 or 4)
                return new CvoloType(wcharSize == 2
                    ? (unsigned ? "ushort" : "short")
                    : (unsigned ? "uint" : "int"));
        }

        if (named.Name is "va_list" or "__builtin_va_list" or "wchar_t")
        {
            diagnostics.Error(DiagnosticIds.UnsupportedType,
                $"Native type '{named.Name}' has no verified by-value ABI mapping for the target. Do not emit an invented Cvolo type.");
            return new CvoloType("void*", true, true);
        }

        var callback = model.Find<CallbackDeclaration>(named.Name);
        if (callback is not null)
            return new CvoloType(_naming.Callback(callback));

        var record = model.Find<StructDeclaration>(named.Name);
        if (record is not null)
        {
            if (record.IsOpaque)
            {
                diagnostics.Error(DiagnosticIds.UnsupportedType,
                    $"Opaque native type '{named.Name}' cannot cross the ABI by value. Use a pointer to it.", record.Location);
                return new CvoloType("void*", true, true);
            }
            return new CvoloType(_naming.Type(record));
        }

        var union = model.Find<UnionDeclaration>(named.Name);
        if (union is not null)
        {
            if (union.IsOpaque)
            {
                diagnostics.Error(DiagnosticIds.UnsupportedType,
                    $"Opaque native union '{named.Name}' cannot cross the ABI by value. Use a pointer to it.", union.Location);
                return new CvoloType("void*", true, true);
            }
            return new CvoloType(_naming.Type(union));
        }

        if (model.Find<EnumDeclaration>(named.Name) is { } enumDecl)
            return new CvoloType(_naming.Type(enumDecl));

        var alias = model.Find<AliasDeclaration>(named.Name);
        if (alias is not null)
        {
            if (!resolving.Add(named.Name))
            {
                diagnostics.Error(DiagnosticIds.UnsupportedType, $"Alias cycle involving '{named.Name}'.", alias.Location);
                return new CvoloType("void*", true, true);
            }

            try
            {
                // Preserve the spelling but inherit safety and representation
                // from the actual target, including chains of typedefs.
                var target = MapCore(alias.TargetType, model, usage, diagnostics, resolving);
                return target with { Text = _naming.Type(alias) };
            }
            finally
            {
                resolving.Remove(named.Name);
            }
        }

        // Included scalar typedefs use the actual target type reported by Clang.
        if (model.Metadata.TryGetValue("typedef." + named.Name, out var nativeKind) &&
            Enum.TryParse<PrimitiveKind>(nativeKind, out var primitiveKind))
        {
            return MapPrimitive(primitiveKind, model, diagnostics);
        }

        diagnostics.Error(DiagnosticIds.UnsupportedType,
            $"Native type '{named.Name}' has no verified by-value ABI mapping.");
        return new CvoloType("void");
    }

    /// <summary>
    /// Returns the expected byte width of the mapped source type for preview
    /// validation. This checks scalar widths and array extent, not Cvolo
    /// alignment, compiler support or native calling classification.
    /// </summary>
    internal long? GetPreviewStorageSize(BindingType type, BindingModel model, Func<string, long?> getRecordSize)
    {
        var resolving = new HashSet<string>(StringComparer.Ordinal);
        return GetSize(type);

        long? GetSize(BindingType value)
        {
            switch (value)
            {
                case PointerType:
                case FunctionPointerType:
                    return GetPointerSize();
                case ArrayType { Length: long length } array when length > 0:
                    var elementSize = GetSize(array.ElementType);
                    if (elementSize is not long size || size <= 0 || length > long.MaxValue / size)
                        return null;

                    return size * length;
                case PrimitiveType primitive:
                    return GetScalarSize(primitive);
                case NamedType named when resolving.Add(named.Name):
                    try
                    {
                        // Match MapNamed's precedence, including its fixed
                        // standard names and target-specific scalar typedefs.
                        if (StandardNames.ContainsKey(named.Name) || IsFastInteger(named.Name) ||
                            named.Name is "wchar_t" or "va_list" or "__builtin_va_list")
                            return GetScalarSize(named);

                        if (model.Find<CallbackDeclaration>(named.Name) is not null)
                            return GetPointerSize();

                        if (model.Find<StructDeclaration>(named.Name) is not null ||
                            model.Find<UnionDeclaration>(named.Name) is not null)
                            return getRecordSize(named.Name);

                        if (model.Find<EnumDeclaration>(named.Name) is { } enumeration)
                            return GetSize(enumeration.StorageType);

                        if (model.Find<AliasDeclaration>(named.Name) is { } alias)
                            return GetSize(alias.TargetType);

                        return GetScalarSize(named);
                    }
                    finally
                    {
                        resolving.Remove(named.Name);
                    }
                default:
                    return null;
            }
        }

        long? GetPointerSize()
        {
            if (model.Metadata.TryGetValue("sizeof.pointer", out var pointerSize))
            {
                return pointerSize switch
                {
                    "4" => 4L,
                    "8" => 8L,
                    _ => null
                };
            }

            return null;
        }

        long? GetScalarSize(BindingType scalar)
        {
            // Use the actual mapper rather than inferring C long/wchar widths
            // or assuming that a native typedef's name proves its size.
            var mappingDiagnostics = new DiagnosticBag();
            var mapped = Map(scalar, model, TypeUsage.Field, mappingDiagnostics);
            if (mappingDiagnostics.HasErrors)
                return null;

            // TODO(INC 10): update this preview width table with the SDK
            // cutover: nchar is one byte, Unicode char is four bytes.
            return mapped.Text switch
            {
                "bool" or "byte" or "sbyte" or "char" => 1L,
                "short" or "ushort" => 2L,
                "int" or "uint" or "float" => 4L,
                "long" or "ulong" or "double" => 8L,
                "nint" or "nuint" => GetPointerSize(),
                _ => null
            };
        }
    }

    private static bool IsKnownName(string name, BindingModel model)
        => StandardNames.ContainsKey(name)
            || IsFastInteger(name)
            || model.Metadata.ContainsKey("typedef." + name)
            || (name == "wchar_t" && model.Metadata.ContainsKey("sizeof.wchar") && model.Metadata.ContainsKey("wchar.type"))
            || model.Find<CallbackDeclaration>(name) is not null
            || model.Find<StructDeclaration>(name) is not null
            || model.Find<UnionDeclaration>(name) is not null
            || model.Find<EnumDeclaration>(name) is not null
            || model.Find<AliasDeclaration>(name) is not null;

    private static bool IsNativeFileHandle(string name)
        => name is "FILE" or "_IO_FILE" or "__sFILE" or "_iobuf";

    private static bool IsOpaque(string name, BindingModel model)
        => OpaqueTypeResolver.ReferencesOpaqueByValue(new NamedType(name), model);

    /// <summary>
    /// Identifies standard fast-integer typedefs whose widths are not fixed by C.
    /// </summary>
    private static bool IsFastInteger(string name)
    {
        return name is "int_fast8_t" or "uint_fast8_t" or "int_fast16_t" or "uint_fast16_t" or
            "int_fast32_t" or "uint_fast32_t" or "int_fast64_t" or "uint_fast64_t";
    }

    /// <summary>
    /// Maps the C long type only when the target width is known.
    /// An error prevents generation when the ABI cannot be represented.
    /// </summary>
    private static string GetLongType(BindingModel model, DiagnosticBag diagnostics, bool signed)
    {
        if (model.Metadata.TryGetValue("sizeof.long", out var value))
        {
            if (value == "4")
                return signed ? "int" : "uint";

            if (value == "8")
                return signed ? "long" : "ulong";
        }

        diagnostics.Error(DiagnosticIds.UnsupportedType, "The target C long width is missing or unsupported.");
        return "void";
    }
}
