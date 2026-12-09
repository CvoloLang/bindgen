using Cvolo.Bindgen.Core.Output;
using Cvolo.Bindgen.Core.Profiles;
using Cvolo.Bindgen.Core.Safety;
using Cvolo.Bindgen.Khronos.Documentation;

namespace Cvolo.Bindgen.Khronos.OpenGL;

public sealed class OpenGLProfileProvider : IBindingProfileProvider
{
    public bool CanHandle(string? api, string sourceKind)
        => string.Equals(sourceKind, "khronos", StringComparison.OrdinalIgnoreCase)
           && (string.Equals(api, "opengl", StringComparison.OrdinalIgnoreCase)
               || string.Equals(api, "gl", StringComparison.OrdinalIgnoreCase));

    public BindingProfile Create(string? stripPrefix = null)
        => new(
            "opengl",
            new OpenGLTypeMapper(),
            new OpenGLNamingPolicy(),
            new DefaultSafetyPolicy(),
            new KhronosRefPageDocumentationProvider(),
            new OpenGLLoaderBuilder(),
            new DefaultOutputLayout());
}
