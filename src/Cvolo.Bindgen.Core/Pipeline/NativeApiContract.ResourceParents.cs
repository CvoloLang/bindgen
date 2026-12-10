using System.Text.Json;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Types;

namespace Cvolo.Bindgen.Core.Pipeline;

/// <summary>
/// Identifies the owned parent acquisition and its zero-based input parameter
/// in the child acquisition. The parent must outlive every owned child.
/// </summary>
internal sealed record NativeResourceParent(string Acquire, int Parameter);

internal sealed partial record NativeApiContract
{
    /// <summary>
    /// Reads explicit parent relationships without accepting implicit
    /// ownership, duplicate fields or unknown lifetime policies.
    /// </summary>
    private static void ReadResourceParents(JsonElement value, Dictionary<string, NativeResourceParent> parents)
    {
        if (value.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Native API contract resourceParents must be an object.");

        foreach (var entry in value.EnumerateObject())
        {
            if (!NativeIdentifierRegex().IsMatch(entry.Name) || entry.Value.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Resource parent entries require exact C function identifiers and an object.");

            var properties = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in entry.Value.EnumerateObject())
            {
                if (!properties.Add(property.Name))
                    throw new InvalidDataException($"Duplicate resource parent property '{property.Name}'.");

                if (property.Name is not ("acquire" or "parameter"))
                    throw new InvalidDataException($"Unknown resource parent property '{property.Name}'.");
            }

            if (!entry.Value.TryGetProperty("acquire", out var acquireProperty) || acquireProperty.ValueKind != JsonValueKind.String ||
                acquireProperty.GetString() is not { } acquire || !NativeIdentifierRegex().IsMatch(acquire))
                throw new InvalidDataException($"Resource parent '{entry.Name}' requires an exact C acquisition function identifier.");

            if (!TryReadInt(entry.Value, "parameter", out var parameter) || parameter < 0)
                throw new InvalidDataException($"Resource parent '{entry.Name}' requires a nonnegative parameter index.");

            if (!parents.TryAdd(entry.Name, new NativeResourceParent(acquire, parameter)))
                throw new InvalidDataException($"Duplicate resource parent function '{entry.Name}'.");
        }
    }

    /// <summary>
    /// Each edge must connect two explicitly owned acquisitions. Cycles
    /// cannot express a child-before-parent release ordering.
    /// </summary>
    private static void CheckResourceParentGraph(IReadOnlyDictionary<string, NativeResourceParent> parents,
        IReadOnlyDictionary<string, string> returns, IReadOnlyDictionary<string, NativeOwnedOutput> outputs)
    {
        bool IsOwned(string name)
        {
            return returns.ContainsKey(name) || outputs.ContainsKey(name);
        }

        foreach (var (child, parent) in parents)
        {
            if (!IsOwned(child) || !IsOwned(parent.Acquire))
                throw new InvalidDataException($"Resource parent '{child}' and '{parent.Acquire}' must both be owned acquisitions.");
        }

        foreach (var child in parents.Keys)
        {
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var current = child;
            while (parents.TryGetValue(current, out var parent))
            {
                if (!visited.Add(current))
                    throw new InvalidDataException($"Resource parent cycle involving '{current}'.");

                current = parent.Acquire;
            }
        }
    }

    /// <summary>
    /// Compares the actual native parent type with the child's input type.
    /// Untyped void pointers do not establish resource identity. Ownership
    /// declarations are already validated before this check runs.
    /// </summary>
    private void ValidateResourceParent(BindingModel model, string child, NativeResourceParent parent)
    {
        var childFactory = model.Find<FunctionDeclaration>(child)!;
        var parentFactory = model.Find<FunctionDeclaration>(parent.Acquire)!;
        if (parent.Parameter >= childFactory.Parameters.Count)
            throw new InvalidDataException($"Resource parent '{child}' parameter index is out of range.");

        if (OwnedOutputs.TryGetValue(child, out var childOutput) && parent.Parameter == childOutput.Parameter)
            throw new InvalidDataException($"Resource parent '{child}' parameter cannot be its owned output slot.");

        var parentType = parentFactory.ReturnType;
        if (OwnedOutputs.TryGetValue(parent.Acquire, out var parentOutput))
        {
            var slot = (PointerType)ResolveAlias(parentFactory.Parameters[parentOutput.Parameter].Type, model)!;
            parentType = slot.ElementType;
        }

        var pointee = GetObjectPointee(parentType, model);
        var childPointee = GetObjectPointee(childFactory.Parameters[parent.Parameter].Type, model);
        if (pointee is null or PrimitiveType { Kind: PrimitiveKind.Void } || childPointee != pointee)
            throw new InvalidDataException($"Resource parent '{child}' parameter must match the typed native parent pointer of '{parent.Acquire}'.");
    }
}
