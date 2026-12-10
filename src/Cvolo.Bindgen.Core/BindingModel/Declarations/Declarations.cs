using Cvolo.Bindgen.Core.Models.Metadata;
using Cvolo.Bindgen.Core.Models.Types;

namespace Cvolo.Bindgen.Core.Models.Declarations;

public sealed record Parameter(string Name, BindingType Type);
/// <summary>
/// A native field in declaration order. An unnamed C bitfield has an empty
/// Name; BitWidth is its evaluated width in bits, including zero for a
/// zero-width alignment barrier. A missing width is not evidence of zero.
/// </summary>
public sealed record Field(string Name, BindingType Type, int? BitWidth = null)
{
    /// <summary>
    /// Preserves bitfield identity even if Clang's width cannot be resolved.
    /// Bitfields are diagnostic native facts, not emitted Cvolo fields.
    /// </summary>
    public bool IsBitField { get; init; } = BitWidth is not null;

    /// <summary>
    /// Indicates a C anonymous aggregate member whose synthetic name provides
    /// access to the original nested storage without flattening its fields.
    /// </summary>
    public bool IsAnonymous { get; init; }

    /// <summary>
    /// Indicates native field-specific packing or alignment attributes.
    /// The source preview may represent their measured effect on storage
    /// without introducing a field-level Layout directive.
    /// </summary>
    public bool HasLayoutAttributes { get; init; }
}
public sealed record EnumValue(string Name, string? Value);

/// <summary>
/// Native field storage facts measured by the source compiler, in bytes.
/// </summary>
public sealed record NativeFieldLayout(string Name, long Offset, long Size, long? NaturalAlignment = null);

/// <summary>
/// Native record storage facts for the input compilation target.
/// This is not proof of matching Cvolo storage or native call transport.
/// </summary>
public sealed record NativeRecordLayout(long Size, long Alignment, IReadOnlyList<NativeFieldLayout> Fields);

/// <summary>
/// Physical field position in Clang's record layout, in bits from the
/// record start. A null BitWidth denotes an ordinary non-bitfield member.
/// Index is implicit in the ordered field list, including unnamed fields.
/// </summary>
public sealed record NativeBitFieldLayout(string Name, long BitOffset, int? BitWidth);

/// <summary>
/// Measured size and alignment in bytes, with physical field positions in bits.
/// Does not describe bit numbering within bytes, storage units or accessors.
/// </summary>
public sealed record NativeBitRecordLayout(long Size, long Alignment, IReadOnlyList<NativeBitFieldLayout> Fields);

/// <summary>
/// Measured C flexible array storage in bytes. HeaderSize is sizeof the
/// complete record, not the offset of its flexible member. ElementAlignment
/// is the natural alignment of the element type, not its packed placement.
/// These facts describe neither allocation extent nor an element count.
/// </summary>
public sealed record NativeFlexibleArrayLayout(long HeaderSize, long Alignment, string MemberName, long Offset, long ElementSize, long ElementAlignment);

/// <summary>
/// An INC 11.9 directive selected against native measurements.
/// It remains a source preview until a supporting Cvolo SDK verifies it.
/// </summary>
public sealed record NativeLayoutDirective(long? Pack = null, long? Align = null, long? Size = null)
{
    /// <summary>
    /// Selects explicit field offsets from the record's measured NativeLayout.
    /// Only ordinary structs may use this representation.
    /// </summary>
    public bool IsExplicit { get; init; }
}

public sealed record FunctionDeclaration(
    string Name,
    BindingType ReturnType,
    IReadOnlyList<Parameter> Parameters,
    CallingConvention CallingConvention = CallingConvention.C,
    bool IsVariadic = false) : BindingDeclaration(Name)
{
    /// <summary>
    /// False for a C declaration with an unspecified parameter list.
    /// An empty parameter collection alone does not establish zero arity.
    /// </summary>
    public bool HasPrototype { get; init; } = true;
}

public sealed record StructDeclaration(
    string Name,
    IReadOnlyList<Field> Fields,
    bool IsOpaque = false,
    bool IsPacked = false,
    int? ExplicitAlignment = null) : BindingDeclaration(Name)
{
    public NativeRecordLayout? NativeLayout { get; init; }

    public NativeBitRecordLayout? NativeBitLayout { get; init; }

    public NativeFlexibleArrayLayout? NativeFlexibleLayout { get; init; }

    /// <summary>
    /// Clang reports a maximum field alignment attribute without its numeric cap.
    /// </summary>
    public bool HasPragmaPacking { get; init; }

    public NativeLayoutDirective? PreviewLayout { get; init; }
}

public sealed record UnionDeclaration(
    string Name,
    IReadOnlyList<Field> Fields,
    bool IsOpaque = false,
    bool IsPacked = false,
    int? ExplicitAlignment = null) : BindingDeclaration(Name)
{
    public NativeRecordLayout? NativeLayout { get; init; }

    public NativeBitRecordLayout? NativeBitLayout { get; init; }

    /// <summary>
    /// Clang reports a maximum field alignment attribute without its numeric cap.
    /// </summary>
    public bool HasPragmaPacking { get; init; }

    public NativeLayoutDirective? PreviewLayout { get; init; }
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

    /// <summary>
    /// False for a C function pointer with an unspecified parameter list.
    /// </summary>
    public bool HasPrototype { get; init; } = true;
}

/// <summary>
/// A native externally linked object with supported storage, imported by symbol rather
/// than copied into a generated constant. Read-only describes the C
/// declaration's top-level const qualifier.
/// </summary>
public sealed record GlobalDeclaration(string Name, BindingType Type, bool IsReadOnly) : BindingDeclaration(Name)
{
    /// <summary>
    /// Original Clang type spelling, including typedef names and qualifiers.
    /// Type holds the supported storage type used at the ABI boundary.
    /// </summary>
    public string? NativeTypeSpelling { get; init; }
}

public sealed record ConstantDeclaration(
    string Name,
    string Value,
    BindingType? Type = null) : BindingDeclaration(Name)
{
    /// <summary>
    /// Compiler-evaluated numeric value or a normalized quoted text literal.
    /// Value retains the original native macro spelling for inspection.
    /// Text constants have no primitive native Type: C strings are arrays,
    /// and the quoted result is a convenience Cvolo text representation.
    /// </summary>
    public string? EvaluatedValue { get; init; }
}
