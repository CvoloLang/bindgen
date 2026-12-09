using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Types;

namespace Cvolo.Bindgen.Core.Mapping;

/// <summary>
/// Identifies explicit nested pointers and pointer layers hidden by C typedefs.
/// Leaves the original native type graph untouched.
/// </summary>
internal static class NativePointerShape
{
    /// <summary>
    /// Resolves only alias layers, without treating arrays as pointers.
    /// </summary>
    public static bool IsNestedPointer(PointerType pointer, BindingModel model)
    {
        var element = pointer.ElementType;
        if (model.SourceKind == "clang")
        {
            var visited = new HashSet<string>(StringComparer.Ordinal);
            while (element is NamedType named && visited.Add(named.Name))
            {
                if (model.Find<StructDeclaration>(named.Name) is not null ||
                    model.Find<UnionDeclaration>(named.Name) is not null ||
                    model.Find<EnumDeclaration>(named.Name) is not null)
                    break;

                // A named C callback already denotes one function pointer.
                if (model.Find<CallbackDeclaration>(named.Name) is not null)
                    return true;

                if (model.Find<AliasDeclaration>(named.Name) is not { } alias)
                    break;

                element = alias.TargetType;
            }
        }

        return element is PointerType or FunctionPointerType;
    }

    /// <summary>
    /// Finds nested pointers in emitted type positions for diagnostics and
    /// wrapper documentation. A named alias has its own declaration.
    /// </summary>
    public static bool ContainsNestedPointer(BindingType type, BindingModel model)
    {
        return type switch
        {
            PointerType pointer => IsNestedPointer(pointer, model) || ContainsNestedPointer(pointer.ElementType, model),
            ArrayType array => ContainsNestedPointer(array.ElementType, model),
            FunctionPointerType callback => ContainsNestedPointer(callback.ReturnType, model) ||
                callback.Parameters.Any(parameter => ContainsNestedPointer(parameter.Type, model)),
            _ => false
        };
    }
}
