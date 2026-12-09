using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Pipeline;

namespace Cvolo.Bindgen.Core.Sources;

public interface IBindingSource
{
    string Id { get; }
    bool CanHandle(BindingRequest request);
    Task<BindingModel> ReadAsync(BindingRequest request, DiagnosticBag diagnostics, CancellationToken cancellationToken = default);
}
