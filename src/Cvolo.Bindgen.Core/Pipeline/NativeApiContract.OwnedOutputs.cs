using System.Text.Json;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Metadata;
using Cvolo.Bindgen.Core.Models.Types;

namespace Cvolo.Bindgen.Core.Pipeline;

/// <summary>
/// Describes a zero-based output slot containing an owned pointer on any
/// non-null result, independently of the acquisition status. Release
/// consumption is explicit because a failed release can retain ownership.
/// </summary>
internal sealed record NativeOwnedOutput(int Parameter, int SuccessCode, string Release, int ReleaseSuccessCode, string ReleaseConsumes);

internal sealed partial record NativeApiContract
{
    /// <summary>
    /// Parses a bounded status-returning output contract. No status code
    /// or consumption policy has a default.
    /// </summary>
    private static void ReadOwnedOutputs(JsonElement value, Dictionary<string, NativeOwnedOutput> outputs)
    {
        if (value.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Native API contract ownedOutputs must be an object.");

        foreach (var entry in value.EnumerateObject())
        {
            if (!NativeIdentifierRegex().IsMatch(entry.Name) || entry.Value.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Owned output entries require exact C function identifiers and an object.");

            var properties = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in entry.Value.EnumerateObject())
            {
                if (!properties.Add(property.Name))
                    throw new InvalidDataException($"Duplicate owned output property '{property.Name}'.");

                if (property.Name is not ("parameter" or "successCode" or "release" or "releaseSuccessCode" or "releaseConsumes"))
                    throw new InvalidDataException($"Unknown owned output property '{property.Name}'.");
            }

            var definition = entry.Value;
            if (!TryReadInt(definition, "parameter", out var parameter) || parameter < 0 ||
                !TryReadInt(definition, "successCode", out var successCode) ||
                !TryReadInt(definition, "releaseSuccessCode", out var releaseSuccessCode))
                throw new InvalidDataException($"Owned output '{entry.Name}' requires a nonnegative parameter index and explicit integer status codes.");

            if (!definition.TryGetProperty("release", out var releaseProperty) || releaseProperty.ValueKind != JsonValueKind.String ||
                releaseProperty.GetString() is not { } release || !NativeIdentifierRegex().IsMatch(release))
                throw new InvalidDataException($"Owned output '{entry.Name}' requires an exact C release function identifier.");

            if (!definition.TryGetProperty("releaseConsumes", out var consumesProperty) || consumesProperty.ValueKind != JsonValueKind.String ||
                consumesProperty.GetString() is not ("always" or "onSuccess"))
                throw new InvalidDataException($"Owned output '{entry.Name}' requires releaseConsumes to be always or onSuccess.");

            var output = new NativeOwnedOutput(parameter, successCode, release, releaseSuccessCode, consumesProperty.GetString()!);
            if (!outputs.TryAdd(entry.Name, output))
                throw new InvalidDataException($"Duplicate owned output function '{entry.Name}'.");
        }
    }

    private static bool TryReadInt(JsonElement definition, string name, out int value)
    {
        value = 0;
        return definition.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.Number && property.TryGetInt32(out value);
    }

    /// <summary>
    /// Requires int status results and exactly T** output / T* release
    /// signatures before native type lowering. The declared consumption
    /// semantics remain a user-supplied contract, not inferred behavior.
    /// </summary>
    private static void ValidateOwnedOutput(BindingModel model, string acquire, NativeOwnedOutput output)
    {
        var factory = model.Find<FunctionDeclaration>(acquire);
        var destructor = model.Find<FunctionDeclaration>(output.Release);
        if (factory is null || destructor is null)
            throw new InvalidDataException($"Owned output '{acquire}' and release '{output.Release}' must be available native functions.");

        if (!factory.HasPrototype || factory.IsVariadic || factory.CallingConvention != CallingConvention.C ||
            !destructor.HasPrototype || destructor.IsVariadic || destructor.CallingConvention != CallingConvention.C)
            throw new InvalidDataException($"Owned output '{acquire}' and release '{output.Release}' require nonvariadic C prototypes.");

        if (ResolveAlias(factory.ReturnType, model) is not PrimitiveType { Kind: PrimitiveKind.Int } ||
            ResolveAlias(destructor.ReturnType, model) is not PrimitiveType { Kind: PrimitiveKind.Int })
            throw new InvalidDataException($"Owned output '{acquire}' and release '{output.Release}' must return native int status codes.");

        if (output.Parameter >= factory.Parameters.Count)
            throw new InvalidDataException($"Owned output '{acquire}' parameter index is out of range.");

        var parameterType = ResolveAlias(factory.Parameters[output.Parameter].Type, model);
        if (parameterType is not PointerType { IsConst: false } outer || GetObjectPointee(outer.ElementType, model) is not { } pointee)
            throw new InvalidDataException($"Owned output '{acquire}' requires a writable pointer-to-pointer parameter.");

        if (destructor.Parameters.Count != 1 || GetObjectPointee(destructor.Parameters[0].Type, model) != pointee)
            throw new InvalidDataException($"Release '{output.Release}' must accept exactly the owned pointer type of '{acquire}'.");
    }
}
