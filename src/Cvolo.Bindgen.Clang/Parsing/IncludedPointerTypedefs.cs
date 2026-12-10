using System.Text.Json;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Metadata;
using Cvolo.Bindgen.Core.Models.Types;

namespace Cvolo.Bindgen.Clang.Parsing;

/// <summary>
/// Materializes referenced C typedefs from included headers without
/// importing unrelated declarations. Admits ordinary pointers, supported
/// callable signatures and arrays of scalar or address elements. Clang's
/// type tree supplies array extents, pointer depth, conventions and qualifiers.
/// </summary>
internal static class IncludedPointerTypedefs
{
    public static void Materialize(BindingModel model, IReadOnlyDictionary<string, JsonElement> included, JsonElement declarations)
    {
        if (included.Count == 0)
            return;

        // A typedef's layout attributes may not survive desugaring. Track
        // its declaration identity even when a second typedef refers to it.
        var attributed = declarations.EnumerateArray()
            .Where(node => ReadString(node, "kind") == "TypedefDecl" && HasAttributes(node))
            .Select(node => ReadString(node, "id"))
            .OfType<string>().ToHashSet(StringComparer.Ordinal);

        var declared = model.Declarations.Where(declaration => declaration is AliasDeclaration or StructDeclaration or UnionDeclaration or EnumDeclaration or CallbackDeclaration)
            .Select(declaration => declaration.NativeName).ToHashSet(StringComparer.Ordinal);
        // A NamedType shares one namespace for tags and typedefs in the
        // binding model. Admit only external tags already marked opaque
        // and not shadowed by a materialized type or scalar mapping.
        var opaqueTags = declarations.EnumerateArray()
            .Where(node => ReadString(node, "kind") == "RecordDecl")
            .Where(node => ReadString(node, "name") is { Length: > 0 } name &&
                !declared.Contains(name) && model.Metadata.ContainsKey("typedef.opaque." + name) &&
                !model.Metadata.ContainsKey("typedef." + name))
            .Where(node => ReadString(node, "tagUsed") is "struct" or "union")
            .Where(node => ReadString(node, "id") is not null)
            .GroupBy(node => ReadString(node, "id")!, StringComparer.Ordinal)
            .ToDictionary(group => group.Key,
                group => (Name: ReadString(group.First(), "name")!, Tag: ReadString(group.First(), "tagUsed")!), StringComparer.Ordinal);

        var visited = new HashSet<string>(StringComparer.Ordinal);
        var imported = new List<BindingDeclaration>();
        var callbacks = new HashSet<string>(StringComparer.Ordinal);
        var arrays = new HashSet<string>(StringComparer.Ordinal);
        foreach (var declaration in model.Declarations)
        {
            foreach (var type in GetTypes(declaration))
            {
                Visit(type);
            }
        }

        model.AddRange(imported);

        void Visit(BindingType type)
        {
            switch (type)
            {
                case NamedType named when visited.Add(named.Name) && !declared.Contains(named.Name) &&
                    included.TryGetValue(named.Name, out var node):
                    // Scalar typedefs already have target metadata. Do not
                    // shadow those mappings or the external opaque fallback.
                    if (model.Metadata.ContainsKey("typedef." + named.Name) || model.Metadata.ContainsKey("typedef.opaque." + named.Name))
                        break;

                    if (HasAttributes(node) || !TryGetTypeChild(node, out var child))
                        break;

                    var references = new HashSet<string>(StringComparer.Ordinal);
                    var parsed = ReadType(child, attributed, opaqueTags, references);
                    if (parsed is null || parsed.IsFunction)
                        break;

                    // Resolve named callable and callable-array dependencies
                    // only after the entire candidate has been parsed.
                    // Unsupported names must not invent anonymous delegates.
                    foreach (var reference in references)
                    {
                        Visit(new NamedType(reference));
                    }

                    if (references.Any(reference => !callbacks.Contains(reference) && !arrays.Contains(reference) &&
                        model.Find<CallbackDeclaration>(reference) is null &&
                        model.Find<AliasDeclaration>(reference)?.TargetType is not ArrayType))
                        break;

                    if (parsed.Type is PointerType or ArrayType)
                    {
                        imported.Add(new AliasDeclaration(named.Name, parsed.Type));
                        if (parsed.Type is ArrayType)
                            arrays.Add(named.Name);
                    }
                    else if (parsed.Type is FunctionPointerType callbackType)
                    {
                        // Preserve nominal identity for aliases of an existing
                        // callback typedef instead of declaring another delegate.
                        var target = GetReferencedTypedef(child);
                        if (target is not null)
                        {
                            Visit(new NamedType(target));
                            if (!callbacks.Contains(target) && model.Find<CallbackDeclaration>(target) is null)
                                break;

                            imported.Add(new AliasDeclaration(named.Name, new NamedType(target)));
                        }
                        else
                        {
                            imported.Add(new CallbackDeclaration(named.Name, callbackType.ReturnType, callbackType.Parameters, callbackType.CallingConvention)
                            {
                                IsVariadic = callbackType.IsVariadic,
                                HasPrototype = callbackType.HasPrototype
                            });
                        }

                        callbacks.Add(named.Name);
                    }

                    break;
                case PointerType pointer:
                    Visit(pointer.ElementType);
                    break;
                case ArrayType array:
                    Visit(array.ElementType);
                    break;
                case FunctionPointerType callback:
                    Visit(callback.ReturnType);
                    foreach (var parameter in callback.Parameters)
                    {
                        Visit(parameter.Type);
                    }

                    break;
            }
        }
    }

