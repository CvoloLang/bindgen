using System.Text.Json;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Metadata;
using Cvolo.Bindgen.Core.Models.Types;

namespace Cvolo.Bindgen.Core.Pipeline;

/// <summary>
/// A caller-owned writable byte buffer with a signed C int capacity and
/// separate writable int output count. The count is valid on success only.
/// </summary>
internal sealed record NativeOutputBuffer(int Pointer, int Capacity, int Written, int SuccessCode)
{
    /// <summary>
    /// Identifies parameters reserved for this buffer contract.
    /// </summary>
    public bool UsesParameter(int index)
    {
        return index == Pointer || index == Capacity || index == Written;
    }
}

internal sealed partial record NativeApiContract
{
    /// <summary>
    /// Reads one output buffer per function with explicit bounds and
    /// success semantics. No policy is inferred from pointer mutability.
    /// </summary>
    private static void ReadOutputBuffers(JsonElement value, Dictionary<string, NativeOutputBuffer> buffers)
    {
        if (value.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Native API contract outputBuffers must be an object.");

        foreach (var entry in value.EnumerateObject())
        {
            if (!NativeIdentifierRegex().IsMatch(entry.Name) || entry.Value.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Output buffer entries require exact C function identifiers and an object.");

            var properties = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in entry.Value.EnumerateObject())
            {
                if (!properties.Add(property.Name))
                    throw new InvalidDataException($"Duplicate output buffer property '{property.Name}'.");

                if (property.Name is not ("pointer" or "capacity" or "written" or "successCode" or "unit" or "lifetime" or "empty" or "writtenOn"))
                    throw new InvalidDataException($"Unknown output buffer property '{property.Name}'.");
            }

            var definition = entry.Value;
            if (!TryReadInt(definition, "pointer", out var pointer) || pointer < 0 ||
                !TryReadInt(definition, "capacity", out var capacity) || capacity < 0 ||
                !TryReadInt(definition, "written", out var written) || written < 0 ||
                pointer == capacity || pointer == written || capacity == written)
                throw new InvalidDataException($"Output buffer '{entry.Name}' requires distinct nonnegative pointer, capacity and written indices.");

            if (!TryReadInt(definition, "successCode", out var successCode))
                throw new InvalidDataException($"Output buffer '{entry.Name}' requires an explicit integer success code.");

            if (!HasInputBufferPolicy(definition, "unit", "bytes") ||
                !HasInputBufferPolicy(definition, "lifetime", "call") ||
                !HasInputBufferPolicy(definition, "empty", "null") ||
                !HasInputBufferPolicy(definition, "writtenOn", "success"))
                throw new InvalidDataException($"Output buffer '{entry.Name}' requires unit bytes, lifetime call, empty null and writtenOn success.");

            if (!buffers.TryAdd(entry.Name, new NativeOutputBuffer(pointer, capacity, written, successCode)))
                throw new InvalidDataException($"Duplicate output buffer function '{entry.Name}'.");
        }
    }

    /// <summary>
    /// Validates ABI positions after filtering. The native implementation,
    /// not its signature, must guarantee bounds and the declared count semantics.
    /// </summary>
    private static void ValidateOutputBuffer(BindingModel model, string name, NativeOutputBuffer buffer)
    {
        if (model.Find<FunctionDeclaration>(name) is not { } function ||
            !function.HasPrototype || function.IsVariadic || function.CallingConvention != CallingConvention.C)
            throw new InvalidDataException($"Output buffer '{name}' requires an available nonvariadic C prototype.");

        if (buffer.Pointer >= function.Parameters.Count || buffer.Capacity >= function.Parameters.Count ||
            buffer.Written >= function.Parameters.Count)
            throw new InvalidDataException($"Output buffer '{name}' parameter index is out of range.");

        if (ResolveAlias(function.ReturnType, model) is not PrimitiveType { Kind: PrimitiveKind.Int })
            throw new InvalidDataException($"Output buffer '{name}' requires a native int status result.");

        if (ResolveAlias(function.Parameters[buffer.Pointer].Type, model) is not PointerType { IsConst: false } pointer ||
            ResolveAlias(pointer.ElementType, model) is not PrimitiveType { Kind: PrimitiveKind.Byte or PrimitiveKind.SByte or PrimitiveKind.Char })
            throw new InvalidDataException($"Output buffer '{name}' requires a writable single-level byte pointer.");

        if (ResolveAlias(function.Parameters[buffer.Capacity].Type, model) is not PrimitiveType { Kind: PrimitiveKind.Int })
            throw new InvalidDataException($"Output buffer '{name}' requires a native int byte capacity.");

        if (ResolveAlias(function.Parameters[buffer.Written].Type, model) is not PointerType { IsConst: false } written ||
            ResolveAlias(written.ElementType, model) is not PrimitiveType { Kind: PrimitiveKind.Int })
            throw new InvalidDataException($"Output buffer '{name}' requires a writable native int pointer for the written count.");
    }
}
