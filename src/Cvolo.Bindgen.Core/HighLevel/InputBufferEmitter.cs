using Cvolo.Bindgen.Core.Mapping;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Output;
using static Cvolo.Bindgen.Core.Output.CvoloEmissionUtilities;

namespace Cvolo.Bindgen.Core.HighLevel;

/// <summary>
/// Emits checked pointer/length adapters for standalone input buffers with
/// an integer result. The caller still owns and validates the storage.
/// </summary>
internal sealed class InputBufferEmitter : IHighLevelStep
{
    public void Append(HighLevelContext context)
    {
        if (context.Contract is not { } contract || contract.InputBuffers.Count == 0)
            return;

        var writer = Header(context.Request, "Optional checked input buffer adapters.");
        writer.Line($"namespace {context.Request.Namespace};");
        writer.Line();

        var emitted = false;
        foreach (var (name, definition) in contract.InputBuffers.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var function = context.Model.Find<FunctionDeclaration>(name)!;
            if (function.Parameters.Count != 2 || contract.OutputBuffers.ContainsKey(name))
                continue;

            var pointer = NativeAbiTypeLowering.Map(function.Parameters[definition.Pointer].Type, context.Model, context.Profile.TypeMapper, TypeUsage.Parameter, context.Diagnostics).Text;
            var length = NativeAbiTypeLowering.Map(function.Parameters[definition.Length].Type, context.Model, context.Profile.TypeMapper, TypeUsage.Parameter, context.Diagnostics).Text;
            var result = NativeAbiTypeLowering.Map(function.ReturnType, context.Model, context.Profile.TypeMapper, TypeUsage.Return, context.Diagnostics).Text;
            if (pointer is not ("byte*" or "sbyte*" or "char*") || length != "int" || result != "int")
                continue;

            var helper = UniqueTypeName(context.Profile.Naming.Function(function) + "Buffer", "Function", context.Names);
            var resultType = UniqueTypeName(helper + "Result", "Type", context.Names);
            var arguments = new string[2];
            arguments[definition.Pointer] = "source";
            arguments[definition.Length] = "length";
            var call = $"{context.Request.Namespace}.Native.{context.Profile.Naming.NativeFunction(function)}({string.Join(", ", arguments)})";

            writer.Line("/// <summary>");
            writer.Line("/// Value preserves the native integer result and is meaningful only when Called is true.");
            writer.Line("/// </summary>");
            writer.Line($"public struct {resultType}");
            writer.Line("{");
            writer.Line("    public bool Called;");
            writer.Line("    public int Value;");
            writer.Line("}");
            writer.Line();
            writer.Line("/// <summary>");
            writer.Line($"/// Calls {name} after validating the declared input buffer arguments.");
            writer.Line("/// </summary>");
            writer.Line("/// <remarks>");
            writer.Line("/// Data must remain readable for length bytes throughout the call.");
            writer.Line("/// Negative length or nonempty null input skips the native call. Zero length passes null.");
            writer.Line("/// This unsafe adapter cannot verify the actual allocation extent or native encoding requirements.");
            writer.Line("/// </remarks>");
            writer.Line($"public unsafe {resultType} {helper}({pointer} data, int length)");
            writer.Line("{");
            writer.Line("    if (length < 0 || (length > 0 && data == null))");
            writer.Line("    {");
            writer.Line($"        return {resultType} {{ Called: false, Value: 0 }};");
            writer.Line("    }");
            writer.Line();
            writer.Line($"    var {pointer} source = data;");
            writer.Line("    if (length == 0)");
            writer.Line("    {");
            writer.Line($"        source = ({pointer})null;");
            writer.Line("    }");
            writer.Line();
            writer.Line($"    val value = {call};");
            writer.Line($"    return {resultType} {{ Called: true, Value: value }};");
            writer.Line("}");
            writer.Line();
            emitted = true;
        }

        if (emitted)
            context.Output.Add("input-buffers.cvl", writer.ToString());
    }
}
