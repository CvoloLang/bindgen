using System.Text.Json;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Metadata;
using Cvolo.Bindgen.Core.Models.Types;

namespace Cvolo.Bindgen.Core.Pipeline;

/// <summary>
/// A nullable, non-owning read-only pointer tied to an owned resource input.
/// Each invalidation maps a native function to its owner parameter index.
/// </summary>
internal sealed record NativeBorrowedReturn(string Owner, int Parameter, IReadOnlyDictionary<string, int> InvalidatedBy);

internal sealed partial record NativeApiContract
{
    /// <summary>
    /// Reads explicit borrowing and conservative invalidation contracts.
    /// No invalidation or owner parameter is inferred.
    /// </summary>
    private static void ReadBorrowedReturns(JsonElement value, Dictionary<string, NativeBorrowedReturn> borrowed)
    {
        if (value.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Native API contract borrowedReturns must be an object.");

        foreach (var entry in value.EnumerateObject())
        {
            if (!NativeIdentifierRegex().IsMatch(entry.Name) || entry.Value.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Borrowed return entries require exact C function identifiers and an object.");

            var properties = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in entry.Value.EnumerateObject())
            {
                if (!properties.Add(property.Name))
                    throw new InvalidDataException($"Duplicate borrowed return property '{property.Name}'.");

                if (property.Name is not ("owner" or "parameter" or "invalidatedBy"))
                    throw new InvalidDataException($"Unknown borrowed return property '{property.Name}'.");
            }

            var definition = entry.Value;
            if (!definition.TryGetProperty("owner", out var ownerProperty) || ownerProperty.ValueKind != JsonValueKind.String ||
                ownerProperty.GetString() is not { } owner || !NativeIdentifierRegex().IsMatch(owner))
                throw new InvalidDataException($"Borrowed return '{entry.Name}' requires an exact C owner acquisition identifier.");

            if (!TryReadInt(definition, "parameter", out var parameter) || parameter < 0)
                throw new InvalidDataException($"Borrowed return '{entry.Name}' requires a nonnegative owner parameter index.");

            if (!definition.TryGetProperty("invalidatedBy", out var invalidators) || invalidators.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"Borrowed return '{entry.Name}' requires an invalidatedBy object.");

            var invalidatedBy = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var invalidator in invalidators.EnumerateObject())
            {
                if (!NativeIdentifierRegex().IsMatch(invalidator.Name) || invalidator.Value.ValueKind != JsonValueKind.Number ||
                    !invalidator.Value.TryGetInt32(out var index) || index < 0)
                    throw new InvalidDataException("Borrow invalidations require exact C function identifiers and nonnegative parameter indices.");

                if (!invalidatedBy.TryAdd(invalidator.Name, index))
                    throw new InvalidDataException($"Duplicate borrow invalidation function '{invalidator.Name}'.");
            }

            if (!borrowed.TryAdd(entry.Name, new NativeBorrowedReturn(owner, parameter, invalidatedBy)))
                throw new InvalidDataException($"Duplicate borrowed return function '{entry.Name}'.");
        }
    }

    /// <summary>
    /// Requires explicit ownership of the source resource and invalidation
    /// on every invocation of its release, including failed releases.
    /// </summary>
    private static void CheckBorrowedReturns(IReadOnlyDictionary<string, NativeBorrowedReturn> borrowed,
        IReadOnlyDictionary<string, string> returns, IReadOnlyDictionary<string, NativeOwnedOutput> outputs, HashSet<string> selected)
    {
        foreach (var (borrow, definition) in borrowed)
        {
            if (!selected.Contains(borrow) || definition.InvalidatedBy.Keys.Any(name => !selected.Contains(name)))
                throw new InvalidDataException($"Borrowed return '{borrow}' and its invalidation functions must be selected.");

            if (returns.ContainsKey(borrow) || outputs.ContainsKey(borrow))
                throw new InvalidDataException($"Function '{borrow}' cannot declare both ownership and a borrowed return.");

            if (!returns.TryGetValue(definition.Owner, out var release))
            {
                if (!outputs.TryGetValue(definition.Owner, out var output))
                    throw new InvalidDataException($"Borrowed return '{borrow}' requires an owned acquisition as owner.");

                release = output.Release;
            }

            if (!definition.InvalidatedBy.TryGetValue(release, out var releaseParameter) || releaseParameter != 0)
                throw new InvalidDataException($"Borrowed return '{borrow}' must invalidate on owner release '{release}' at parameter zero.");
        }
    }

    /// <summary>
    /// Validates the read-only result and matches each owner parameter
    /// against the native acquired pointer, before opaque ABI lowering.
    /// This does not prove that the declared invalidation set is complete.
    /// </summary>
    private void ValidateBorrowedReturn(BindingModel model, string borrow, NativeBorrowedReturn definition)
    {
        var function = RequireBorrowFunction(model, borrow);
        if (ResolveAlias(function.ReturnType, model) is not PointerType { IsConst: true } result ||
            GetObjectPointee(result with { IsConst = false }, model) is not { } returned ||
            returned is PrimitiveType { Kind: PrimitiveKind.Void })
            throw new InvalidDataException($"Borrowed return '{borrow}' must return a typed read-only single-level pointer.");

        var owner = model.Find<FunctionDeclaration>(definition.Owner)!;
        var ownerType = owner.ReturnType;
        if (OwnedOutputs.TryGetValue(definition.Owner, out var output))
        {
            var slot = (PointerType)ResolveAlias(owner.Parameters[output.Parameter].Type, model)!;
            ownerType = slot.ElementType;
        }

        var pointee = GetObjectPointee(ownerType, model);
        if (pointee is null or PrimitiveType { Kind: PrimitiveKind.Void })
            throw new InvalidDataException($"Borrowed return '{borrow}' requires a typed native owner pointer.");

        CheckBorrowOwnerParameter(function, definition.Parameter, pointee, model);
        foreach (var (name, index) in definition.InvalidatedBy)
        {
            CheckBorrowOwnerParameter(RequireBorrowFunction(model, name), index, pointee, model);
        }
    }

    private static FunctionDeclaration RequireBorrowFunction(BindingModel model, string name)
    {
        if (model.Find<FunctionDeclaration>(name) is not { } function)
            throw new InvalidDataException($"Borrow contract '{name}' must identify an available native function.");

        if (!function.HasPrototype || function.IsVariadic || function.CallingConvention != CallingConvention.C)
            throw new InvalidDataException($"Borrow contract '{name}' requires a nonvariadic C prototype.");

        return function;
    }

    /// <summary>
    /// An invalidation is attached to the resource instance passed at the
    /// specified argument, not every instance of its native type.
    /// </summary>
    private static void CheckBorrowOwnerParameter(FunctionDeclaration function, int index, BindingType pointee, BindingModel model)
    {
        if (index >= function.Parameters.Count)
            throw new InvalidDataException($"Borrow contract '{function.NativeName}' owner parameter index is out of range.");

        if (ResolveAlias(function.Parameters[index].Type, model) is not PointerType pointer ||
            GetObjectPointee(pointer with { IsConst = false }, model) != pointee)
            throw new InvalidDataException($"Borrow contract '{function.NativeName}' parameter must match the typed native owner pointer.");
    }
}
