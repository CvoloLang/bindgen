using Cvolo.Bindgen.Core.Output;
using static Cvolo.Bindgen.Core.Output.CvoloEmissionUtilities;

namespace Cvolo.Bindgen.Core.HighLevel;

/// <summary>
/// Writes mutable-receiver methods inside the existing handle extension block.
/// Only emitted contract-driven release helpers are eligible. When a handle
/// has several acquisitions, names preserve the acquisition identity instead
/// of selecting an arbitrary release policy.
/// </summary>
internal static class HandleReleaseMethodEmitter
{
    public static void Emit(CvoloCodeWriter writer, HighLevelContext context, HashSet<string> names, IReadOnlyList<EmittedTypedRelease> releases)
    {
        foreach (var release in releases)
        {
            var baseName = releases.Count == 1 ? "Release" : "Release" + context.Profile.Naming.Function(release.Acquisition);
            var name = UniqueTypeName(baseName, "Method", names);
            // The explicit refvar receiver already is a mutable reference.
            // Forward it directly, without creating a copy or reborrowing it.
            var call = $"{context.Request.Namespace}.{release.Name}(this)";

            writer.Line("    /// <summary>");
            writer.Line($"    /// Releases a resource acquired by {release.Acquisition.NativeName} and updates this handle.");
            writer.Line("    /// </summary>");
            writer.Line("    /// <remarks>");
            writer.Line("    /// The caller must exclusively manage the resource and release its children first.");
            writer.Line("    /// Copies and borrowed views are not invalidated by clearing this handle.");
            writer.Line("    /// </remarks>");
            writer.Line($"    public unsafe {release.ReturnType} {name}(refvar this)");
            writer.Line("    {");
            writer.Line(release.ReturnType == "void" ? $"        {call};" : $"        return {call};");
            writer.Line("    }");
            writer.Line();
        }
    }
}
