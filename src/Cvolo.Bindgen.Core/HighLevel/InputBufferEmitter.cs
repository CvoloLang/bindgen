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
            if (contract.OutputBuffers.ContainsKey(name))
                continue;

            var types = function.Parameters.Select(parameter =>
                NativeAbiTypeLowering.Map(parameter.Type, context.Model, context.Profile.TypeMapper, TypeUsage.Parameter, context.Diagnostics).Text).ToArray();
            var pointer = types[definition.Pointer];
            var length = types[definition.Length];
            var result = NativeAbiTypeLowering.Map(function.ReturnType, context.Model, context.Profile.TypeMapper, TypeUsage.Return, context.Diagnostics).Text;
            if (pointer is not ("byte*" or "sbyte*" or "char*") || length != "int" || result != "int")
                continue;

            var arguments = new string[function.Parameters.Count];
            arguments[definition.Pointer] = "source";
            arguments[definition.Length] = "length";
            var declarations = new List<string> { $"{pointer} data", "int length" };
            var localNames = new HashSet<string>(StringComparer.Ordinal) { "data", "length", "source", "value" };
            if (!BufferAdapterArguments.TryAppend(context, function, types, arguments, declarations, localNames))
                continue;

            var helper = UniqueTypeName(context.Profile.Naming.Function(function) + "Buffer", "Function", context.Names);
            var resultType = UniqueTypeName(helper + "Result", "Type", context.Names);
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
            writer.Line("/// Additional parameters retain their native preconditions, including handle validity.");
            writer.Line("/// This unsafe adapter cannot verify the actual allocation extent or native encoding requirements.");
            writer.Line("/// </remarks>");
            writer.Line($"public unsafe {resultType} {helper}({string.Join(", ", declarations)})");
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
