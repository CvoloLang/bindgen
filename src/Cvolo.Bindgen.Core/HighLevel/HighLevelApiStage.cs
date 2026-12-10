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
    // Explicit order: typed release adapters consume names allocated by the
    // ownership and callback slot steps. Typed byte copies consume the allocated copy
    // helper and handle accessors. All shared state belongs to this run.
    private static readonly IHighLevelStep[] Steps =
    [
        new OwnershipSlotEmitter(),
        new BorrowedByteEmitter(),
        new PersistentCallbackSlotEmitter(),
        new TypedHandleEmitter(),
        new TypedBorrowedByteEmitter(),
        new HandleMethodEmitter(),
        new OutputBufferEmitter(),
        new InputBufferEmitter()
    ];

    public static void Append(PreparedBinding prepared, BindingRequest request, DiagnosticBag diagnostics, OutputPackage output, NativeApiContract? contract)
    {
        if (!request.EmitWrappers || diagnostics.HasErrors)
            return;

        var context = new HighLevelContext(prepared, request, diagnostics, output, contract);
        foreach (var step in Steps)
        {
            if (diagnostics.HasErrors)
                break;

            step.Append(context);
        }
    }
}
