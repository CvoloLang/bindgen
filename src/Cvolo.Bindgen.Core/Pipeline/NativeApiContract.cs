using System.Text.Json;
using System.Text.RegularExpressions;
using System.Globalization;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Metadata;
using Cvolo.Bindgen.Core.Models.Types;

namespace Cvolo.Bindgen.Core.Pipeline;

/// <summary>
/// Reads explicit native API selection, ownership and buffer declarations.
/// Unknown properties and unsupported semantics are rejected rather than ignored.
/// </summary>
internal sealed partial record NativeApiContract(int Version, string Symbols, IReadOnlyDictionary<string, string> OwnedReturns, IReadOnlyDictionary<string, NativeOwnedOutput> OwnedOutputs, IReadOnlyDictionary<string, NativeResourceParent> ResourceParents, IReadOnlyDictionary<string, NativeBorrowedReturn> BorrowedReturns, IReadOnlyDictionary<string, NativeInputBuffer> InputBuffers, IReadOnlyDictionary<string, NativeOutputBuffer> OutputBuffers, IReadOnlyDictionary<string, NativeCallCallback> Callbacks, IReadOnlyDictionary<string, NativePersistentCallback> PersistentCallbacks)
{
    public static async Task<NativeApiContract> ReadAsync(string path, CancellationToken cancellationToken)
    {
        using var stream = File.OpenRead(path);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Native API contract must be a JSON object.");

        var properties = new HashSet<string>(StringComparer.Ordinal);
        var version = 0;
        var symbols = new List<string>();
        var ownedReturns = new Dictionary<string, string>(StringComparer.Ordinal);
        var ownedOutputs = new Dictionary<string, NativeOwnedOutput>(StringComparer.Ordinal);
        var resourceParents = new Dictionary<string, NativeResourceParent>(StringComparer.Ordinal);
        var borrowedReturns = new Dictionary<string, NativeBorrowedReturn>(StringComparer.Ordinal);
        var inputBuffers = new Dictionary<string, NativeInputBuffer>(StringComparer.Ordinal);
        var outputBuffers = new Dictionary<string, NativeOutputBuffer>(StringComparer.Ordinal);
        var callbacks = new Dictionary<string, NativeCallCallback>(StringComparer.Ordinal);
        var persistentCallbacks = new Dictionary<string, NativePersistentCallback>(StringComparer.Ordinal);
        foreach (var property in root.EnumerateObject())
        {
            if (!properties.Add(property.Name))
                throw new InvalidDataException($"Duplicate native API contract property '{property.Name}'.");

            switch (property.Name)
            {
                case "version":
                    if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt32(out version) || version is not (1 or 2 or 3 or 4 or 5 or 6 or 7 or 8 or 9))
                        throw new InvalidDataException("Unsupported native API contract version; expected 1, 2, 3, 4, 5, 6, 7, 8 or 9.");

                    break;

                case "symbols":
                    if (property.Value.ValueKind != JsonValueKind.Array)
                        throw new InvalidDataException("Native API contract symbols must be an array.");

                    foreach (var item in property.Value.EnumerateArray())
                    {
                        if (item.ValueKind != JsonValueKind.String || item.GetString() is not { } name || !NativeIdentifierRegex().IsMatch(name))
                            throw new InvalidDataException("Native API contract symbols must be exact C identifiers.");

                        symbols.Add(name);
                    }

                    break;

                case "ownedReturns":
                    if (property.Value.ValueKind != JsonValueKind.Object)
                        throw new InvalidDataException("Native API contract ownedReturns must be an object.");

                    foreach (var item in property.Value.EnumerateObject())
                    {
                        if (!NativeIdentifierRegex().IsMatch(item.Name) || item.Value.ValueKind != JsonValueKind.String ||
                            item.Value.GetString() is not { } release || !NativeIdentifierRegex().IsMatch(release))
                            throw new InvalidDataException("Owned return entries must use exact C function identifiers.");

                        if (!ownedReturns.TryAdd(item.Name, release))
                            throw new InvalidDataException($"Duplicate owned return function '{item.Name}'.");
                    }

                    break;

                case "ownedOutputs":
                    ReadOwnedOutputs(property.Value, ownedOutputs);
                    break;

                case "resourceParents":
                    ReadResourceParents(property.Value, resourceParents);
                    break;

                case "borrowedReturns":
                    ReadBorrowedReturns(property.Value, borrowedReturns);
                    break;

                case "inputBuffers":
                    ReadInputBuffers(property.Value, inputBuffers);
                    break;

                case "outputBuffers":
                    ReadOutputBuffers(property.Value, outputBuffers);
                    break;

                case "callbacks":
                    ReadCallbacks(property.Value, callbacks);
                    break;

                case "persistentCallbacks":
                    ReadPersistentCallbacks(property.Value, persistentCallbacks);
                    break;

                default:
                    throw new InvalidDataException($"Unknown native API contract property '{property.Name}'.");
            }
        }