    /// <summary>
    /// Reads the actual type tree rather than desugaredQualType, which may
    /// retain a typedef name within a pointer. Qualifiers describe the
    /// current type; the enclosing pointer records its pointee's constness.
    /// External record leaves retain only a verified tag identity, never
    /// fields or layout. Unrecognized nodes and attributes are rejected.
    /// </summary>
    private static QualifiedType? ReadType(JsonElement node, HashSet<string> attributed,
        IReadOnlyDictionary<string, (string Name, string Tag)> opaqueTags, HashSet<string> references)
    {
        var kind = ReadString(node, "kind");
        if (kind == "BuiltinType")
        {
            if (!node.TryGetProperty("type", out var spelling) || ReadString(spelling, "qualType") is not { } text)
                return null;

            return CTypeSpellingParser.Parse(text) is PrimitiveType primitive ? new QualifiedType(primitive, false) : null;
        }

        if (kind is "ConstantArrayType" or "IncompleteArrayType")
        {
            if (!TryGetTypeChild(node, out var element) ||
                ReadType(element, attributed, opaqueTags, references) is not { IsFunction: false } item ||
                !IsSupportedArrayElement(item.Type))
                return null;

            long? length = null;
            if (kind == "ConstantArrayType")
            {
                if (!node.TryGetProperty("size", out var size) || size.ValueKind != JsonValueKind.Number ||
                    !size.TryGetInt64(out var extent) || extent < 0)
                    return null;

                length = extent;
            }

            // In C an array's qualification follows its element. Keep it
            // until an enclosing pointer consumes the qualifier; an inline
            // ArrayType itself has no const flag in the native model.
            var elementType = item.Type;
            if (elementType is FunctionPointerType && GetReferencedTypedef(element) is { } callbackName)
            {
                references.Add(callbackName);
                elementType = new NamedType(callbackName);
            }

            return new QualifiedType(new ArrayType(elementType, length), item.IsConst);
        }

        if (kind is "FunctionProtoType" or "FunctionNoProtoType")
            return ReadFunction(node, attributed, opaqueTags, references);

        if (kind == "AttributedType")
        {
            // For these callable attributes Clang stores original and
            // effective type trees. Use the latter only for a recognized
            // convention spelling; do not strip general type attributes.
            if (!node.TryGetProperty("type", out var spelling) || ReadString(spelling, "qualType") is not { } text ||
                !IsCallingConventionAttribute(text) ||
                !node.TryGetProperty("inner", out var children) || children.ValueKind != JsonValueKind.Array ||
                children.GetArrayLength() != 2)
                return null;

            var effective = ReadType(children[1], attributed, opaqueTags, references);
            return effective is { IsFunction: true } ? effective : null;
        }

        if (kind == "RecordType")
        {
            if (!node.TryGetProperty("decl", out var record) ||
                ReadString(record, "id") is not { } recordId ||
                !opaqueTags.TryGetValue(recordId, out var tag) ||
                !node.TryGetProperty("type", out var spelling) ||
                ReadString(spelling, "qualType") != $"{tag.Tag} {tag.Name}")
                return null;

            return new QualifiedType(new NamedType(tag.Name), false);
        }

        if (kind == "TypedefType" &&
            (!node.TryGetProperty("decl", out var declaration) || ReadString(declaration, "id") is not { } id || attributed.Contains(id)))
            return null;

        if (kind is not ("QualType" or "TypedefType" or "ElaboratedType" or "ParenType" or "PointerType") ||
            !TryGetTypeChild(node, out var child) || ReadType(child, attributed, opaqueTags, references) is not { } inner)
            return null;

        if (kind == "PointerType")
        {
            // FunctionPointerType represents the first star itself. A
            // function typedef alone is not a stored function pointer.
            if (inner.IsFunction)
                return new QualifiedType(inner.Type, false);

            // A pointer to a callable array must refer to the same
            // array alias, particularly when that alias owns an anonymous
            // delegate created during inline callback lowering. The emitter
            // does not lower anonymous callbacks under raw array pointers.
            if (inner.Type is ArrayType array && HasCallableElements(array))
            {
                if (GetReferencedTypedef(child) is not { } arrayName)
                    return null;

                references.Add(arrayName);
                return new QualifiedType(new PointerType(new NamedType(arrayName), inner.IsConst), false);
            }

            return new QualifiedType(new PointerType(inner.Type, inner.IsConst), false);
        }

        if (kind == "QualType")
        {
            // Volatile, atomic, address-space and other qualified storage
            // require separate support; do not erase them here.
            var qualifiers = ReadString(node, "qualifiers");
            if (qualifiers != "const")
                return null;

            return inner with { IsConst = true };
        }

        return inner;
    }

