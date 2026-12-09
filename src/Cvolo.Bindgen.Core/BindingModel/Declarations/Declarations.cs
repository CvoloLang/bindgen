using Cvolo.Bindgen.Core.Models.Metadata;
using Cvolo.Bindgen.Core.Models.Types;

namespace Cvolo.Bindgen.Core.Models.Declarations;

public sealed record Parameter(string Name, BindingType Type);
public sealed record Field(string Name, BindingType Type, int? BitWidth = null)
{
    /// <summary>
    /// Indicates a C anonymous aggregate member whose synthetic name provides
    /// access to the original nested storage without flattening its fields.
    /// </summary>
    public bool IsAnonymous { get; init; }
}
public sealed record EnumValue(string Name, string? Value);

/// <summary>
/// Native field storage facts measured by the source compiler, in bytes.
/// </summary>
public sealed record NativeFieldLayout(string Name, long Offset, long Size);

/// <summary>
/// Native record storage facts for the input compilation target.
/// This is not proof of matching Cvolo storage or native call transport.
/// </summary>
public sealed record NativeRecordLayout(long Size, long Alignment, IReadOnlyList<NativeFieldLayout> Fields);

public sealed record FunctionDeclaration(
    string Name,
    BindingType ReturnType,
    IReadOnlyList<Parameter> Parameters,
    CallingConvention CallingConvention = CallingConvention.C,
    bool IsVariadic = false) : BindingDeclaration(Name);

public sealed record StructDeclaration(
    string Name,
    IReadOnlyList<Field> Fields,
    bool IsOpaque = false,
    bool IsPacked = false,
    int? ExplicitAlignment = null) : BindingDeclaration(Name)
{
    public NativeRecordLayout? NativeLayout { get; init; }
}

public sealed record UnionDeclaration(
    string Name,
    IReadOnlyList<Field> Fields,
    bool IsOpaque = false,
    bool IsPacked = false,
    int? ExplicitAlignment = null) : BindingDeclaration(Name)
{
    public NativeRecordLayout? NativeLayout { get; init; }
}

public sealed record EnumDeclaration(
    string Name,
    BindingType StorageType,
    IReadOnlyList<EnumValue> Values) : BindingDeclaration(Name);

public sealed record AliasDeclaration(
    string Name,
    BindingType TargetType) : BindingDeclaration(Name);

public sealed record CallbackDeclaration(
    string Name,
    BindingType ReturnType,
    IReadOnlyList<Parameter> Parameters,
    CallingConvention CallingConvention = CallingConvention.C) : BindingDeclaration(Name)
{
    public bool IsVariadic { get; init; }
}

public sealed record ConstantDeclaration(
    string Name,
    string Value,
    BindingType? Type = null) : BindingDeclaration(Name);