        if (version == 0)
            throw new InvalidDataException("Native API contract requires version 1, 2, 3, 4, 5, 6, 7, 8 or 9.");

        if (symbols.Count == 0)
            throw new InvalidDataException("Native API contract requires at least one symbol.");

        if (version == 1 && properties.Contains("ownedReturns"))
            throw new InvalidDataException("Native API contract ownedReturns requires version 2.");

        if (version == 2 && ownedReturns.Count == 0)
            throw new InvalidDataException("Native API contract version 2 requires at least one owned return.");

        if (version < 3 && properties.Contains("ownedOutputs"))
            throw new InvalidDataException("Native API contract ownedOutputs requires version 3.");

        if (version == 3 && ownedOutputs.Count == 0)
            throw new InvalidDataException("Native API contract version 3 requires at least one owned output.");

        if (version < 4 && properties.Contains("resourceParents"))
            throw new InvalidDataException("Native API contract resourceParents requires version 4.");

        if (version == 4 && resourceParents.Count == 0)
            throw new InvalidDataException("Native API contract version 4 requires at least one resource parent.");

        if (version < 5 && properties.Contains("borrowedReturns"))
            throw new InvalidDataException("Native API contract borrowedReturns requires version 5.");

        if (version == 5 && borrowedReturns.Count == 0)
            throw new InvalidDataException("Native API contract version 5 requires at least one borrowed return.");

        if (version < 6 && properties.Contains("inputBuffers"))
            throw new InvalidDataException("Native API contract inputBuffers requires version 6.");

        if (version == 6 && inputBuffers.Count == 0)
            throw new InvalidDataException("Native API contract version 6 requires at least one input buffer.");

        if (version < 7 && properties.Contains("outputBuffers"))
            throw new InvalidDataException("Native API contract outputBuffers requires version 7.");

        if (version == 7 && outputBuffers.Count == 0)
            throw new InvalidDataException("Native API contract version 7 requires at least one output buffer.");

        if (version < 8 && properties.Contains("callbacks"))
            throw new InvalidDataException("Native API contract callbacks requires version 8.");

        if (version == 8 && callbacks.Count == 0)
            throw new InvalidDataException("Native API contract version 8 requires at least one callback.");

        if (version < 9 && properties.Contains("persistentCallbacks"))
            throw new InvalidDataException("Native API contract persistentCallbacks requires version 9.");

        if (version == 9 && persistentCallbacks.Count == 0)
            throw new InvalidDataException("Native API contract version 9 requires at least one persistent callback.");

