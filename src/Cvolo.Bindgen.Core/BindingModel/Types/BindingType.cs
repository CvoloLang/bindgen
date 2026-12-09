using System.Text.Json.Serialization;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Metadata;

namespace Cvolo.Bindgen.Core.Models.Types;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$kind")]
[JsonDerivedType(typeof(PrimitiveType), "primitive")]
[JsonDerivedType(typeof(NamedType), "named")]
[JsonDerivedType(typeof(PointerType), "pointer")]
[JsonDerivedType(typeof(ArrayType), "array")]
[JsonDerivedType(typeof(FunctionPointerType), "functionPointer")]
public abstract record BindingType;

public enum PrimitiveKind
{
    Void,
    Bool,
    SByte,
    Byte,
    Short,
    UShort,
    Int,
    UInt,
    Long,
    ULong,
    LongLong,
    ULongLong,
    Float,
    Double,

    /// <summary>
    /// Native C plain char, distinct from signed char and unsigned char.
    /// INC 10 / INC 11.1 will map this category to nchar rather than the
    /// Unicode scalar char. Preserve its native identity across aliases.
    /// </summary>
    Char
}

public sealed record PrimitiveType(PrimitiveKind Kind) : BindingType;
public sealed record NamedType(string Name) : BindingType;
/// <summary>
/// Represents a native pointer. IsConst describes the immediate pointee,
/// not the pointer object's own top-level const qualification.
/// </summary>
public sealed record PointerType(BindingType ElementType, bool IsConst = false) : BindingType;
public sealed record ArrayType(BindingType ElementType, long? Length) : BindingType;
public sealed record FunctionPointerType(
    BindingType ReturnType,
    IReadOnlyList<Parameter> Parameters,
    CallingConvention CallingConvention) : BindingType
{
    public bool IsVariadic { get; init; }

    /// <summary>
    /// Distinguishes C's unspecified parameter list from a void prototype.
    /// </summary>
    public bool HasPrototype { get; init; } = true;
}
