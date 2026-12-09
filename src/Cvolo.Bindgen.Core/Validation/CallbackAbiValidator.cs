using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Mapping;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Types;
using Cvolo.Bindgen.Core.Models.Metadata;

namespace Cvolo.Bindgen.Core.Validation;

/// <summary>
/// Rejects unsupported native callable conventions and callback signatures.
/// Function ABI verification does not establish the calling ABI of a
/// delegate, including delegates embedded in native records.
/// </summary>
internal static class CallbackAbiValidator
{
    /// <summary>
    /// Checks named and inline callback types that the emitter may generate.
    /// In strict mode, unsupported callbacks are fatal.
    /// </summary>
    public static void Validate(BindingModel model, DiagnosticBag diagnostics)
    {
        foreach (var declaration in model.Declarations)
        {
            if (HasUnsupportedConvention(declaration, model))
            {
                diagnostics.Error(DiagnosticIds.UnsupportedDeclaration,
                    $"Native declaration '{declaration.NativeName}' contains an unsupported or ambiguous calling convention for the target. Cvolo supports C and target-specific system conventions.", declaration.Location);
            }
            else if (HasUnspecifiedParameters(declaration))
            {
                diagnostics.Error(DiagnosticIds.UnsupportedDeclaration,
                    $"Native declaration '{declaration.NativeName}' contains a C callable with an unspecified parameter list. A fixed zero-parameter signature would not preserve its ABI.", declaration.Location);
            }
            else if (HasVariadicCallback(declaration))
            {
                diagnostics.Error(DiagnosticIds.UnsupportedDeclaration,
                    $"Native declaration '{declaration.NativeName}' contains a variadic callback. Cvolo native delegates do not support variadic signatures.", declaration.Location);
            }
            else if (HasUnsupportedCallback(declaration, model))
            {
                diagnostics.Error(DiagnosticIds.UnsupportedLayout,
                    $"Native declaration '{declaration.NativeName}' contains a callback passing or returning an unverified aggregate by value. Callback ABI verification is not implemented.", declaration.Location);
            }
        }
    }

    /// <summary>
    /// Omits unsupported callbacks and declarations that depend on their types.
    /// Includes pointer references so no retained declaration refers to a
    /// removed type. No callback ABI or replacement layout is invented.
    /// </summary>
    public static BindingModel DropUnsupportedCallbacks(BindingModel model, DiagnosticBag diagnostics)
    {
        var retained = new List<BindingDeclaration>();
        var omittedTypes = new HashSet<string>(StringComparer.Ordinal);

        foreach (var declaration in model.Declarations)
        {
            var unsupportedConvention = HasUnsupportedConvention(declaration, model);
            var unspecifiedParameters = HasUnspecifiedParameters(declaration);
            var hasVariadicCallback = HasVariadicCallback(declaration);
            if (unsupportedConvention || unspecifiedParameters || hasVariadicCallback || HasUnsupportedCallback(declaration, model))
            {
                var reason = "contains a callback with an unverified by-value ABI";
                if (unsupportedConvention)
                    reason = "contains an unsupported or ambiguous calling convention for the target";
                else if (unspecifiedParameters)
                    reason = "contains a C callable with an unspecified parameter list";
                else if (hasVariadicCallback)
                    reason = "contains a variadic callback unsupported by Cvolo native delegates";
                ReportOmission(declaration, reason, diagnostics);
                if (IsTypeDeclaration(declaration))
                    omittedTypes.Add(declaration.NativeName);
            }
            else
            {
                retained.Add(declaration);
            }
        }

        // Repeat until all transitive dependencies have been removed,
        // regardless of declaration order or recursive type references.
        bool changed;
        do
        {
            changed = false;
            for (var i = retained.Count - 1; i >= 0; i--)
            {
                var declaration = retained[i];
                if (!GetReferencedTypes(declaration).Any(type => ReferencesOmittedType(type, omittedTypes)))
                    continue;

                retained.RemoveAt(i);
                ReportOmission(declaration, "depends on a type omitted because of an unsupported callable ABI", diagnostics);
                if (IsTypeDeclaration(declaration))
                    changed |= omittedTypes.Add(declaration.NativeName);
            }
        }
        while (changed);

        var clean = new BindingModel(model.SourceName, model.SourceKind);
        foreach (var (key, value) in model.Metadata)
            clean.Metadata[key] = value;

        clean.AddRange(retained);
        return clean;
    }

    /// <summary>
    /// Reports each omitted declaration using the partial ABI diagnostic.
    /// </summary>
    private static void ReportOmission(BindingDeclaration declaration, string reason, DiagnosticBag diagnostics)
    {
        diagnostics.Warning(DiagnosticIds.PartialAbiSkipped,
            $"Native declaration '{declaration.NativeName}' omitted: {reason}. Bindings are partial.", declaration.Location);
    }

    private static bool IsTypeDeclaration(BindingDeclaration declaration)
    {
        return declaration is AliasDeclaration or CallbackDeclaration or StructDeclaration or UnionDeclaration or EnumDeclaration;
    }

    /// <summary>
    /// Enumerates emitted type positions. Opaque records do not expose fields.
    /// </summary>
    private static IEnumerable<BindingType> GetReferencedTypes(BindingDeclaration declaration)
    {
        return declaration switch
        {
            FunctionDeclaration function => function.Parameters.Select(parameter => parameter.Type).Prepend(function.ReturnType),
            CallbackDeclaration callback => callback.Parameters.Select(parameter => parameter.Type).Prepend(callback.ReturnType),
            StructDeclaration { IsOpaque: false } record => record.Fields.Select(field => field.Type),
            UnionDeclaration { IsOpaque: false } union => union.Fields.Select(field => field.Type),
            AliasDeclaration alias => [alias.TargetType],
            EnumDeclaration enumeration => [enumeration.StorageType],
            GlobalDeclaration global => [global.Type],
            ConstantDeclaration { Type: { } type } => [type],
            _ => []
        };
    }

