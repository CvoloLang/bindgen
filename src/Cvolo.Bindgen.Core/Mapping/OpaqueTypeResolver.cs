using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Types;

namespace Cvolo.Bindgen.Core.Mapping;

/// <summary>
/// Resolves unsupported inline native storage through typedef chains.
/// Opaque records and C arrays without a positive extent have no Cvolo
/// by-value representation; a pointer to them is still a native address.
/// </summary>
public static class OpaqueTypeResolver
{
    public static bool ReferencesOpaqueByValue(BindingType type, BindingModel model)
        => ReferencesOpaqueByValue(type, model, new HashSet<string>(StringComparer.Ordinal));

    private static bool ReferencesOpaqueByValue(BindingType type, BindingModel model, HashSet<string> activeAliases)
    {
        switch (type)
        {
            case PointerType:
            case FunctionPointerType:
                return false;
            case ArrayType { Length: null or <= 0 } when model.SourceKind == "clang":
                return true;
            case ArrayType array:
                return ReferencesOpaqueByValue(array.ElementType, model, activeAliases);
            case NamedType named:
                if (model.Find<StructDeclaration>(named.Name) is { IsOpaque: true } ||
                    model.Find<UnionDeclaration>(named.Name) is { IsOpaque: true })
                    return true;
                // A concrete declaration in the input takes precedence over
                // a forward declaration or typedef from an included header.
                if (model.Find<StructDeclaration>(named.Name) is not null ||
                    model.Find<UnionDeclaration>(named.Name) is not null ||
                    model.Find<EnumDeclaration>(named.Name) is not null ||
                    model.Find<CallbackDeclaration>(named.Name) is not null)
                    return false;

                if (!activeAliases.Add(named.Name))
                    return false; // A cyclic alias is diagnosed separately.
                try
                {
                    if (model.Find<AliasDeclaration>(named.Name) is { } alias)
                        return ReferencesOpaqueByValue(alias.TargetType, model, activeAliases);

                    return model.Metadata.ContainsKey("typedef.opaque." + named.Name);
                }
                finally
                {
                    activeAliases.Remove(named.Name);
                }
            default:
                return false;
        }
    }
}
