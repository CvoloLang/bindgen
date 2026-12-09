using Cvolo.Bindgen.Core.Docs;
using Cvolo.Bindgen.Core.Loading;
using Cvolo.Bindgen.Core.Mapping;
using Cvolo.Bindgen.Core.Naming;
using Cvolo.Bindgen.Core.Output;
using Cvolo.Bindgen.Core.Profiles;
using Cvolo.Bindgen.Core.Safety;

namespace Cvolo.Bindgen.Khronos.Vulkan;

/// <summary>
/// Uses the shared native import emitter for the Vulkan loader exports.
/// Instance and device dispatch tables are outside the bootstrap profile.
/// </summary>
public sealed class VulkanProfileProvider : IBindingProfileProvider
{
    public bool CanHandle(string? api, string sourceKind)
    {
        return sourceKind.Equals("khronos", StringComparison.OrdinalIgnoreCase) &&
            (string.Equals(api, "vulkan", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(api, "vk", StringComparison.OrdinalIgnoreCase));
    }

    public BindingProfile Create(string? stripPrefix = null)
    {
        var naming = new DefaultNamingPolicy("vk");
        return new BindingProfile("vulkan", new CAbiTypeMapper(naming), naming, new DefaultSafetyPolicy(),
            new NoDocumentationProvider(), new NoLoaderBuilder(), new DefaultOutputLayout());
    }
}
