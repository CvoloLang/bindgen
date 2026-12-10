using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Output;
using Cvolo.Bindgen.Core.Profiles;

namespace Cvolo.Bindgen.Core.Pipeline;

/// <summary>
/// Appends files after native and optional high-level emission, before the
/// package is written. The model and collision-resolved profile are inputs,
/// not mutation targets. Implementations must use unique output paths and
/// avoid conflicting Cvolo identifiers; files must be added to the package
/// rather than written directly. Implementations are trusted in-process code
/// and must support reuse.
/// </summary>
public interface IBindingOutputStage
{
    void Append(BindingModel model, BindingRequest request, BindingProfile profile, DiagnosticBag diagnostics, OutputPackage output);
}
