using System.Text.Json;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Loading;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Pipeline;
using Cvolo.Bindgen.Core.Profiles;

namespace Cvolo.Bindgen.Core.Output;

/// <summary>
/// Describes direct native link inputs without resolving files, inferring
/// runtime dependencies or executing a build. Custom loader profiles may
/// introduce additional imports and are not covered by this initial plan.
/// </summary>
internal sealed class NativeLinkPlanStage : IBindingOutputStage
{
    public void Append(BindingModel model, BindingRequest request, BindingProfile profile, DiagnosticBag diagnostics, OutputPackage output)
    {
        if (!request.EmitNativeLinkPlan)
            return;

        if (profile.Loader is not NoLoaderBuilder)
        {
            diagnostics.Error(DiagnosticIds.UnsupportedDeclaration,
                "Native link plans currently support direct library imports only; custom native loader/support emission is not covered.");
            return;
        }

        var imports = new List<object>();
        if (model.Functions.Any() || model.Globals.Any())
        {
            var library = NativeLibraryImport.Resolve(request, profile);
            imports.Add(new
            {
                library = library.Name,
                windows = Describe(library.WinPath, library.Name),
                linux = Describe(library.LinuxPath, library.Name),
                macos = Describe(library.MacPath, library.Name)
            });
        }

        var plan = new
        {
            version = 1,
            profile = profile.Id,
            target = model.Metadata.TryGetValue("target", out var target) ? target : request.Target,
            imports
        };
        output.Add("native-link-plan.json", JsonSerializer.Serialize(plan, new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>
    /// Mirrors the pinned SDK's link-input interpretation: explicit path
    /// separators identify file inputs; bare overrides are library search
    /// names with their last extension removed. Never resolve a target
    /// path using the generator host's filesystem conventions.
    /// </summary>
    private static object Describe(string? path, string name)
    {
        if (path is null)
            return new { kind = "search", value = name };

        if (path.Contains('/') || path.Contains('\\'))
            return new { kind = "file", value = path };

        return new { kind = "search", value = Path.GetFileNameWithoutExtension(path) };
    }
}
