using System.Globalization;
using Cvolo.Bindgen.Core.Mapping;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Output;
using static Cvolo.Bindgen.Core.Output.CvoloEmissionUtilities;

namespace Cvolo.Bindgen.Core.HighLevel;

/// <summary>
/// Emits explicit cancellation helpers for opaque registration tokens.
/// Clearing the supplied slot records successful cancellation; it cannot
/// enforce callback lifetime, thread affinity or exclusive ownership.
/// </summary>
internal sealed class PersistentCallbackSlotEmitter : IHighLevelStep
{
    public void Append(HighLevelContext context)
    {
        if (context.Contract is not { } contract || contract.PersistentCallbacks.Count == 0)
            return;

        var writer = Header(context.Request, "Optional persistent callback cancellation slot helpers.");
        writer.Line($"namespace {context.Request.Namespace};");
        writer.Line();

        var emitted = false;
        foreach (var (name, definition) in contract.PersistentCallbacks.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var registration = context.Model.Find<FunctionDeclaration>(name)!;
            var unregister = context.Model.Find<FunctionDeclaration>(definition.Unregister)!;
            var registrationResult = NativeAbiTypeLowering.Map(registration.ReturnType, context.Model, context.Profile.TypeMapper, TypeUsage.Return, context.Diagnostics);
            var parameter = NativeAbiTypeLowering.Map(unregister.Parameters[0].Type, context.Model, context.Profile.TypeMapper, TypeUsage.Parameter, context.Diagnostics);
            var result = NativeAbiTypeLowering.Map(unregister.ReturnType, context.Model, context.Profile.TypeMapper, TypeUsage.Return, context.Diagnostics);
            if (registrationResult.Text != "void*" || parameter.Text != "void*" || result.Text != "int")
                continue;

            var helperName = UniqueTypeName("Unregister" + context.Profile.Naming.Function(registration) + "Slot", "Function", context.Names);
            context.PersistentCallbackSlots.Add(name, helperName);
            var success = definition.UnregisterSuccessCode == int.MinValue
                ? "(-2147483647 - 1)"
                : definition.UnregisterSuccessCode.ToString(CultureInfo.InvariantCulture);

            writer.Line("/// <summary>");
            writer.Line($"/// Cancels a registration created by {name} and clears the token only on success.");
            writer.Line("/// An empty slot is a no-op returning the declared success code.");
            writer.Line("/// </summary>");
            writer.Line("/// <remarks>");
            writer.Line("/// Call on the registration thread, never from its callback. The slot must be valid, writable and exclusive.");
            writer.Line("/// Keep the callback and userdata alive until cancellation returns success.");
            writer.Line("/// Failure preserves the token and registration. Other copies are not invalidated.");
            writer.Line("/// This unsafe helper does not allocate, release or otherwise manage userdata.");
            writer.Line("/// </remarks>");
            writer.Line($"public unsafe int {helperName}(nint* slot)");
            writer.Line("{");
            writer.Line("    if (*slot == 0)");
            writer.Line("    {");
            writer.Line($"        return {success};");
            writer.Line("    }");
            writer.Line();
            writer.Line($"    val status = {context.Request.Namespace}.Native.{context.Profile.Naming.NativeFunction(unregister)}((void*)*slot);");
            writer.Line($"    if (status == {success})");
            writer.Line("    {");
            writer.Line("        *slot = 0;");
            writer.Line("    }");
            writer.Line();
            writer.Line("    return status;");
            writer.Line("}");
            writer.Line();
            emitted = true;
        }

        if (emitted)
            context.Output.Add("persistent-callback-slots.cvl", writer.ToString());
    }
}
