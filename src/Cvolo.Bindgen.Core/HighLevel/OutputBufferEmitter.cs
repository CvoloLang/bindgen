using System.Globalization;
using Cvolo.Bindgen.Core.Mapping;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Types;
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
            var types = function.Parameters.Select(parameter =>
                NativeAbiTypeLowering.Map(parameter.Type, context.Model, context.Profile.TypeMapper, TypeUsage.Parameter, context.Diagnostics).Text).ToArray();
            var result = NativeAbiTypeLowering.Map(function.ReturnType, context.Model, context.Profile.TypeMapper, TypeUsage.Return, context.Diagnostics).Text;
            var pointerType = types[definition.Pointer];
            if (pointerType is not ("byte*" or "sbyte*" or "char*") ||
                types[definition.Capacity] != "int" || types[definition.Written] != "int*" || result != "int")
                continue;

            contract.InputBuffers.TryGetValue(name, out var input);
            if (input is not null && (types[input.Pointer] is not ("byte*" or "sbyte*" or "char*") || types[input.Length] != "int"))
                continue;

            var arguments = new string[function.Parameters.Count];
            arguments[definition.Pointer] = "destination";
            arguments[definition.Capacity] = "capacity";
            arguments[definition.Written] = "&written";
            var declarations = new List<string> { $"{pointerType} data", "int capacity" };
            var localNames = new HashSet<string>(StringComparer.Ordinal)
            {
                "data", "capacity", "destination", "written", "status", "source", "length", "inputData"
            };
            localNames.UnionWith(context.Request.Namespace.Split('.'));

            if (input is not null)
            {
                declarations.Add($"{types[input.Pointer]} source");
                declarations.Add("int length");
                arguments[input.Pointer] = "inputData";
                arguments[input.Length] = "length";
            }

            var supported = true;
            for (var index = 0; index < arguments.Length; index++)
            {
                if (arguments[index] is not null)
                    continue;

                var parameter = function.Parameters[index];
                var parameterName = UniqueTypeName(context.Profile.Naming.Parameter(parameter), "Value", localNames);
                if (parameter.Type is PrimitiveType { Kind: not PrimitiveKind.Void })
                {
                    declarations.Add($"{types[index]} {parameterName}");
                    arguments[index] = parameterName;
                }
                else if (types[index] == "void*" && OpaqueHandleResolver.Resolve(parameter.Type, context.Model) is { } handle)
                {
                    if (context.Handles.TryGetValue(handle, out var nominal))
                    {
                        declarations.Add($"{nominal.Type} {parameterName}");
                        arguments[index] = $"(void*){context.Request.Namespace}.{nominal.AddressAccessor}({parameterName})";
                    }
                    else
                    {
                        declarations.Add($"void* {parameterName}");
                        arguments[index] = parameterName;
                    }
                }
                else
                {
                    supported = false;
                    break;
                }
            }

            if (!supported)
                continue;

            var helper = UniqueTypeName(context.Profile.Naming.Function(function) + "Buffer", "Function", context.Names);
            var resultType = UniqueTypeName(helper + "Result", "Type", context.Names);
            var success = definition.SuccessCode == int.MinValue
                ? "(-2147483647 - 1)"
                : definition.SuccessCode.ToString(CultureInfo.InvariantCulture);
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
            if (input is not null)
                writer.Line("/// Source must be readable for length bytes. Zero length passes null. Observe the native aliasing requirements.");

            writer.Line("/// Additional parameters retain their native preconditions, including handle validity.");
            writer.Line("/// Invalid results expose no written count; the native call may still have modified the buffer.");
            writer.Line("/// This unsafe adapter cannot check the actual allocation extent or prevent a native overrun.");
            writer.Line("/// </remarks>");
            writer.Line($"public unsafe {resultType} {helper}({string.Join(", ", declarations)})");
            writer.Line("{");
            var invalid = "capacity < 0 || (capacity > 0 && data == null)";
            if (input is not null)
                invalid += " || length < 0 || (length > 0 && source == null)";

            writer.Line($"    if ({invalid})");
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
            if (input is not null)
            {
                var sourceType = types[input.Pointer];
                writer.Line($"    var {sourceType} inputData = source;");
                writer.Line("    if (length == 0)");
                writer.Line("    {");
                writer.Line($"        inputData = ({sourceType})null;");
                writer.Line("    }");
                writer.Line();
            }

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
