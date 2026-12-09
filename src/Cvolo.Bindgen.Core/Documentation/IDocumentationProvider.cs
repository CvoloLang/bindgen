using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Pipeline;

namespace Cvolo.Bindgen.Core.Docs;

public interface IDocumentationProvider
{
    Task EnrichAsync(BindingModel model, BindingRequest request, DiagnosticBag diagnostics, CancellationToken cancellationToken = default);
}

public sealed class NoDocumentationProvider : IDocumentationProvider
{
    public Task EnrichAsync(BindingModel model, BindingRequest request, DiagnosticBag diagnostics, CancellationToken cancellationToken = default)
        => Task.CompletedTask;
}
