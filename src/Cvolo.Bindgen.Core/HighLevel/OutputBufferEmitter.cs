using System.Globalization;
using Cvolo.Bindgen.Core.Mapping;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Output;
using static Cvolo.Bindgen.Core.Output.CvoloEmissionUtilities;

namespace Cvolo.Bindgen.Core.HighLevel;

/// <summary>
/// Adapts an explicit output buffer contract to a status and validated count.
/// The caller still supplies valid, writable storage of the declared extent.
/// </summary>
internal sealed class OutputBufferEmitter : IHighLevelStep
{
    public void Append(HighLevelContext context)
    {
        if (context.Contract is not { } contract || contract.OutputBuffers.Count == 0)
            return;

        var writer = Header(context.Request, "Optional checked output buffer result adapters.");
        writer.Line($"namespace {context.Request.Namespace};");
        writer.Line();

        var emitted = false;
        foreach (var (name, definition) in contract.OutputBuffers.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var function = context.Model.Find<FunctionDeclaration>(name)!;
            if (function.Parameters.Count != 3)
                continue;

            var types = function.Parameters.Select(parameter =>
                NativeAbiTypeLowering.Map(parameter.Type, context.Model, context.Profile.TypeMapper, TypeUsage.Parameter, context.Diagnostics).Text).ToArray();
            var result = NativeAbiTypeLowering.Map(function.ReturnType, context.Model, context.Profile.TypeMapper, TypeUsage.Return, context.Diagnostics).Text;
            var pointerType = types[definition.Pointer];
            if (pointerType is not ("byte*" or "sbyte*" or "char*") ||
                types[definition.Capacity] != "int" || types[definition.Written] != "int*" || result != "int")
                continue;

            var helper = UniqueTypeName(context.Profile.Naming.Function(function) + "Buffer", "Function", context.Names);
            var resultType = UniqueTypeName(helper + "Result", "Type", context.Names);
            var success = definition.SuccessCode == int.MinValue
                ? "(-2147483647 - 1)"
                : definition.SuccessCode.ToString(CultureInfo.InvariantCulture);
            var arguments = new string[3];
            arguments[definition.Pointer] = "destination";
            arguments[definition.Capacity] = "capacity";
            arguments[definition.Written] = "&written";
            var call = $"{context.Request.Namespace}.Native.{context.Profile.Naming.NativeFunction(function)}({string.Join(", ", arguments)})";

            writer.Line("/// <summary>");
            writer.Line("/// Status is meaningful only when Called is true. Written is meaningful only when Valid is true.");
            writer.Line("/// </summary>");
            writer.Line($"public struct {resultType}");
            writer.Line("{");
            writer.Line("    public bool Called;");
            writer.Line("    public int Status;");
            writer.Line("    public bool Valid;");
            writer.Line("    public int Written;");
            writer.Line("}");
            writer.Line();
            writer.Line("/// <summary>");
            writer.Line($"/// Calls {name} with a local output count and validates the returned status and count.");
            writer.Line("/// </summary>");
            writer.Line("/// <remarks>");
            writer.Line("/// Data must identify writable storage of at least capacity bytes for the entire call.");
            writer.Line("/// Invalid arguments skip the native call. A zero capacity passes null to native code.");
            writer.Line("/// Invalid results expose no written count; the native call may still have modified the buffer.");
            writer.Line("/// This unsafe adapter cannot check the actual allocation extent or prevent a native overrun.");
            writer.Line("/// </remarks>");
            writer.Line($"public unsafe {resultType} {helper}({pointerType} data, int capacity)");
            writer.Line("{");
            writer.Line("    if (capacity < 0 || (capacity > 0 && data == null))");
            writer.Line("    {");
            writer.Line($"        return {resultType} {{ Called: false, Status: 0, Valid: false, Written: 0 }};");
            writer.Line("    }");
            writer.Line();
            writer.Line($"    var {pointerType} destination = data;");
            writer.Line("    if (capacity == 0)");
            writer.Line("    {");
            writer.Line($"        destination = ({pointerType})null;");
            writer.Line("    }");
            writer.Line();
            writer.Line("    var int written = -1;");
            writer.Line($"    val status = {call};");
            writer.Line($"    if (status != {success} || written < 0 || written > capacity)");
            writer.Line("    {");
            writer.Line($"        return {resultType} {{ Called: true, Status: status, Valid: false, Written: 0 }};");
            writer.Line("    }");
            writer.Line();
            writer.Line($"    return {resultType} {{ Called: true, Status: status, Valid: true, Written: written }};");
            writer.Line("}");
            writer.Line();
            emitted = true;
        }

        if (emitted)
            context.Output.Add("output-buffers.cvl", writer.ToString());
    }
}
