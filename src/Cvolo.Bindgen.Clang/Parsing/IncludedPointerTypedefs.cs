using System.Text.Json;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Types;

namespace Cvolo.Bindgen.Clang.Parsing;

/// <summary>
/// Materializes referenced C pointer typedefs from included headers without
/// importing unrelated declarations. Ordinary pointers to supported
/// primitives and named external opaque records are admitted; Clang's
/// type tree supplies pointer depth and qualifiers hidden behind typedefs.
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
        var aliases = new List<AliasDeclaration>();
        foreach (var declaration in model.Declarations)
        {
            foreach (var type in GetTypes(declaration))
            {
                Visit(type);
            }
        }

        model.AddRange(aliases);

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

                    var parsed = ReadType(child, attributed, opaqueTags);
                    if (parsed?.Type is PointerType resolvedPointer)
                        aliases.Add(new AliasDeclaration(named.Name, resolvedPointer));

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
        IReadOnlyDictionary<string, (string Name, string Tag)> opaqueTags)
    {
        var kind = ReadString(node, "kind");
        if (kind == "BuiltinType")
        {
            if (!node.TryGetProperty("type", out var spelling) || ReadString(spelling, "qualType") is not { } text)
                return null;

            return CTypeSpellingParser.Parse(text) is PrimitiveType primitive ? new QualifiedType(primitive, false) : null;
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
            !TryGetTypeChild(node, out var child) || ReadType(child, attributed, opaqueTags) is not { } inner)
            return null;

        if (kind == "PointerType")
            return new QualifiedType(new PointerType(inner.Type, inner.IsConst), false);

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
    private sealed record QualifiedType(BindingType Type, bool IsConst);
}
