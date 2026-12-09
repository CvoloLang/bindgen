using Cvolo.Bindgen.Core.Docs;
using Cvolo.Bindgen.Core.Loading;
using Cvolo.Bindgen.Core.Mapping;
using Cvolo.Bindgen.Core.Naming;
using Cvolo.Bindgen.Core.Output;
using Cvolo.Bindgen.Core.Safety;

namespace Cvolo.Bindgen.Core.Profiles;

public sealed record BindingProfile(
    string Id,
    ITypeMapper TypeMapper,
    INamingPolicy Naming,
    ISafetyPolicy Safety,
    IDocumentationProvider Documentation,
    ILoaderBuilder Loader,
    IOutputLayout OutputLayout);

public interface IBindingProfileProvider
{
    bool CanHandle(string? api, string sourceKind);
    BindingProfile Create(string? stripPrefix = null);
}

public sealed class BindingProfileRegistry(IEnumerable<IBindingProfileProvider> providers)
{
    private readonly IReadOnlyList<IBindingProfileProvider> _providers = providers.ToArray();

    public BindingProfile Resolve(string? api, string sourceKind, string? stripPrefix)
    {
        var matches = _providers.Where(x => x.CanHandle(api, sourceKind)).ToArray();
        return matches.Length switch
        {
            1 => matches[0].Create(stripPrefix),
            0 => throw new InvalidOperationException($"No binding profile for api='{api ?? "<auto>"}', source='{sourceKind}'."),
            _ => throw new InvalidOperationException($"Multiple binding profiles matched api='{api ?? "<auto>"}', source='{sourceKind}'.")
        };
    }
}
