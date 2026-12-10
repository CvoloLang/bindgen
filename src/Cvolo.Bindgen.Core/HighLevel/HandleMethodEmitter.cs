using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Types;
using static Cvolo.Bindgen.Core.Output.CvoloEmissionUtilities;

namespace Cvolo.Bindgen.Core.HighLevel;

/// <summary>
/// Adds instance syntax over existing typed functions. No native signatures,
/// ownership policies or private handle fields are inspected or reproduced.
/// </summary>
internal sealed class HandleMethodEmitter : IHighLevelStep
{
    public void Append(HighLevelContext context)
    {
        if (!context.Request.HandleMethods)
            return;

        var releases = new HashSet<string>(StringComparer.Ordinal);
        if (context.Contract is { } contract)
        {
            releases.UnionWith(contract.OwnedReturns.Values);
            releases.UnionWith(contract.OwnedOutputs.Values.Select(output => output.Release));
            releases.UnionWith(contract.PersistentCallbacks.Values.Select(callback => callback.Unregister));
        }

        var methods = new Dictionary<BindingDeclaration, List<EmittedTypedAdapter>>();
        foreach (var adapter in context.TypedAdapters)
        {
            var plan = adapter.Plan;
            if (plan.OutputIndex is not null || plan.Result is not null || plan.Parameters.Length == 0 ||
                plan.Parameters[0] is not { } receiver || releases.Contains(plan.Function.NativeName))
                continue;

            if (plan.Function.Parameters.Skip(1).Any(parameter => parameter.Type is not PrimitiveType { Kind: not PrimitiveKind.Void }))
                continue;

            if (!methods.TryGetValue(receiver, out var members))
            {
                members = [];
                methods.Add(receiver, members);
            }

            members.Add(adapter);
        }

        var releaseMethods = context.TypedReleases.ToLookup(release => release.Handle);
        var acquisitions = HandleAcquisitionMethodEmitter.Collect(context);
        var receivers = methods.Keys.Concat(releaseMethods.Select(group => group.Key))
            .Concat(acquisitions.Select(group => group.Key)).Distinct()
            .OrderBy(receiver => receiver.NativeName, StringComparer.Ordinal).ToArray();
        if (receivers.Length == 0)
            return;

        var writer = Header(context.Request, "Optional non-owning handle instance methods.");
        writer.Line($"namespace {context.Request.Namespace};");
        writer.Line();

        foreach (var receiver in receivers)
        {
            var type = context.Handles[receiver].Type;
            var names = new HashSet<string>(StringComparer.Ordinal) { "Address", type };
            writer.Line($"public extension {type}");
            writer.Line("{");
            foreach (var adapter in methods.GetValueOrDefault(receiver) ?? [])
            {
                var function = adapter.Plan.Function;
                var name = UniqueTypeName(context.Profile.Naming.Function(function), "Method", names);
                var declarations = new[] { "ref this" }.Concat(adapter.Declarations.Skip(1));
                var arguments = new[] { "this" }.Concat(function.Parameters.Skip(1).Select(context.Profile.Naming.Parameter));
                var call = $"{context.Request.Namespace}.{adapter.Name}({string.Join(", ", arguments)})";

                writer.Line("    /// <summary>");
                writer.Line($"    /// Forwards to the typed adapter for {function.NativeName}.");
                writer.Line("    /// </summary>");
                writer.Line("    /// <remarks>");
                writer.Line("    /// The receiver address is borrowed read-only; native state may still change.");
                writer.Line("    /// The caller is responsible for resource validity and native preconditions.");
                writer.Line("    /// </remarks>");
                writer.Line($"    public unsafe {adapter.ReturnType} {name}({string.Join(", ", declarations)})");
                writer.Line("    {");
                writer.Line(adapter.ReturnType == "void" ? $"        {call};" : $"        return {call};");
                writer.Line("    }");
                writer.Line();
            }

            HandleReleaseMethodEmitter.Emit(writer, context, names, releaseMethods[receiver].ToArray());
            HandleAcquisitionMethodEmitter.Emit(writer, context, names, acquisitions[receiver]);
            writer.Line("}");
            writer.Line();
        }

        context.Output.Add("handle-methods.cvl", writer.ToString());
    }
}
