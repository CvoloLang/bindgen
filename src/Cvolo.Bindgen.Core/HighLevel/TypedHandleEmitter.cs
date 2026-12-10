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

internal sealed class TypedHandleEmitter : IHighLevelStep
{
    public void Append(HighLevelContext context)
    {
        if (!context.Request.TypedHandles)
            return;

        var source = Emit(context.Model, context.Request, context.Profile, context.Diagnostics, context.Names, context.Contract, context.ReleaseSlots, context.PersistentCallbackSlots, context.Handles, context.TypedAdapters, context.TypedReleases);
        if (source is not null)
            context.Output.Add("typed-handles.cvl", source);
    }


    /// <summary>
    /// Emits nominal Cvolo address values and adapters only for simple
    /// scalar/opaque-pointer signatures. The original public wrappers and
    /// native imports remain unchanged; no struct crosses the C ABI.
    /// </summary>
    private static string? Emit(BindingModel model, BindingRequest request, BindingProfile profile, DiagnosticBag diagnostics, HashSet<string> names, NativeApiContract? contract, IReadOnlyDictionary<string, string> releaseSlots, IReadOnlyDictionary<string, string> callbackSlots, Dictionary<BindingDeclaration, NominalHandleNames> publishedHandles, List<EmittedTypedAdapter> publishedAdapters, List<EmittedTypedRelease> publishedReleases)
    {
        var stringInputs = CStringInputAdapter.Read(request, model, profile, diagnostics);
        var adapters = TypedAdapterPlanner.Build(model, profile, diagnostics, contract, stringInputs, callbackSlots);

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
            publishedHandles.Add(declaration, new NominalHandleNames(name, address));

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

        foreach (var adapter in adapters)
        {
            var (function, result, parameters, outputIndex) = adapter;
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
            if (callbackSlots.ContainsKey(function.NativeName))
            {
                writer.Line("/// Keep the non-null callback and userdata valid from registration through successful cancellation.");
                writer.Line("/// An empty returned handle indicates failed registration. Respect registration thread affinity.");
            }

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

            publishedAdapters.Add(new EmittedTypedAdapter(adapter, name, returnType, declarations.ToArray()));

            if (stringInputs.TryGetValue(function.NativeName, out var stringParameters))
                CStringInputAdapter.Emit(writer, request, profile, names, function, name, returnType, declarations, outputIndex, stringParameters);
        }

        if (contract is not null)
        {
            TypedReleaseEmitter.Emit(writer, model, request, profile, names, handles, contract, releaseSlots, publishedReleases);
            TypedReleaseEmitter.EmitPersistentCallbacks(writer, request, profile, names, handles, callbackSlots, publishedAdapters, publishedReleases);
        }

        return writer.ToString();
    }
}
