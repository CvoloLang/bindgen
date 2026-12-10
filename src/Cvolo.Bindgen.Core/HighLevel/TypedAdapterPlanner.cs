using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Mapping;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Metadata;
using Cvolo.Bindgen.Core.Models.Types;
using Cvolo.Bindgen.Core.Pipeline;
using Cvolo.Bindgen.Core.Profiles;
using static Cvolo.Bindgen.Core.Output.CvoloEmissionUtilities;

namespace Cvolo.Bindgen.Core.HighLevel;

/// <summary>
/// A supported typed adapter signature before Cvolo names are allocated.
/// Parameter entries are aligned with the original native parameter list;
/// OutputIndex identifies the single explicitly declared acquisition slot.
/// </summary>
internal sealed record TypedAdapterPlan(FunctionDeclaration Function, BindingDeclaration? Result, BindingDeclaration?[] Parameters, int? OutputIndex);

/// <summary>
/// Selects supported signatures and validates explicit string selections.
/// Does not allocate emitted names or write Cvolo source.
/// </summary>
internal static class TypedAdapterPlanner
{
    public static IReadOnlyList<TypedAdapterPlan> Build(BindingModel model, BindingProfile profile, DiagnosticBag diagnostics, NativeApiContract? contract, IReadOnlyDictionary<string, HashSet<int>> stringInputs, IReadOnlyDictionary<string, string> callbackSlots)
    {
        var adapters = new List<TypedAdapterPlan>();
        foreach (var function in DistinctByName(model.Functions))
        {
            if (!function.HasPrototype || function.IsVariadic || function.CallingConvention != CallingConvention.C)
                continue;

            stringInputs.TryGetValue(function.NativeName, out var stringParameters);
            var result = OpaqueHandleResolver.Resolve(function.ReturnType, model);
            var parameters = function.Parameters.Select(parameter => OpaqueHandleResolver.Resolve(parameter.Type, model)).ToArray();
            int? outputIndex = null;
            if (contract is not null && contract.OwnedOutputs.TryGetValue(function.NativeName, out var output))
            {
                // Only an explicitly declared write-only acquisition slot can
                // be replaced by local zero-initialized storage. Ordinary T**
                // parameters may be in/out or arrays and must remain raw.
                if (function.ReturnType is not PrimitiveType { Kind: PrimitiveKind.Int } ||
                    function.Parameters[output.Parameter].Type is not PointerType { IsConst: false } slot ||
                    OpaqueHandleResolver.Resolve(slot.ElementType, model) is not { } outputHandle ||
                    profile.TypeMapper.Map(slot, model, TypeUsage.Parameter, diagnostics).Text != "nint*")
                    continue;

                outputIndex = output.Parameter;
                result = outputHandle;
            }

            if (result is null && parameters.All(parameter => parameter is null) && stringParameters is null)
                continue;

            if (outputIndex is null && !SupportsHandleAdapterPosition(function.ReturnType, result, model, profile, TypeUsage.Return, diagnostics))
                continue;

            // Only a validated registration with an emitted cancellation slot
            // may add its named delegate and context to the nominal adapter.
            var registration = contract is not null && callbackSlots.ContainsKey(function.NativeName) &&
                contract.PersistentCallbacks.TryGetValue(function.NativeName, out var callback) &&
                result is not null &&
                profile.TypeMapper.Map(function.Parameters[callback.Userdata].Type, model, TypeUsage.Parameter, diagnostics).Text == "void*";

            if (function.Parameters.Where((parameter, index) => index != outputIndex &&
                !SupportsHandleAdapterPosition(parameter.Type, parameters[index], model, profile, TypeUsage.Parameter, diagnostics) &&
                !(outputIndex is not null && IsPrimitivePointerArgument(parameter.Type)) &&
                !registration && !(stringParameters?.Contains(index) ?? false)).Any())
                continue;

            adapters.Add(new TypedAdapterPlan(function, result, parameters, outputIndex));
        }

        foreach (var (functionName, indices) in stringInputs)
        {
            var adapter = adapters.SingleOrDefault(adapter => adapter.Function.NativeName == functionName);
            if (adapter is null || adapter.Function.Parameters.Where((parameter, index) =>
                index != adapter.OutputIndex && !indices.Contains(index) &&
                adapter.Parameters[index] is null && parameter.Type is not PrimitiveType).Any())
                throw new InvalidDataException($"C string input '{functionName}' requires a supported adapter without additional raw pointer arguments.");
        }

        return adapters;
    }

    /// <summary>
    /// Allows unchanged primitive pointers and primitive pointer slots in
    /// owned-output adapters (for example SQL text and a tail pointer).
    /// Additional opaque output slots, callbacks and aggregates stay raw.
    /// </summary>
    private static bool IsPrimitivePointerArgument(BindingType type)
    {
        return type is PointerType { ElementType: PrimitiveType or PointerType { ElementType: PrimitiveType } };
    }

    /// <summary>
    /// Restricts adapters to ABI positions already emitted as void pointers
    /// or primitive values. Nested pointers and callbacks stay on the raw API.
    /// </summary>
    private static bool SupportsHandleAdapterPosition(BindingType type, BindingDeclaration? handle, BindingModel model, BindingProfile profile, TypeUsage usage, DiagnosticBag diagnostics)
    {
        if (handle is not null)
            return profile.TypeMapper.Map(type, model, usage, diagnostics).Text == "void*";

        return type is PrimitiveType;
    }
}
