using System.Globalization;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Mapping;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Pipeline;
using Cvolo.Bindgen.Core.Profiles;
using Cvolo.Bindgen.Core.Output;
using static Cvolo.Bindgen.Core.Output.CvoloEmissionUtilities;

namespace Cvolo.Bindgen.Core.HighLevel;

internal static partial class HighLevelApiStage
{
    /// <summary>
    /// Emits explicitly unsafe slot release helpers for the initial opaque
    /// pointer ABI subset with void or int-status releases. Clearing one caller-owned slot
    /// does not invalidate copies, children or borrowed pointers.
    /// </summary>
    private static string? EmitOwnershipSlots(BindingModel model, BindingRequest request, BindingProfile profile, DiagnosticBag diagnostics, NativeApiContract contract, HashSet<string> names, Dictionary<string, string> releaseSlots)
    {
        var writer = Header(request, "Optional owned resource slot release helpers.");
        writer.Line($"namespace {request.Namespace};");
        writer.Line();

        var emitted = false;
        foreach (var (acquire, definition) in contract.OwnedOutputs.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var factory = model.Find<FunctionDeclaration>(acquire)!;
            var release = model.Find<FunctionDeclaration>(definition.Release)!;
            var parameter = NativeAbiTypeLowering.Map(release.Parameters[0].Type, model, profile.TypeMapper, TypeUsage.Parameter, diagnostics);
            var result = NativeAbiTypeLowering.Map(release.ReturnType, model, profile.TypeMapper, TypeUsage.Return, diagnostics);
            if (parameter.Text != "void*" || result.Text != "int")
                continue;

            var name = UniqueTypeName("Release" + profile.Naming.Function(factory) + "Slot", "Function", names);
            releaseSlots.Add(acquire, name);
            var success = definition.ReleaseSuccessCode == int.MinValue
                ? "(-2147483647 - 1)"
                : definition.ReleaseSuccessCode.ToString(CultureInfo.InvariantCulture);

            writer.Line("/// <summary>");
            writer.Line($"/// Releases a resource acquired by {acquire} and clears the address slot when ownership ends.");
            writer.Line("/// An empty slot is a no-op returning the declared release success code.");
            writer.Line("/// </summary>");
            writer.Line("/// <remarks>");
            writer.Line("/// The slot must be writable, non-null and exclusively owned by the caller.");
            writer.Line("/// Release all children and stop using borrowed views and address copies before calling.");
            writer.Line("/// This helper is not an ownership type and cannot check aliases or resource dependencies.");
            writer.Line("/// </remarks>");
            writer.Line($"public unsafe int {name}(nint* slot)");
            writer.Line("{");
            writer.Line("    if (*slot == 0)");
            writer.Line("    {");
            writer.Line($"        return {success};");
            writer.Line("    }");
            writer.Line();
            writer.Line($"    val status = {request.Namespace}.Native.{profile.Naming.NativeFunction(release)}((void*)*slot);");
            if (definition.ReleaseConsumes == "always")
            {
                writer.Line("    *slot = 0;");
            }
            else
            {
                writer.Line("    if (status == " + success + ")");
                writer.Line("    {");
                writer.Line("        *slot = 0;");
                writer.Line("    }");
            }

            writer.Line();
            writer.Line("    return status;");
            writer.Line("}");
            writer.Line();
            emitted = true;
        }

        foreach (var (acquire, releaseName) in contract.OwnedReturns.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var factory = model.Find<FunctionDeclaration>(acquire)!;
            var release = model.Find<FunctionDeclaration>(releaseName)!;
            var parameter = NativeAbiTypeLowering.Map(release.Parameters[0].Type, model, profile.TypeMapper, TypeUsage.Parameter, diagnostics);
            var result = NativeAbiTypeLowering.Map(release.ReturnType, model, profile.TypeMapper, TypeUsage.Return, diagnostics);
            if (parameter.Text != "void*" || result.Text != "void")
                continue;

            var name = UniqueTypeName("Release" + profile.Naming.Function(factory) + "Slot", "Function", names);
            releaseSlots.Add(acquire, name);
            writer.Line("/// <summary>");
            writer.Line($"/// Releases a resource acquired by {acquire} and clears the address slot.");
            writer.Line("/// An empty slot is a no-op.");
            writer.Line("/// </summary>");
            writer.Line("/// <remarks>");
            writer.Line("/// The slot must be writable, non-null and exclusively owned by the caller.");
            writer.Line("/// Release all children and stop using borrowed views and address copies before calling.");
            writer.Line("/// This helper is not an ownership type and cannot check aliases or resource dependencies.");
            writer.Line("/// </remarks>");
            writer.Line($"public unsafe void {name}(nint* slot)");
            writer.Line("{");
            writer.Line("    if (*slot == 0)");
            writer.Line("    {");
            writer.Line("        return;");
            writer.Line("    }");
            writer.Line();
            writer.Line($"    {request.Namespace}.Native.{profile.Naming.NativeFunction(release)}((void*)*slot);");
            writer.Line("    *slot = 0;");
            writer.Line("}");
            writer.Line();
            emitted = true;
        }

        return emitted ? writer.ToString() : null;
    }

    /// <summary>
    /// Reserves existing declaration and target metadata names before
    /// allocating optional resource helper identifiers.
    /// </summary>
    private static HashSet<string> CollectResourceHelperNames(BindingModel model, BindingProfile profile)
    {
        var names = new HashSet<string>(StringComparer.Ordinal)
        {
            "TargetVersionMajor", "TargetVersionMinor", "NativePointerSize", "NativeLongSize"
        };

        foreach (var function in model.Functions)
        {
            names.Add(profile.Naming.Function(function));
        }

        foreach (var constant in model.Constants)
        {
            names.Add(profile.Naming.Constant(constant));
        }

        foreach (var declaration in NativeTypeEmissionOrder.CollectDeclarations(model))
        {
            names.Add(declaration is CallbackDeclaration callback ? profile.Naming.Callback(callback) : profile.Naming.Type(declaration));
        }

        return names;
    }
}
