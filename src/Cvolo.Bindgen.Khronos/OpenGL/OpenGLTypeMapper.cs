using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Types;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Mapping;

namespace Cvolo.Bindgen.Khronos.OpenGL;

internal sealed class OpenGLTypeMapper : ITypeMapper
{
    private static readonly IReadOnlyDictionary<string, CvoloType> Direct = new Dictionary<string, CvoloType>(StringComparer.Ordinal)
    {
        ["GLvoid"] = new("void"),
        ["GLboolean"] = new("byte"),
        ["GLbyte"] = new("sbyte"),
        ["GLubyte"] = new("byte"),
        ["GLchar"] = new("char"),
        ["GLcharARB"] = new("char"),
        ["GLshort"] = new("short"),
        ["GLushort"] = new("ushort"),
        ["GLhalf"] = new("ushort"),
        ["GLhalfARB"] = new("ushort"),
        ["GLint"] = new("int"),
        ["GLsizei"] = new("int"),
        ["GLfixed"] = new("int"),
        ["GLclampx"] = new("int"),
        ["GLuint"] = new("uint"),
        ["GLenum"] = new("uint"),
        ["GLbitfield"] = new("uint"),
        ["GLint64"] = new("long"),
        ["GLint64EXT"] = new("long"),
        ["GLuint64"] = new("ulong"),
        ["GLuint64EXT"] = new("ulong"),
        ["GLfloat"] = new("float"),
        ["GLclampf"] = new("float"),
        ["GLdouble"] = new("double"),
        ["GLclampd"] = new("double"),
        ["GLintptr"] = new("nint"),
        ["GLintptrARB"] = new("nint"),
        ["GLsizeiptr"] = new("nint"),
        ["GLsizeiptrARB"] = new("nint"),
        ["GLsync"] = new("void*", RequiresUnsafe: true, IsPointerLike: true),
        ["GLDEBUGPROC"] = new("DebugProc"),
        ["GLDEBUGPROCARB"] = new("DebugProcARB"),
        ["GLDEBUGPROCKHR"] = new("DebugProcKHR")
    };

    public CvoloType Map(BindingType type, BindingModel model, TypeUsage usage, DiagnosticBag diagnostics)
    {
        switch (type)
        {
            case PrimitiveType primitive:
                return primitive.Kind switch
                {
                    PrimitiveKind.Void => new CvoloType("void"),
                    PrimitiveKind.Bool => new CvoloType("bool"),
                    PrimitiveKind.SByte => new CvoloType("sbyte"),
                    PrimitiveKind.Byte => new CvoloType("byte"),
                    PrimitiveKind.Short => new CvoloType("short"),
                    PrimitiveKind.UShort => new CvoloType("ushort"),
                    PrimitiveKind.Int => new CvoloType("int"),
                    PrimitiveKind.UInt => new CvoloType("uint"),
                    PrimitiveKind.Long or PrimitiveKind.LongLong => new CvoloType("long"),
                    PrimitiveKind.ULong or PrimitiveKind.ULongLong => new CvoloType("ulong"),
                    PrimitiveKind.Float => new CvoloType("float"),
                    PrimitiveKind.Double => new CvoloType("double"),
                    PrimitiveKind.Char => new CvoloType("char"),
                    _ => throw new ArgumentOutOfRangeException()
                };

            case NamedType { Name: "GLhandleARB" }:
                // The registry's glext.h defines a pointer on Apple and
                // unsigned int elsewhere. This is not a fixed-width GLenum.
                if (model.Metadata.TryGetValue("abi.glhandle_arb", out var handleType))
                {
                    if (handleType == "pointer")
                        return new CvoloType("void*", RequiresUnsafe: true, IsPointerLike: true);

                    if (handleType == "uint")
                        return new CvoloType("uint");
                }

                diagnostics.Error(DiagnosticIds.UnsupportedType, "GLhandleARB requires a known OpenGL target ABI.");
                return new CvoloType("void*", RequiresUnsafe: true, IsPointerLike: true);

            case NamedType named when Direct.TryGetValue(named.Name, out var mapped):
                return mapped;

            case PointerType pointer:
            {
                var element = Map(pointer.ElementType, model, TypeUsage.Field, diagnostics);
                // Nested native pointers occupy pointer-sized address slots.
                // Match the C frontend rather than emitting unsupported T**.
                if (pointer.ElementType is PointerType or FunctionPointerType || element.IsPointerLike)
                    return new CvoloType("nint*", RequiresUnsafe: true, IsPointerLike: true);

                return new CvoloType(element.Text + "*", RequiresUnsafe: true, IsPointerLike: true);
            }

            case ArrayType array:
            {
                var element = Map(array.ElementType, model, TypeUsage.Field, diagnostics);
                return array.Length is null
                    ? new CvoloType(element.Text + "*", true, true)
                    : new CvoloType($"{element.Text}[{array.Length.Value}]", element.RequiresUnsafe, element.IsPointerLike);
            }

            case FunctionPointerType functionPointer:
            {
                var ret = Map(functionPointer.ReturnType, model, TypeUsage.Return, diagnostics);
                var args = functionPointer.Parameters.Select(x => Map(x.Type, model, TypeUsage.Parameter, diagnostics).Text);
                return new CvoloType($"fn*({string.Join(", ", args)}) -> {ret.Text}", true, true);
            }

            case NamedType named:
                diagnostics.Error(DiagnosticIds.UnsupportedType, $"Unsupported OpenGL registry type '{named.Name}'.");
                return new CvoloType("void*", true, true);

            default:
                diagnostics.Error(DiagnosticIds.UnsupportedType, $"Unsupported OpenGL binding type '{type.GetType().Name}'.");
                return new CvoloType("void*", true, true);
        }
    }
}