    private static bool ReferencesOmittedType(BindingType type, HashSet<string> omittedTypes)
    {
        return type switch
        {
            NamedType named => omittedTypes.Contains(named.Name),
            PointerType pointer => ReferencesOmittedType(pointer.ElementType, omittedTypes),
            ArrayType array => ReferencesOmittedType(array.ElementType, omittedTypes),
            FunctionPointerType callback => ReferencesOmittedType(callback.ReturnType, omittedTypes) ||
                callback.Parameters.Any(parameter => ReferencesOmittedType(parameter.Type, omittedTypes)),
            _ => false
        };
    }

    /// <summary>
    /// Rejects callable conventions that cannot be expressed by the current
    /// Cvolo ABI. A native stdcall on 32-bit non-Windows x86 is not "system".
    /// </summary>
    private static bool HasUnsupportedConvention(BindingDeclaration declaration, BindingModel model)
    {
        return declaration is FunctionDeclaration function && !IsSupportedConvention(function.CallingConvention, model) ||
            declaration is CallbackDeclaration callback && !IsSupportedConvention(callback.CallingConvention, model) ||
            GetReferencedTypes(declaration).Any(type => ContainsUnsupportedConvention(type, model));
    }

    private static bool ContainsUnsupportedConvention(BindingType type, BindingModel model)
    {
        return type switch
        {
            FunctionPointerType callback => !IsSupportedConvention(callback.CallingConvention, model) ||
                ContainsUnsupportedConvention(callback.ReturnType, model) ||
                callback.Parameters.Any(parameter => ContainsUnsupportedConvention(parameter.Type, model)),
            PointerType pointer => ContainsUnsupportedConvention(pointer.ElementType, model),
            ArrayType array => ContainsUnsupportedConvention(array.ElementType, model),
            _ => false
        };
    }

    private static bool IsSupportedConvention(CallingConvention convention, BindingModel model)
    {
        if (convention == CallingConvention.C)
            return true;

        if (convention != CallingConvention.System)
            return false;

        if (model.SourceKind != "clang")
            return true;

        // On non-Windows targets, Clang may accept an explicit stdcall
        // attribute, even though Cvolo "system" resolves to default C.
        if (!model.Metadata.TryGetValue("target", out var target))
            return false;

        return target.Contains("windows", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// An unspecified C parameter list cannot be emitted as a callable with
    /// fixed arity. Inspect inline types as well as named declarations; the
    /// partial dependency closure handles references to omitted named types.
    /// </summary>
    private static bool HasUnspecifiedParameters(BindingDeclaration declaration)
    {
        return declaration is FunctionDeclaration { HasPrototype: false } or CallbackDeclaration { HasPrototype: false } ||
            GetReferencedTypes(declaration).Any(ContainsUnspecifiedParameters);
    }

    private static bool ContainsUnspecifiedParameters(BindingType type)
    {
        return type switch
        {
            FunctionPointerType callback => !callback.HasPrototype || ContainsUnspecifiedParameters(callback.ReturnType) ||
                callback.Parameters.Any(parameter => ContainsUnspecifiedParameters(parameter.Type)),
            PointerType pointer => ContainsUnspecifiedParameters(pointer.ElementType),
            ArrayType array => ContainsUnspecifiedParameters(array.ElementType),
            _ => false
        };
    }

    /// <summary>
    /// Detects variadic callback declarations and inline signatures, including
    /// callbacks nested inside arrays, pointers and other callbacks.
    /// Named callback dependencies are removed by the existing closure pass.
    /// </summary>
    private static bool HasVariadicCallback(BindingDeclaration declaration)
    {
        return declaration is CallbackDeclaration { IsVariadic: true } ||
            GetReferencedTypes(declaration).Any(ContainsVariadicCallback);
    }

    private static bool ContainsVariadicCallback(BindingType type)
    {
        return type switch
        {
            FunctionPointerType callback => callback.IsVariadic || ContainsVariadicCallback(callback.ReturnType) ||
                callback.Parameters.Any(parameter => ContainsVariadicCallback(parameter.Type)),
            PointerType pointer => ContainsVariadicCallback(pointer.ElementType),
            ArrayType array => ContainsVariadicCallback(array.ElementType),
            _ => false
        };
    }

    private static bool HasUnsupportedCallback(BindingDeclaration declaration, BindingModel model)
    {
        return declaration switch
        {
            CallbackDeclaration callback => HasUnsupportedSignature(callback.ReturnType, callback.Parameters, model),
            FunctionDeclaration function => ContainsUnsupportedCallback(function.ReturnType, model) ||
                function.Parameters.Any(parameter => ContainsUnsupportedCallback(parameter.Type, model)),
            StructDeclaration { IsOpaque: false } record => record.Fields.Any(field => ContainsUnsupportedCallback(field.Type, model)),
            UnionDeclaration { IsOpaque: false } union => union.Fields.Any(field => ContainsUnsupportedCallback(field.Type, model)),
            AliasDeclaration alias => ContainsUnsupportedCallback(alias.TargetType, model),
            GlobalDeclaration global => ContainsUnsupportedCallback(global.Type, model),
            _ => false
        };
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
