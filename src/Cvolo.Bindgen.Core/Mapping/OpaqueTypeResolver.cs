using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Types;

namespace Cvolo.Bindgen.Core.Mapping;

/// <summary>
/// Resolves opaque native records through typedef chains. A typedef to an
/// opaque record has no Cvolo by-value representation; a pointer to it still
/// has the ABI of a single native address.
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
            case ArrayType array:
                return ReferencesOpaqueByValue(array.ElementType, model, activeAliases);
            case NamedType named:
                if (model.Find<StructDeclaration>(named.Name) is { IsOpaque: true } ||
                    model.Find<UnionDeclaration>(named.Name) is { IsOpaque: true })
                    return true;
                if (!activeAliases.Add(named.Name))
                    return false; // A cyclic alias is diagnosed separately.
                try
                {
                    return model.Find<AliasDeclaration>(named.Name) is { } alias &&
                           ReferencesOpaqueByValue(alias.TargetType, model, activeAliases);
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
