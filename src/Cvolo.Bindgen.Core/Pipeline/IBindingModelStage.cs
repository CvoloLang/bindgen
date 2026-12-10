using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Profiles;

namespace Cvolo.Bindgen.Core.Pipeline;

/// <summary>
/// Transforms a selected native model after profile resolution, before
/// documentation, layout and ABI validation. Implementations must preserve
/// the selected symbol scope and keep native layout metadata consistent
/// with the returned declarations. The required validation still runs.
/// Implementations are trusted in-process code and must support reuse.
/// </summary>
public interface IBindingModelStage
{
    BindingModel Transform(BindingModel model, BindingRequest request, BindingProfile profile, DiagnosticBag diagnostics);
}
