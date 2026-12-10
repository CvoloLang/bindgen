using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Mapping;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Metadata;
using Cvolo.Bindgen.Core.Models.Types;
using Cvolo.Bindgen.Core.Pipeline;
using Cvolo.Bindgen.Core.Profiles;
using Cvolo.Bindgen.Core.Output;
using static Cvolo.Bindgen.Core.Output.CvoloEmissionUtilities;

namespace Cvolo.Bindgen.Core.HighLevel;

internal static partial class HighLevelApiStage
{
    /// <summary>
    /// Emits nominal Cvolo address values and adapters only for simple
    /// scalar/opaque-pointer signatures. The original public wrappers and
    /// native imports remain unchanged; no struct crosses the C ABI.
    /// </summary>
    private static string? EmitTypedHandles(BindingModel model, BindingRequest request, BindingProfile profile, DiagnosticBag diagnostics, HashSet<string> names, NativeApiContract? contract, IReadOnlyDictionary<string, string> releaseSlots)
    {
        var stringInputs = ReadCStringInputs(request, model, profile, diagnostics);
        var adapters = new List<(FunctionDeclaration Function, BindingDeclaration? Result, BindingDeclaration?[] Parameters, int? OutputIndex)>();
        foreach (var function in DistinctByName(model.Functions))
        {
            if (!function.HasPrototype || function.IsVariadic || function.CallingConvention != CallingConvention.C)
                continue;

            stringInputs.TryGetValue(function.NativeName, out var stringParameters);
            var result = GetOpaqueHandle(function.ReturnType, model);
            var parameters = function.Parameters.Select(parameter => GetOpaqueHandle(parameter.Type, model)).ToArray();
            int? outputIndex = null;
            if (contract is not null && contract.OwnedOutputs.TryGetValue(function.NativeName, out var output))
            {
                // Only an explicitly declared write-only acquisition slot can
                // be replaced by local zero-initialized storage. Ordinary T**
                // parameters may be in/out or arrays and must remain raw.
                if (function.ReturnType is not PrimitiveType { Kind: PrimitiveKind.Int } ||
                    function.Parameters[output.Parameter].Type is not PointerType { IsConst: false } slot ||
                    GetOpaqueHandle(slot.ElementType, model) is not { } outputHandle ||
                    profile.TypeMapper.Map(slot, model, TypeUsage.Parameter, diagnostics).Text != "nint*")
                    continue;

                outputIndex = output.Parameter;
                result = outputHandle;
            }

            if (result is null && parameters.All(parameter => parameter is null) && stringParameters is null)
                continue;

            if (outputIndex is null && !SupportsHandleAdapterPosition(function.ReturnType, result, model, profile, TypeUsage.Return, diagnostics))
                continue;

            if (function.Parameters.Where((parameter, index) => index != outputIndex &&
                !SupportsHandleAdapterPosition(parameter.Type, parameters[index], model, profile, TypeUsage.Parameter, diagnostics) &&
                !(outputIndex is not null && IsPrimitivePointerArgument(parameter.Type)) &&
                !(stringParameters?.Contains(index) ?? false)).Any())
                continue;

            adapters.Add((function, result, parameters, outputIndex));
        }

        foreach (var (functionName, indices) in stringInputs)
        {
            var adapter = adapters.SingleOrDefault(adapter => adapter.Function.NativeName == functionName);
            if (adapter.Function is null || adapter.Function.Parameters.Where((parameter, index) =>
                index != adapter.OutputIndex && !indices.Contains(index) &&
                adapter.Parameters[index] is null && parameter.Type is not PrimitiveType).Any())
                throw new InvalidDataException($"C string input '{functionName}' requires a supported adapter without additional raw pointer arguments.");
        }

        if (adapters.Count == 0)
            return null;

        var handles = new Dictionary<BindingDeclaration, string>();
        foreach (var declaration in adapters.SelectMany(adapter => adapter.Parameters.Append(adapter.Result))
                     .OfType<BindingDeclaration>().Distinct().OrderBy(declaration => declaration.NativeName, StringComparer.Ordinal))
        {
            handles.Add(declaration, UniqueTypeName(profile.Naming.Type(declaration) + "Handle", "Type", names));
        }

        var writer = Header(request, "Optional nominal native handle adapters (non-owning).");
        writer.Line($"namespace {request.Namespace};");
        writer.Line();
        foreach (var (declaration, name) in handles)
        {
            var from = UniqueTypeName(name + "FromAddress", "Function", names);
            var address = UniqueTypeName(name + "Address", "Function", names);

            writer.Line("/// <summary>");
            writer.Line($"/// Non-owning native address of {declaration.NativeName}. Copies do not transfer ownership.");
            writer.Line("/// </summary>");
            writer.Line($"public struct {name}");
            writer.Line("{");
            writer.Line("    private nint Address;");
            writer.Line("}");
            writer.Line();
            writer.Line("/// <summary>");
            writer.Line("/// Wraps an address of the declared native type. The caller must ensure its identity and lifetime.");
            writer.Line("/// </summary>");
            writer.Line($"public unsafe {name} {from}(nint address)");
            writer.Line("{");
            writer.Line($"    return {name} {{ Address: address }};");
            writer.Line("}");
            writer.Line();
            writer.Line("/// <summary>");
            writer.Line("/// Returns the raw address without transferring ownership.");
            writer.Line("/// </summary>");
            writer.Line($"public unsafe nint {address}({name} handle)");
            writer.Line("{");
            writer.Line("    return handle.Address;");
            writer.Line("}");
            writer.Line();
        }

        foreach (var (function, result, parameters, outputIndex) in adapters)
        {
            var returnType = result is not null ? handles[result] : profile.TypeMapper.Map(function.ReturnType, model, TypeUsage.Return, diagnostics).Text;
            var name = UniqueTypeName(profile.Naming.Function(function) + "Typed", "Function", names);
            var localNames = function.Parameters.Select(profile.Naming.Parameter).ToHashSet(StringComparer.Ordinal);
            var address = UniqueTypeName("address", "Value", localNames);
            var status = UniqueTypeName("status", "Value", localNames);
            var handleValue = UniqueTypeName("handle", "Value", localNames);
            var declarations = new List<string>();
            var arguments = new List<string>();
            for (var index = 0; index < function.Parameters.Count; index++)
            {
                var parameter = function.Parameters[index];
                var parameterName = profile.Naming.Parameter(parameter);
                if (index == outputIndex)
                {
                    arguments.Add("&" + address);
                }
                else if (parameters[index] is { } handle)
                {
                    declarations.Add($"{handles[handle]} {parameterName}");
                    arguments.Add($"(void*){parameterName}.Address");
                }
                else
                {
                    var type = profile.TypeMapper.Map(parameter.Type, model, TypeUsage.Parameter, diagnostics).Text;
                    declarations.Add($"{type} {parameterName}");
                    arguments.Add(parameterName);
                }
            }

            var call = $"{request.Namespace}.{profile.Naming.Function(function)}({string.Join(", ", arguments)})";
            if (outputIndex is not null)
            {
                var resultType = UniqueTypeName(name + "Result", "Type", names);
                writer.Line("/// <summary>");
                writer.Line("/// Native status and output handle, including non-null handles returned on failure.");
                writer.Line("/// </summary>");
                writer.Line($"public struct {resultType}");
                writer.Line("{");
                writer.Line("    public int Status;");
                writer.Line($"    public {returnType} Handle;");
                writer.Line("}");
                writer.Line();
                returnType = resultType;
            }

            writer.Line("/// <summary>");
            writer.Line($"/// Calls {function.NativeName} using nominal non-owning handle values.");
            writer.Line("/// </summary>");
            writer.Line("/// <remarks>");
            writer.Line("/// The caller is responsible for validity, ownership, nullability and release ordering.");
            if (outputIndex is not null)
                writer.Line("/// Check both status and handle. Any nonzero output address must be released according to the native contract.");

            writer.Line("/// </remarks>");
            writer.Line($"public unsafe {returnType} {name}({string.Join(", ", declarations)})");
            writer.Line("{");
            if (outputIndex is not null)
            {
                writer.Line($"    var nint {address} = 0;");
                writer.Line($"    val {status} = {call};");
                writer.Line($"    {handles[result!]} {handleValue}(Address: {address});");
                writer.Line($"    return {returnType} {{ Status: {status}, Handle: {handleValue} }};");
            }
            else if (result is not null)
                writer.Line($"    return {returnType} {{ Address: (nint){call} }};");
            else if (returnType == "void")
                writer.Line($"    {call};");
            else
                writer.Line($"    return {call};");

            writer.Line("}");
            writer.Line();

            if (stringInputs.TryGetValue(function.NativeName, out var stringParameters))
                EmitCStringAdapter(writer, request, profile, names, function, name, returnType, declarations, outputIndex, stringParameters);
        }

        if (contract is not null)
            EmitTypedRelease(writer, model, request, profile, names, handles, contract, releaseSlots);

        return writer.ToString();
    }

