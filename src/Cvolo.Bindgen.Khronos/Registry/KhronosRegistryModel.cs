namespace Cvolo.Bindgen.Khronos.Registry;

internal sealed record RegistryParameter(string Name, string NativeType, int PointerDepth, bool IsConst);
internal sealed record RegistryCommand(string Name, string ReturnNativeType, int ReturnPointerDepth, IReadOnlyList<RegistryParameter> Parameters);
internal sealed record RegistryEnum(string Name, string? Value, string? Alias, string? BitPos, string? Type);

internal sealed record KhronosRegistryModel(
    IReadOnlyDictionary<string, RegistryCommand> Commands,
    IReadOnlyDictionary<string, RegistryEnum> Enums);

internal sealed record RegistrySelection(
    IReadOnlyList<RegistryCommand> Commands,
    IReadOnlyList<RegistryEnum> Enums,
    Version Version,
    string Profile);
