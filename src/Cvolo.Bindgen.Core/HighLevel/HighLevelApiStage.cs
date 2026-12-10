using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Output;
using Cvolo.Bindgen.Core.Pipeline;

namespace Cvolo.Bindgen.Core.HighLevel;

/// <summary>
/// Optional semantic API generation stage. Consumes the prepared native
/// emission model and shared naming policy without changing the native ABI.
/// All generated files are appended before the pipeline writes the package.
/// </summary>
internal static class HighLevelApiStage
{
    public static void Append(PreparedBinding prepared, BindingRequest request, DiagnosticBag diagnostics, OutputPackage output, NativeApiContract? contract)
    {
        if (!request.EmitWrappers || diagnostics.HasErrors)
            return;

        var model = prepared.Model;
        var profile = prepared.Profile;
        var helperNames = HighLevelNames.Collect(model, profile);
        var releaseSlots = new Dictionary<string, string>(StringComparer.Ordinal);

        if (contract is not null && (contract.OwnedOutputs.Count != 0 || contract.OwnedReturns.Count != 0))
        {
            var ownership = OwnershipSlotEmitter.Emit(model, request, profile, diagnostics, contract, helperNames, releaseSlots);
            if (ownership is not null)
                output.Add("ownership-slots.cvl", ownership);
        }

        if (contract is not null && contract.BorrowedReturns.Count != 0)
        {
            var borrowedBytes = BorrowedByteEmitter.Emit(model, request, profile, diagnostics, contract, helperNames);
            if (borrowedBytes is not null)
                output.Add("borrowed-bytes.cvl", borrowedBytes);
        }

        if (request.TypedHandles && !diagnostics.HasErrors)
        {
            var handles = TypedHandleEmitter.Emit(model, request, profile, diagnostics, helperNames, contract, releaseSlots);
            if (handles is not null)
                output.Add("typed-handles.cvl", handles);
        }
    }
}
