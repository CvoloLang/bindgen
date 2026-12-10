using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Output;
using Cvolo.Bindgen.Core.Pipeline;
using Cvolo.Bindgen.Core.Profiles;
using static Cvolo.Bindgen.Core.Output.CvoloEmissionUtilities;

namespace Cvolo.Bindgen.Core.HighLevel;

internal static class TypedReleaseEmitter
{
    /// <summary>
    /// Adapts existing slot releases to mutable nominal handle references.
    /// Reuses the allocated slot helper names and their consumption policies
    /// rather than interpreting release status again. Only the supplied handle
    /// is updated; other copies and dependent resources remain caller-managed.
    /// </summary>
    public static void Emit(CvoloCodeWriter writer, BindingModel model, BindingRequest request, BindingProfile profile, HashSet<string> names,
        IReadOnlyDictionary<BindingDeclaration, string> handles, NativeApiContract contract, IReadOnlyDictionary<string, string> releaseSlots, List<EmittedTypedRelease> publishedReleases)
    {
        foreach (var (acquire, slotName) in releaseSlots.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var hasStatus = contract.OwnedOutputs.TryGetValue(acquire, out var output);
            var releaseName = hasStatus ? output!.Release : contract.OwnedReturns[acquire];
            var release = model.Find<FunctionDeclaration>(releaseName)!;
            var declaration = OpaqueHandleResolver.Resolve(release.Parameters[0].Type, model);
            if (declaration is null || !handles.TryGetValue(declaration, out var handleType))
                continue;

            var factory = model.Find<FunctionDeclaration>(acquire)!;
            var name = UniqueTypeName("Release" + profile.Naming.Function(factory) + "Handle", "Function", names);
            var returnType = hasStatus ? "int" : "void";
            var call = $"{request.Namespace}.{slotName}(&address)";

            writer.Line("/// <summary>");
            writer.Line($"/// Releases a resource acquired by {acquire} and updates the supplied handle when ownership ends.");
            writer.Line("/// An empty handle is a no-op.");
            writer.Line("/// </summary>");
            writer.Line("/// <remarks>");
            writer.Line("/// The caller must exclusively manage the native resource and release all children first.");
            writer.Line("/// Other handle copies and borrowed views are not invalidated by clearing this value.");
            writer.Line("/// </remarks>");
            writer.Line($"public unsafe {returnType} {name}(refvar {handleType} handle)");
            writer.Line("{");
            writer.Line("    var nint address = handle.Address;");
            if (hasStatus)
                writer.Line($"    val status = {call};");
            else
                writer.Line($"    {call};");

            writer.Line("    handle.Address = address;");
            if (hasStatus)
            {
                writer.Line();
                writer.Line("    return status;");
            }

            writer.Line("}");
            writer.Line();
            publishedReleases.Add(new EmittedTypedRelease(declaration, factory, name, returnType));
        }
    }
}
