using System.Text.Json;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Metadata;
using Cvolo.Bindgen.Core.Models.Types;

namespace Cvolo.Bindgen.Core.Pipeline;

/// <summary>
/// A callback retained by a successful native registration. Its distinct
/// typed token identifies the registration until successful cancellation.
/// </summary>
internal sealed record NativePersistentCallback(int Callback, int Userdata, int CallbackUserdata, string Unregister, int UnregisterSuccessCode);

internal sealed partial record NativeApiContract
{
    /// <summary>
    /// Reads the token-based registration subset. Retention, thread and
    /// cancellation semantics are mandatory declarations.
    /// </summary>
    private static void ReadPersistentCallbacks(JsonElement value, Dictionary<string, NativePersistentCallback> callbacks)
    {
        if (value.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Native API contract persistentCallbacks must be an object.");

        foreach (var entry in value.EnumerateObject())
        {
            if (!NativeIdentifierRegex().IsMatch(entry.Name) || entry.Value.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Persistent callback entries require exact C function identifiers and an object.");

            var properties = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in entry.Value.EnumerateObject())
            {
                if (!properties.Add(property.Name))
                    throw new InvalidDataException($"Duplicate persistent callback property '{property.Name}'.");

                if (property.Name is not ("callback" or "userdata" or "callbackUserdata" or "unregister" or "unregisterSuccessCode" or "lifetime" or "thread" or "callbackNull" or "registerFailure" or "unregisterFailure" or "quiescence"))
                    throw new InvalidDataException($"Unknown persistent callback property '{property.Name}'.");
            }

            var definition = entry.Value;
            if (!TryReadInt(definition, "callback", out var callback) || callback < 0 ||
                !TryReadInt(definition, "userdata", out var userdata) || userdata < 0 ||
                !TryReadInt(definition, "callbackUserdata", out var callbackUserdata) || callbackUserdata < 0 ||
                callback == userdata)
                throw new InvalidDataException($"Persistent callback '{entry.Name}' requires distinct nonnegative callback and userdata indices and a nonnegative callbackUserdata index.");

            if (!definition.TryGetProperty("unregister", out var unregisterProperty) || unregisterProperty.ValueKind != JsonValueKind.String ||
                unregisterProperty.GetString() is not { } unregister || !NativeIdentifierRegex().IsMatch(unregister) ||
                !TryReadInt(definition, "unregisterSuccessCode", out var successCode))
                throw new InvalidDataException($"Persistent callback '{entry.Name}' requires an exact unregister identifier and an explicit integer success code.");

            if (!HasInputBufferPolicy(definition, "lifetime", "registration") ||
                !HasInputBufferPolicy(definition, "thread", "registration") ||
                !HasInputBufferPolicy(definition, "callbackNull", "forbidden") ||
                !HasInputBufferPolicy(definition, "registerFailure", "notRetained") ||
                !HasInputBufferPolicy(definition, "unregisterFailure", "retained") ||
                !HasInputBufferPolicy(definition, "quiescence", "onSuccess"))
                throw new InvalidDataException($"Persistent callback '{entry.Name}' requires registration lifetime/thread, non-null callback, no retention on registration failure, retention on unregister failure and quiescence on success.");

            if (!callbacks.TryAdd(entry.Name, new NativePersistentCallback(callback, userdata, callbackUserdata, unregister, successCode)))
                throw new InvalidDataException($"Duplicate persistent callback function '{entry.Name}'.");
        }
    }

    /// <summary>
    /// Checks the shared callback signature and distinct native token
    /// identity before ABI lowering. Runtime guarantees remain contractual.
    /// </summary>
    private static void ValidatePersistentCallback(BindingModel model, string name, NativePersistentCallback contract)
    {
        var registration = ValidateCallbackSignature(model, name, contract.Callback, contract.Userdata, contract.CallbackUserdata);
        if (registration.Parameters.Count != 2)
            throw new InvalidDataException($"Persistent callback '{name}' requires exactly callback and userdata parameters.");

        if (GetObjectPointee(registration.ReturnType, model) is not NamedType token ||
            (model.Find<StructDeclaration>(token.Name) is null && model.Find<UnionDeclaration>(token.Name) is null))
            throw new InvalidDataException($"Persistent callback '{name}' must return a mutable typed registration token pointer.");

        if (model.Find<FunctionDeclaration>(contract.Unregister) is not { } unregister ||
            !unregister.HasPrototype || unregister.IsVariadic || unregister.CallingConvention != CallingConvention.C)
            throw new InvalidDataException($"Persistent callback unregister '{contract.Unregister}' requires an available nonvariadic C prototype.");

        if (unregister.Parameters.Count != 1 || GetObjectPointee(unregister.Parameters[0].Type, model) != token)
            throw new InvalidDataException($"Persistent callback unregister '{contract.Unregister}' must accept exactly the registration token type.");

        if (ResolveAlias(unregister.ReturnType, model) is not PrimitiveType { Kind: PrimitiveKind.Int })
            throw new InvalidDataException($"Persistent callback unregister '{contract.Unregister}' must return a native int status.");
    }
}
