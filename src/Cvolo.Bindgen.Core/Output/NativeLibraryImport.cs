using Cvolo.Bindgen.Core.Pipeline;
using Cvolo.Bindgen.Core.Profiles;

namespace Cvolo.Bindgen.Core.Output;

/// <summary>
/// Shared logical import used by direct extern emission and link planning.
/// Blank platform overrides are absent, exactly as in LibraryImport.
/// </summary>
internal sealed record NativeLibraryImport(string Name, string? WinPath, string? LinuxPath, string? MacPath)
{
    public static NativeLibraryImport Resolve(BindingRequest request, BindingProfile profile)
    {
        var name = request.LibraryName;
        if (string.IsNullOrWhiteSpace(name))
        {
            name = profile.Id == "vulkan" ? "vulkan" : Path.GetFileNameWithoutExtension(request.InputPath);
        }

        return new NativeLibraryImport(name, Normalize(request.LibraryWinPath), Normalize(request.LibraryLinuxPath), Normalize(request.LibraryMacPath));
    }

    private static string? Normalize(string? path)
    {
        return string.IsNullOrWhiteSpace(path) ? null : path;
    }
}
