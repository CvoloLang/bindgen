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
        ["uint_least64_t"] = "ulong",
        ["int_fast8_t"] = "sbyte",
        ["uint_fast8_t"] = "byte",
        ["int_fast16_t"] = "short",
        ["uint_fast16_t"] = "ushort",
        ["int_fast32_t"] = "int",
        ["uint_fast32_t"] = "uint",
        ["int_fast64_t"] = "long",
        ["uint_fast64_t"] = "ulong"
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
                return MapPrimitive(primitive.Kind, model);

            case PointerType pointer:
            {
                // Pointer-to-pointer is still one native address at the FFI boundary.
                // Cvolo's current raw-pointer syntax does not support T** reliably.
                // An nint* gives callers an addressable array of pointer-sized slots
                // without emitting an invalid nested pointer type such as void**.
                // Keep the full native pointer graph in BindingModel for future typed lowering.
                if (pointer.ElementType is PointerType or FunctionPointerType)
                {
                    return new CvoloType("nint*", RequiresUnsafe: true, IsPointerLike: true);
                }

                if (pointer.ElementType is PrimitiveType { Kind: PrimitiveKind.Void })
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

    private static CvoloType MapPrimitive(PrimitiveKind kind, BindingModel model)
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
            PrimitiveKind.Long => GetLongType(model, signed: true),
            PrimitiveKind.ULong => GetLongType(model, signed: false),
            PrimitiveKind.LongLong => "long",
            PrimitiveKind.ULongLong => "ulong",
            PrimitiveKind.Float => "float",
            PrimitiveKind.Double => "double",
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
                // Preserve the public alias name in generated signatures. Its own declaration is emitted separately.
                return new CvoloType(_naming.Type(alias));
            }
            finally
            {
                resolving.Remove(named.Name);
            }
        }

        // Native SDK/platform typedefs that were introduced by included headers are intentionally
        // not copied into the model. Recognize the common spelling first; otherwise preserve the
        // name and emit a diagnostic so the user can add an override later.
        diagnostics.Warning(DiagnosticIds.UnsupportedType,
            $"Unknown named native type '{named.Name}' was preserved verbatim. Verify that Cvolo can resolve it or add a mapper override.");
        return new CvoloType(CvoloIdentifier.PascalCase(named.Name));
    }

    private static bool IsKnownName(string name, BindingModel model)
        => StandardNames.ContainsKey(name)
            || model.Find<CallbackDeclaration>(name) is not null
            || model.Find<StructDeclaration>(name) is not null
            || model.Find<UnionDeclaration>(name) is not null
            || model.Find<EnumDeclaration>(name) is not null
            || model.Find<AliasDeclaration>(name) is not null;

    private static bool IsNativeFileHandle(string name)
        => name is "FILE" or "_IO_FILE" or "__sFILE" or "_iobuf";

    private static bool IsOpaque(string name, BindingModel model)
        => OpaqueTypeResolver.ReferencesOpaqueByValue(new NamedType(name), model);

    private static string GetLongType(BindingModel model, bool signed)
    {
        if (model.Metadata.TryGetValue("sizeof.long", out var value) && int.TryParse(value, out var size))
            return size <= 4 ? (signed ? "int" : "uint") : (signed ? "long" : "ulong");

        return signed ? "long" : "ulong";
    }
}
