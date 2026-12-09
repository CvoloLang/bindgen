using Cvolo.Bindgen.Core.Docs;
using Cvolo.Bindgen.Core.Loading;
using Cvolo.Bindgen.Core.Mapping;
using Cvolo.Bindgen.Core.Naming;
using Cvolo.Bindgen.Core.Output;
using Cvolo.Bindgen.Core.Profiles;
using Cvolo.Bindgen.Core.Safety;

namespace Cvolo.Bindgen.Clang.Profiles;

public sealed class CHeaderProfileProvider : IBindingProfileProvider
{
    public bool CanHandle(string? api, string sourceKind)
        => string.Equals(sourceKind, "clang", StringComparison.OrdinalIgnoreCase)
           && (string.IsNullOrWhiteSpace(api) || string.Equals(api, "c", StringComparison.OrdinalIgnoreCase));

    public BindingProfile Create(string? stripPrefix = null)
    {
        var naming = new DefaultNamingPolicy(stripPrefix);
        return new(
            "c",
            new CAbiTypeMapper(naming),
            naming,
            new DefaultSafetyPolicy(),
            new NoDocumentationProvider(),
            new NoLoaderBuilder(),
            new DefaultOutputLayout());
    }
}
