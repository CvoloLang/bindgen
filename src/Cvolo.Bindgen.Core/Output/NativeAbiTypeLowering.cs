using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Types;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Mapping;

namespace Cvolo.Bindgen.Core.Output;

/// <summary>
/// Keep idiomatic enum types in the public API while using their native integer
/// storage at the imported C ABI boundary. This is deliberately restricted to
/// direct by-value enum positions (including native callback arguments/results):
/// pointers and struct fields retain their original types and layout.
/// </summary>
internal static class NativeAbiTypeLowering
{
    public static CvoloType Map(BindingType type, BindingModel model, ITypeMapper mapper,
        TypeUsage usage, DiagnosticBag diagnostics)
    {
        if (TryEnumStorage(type, model, new HashSet<string>(StringComparer.Ordinal), out var storage))
            return mapper.Map(storage!, model, usage, diagnostics);

        if (type is FunctionPointerType functionPointer)
        {
            var result = Map(functionPointer.ReturnType, model, mapper, TypeUsage.Return, diagnostics);
            var args = functionPointer.Parameters.Select(p => Map(p.Type, model, mapper, TypeUsage.Parameter, diagnostics).Text);
            return new CvoloType($"fn*({string.Join(", ", args)}) -> {result.Text}", RequiresUnsafe: true, IsPointerLike: true);
        }

        return mapper.Map(type, model, usage, diagnostics);
    }

    public static bool IsByValueEnum(BindingType type, BindingModel model)
        => TryEnumStorage(type, model, new HashSet<string>(StringComparer.Ordinal), out _);

    private static bool TryEnumStorage(BindingType type, BindingModel model,
        HashSet<string> visited, out BindingType? storage)
    {
        storage = null;
        if (type is not NamedType named || !visited.Add(named.Name))
            return false;
        if (model.Find<EnumDeclaration>(named.Name) is { } enumeration)
        {
            storage = enumeration.StorageType;
            return true;
        }
        if (model.Find<AliasDeclaration>(named.Name) is { } alias)
            return TryEnumStorage(alias.TargetType, model, visited, out storage);
        return false;
    }
}
