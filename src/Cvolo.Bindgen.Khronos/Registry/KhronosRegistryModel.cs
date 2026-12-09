namespace Cvolo.Bindgen.Khronos.Registry;

/// <summary>
/// Pointer qualifiers are ordered from the native base type outward.
/// Each entry describes the immediate pointee, not the pointer itself.
/// </summary>
internal sealed record RegistryType(string NativeType, IReadOnlyList<bool> PointerConstness);

internal sealed record RegistryParameter(string Name, RegistryType Type);
internal sealed record RegistryCommand(string Name, RegistryType ReturnType, IReadOnlyList<RegistryParameter> Parameters);
internal sealed record RegistryEnum(string Name, string? Value, string? Alias, string? BitPos, string? Type);

internal sealed record KhronosRegistryModel(
    IReadOnlyDictionary<string, RegistryCommand> Commands,
    IReadOnlyDictionary<string, RegistryEnum> Enums);

internal sealed record RegistrySelection(
    IReadOnlyList<RegistryCommand> Commands,
    IReadOnlyList<RegistryEnum> Enums,
    Version Version,
    string Profile);
