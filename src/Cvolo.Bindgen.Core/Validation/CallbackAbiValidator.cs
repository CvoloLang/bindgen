using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Mapping;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Types;

namespace Cvolo.Bindgen.Core.Validation;

/// <summary>
/// Rejects callback signatures containing unverified by-value aggregates.
/// Function ABI verification does not establish the calling ABI of a
/// delegate, including delegates embedded in native records.
/// </summary>
internal static class CallbackAbiValidator
{
    /// <summary>
    /// Checks named and inline callback types that the emitter may generate.
    /// Errors are fatal in partial mode too, until callback omission and
    /// dependency pruning are supported.
    /// </summary>
    public static void Validate(BindingModel model, DiagnosticBag diagnostics)
    {
        foreach (var declaration in model.Declarations)
        {
            var unsupported = declaration switch
            {
                CallbackDeclaration callback => HasUnsupportedSignature(callback.ReturnType, callback.Parameters, model),
                FunctionDeclaration function => ContainsUnsupportedCallback(function.ReturnType, model) ||
                    function.Parameters.Any(parameter => ContainsUnsupportedCallback(parameter.Type, model)),
                StructDeclaration { IsOpaque: false } record => record.Fields.Any(field => ContainsUnsupportedCallback(field.Type, model)),
                UnionDeclaration { IsOpaque: false } union => union.Fields.Any(field => ContainsUnsupportedCallback(field.Type, model)),
                AliasDeclaration alias => ContainsUnsupportedCallback(alias.TargetType, model),
                _ => false
            };

            if (unsupported)
            {
                diagnostics.Error(DiagnosticIds.UnsupportedLayout,
                    $"Native declaration '{declaration.NativeName}' contains a callback passing or returning an unverified aggregate by value. Callback ABI verification is not implemented.", declaration.Location);
            }
        }
    }

    /// <summary>
    /// Checks the ABI positions of a callback itself, not the size of the
    /// function pointer used to carry it.
    /// </summary>
    private static bool HasUnsupportedSignature(BindingType returnType, IReadOnlyList<Parameter> parameters, BindingModel model)
    {
        return IsUnsupportedValue(returnType, model, new HashSet<string>(StringComparer.Ordinal)) ||
            parameters.Any(parameter => IsUnsupportedValue(parameter.Type, model, new HashSet<string>(StringComparer.Ordinal))) ||
            ContainsUnsupportedCallback(returnType, model) ||
            parameters.Any(parameter => ContainsUnsupportedCallback(parameter.Type, model));
    }

    /// <summary>
    /// Detects inline function pointers in emitted type positions. Named
    /// callbacks and aliases are checked as declarations independently, so
    /// recursive typedef graphs cannot cause recursive validation.
    /// </summary>
    private static bool ContainsUnsupportedCallback(BindingType type, BindingModel model)
    {
        return type switch
        {
            FunctionPointerType callback => HasUnsupportedSignature(callback.ReturnType, callback.Parameters, model),
            ArrayType array => ContainsUnsupportedCallback(array.ElementType, model),
            PointerType { ElementType: PointerType or FunctionPointerType } => false,
            PointerType pointer => ContainsUnsupportedCallback(pointer.ElementType, model),
            _ => false
        };
    }

    /// <summary>
    /// Follows aliases at a direct by-value position. Pointers to records are
    /// addresses rather than aggregate values; inline arrays and unresolved
    /// opaque record values are not verified for callback calls.
    /// </summary>
    private static bool IsUnsupportedValue(BindingType type, BindingModel model, HashSet<string> visited)
    {
        if (type is ArrayType)
            return true;

        if (type is not NamedType named || !visited.Add(named.Name))
            return false;

        if (model.Find<StructDeclaration>(named.Name) is not null ||
            model.Find<UnionDeclaration>(named.Name) is not null ||
            OpaqueTypeResolver.ReferencesOpaqueByValue(named, model))
            return true;

        if (model.Find<AliasDeclaration>(named.Name) is { } alias)
            return IsUnsupportedValue(alias.TargetType, model, visited);

        return false;
    }
}