        var selected = symbols.ToHashSet(StringComparer.Ordinal);
        var persistentFunctions = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, callback) in persistentCallbacks)
        {
            if (name == callback.Unregister || !selected.Contains(name) || !selected.Contains(callback.Unregister))
                throw new InvalidDataException($"Persistent callback '{name}' and its distinct unregister function '{callback.Unregister}' must both be selected.");

            foreach (var function in new[] { name, callback.Unregister })
            {
                if (!persistentFunctions.Add(function) || callbacks.ContainsKey(function) ||
                    inputBuffers.ContainsKey(function) || outputBuffers.ContainsKey(function) ||
                    ownedReturns.ContainsKey(function) || ownedOutputs.ContainsKey(function) ||
                    ownedReturns.ContainsValue(function) || ownedOutputs.Values.Any(output => output.Release == function) ||
                    borrowedReturns.ContainsKey(function))
                    throw new InvalidDataException($"Persistent callback function '{function}' cannot participate in another callback, buffer or ownership contract.");
            }
        }

        foreach (var (name, callback) in callbacks)
        {
            if (!selected.Contains(name))
                throw new InvalidDataException($"Callback function '{name}' must be selected.");

            if (inputBuffers.TryGetValue(name, out var input) &&
                (callback.UsesParameter(input.Pointer) || callback.UsesParameter(input.Length)))
                throw new InvalidDataException($"Callback '{name}' must not share input buffer parameters.");

            if (outputBuffers.TryGetValue(name, out var output) &&
                (output.UsesParameter(callback.Callback) || output.UsesParameter(callback.Userdata)))
                throw new InvalidDataException($"Callback '{name}' must not share output buffer parameters.");

            if (ownedOutputs.TryGetValue(name, out var owned) && callback.UsesParameter(owned.Parameter))
                throw new InvalidDataException($"Callback '{name}' must not share an owned output slot.");
        }

        foreach (var (name, buffer) in outputBuffers)
        {
            if (!selected.Contains(name))
                throw new InvalidDataException($"Output buffer function '{name}' must be selected.");

            if (inputBuffers.TryGetValue(name, out var input) &&
                (buffer.UsesParameter(input.Pointer) || buffer.UsesParameter(input.Length)))
                throw new InvalidDataException($"Input and output buffer contracts for '{name}' must not share parameters.");

            if (ownedOutputs.TryGetValue(name, out var output) && buffer.UsesParameter(output.Parameter))
                throw new InvalidDataException($"Output buffer '{name}' must not share an owned output slot.");
        }

        foreach (var name in inputBuffers.Keys)
        {
            if (!selected.Contains(name))
                throw new InvalidDataException($"Input buffer function '{name}' must be selected.");
        }

        foreach (var (acquire, release) in ownedReturns)
        {
            if (acquire == release || !selected.Contains(acquire) || !selected.Contains(release))
                throw new InvalidDataException($"Owned return '{acquire}' and its distinct release '{release}' must both be selected.");
        }

        foreach (var (acquire, output) in ownedOutputs)
        {
            if (acquire == output.Release || !selected.Contains(acquire) || !selected.Contains(output.Release))
                throw new InvalidDataException($"Owned output '{acquire}' and its distinct release '{output.Release}' must both be selected.");

            if (ownedReturns.ContainsKey(acquire))
                throw new InvalidDataException($"Function '{acquire}' cannot declare both an owned return and an owned output.");
        }

        CheckResourceParentGraph(resourceParents, ownedReturns, ownedOutputs);
        CheckBorrowedReturns(borrowedReturns, ownedReturns, ownedOutputs, selected);
        return new NativeApiContract(version, string.Join(";", symbols.Distinct(StringComparer.Ordinal)), ownedReturns, ownedOutputs, resourceParents, borrowedReturns, inputBuffers, outputBuffers, callbacks, persistentCallbacks);
    }

    /// <summary>
    /// Validates explicit ownership and buffer declarations after partial ABI filtering.
    /// Signature checks cannot establish the library's runtime ownership,
    /// nullability or release behavior.
    /// </summary>
    public void Validate(BindingModel model)
    {
        foreach (var (acquire, release) in OwnedReturns)
        {
            var factory = model.Find<FunctionDeclaration>(acquire);
            var destructor = model.Find<FunctionDeclaration>(release);
            if (factory is null || destructor is null)
                throw new InvalidDataException($"Owned return '{acquire}' and release '{release}' must be available native functions.");

            if (!factory.HasPrototype || factory.IsVariadic || factory.CallingConvention != CallingConvention.C ||
                !destructor.HasPrototype || destructor.IsVariadic || destructor.CallingConvention != CallingConvention.C)
                throw new InvalidDataException($"Owned return '{acquire}' and release '{release}' require nonvariadic C prototypes.");

            var returned = GetObjectPointee(factory.ReturnType, model);
            if (returned is null)
                throw new InvalidDataException($"Owned return '{acquire}' must return a mutable object pointer.");

            if (destructor.Parameters.Count != 1 || ResolveAlias(destructor.ReturnType, model) is not PrimitiveType { Kind: PrimitiveKind.Void } ||
                GetObjectPointee(destructor.Parameters[0].Type, model) != returned)
                throw new InvalidDataException($"Release '{release}' must return void and accept exactly the owned pointer type of '{acquire}'.");
        }

        foreach (var (acquire, output) in OwnedOutputs)
        {
            ValidateOwnedOutput(model, acquire, output);
        }

        foreach (var (child, parent) in ResourceParents)
        {
            ValidateResourceParent(model, child, parent);
        }

        foreach (var (borrow, definition) in BorrowedReturns)
        {
            ValidateBorrowedReturn(model, borrow, definition);
        }

        foreach (var (name, buffer) in InputBuffers)
        {
            ValidateInputBuffer(model, name, buffer);
        }

        foreach (var (name, buffer) in OutputBuffers)
        {
            ValidateOutputBuffer(model, name, buffer);
        }

        foreach (var (name, callback) in Callbacks)
        {
            ValidateCallbackSignature(model, name, callback.Callback, callback.Userdata, callback.CallbackUserdata);
        }

        foreach (var (name, callback) in PersistentCallbacks)
        {
            ValidatePersistentCallback(model, name, callback);
        }

        model.Metadata["selection.contract.version"] = Version.ToString(CultureInfo.InvariantCulture);
        foreach (var (acquire, release) in OwnedReturns.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            model.Metadata["ownership.return." + acquire] = release;
        }

        foreach (var (acquire, output) in OwnedOutputs.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var prefix = "ownership.output." + acquire + ".";
            model.Metadata[prefix + "parameter"] = output.Parameter.ToString(CultureInfo.InvariantCulture);
            model.Metadata[prefix + "successCode"] = output.SuccessCode.ToString(CultureInfo.InvariantCulture);
            model.Metadata[prefix + "release"] = output.Release;
            model.Metadata[prefix + "releaseSuccessCode"] = output.ReleaseSuccessCode.ToString(CultureInfo.InvariantCulture);
            model.Metadata[prefix + "releaseConsumes"] = output.ReleaseConsumes;
        }

        foreach (var (child, parent) in ResourceParents.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var prefix = "ownership.parent." + child + ".";
            model.Metadata[prefix + "acquire"] = parent.Acquire;
            model.Metadata[prefix + "parameter"] = parent.Parameter.ToString(CultureInfo.InvariantCulture);
        }

        foreach (var (name, buffer) in InputBuffers.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var prefix = "buffer.input." + name + ".";
            model.Metadata[prefix + "pointer"] = buffer.Pointer.ToString(CultureInfo.InvariantCulture);
            model.Metadata[prefix + "length"] = buffer.Length.ToString(CultureInfo.InvariantCulture);
            model.Metadata[prefix + "unit"] = "bytes";
            model.Metadata[prefix + "lifetime"] = "call";
            model.Metadata[prefix + "empty"] = "null";
        }

        foreach (var (name, buffer) in OutputBuffers.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var prefix = "buffer.output." + name + ".";
            model.Metadata[prefix + "pointer"] = buffer.Pointer.ToString(CultureInfo.InvariantCulture);
            model.Metadata[prefix + "capacity"] = buffer.Capacity.ToString(CultureInfo.InvariantCulture);
            model.Metadata[prefix + "written"] = buffer.Written.ToString(CultureInfo.InvariantCulture);
            model.Metadata[prefix + "successCode"] = buffer.SuccessCode.ToString(CultureInfo.InvariantCulture);
            model.Metadata[prefix + "unit"] = "bytes";
            model.Metadata[prefix + "lifetime"] = "call";
            model.Metadata[prefix + "empty"] = "null";
            model.Metadata[prefix + "writtenOn"] = "success";
        }

        foreach (var (name, callback) in Callbacks.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var prefix = "callback.call." + name + ".";
            model.Metadata[prefix + "callback"] = callback.Callback.ToString(CultureInfo.InvariantCulture);
            model.Metadata[prefix + "userdata"] = callback.Userdata.ToString(CultureInfo.InvariantCulture);
            model.Metadata[prefix + "callbackUserdata"] = callback.CallbackUserdata.ToString(CultureInfo.InvariantCulture);
            model.Metadata[prefix + "lifetime"] = "call";
            model.Metadata[prefix + "thread"] = "caller";
            model.Metadata[prefix + "callbackNull"] = "forbidden";
        }

        foreach (var (name, callback) in PersistentCallbacks.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var prefix = "callback.persistent." + name + ".";
            model.Metadata[prefix + "callback"] = callback.Callback.ToString(CultureInfo.InvariantCulture);
            model.Metadata[prefix + "userdata"] = callback.Userdata.ToString(CultureInfo.InvariantCulture);
            model.Metadata[prefix + "callbackUserdata"] = callback.CallbackUserdata.ToString(CultureInfo.InvariantCulture);
            model.Metadata[prefix + "unregister"] = callback.Unregister;
            model.Metadata[prefix + "unregisterSuccessCode"] = callback.UnregisterSuccessCode.ToString(CultureInfo.InvariantCulture);
            model.Metadata[prefix + "lifetime"] = "registration";
            model.Metadata[prefix + "thread"] = "registration";
            model.Metadata[prefix + "callbackNull"] = "forbidden";
            model.Metadata[prefix + "registerFailure"] = "notRetained";
            model.Metadata[prefix + "unregisterFailure"] = "retained";
            model.Metadata[prefix + "quiescence"] = "onSuccess";
        }

        foreach (var (borrow, definition) in BorrowedReturns.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var prefix = "ownership.borrow." + borrow + ".";
            model.Metadata[prefix + "owner"] = definition.Owner;
            model.Metadata[prefix + "parameter"] = definition.Parameter.ToString(CultureInfo.InvariantCulture);
            foreach (var (invalidate, parameter) in definition.InvalidatedBy.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                model.Metadata[prefix + "invalidatedBy." + invalidate] = parameter.ToString(CultureInfo.InvariantCulture);
            }
        }
    }

    /// <summary>
    /// Compares native pointee identities before Cvolo type lowering can
    /// erase distinct opaque record names to the same void pointer.
    /// </summary>
    private static BindingType? GetObjectPointee(BindingType type, BindingModel model)
    {
        if (ResolveAlias(type, model) is not PointerType { IsConst: false } pointer)
            return null;

        var pointee = ResolveAlias(pointer.ElementType, model);
        if (pointee is PrimitiveType)
            return pointee;

        if (pointee is NamedType named &&
            (model.Find<StructDeclaration>(named.Name) is not null || model.Find<UnionDeclaration>(named.Name) is not null ||
             model.Find<EnumDeclaration>(named.Name) is not null))
            return pointee;

        return null;
    }

    /// <summary>
    /// Resolves typedef chains while retaining tag identity and rejecting cycles.
    /// A same-name tag typedef is represented by the existing tag.
    /// </summary>
    private static BindingType? ResolveAlias(BindingType type, BindingModel model)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        while (type is NamedType named)
        {
            if (model.Find<StructDeclaration>(named.Name) is not null || model.Find<UnionDeclaration>(named.Name) is not null ||
                model.Find<EnumDeclaration>(named.Name) is not null)
                return type;

            if (!visited.Add(named.Name))
                return null;

            if (model.Find<AliasDeclaration>(named.Name) is not { } alias)
                return null;

            type = alias.TargetType;
        }

        return type;
    }

    [GeneratedRegex(@"\A[A-Za-z_][A-Za-z0-9_]*\z")]
    private static partial Regex NativeIdentifierRegex();
}
