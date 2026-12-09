using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Output;

namespace Cvolo.Bindgen.Core.Pipeline;

public sealed record BindingResult(
    BindingModel? Model,
    OutputPackage? Output,
    IReadOnlyList<BindgenDiagnostic> Diagnostics)
{
    public bool Success => Model is not null && !Diagnostics.Any(x => x.Severity == BindgenDiagnosticSeverity.Error);
}