    /// <summary>
    /// Constructs a function signature from Clang's effective type nodes.
    /// Keep prototype and variadic flags for the shared ABI validator.
    /// A bare function type is temporary until its pointer is encountered.
    /// Named callable positions retain their typedef identity; anonymous
    /// ones retain the full inline signature for later delegate lowering.
    /// </summary>
    private static QualifiedType? ReadFunction(JsonElement node, HashSet<string> attributed,
        IReadOnlyDictionary<string, (string Name, string Tag)> opaqueTags, HashSet<string> references)
    {
        if (!node.TryGetProperty("inner", out var children) || children.ValueKind != JsonValueKind.Array ||
            children.GetArrayLength() == 0)
            return null;

        var types = new List<BindingType>();
        foreach (var child in children.EnumerateArray())
        {
            var value = ReadType(child, attributed, opaqueTags, references);
            if (value is not { IsFunction: false })
                return null;

            if (value.Type is FunctionPointerType && GetReferencedTypedef(child) is { } name)
            {
                references.Add(name);
                types.Add(new NamedType(name));
            }
            else
            {
                types.Add(value.Type);
            }
        }

        var convention = ReadString(node, "cc") switch
        {
            "cdecl" => CallingConvention.C,
            "stdcall" => CallingConvention.System,
            _ => CallingConvention.Unsupported
        };
        var parameters = types.Skip(1).Select((type, index) => new Parameter($"arg{index}", type)).ToArray();
        var callback = new FunctionPointerType(types[0], parameters, convention)
        {
            HasPrototype = ReadString(node, "kind") == "FunctionProtoType",
            IsVariadic = node.TryGetProperty("variadic", out var variadic) && variadic.ValueKind == JsonValueKind.True
        };
        return new QualifiedType(callback, false, IsFunction: true);
    }