    /// <summary>
    /// Recognizes only direct pointers to declared incomplete C records.
    /// A void pointer, unknown system type or pointer-to-pointer cannot
    /// establish nominal identity. Pointee aliases resolve to their tag.
    /// </summary>
    private static BindingDeclaration? GetOpaqueHandle(BindingType type, BindingModel model)
    {
        if (type is not PointerType { ElementType: NamedType named })
            return null;

        var visited = new HashSet<string>(StringComparer.Ordinal);
        while (visited.Add(named.Name))
        {
            if (model.Find<StructDeclaration>(named.Name) is { } record)
                return record.IsOpaque ? record : null;

            if (model.Find<UnionDeclaration>(named.Name) is { } union)
                return union.IsOpaque ? union : null;

            if (model.Find<EnumDeclaration>(named.Name) is not null ||
                model.Find<AliasDeclaration>(named.Name)?.TargetType is not NamedType target)
                return null;

            named = target;
        }

        return null;
    }

    /// <summary>
    /// Allows unchanged primitive pointers and primitive pointer slots in
    /// owned-output adapters (for example SQL text and a tail pointer).
    /// Additional opaque output slots, callbacks and aggregates stay raw.
    /// </summary>
    private static bool IsPrimitivePointerArgument(BindingType type)
    {
        return type is PointerType { ElementType: PrimitiveType or PointerType { ElementType: PrimitiveType } };
    }

    /// <summary>
    /// Restricts adapters to ABI positions already emitted as void pointers
    /// or primitive values. Nested pointers and callbacks stay on the raw API.
    /// </summary>
    private static bool SupportsHandleAdapterPosition(BindingType type, BindingDeclaration? handle, BindingModel model, BindingProfile profile, TypeUsage usage, DiagnosticBag diagnostics)
    {
        if (handle is not null)
            return profile.TypeMapper.Map(type, model, usage, diagnostics).Text == "void*";

        return type is PrimitiveType;
    }
}
