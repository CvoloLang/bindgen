using System.Text.Json;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Metadata;
using Cvolo.Bindgen.Core.Models.Types;

namespace Cvolo.Bindgen.Core.Pipeline;

/// <summary>
/// A synchronous callback and its caller-owned context. Neither address
/// may be retained beyond the enclosing native call.
/// </summary>
internal sealed record NativeCallCallback(int Callback, int Userdata, int CallbackUserdata)
{
    /// <summary>
    /// Identifies the enclosing native function parameters used by this contract.
    /// </summary>
    public bool UsesParameter(int index)
    {
        return index == Callback || index == Userdata;
    }
}

internal sealed partial record NativeApiContract
{
    /// <summary>
    /// Reads an explicit call-scoped callback contract. Threading and
    /// retention guarantees are declarations by the contract author.
    /// </summary>
    private static void ReadCallbacks(JsonElement value, Dictionary<string, NativeCallCallback> callbacks)
    {
        if (value.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Native API contract callbacks must be an object.");

        foreach (var entry in value.EnumerateObject())
        {
            if (!NativeIdentifierRegex().IsMatch(entry.Name) || entry.Value.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Callback entries require exact C function identifiers and an object.");

            var properties = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in entry.Value.EnumerateObject())
            {
                if (!properties.Add(property.Name))
                    throw new InvalidDataException($"Duplicate callback property '{property.Name}'.");

                if (property.Name is not ("callback" or "userdata" or "callbackUserdata" or "lifetime" or "thread" or "callbackNull"))
                    throw new InvalidDataException($"Unknown callback property '{property.Name}'.");
            }

            var definition = entry.Value;
            if (!TryReadInt(definition, "callback", out var callback) || callback < 0 ||
                !TryReadInt(definition, "userdata", out var userdata) || userdata < 0 ||
                !TryReadInt(definition, "callbackUserdata", out var callbackUserdata) || callbackUserdata < 0 ||
                callback == userdata)
                throw new InvalidDataException($"Callback '{entry.Name}' requires distinct nonnegative callback and userdata indices and a nonnegative callbackUserdata index.");

            if (!HasInputBufferPolicy(definition, "lifetime", "call") ||
                !HasInputBufferPolicy(definition, "thread", "caller") ||
                !HasInputBufferPolicy(definition, "callbackNull", "forbidden"))
                throw new InvalidDataException($"Callback '{entry.Name}' requires lifetime call, thread caller and callbackNull forbidden.");

            if (!callbacks.TryAdd(entry.Name, new NativeCallCallback(callback, userdata, callbackUserdata)))
                throw new InvalidDataException($"Duplicate callback function '{entry.Name}'.");
        }
    }

    /// <summary>
    /// Requires a named C callback with matching mutable void pointer
    /// context positions. Signature checks cannot prove invocation or retention policies.
    /// </summary>
    private static FunctionDeclaration ValidateCallbackSignature(BindingModel model, string name, int callbackIndex, int userdataIndex, int callbackUserdataIndex)
    {
        if (model.Find<FunctionDeclaration>(name) is not { } function ||
            !function.HasPrototype || function.IsVariadic || function.CallingConvention != CallingConvention.C)
            throw new InvalidDataException($"Callback '{name}' requires an available nonvariadic C prototype.");

        if (callbackIndex >= function.Parameters.Count || userdataIndex >= function.Parameters.Count)
            throw new InvalidDataException($"Callback '{name}' parameter index is out of range.");

        if (function.Parameters[callbackIndex].Type is not NamedType named ||
            model.Find<CallbackDeclaration>(named.Name) is not { } callback ||
            callback.IsVariadic || callback.CallingConvention != CallingConvention.C)
            throw new InvalidDataException($"Callback '{name}' requires a named nonvariadic C callback parameter.");

        if (callbackUserdataIndex >= callback.Parameters.Count)
            throw new InvalidDataException($"Callback '{name}' callbackUserdata index is out of range.");

        if (!IsCallbackContext(function.Parameters[userdataIndex].Type, model) ||
            !IsCallbackContext(callback.Parameters[callbackUserdataIndex].Type, model))
            throw new InvalidDataException($"Callback '{name}' requires mutable void pointer userdata in both signatures.");

        return function;
    }

    /// <summary>
    /// Matches a single native void pointer, not a typed or nested address.
    /// </summary>
    private static bool IsCallbackContext(BindingType type, BindingModel model)
    {
        return ResolveAlias(type, model) is PointerType { IsConst: false } pointer &&
            ResolveAlias(pointer.ElementType, model) is PrimitiveType { Kind: PrimitiveKind.Void };
    }
}
