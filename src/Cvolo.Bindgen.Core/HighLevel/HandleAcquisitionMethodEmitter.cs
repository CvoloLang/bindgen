using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Output;
using static Cvolo.Bindgen.Core.Output.CvoloEmissionUtilities;

namespace Cvolo.Bindgen.Core.HighLevel;

/// <summary>
/// Presents already emitted child acquisitions as methods of their explicitly
/// declared parent. The original typed adapter owns all ABI conversions and
/// result construction. No parent-child lifetime tracking is introduced.
/// </summary>
internal static class HandleAcquisitionMethodEmitter
{
    /// <summary>
    /// Only links acquisitions whose parent and child have emitted typed
    /// adapters with matching nominal identities. Unsupported signatures stay
    /// on the existing API; a first handle parameter alone is not sufficient.
    /// </summary>
    public static ILookup<BindingDeclaration, (EmittedTypedAdapter Adapter, int ParentIndex)> Collect(HighLevelContext context)
    {
        var methods = new List<(BindingDeclaration Handle, EmittedTypedAdapter Adapter, int ParentIndex)>();
        if (context.Contract is { } contract)
        {
            var adapters = context.TypedAdapters.ToDictionary(adapter => adapter.Plan.Function.NativeName, StringComparer.Ordinal);
            foreach (var (child, parent) in contract.ResourceParents.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                if (!adapters.TryGetValue(child, out var adapter) || adapter.Plan.Result is null ||
                    !adapters.TryGetValue(parent.Acquire, out var parentAdapter) ||
                    parentAdapter.Plan.Result is not { } receiver ||
                    adapter.Plan.Parameters[parent.Parameter] != receiver)
                    continue;

                methods.Add((receiver, adapter, parent.Parameter));
            }
        }

        return methods.ToLookup(method => method.Handle, method => (method.Adapter, method.ParentIndex));
    }

    /// <summary>
    /// Removes only the parent argument from the public signature, while
    /// forwarding it at its original position. The output slot was already
    /// removed by the typed acquisition adapter and is never recreated here.
    /// </summary>
    public static void Emit(CvoloCodeWriter writer, HighLevelContext context, HashSet<string> names,
        IEnumerable<(EmittedTypedAdapter Adapter, int ParentIndex)> acquisitions)
    {
        foreach (var (adapter, parentIndex) in acquisitions)
        {
            var function = adapter.Plan.Function;
            var name = UniqueTypeName(context.Profile.Naming.Function(function), "Method", names);
            var declarations = new List<string> { "ref this" };
            var arguments = new List<string>();
            var declarationIndex = 0;
            for (var index = 0; index < function.Parameters.Count; index++)
            {
                if (index == adapter.Plan.OutputIndex)
                    continue;

                var declaration = adapter.Declarations[declarationIndex++];
                if (index == parentIndex)
                {
                    arguments.Add("this");
                }
                else
                {
                    declarations.Add(declaration);
                    arguments.Add(context.Profile.Naming.Parameter(function.Parameters[index]));
                }
            }

            var call = $"{context.Request.Namespace}.{adapter.Name}({string.Join(", ", arguments)})";
            writer.Line("    /// <summary>");
            writer.Line($"    /// Acquires a child resource through {function.NativeName}.");
            writer.Line("    /// </summary>");
            writer.Line("    /// <remarks>");
            writer.Line("    /// The parent must be valid and outlive the child. Release children before the parent.");
            writer.Line("    /// The result preserves the typed adapter's native status and handle semantics.");
            writer.Line("    /// No lifetime tracking or ownership transfer of the receiver occurs.");
            writer.Line("    /// </remarks>");
            writer.Line($"    public unsafe {adapter.ReturnType} {name}({string.Join(", ", declarations)})");
            writer.Line("    {");
            writer.Line($"        return {call};");
            writer.Line("    }");
            writer.Line();
        }
    }
}
