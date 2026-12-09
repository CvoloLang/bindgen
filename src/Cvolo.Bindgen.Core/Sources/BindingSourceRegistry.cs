using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Pipeline;

namespace Cvolo.Bindgen.Core.Sources;

public sealed class BindingSourceRegistry(IEnumerable<IBindingSource> sources)
{
    private readonly IReadOnlyList<IBindingSource> _sources = sources.ToArray();

    public IBindingSource Resolve(BindingRequest request)
    {
        if (!string.Equals(request.Source, "auto", StringComparison.OrdinalIgnoreCase))
        {
            var exact = _sources.FirstOrDefault(x => string.Equals(x.Id, request.Source, StringComparison.OrdinalIgnoreCase));
            return exact ?? throw new InvalidOperationException($"Unknown binding source '{request.Source}'.");
        }

        var candidates = _sources.Where(x => x.CanHandle(request)).ToArray();
        return candidates.Length switch
        {
            1 => candidates[0],
            0 => throw new InvalidOperationException($"No binding source can handle '{request.InputPath}'."),
            _ => throw new InvalidOperationException($"More than one binding source can handle '{request.InputPath}'. Use --source explicitly.")
        };
    }
}
