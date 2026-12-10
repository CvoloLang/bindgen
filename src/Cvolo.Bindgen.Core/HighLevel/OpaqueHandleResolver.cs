using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Types;

namespace Cvolo.Bindgen.Core.HighLevel;

internal static class OpaqueHandleResolver
{
    /// <summary>
    /// Recognizes only direct pointers to declared incomplete C records.
    /// A void pointer, unknown system type or pointer-to-pointer cannot
    /// establish nominal identity. Pointee aliases resolve to their tag.
    /// </summary>
    public static BindingDeclaration? Resolve(BindingType type, BindingModel model)
    {
        if (type is not PointerType { ElementType: NamedType named })
            return null;

        var visited = new HashSet<string>(StringComparer.Ordinal);
        while (visited.Add(named.Name))
        {
            if (model.Find<StructDeclaration>(named.Name) is { } record)
                return record.IsOpaque ? record : null;

            if (model.Find<UnionDeclaration>(named.Name) is { } union)
                return union.IsOpaque ? union : null;

            if (model.Find<EnumDeclaration>(named.Name) is not null ||
                model.Find<AliasDeclaration>(named.Name)?.TargetType is not NamedType target)
                return null;

            named = target;
        }

        return null;
    }
}
