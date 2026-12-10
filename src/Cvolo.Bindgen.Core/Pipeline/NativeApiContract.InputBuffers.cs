using System.Text.Json;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Metadata;
using Cvolo.Bindgen.Core.Models.Types;

namespace Cvolo.Bindgen.Core.Pipeline;

/// <summary>
/// A read-only, call-scoped byte buffer with a signed C int byte count.
/// Empty buffers must be accepted as null with length zero.
/// </summary>
internal sealed record NativeInputBuffer(int Pointer, int Length);

internal sealed partial record NativeApiContract
{
    /// <summary>
    /// Reads one explicit input buffer per function. All lifetime and
    /// empty-buffer policies must be declared, not inferred from const.
    /// </summary>
    private static void ReadInputBuffers(JsonElement value, Dictionary<string, NativeInputBuffer> buffers)
    {
        if (value.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Native API contract inputBuffers must be an object.");

        foreach (var entry in value.EnumerateObject())
        {
            if (!NativeIdentifierRegex().IsMatch(entry.Name) || entry.Value.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Input buffer entries require exact C function identifiers and an object.");

            var properties = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in entry.Value.EnumerateObject())
            {
                if (!properties.Add(property.Name))
                    throw new InvalidDataException($"Duplicate input buffer property '{property.Name}'.");

                if (property.Name is not ("pointer" or "length" or "unit" or "lifetime" or "empty"))
                    throw new InvalidDataException($"Unknown input buffer property '{property.Name}'.");
            }

            var definition = entry.Value;
            if (!TryReadInt(definition, "pointer", out var pointer) || pointer < 0 ||
                !TryReadInt(definition, "length", out var length) || length < 0 || pointer == length)
                throw new InvalidDataException($"Input buffer '{entry.Name}' requires distinct nonnegative pointer and length indices.");

            if (!HasInputBufferPolicy(definition, "unit", "bytes") ||
                !HasInputBufferPolicy(definition, "lifetime", "call") ||
                !HasInputBufferPolicy(definition, "empty", "null"))
                throw new InvalidDataException($"Input buffer '{entry.Name}' requires unit bytes, lifetime call and empty null.");

            if (!buffers.TryAdd(entry.Name, new NativeInputBuffer(pointer, length)))
                throw new InvalidDataException($"Duplicate input buffer function '{entry.Name}'.");
        }
    }

    private static bool HasInputBufferPolicy(JsonElement definition, string name, string expected)
    {
        return definition.TryGetProperty(name, out var property) &&
            property.ValueKind == JsonValueKind.String && property.GetString() == expected;
    }

    /// <summary>
    /// Checks native parameter types after symbol and ABI filtering.
    /// Signature validation does not prove the declared native lifetime
    /// or that null with zero length is accepted by the implementation.
    /// </summary>
    private static void ValidateInputBuffer(BindingModel model, string name, NativeInputBuffer buffer)
    {
        if (model.Find<FunctionDeclaration>(name) is not { } function ||
            !function.HasPrototype || function.IsVariadic || function.CallingConvention != CallingConvention.C)
            throw new InvalidDataException($"Input buffer '{name}' requires an available nonvariadic C prototype.");

        if (buffer.Pointer >= function.Parameters.Count || buffer.Length >= function.Parameters.Count)
            throw new InvalidDataException($"Input buffer '{name}' parameter index is out of range.");

        if (ResolveAlias(function.Parameters[buffer.Pointer].Type, model) is not PointerType { IsConst: true } pointer ||
            ResolveAlias(pointer.ElementType, model) is not PrimitiveType { Kind: PrimitiveKind.Byte or PrimitiveKind.SByte or PrimitiveKind.Char })
            throw new InvalidDataException($"Input buffer '{name}' requires a read-only single-level byte pointer.");

        if (ResolveAlias(function.Parameters[buffer.Length].Type, model) is not PrimitiveType { Kind: PrimitiveKind.Int })
            throw new InvalidDataException($"Input buffer '{name}' requires a native int byte count.");
    }
}