    /// <summary>
    /// Admits scalar and address elements, including function pointers
    /// and nested fixed or incomplete arrays. Inline record storage still
    /// requires separate layout verification.
    /// </summary>
    private static bool IsSupportedArrayElement(BindingType type)
    {
        return type switch
        {
            PrimitiveType { Kind: not PrimitiveKind.Void } => true,
            PointerType or FunctionPointerType => true,
            // A nested array may already contain a named callable element
            // installed by the array reader after validating its signature.
            // A bare NamedType is still rejected as an inline record value.
            ArrayType array => array.ElementType is NamedType || IsSupportedArrayElement(array.ElementType),
            _ => false
        };
    }

    /// <summary>
    /// Identifies inline delegate elements (including named callback
    /// references) in an array. An array of address slots does not need
    /// its element signature materialized.
    /// </summary>
    private static bool HasCallableElements(ArrayType array)
    {
        return array.ElementType switch
        {
            FunctionPointerType or NamedType => true,
            ArrayType nested => HasCallableElements(nested),
            _ => false
        };
    }

    /// <summary>
    /// Recognizes only explicit convention attributes whose effective
    /// callable type Clang exposes. Other attributes remain unsupported.
    /// </summary>
    private static bool IsCallingConventionAttribute(string spelling)
    {
        return new[] { "cdecl", "stdcall", "fastcall", "thiscall", "vectorcall", "regcall", "ms_abi", "sysv_abi" }
            .Any(name => spelling.EndsWith($" __attribute__(({name}))", StringComparison.Ordinal) &&
                spelling.IndexOf("__attribute__", StringComparison.Ordinal) == spelling.LastIndexOf("__attribute__", StringComparison.Ordinal));
    }

    /// <summary>
    /// Finds a direct typedef reference through non-storage wrappers only.
    /// The caller has already validated the resolved function pointer type.
    /// </summary>
    private static string? GetReferencedTypedef(JsonElement node)
    {
        while (ReadString(node, "kind") is "ElaboratedType" or "ParenType" or "QualType")
        {
            if (!TryGetTypeChild(node, out var child))
                return null;

            node = child;
        }

        if (ReadString(node, "kind") != "TypedefType" || !node.TryGetProperty("decl", out var declaration))
            return null;

        return ReadString(declaration, "name");
    }

    private static IEnumerable<BindingType> GetTypes(BindingDeclaration declaration)
    {
        return declaration switch
        {
            FunctionDeclaration function => function.Parameters.Select(parameter => parameter.Type).Prepend(function.ReturnType),
            CallbackDeclaration callback => callback.Parameters.Select(parameter => parameter.Type).Prepend(callback.ReturnType),
            StructDeclaration record => record.Fields.Select(field => field.Type),
            UnionDeclaration union => union.Fields.Select(field => field.Type),
            AliasDeclaration alias => [alias.TargetType],
            GlobalDeclaration global => [global.Type],
            _ => []
        };
    }

    private static bool HasAttributes(JsonElement node)
    {
        return node.TryGetProperty("inner", out var children) && children.ValueKind == JsonValueKind.Array &&
            children.EnumerateArray().Any(child => ReadString(child, "kind")?.EndsWith("Attr", StringComparison.Ordinal) == true);
    }

    private static bool TryGetTypeChild(JsonElement node, out JsonElement child)
    {
        child = default;
        if (!node.TryGetProperty("inner", out var children) || children.ValueKind != JsonValueKind.Array)
            return false;

        var types = children.EnumerateArray().Where(item => ReadString(item, "kind")?.EndsWith("Type", StringComparison.Ordinal) == true).ToArray();
        if (types.Length != 1)
            return false;

        child = types[0];
        return true;
    }

    private static string? ReadString(JsonElement node, string name)
    {
        return node.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    /// <summary>
    /// Temporary const qualification of a type node. Top-level const is
    /// not part of the existing BindingType representation.
    /// </summary>
    private sealed record QualifiedType(BindingType Type, bool IsConst, bool IsFunction = false);
}
