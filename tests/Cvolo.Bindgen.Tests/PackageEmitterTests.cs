using Cvolo.Bindgen.Clang;
using Cvolo.Bindgen.Clang.Profiles;
using Cvolo.Bindgen.Core.Profiles;
using Cvolo.Bindgen.Core.Sources;
using Cvolo.Bindgen.Core.Pipeline;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Metadata;
using Cvolo.Bindgen.Core.Models.Types;
using Cvolo.Bindgen.Core.Naming;
using Cvolo.Bindgen.Core.Output;
using Cvolo.Bindgen.Core.Diagnostics;
using Xunit;

namespace Cvolo.Bindgen.Tests;

public sealed class PackageEmitterTests
{
    [Fact]
    public void EmitsNativeDeclarationsAndPublicWrappers()
    {
        var model = new BindingModel("simple.h", "clang");
        model.Add(new FunctionDeclaration("simple_add", new PrimitiveType(PrimitiveKind.Int),
            [new Parameter("some_value", new PrimitiveType(PrimitiveKind.Int)),
             new Parameter("b", new PrimitiveType(PrimitiveKind.Int))])
            { Location = new SourceLocation(Path.Combine(Path.GetTempPath(), "bindgen-smoke", "simple.h"), 6, 1) });
        model.Add(new StructDeclaration("SimplePoint",
            [new Field("x", new PrimitiveType(PrimitiveKind.Float)),
             new Field("some_value", new PrimitiveType(PrimitiveKind.Float))]));
        model.Add(new ConstantDeclaration("SIMPLE_VERSION", "42", new PrimitiveType(PrimitiveKind.Int)));
        model.Add(new ConstantDeclaration("GLFW_ALPHA_BITS", "0x00021004")
            { Documentation = new Documentation("Framebuffer bit depth hint.", "Desired alpha channel bits.") });
        model.Add(new ConstantDeclaration("GLFW_KEY_MENU", "348"));
        model.Add(new ConstantDeclaration("GLFW_KEY_LAST", "GLFW_KEY_MENU"));
        model.Add(new ConstantDeclaration("GLFW_HAT_UP", "1"));
        model.Add(new ConstantDeclaration("GLFW_HAT_RIGHT", "2"));
        model.Add(new ConstantDeclaration("GLFW_HAT_RIGHT_UP", "(GLFW_HAT_RIGHT | GLFW_HAT_UP)"));
        // Regression for CVLX: trailing hexadecimal F is a digit, never a float suffix.
        model.Add(new ConstantDeclaration("GLFW_POSITION_Y", "0x0002000F"));
        model.Add(new ConstantDeclaration("GLFW_REFRESH_RATE", "0x0002100F"));
        model.Add(new ConstantDeclaration("GLFW_POSITION_Y_ALIAS", "GLFW_POSITION_Y"));
        model.Add(new ConstantDeclaration("FLOAT_SAMPLE", "3.5f"));
        model.Add(new ConstantDeclaration("DOUBLE_SAMPLE", "3.5"));
        model.Add(new FunctionDeclaration("simple_visit", new PrimitiveType(PrimitiveKind.Void),
            [new Parameter("point", new PointerType(new NamedType("SimplePoint")))]));
        model.Add(new StructDeclaration("PublicPointerData", [new Field("values", new PointerType(new PrimitiveType(PrimitiveKind.Int)))]));
        model.Add(new FunctionDeclaration("simple_read", new PrimitiveType(PrimitiveKind.Void),
            [new Parameter("data", new PointerType(new NamedType("PublicPointerData")))]));
        model.Add(new AliasDeclaration("PrivateId", new PrimitiveType(PrimitiveKind.UInt)));
        model.Add(new FunctionDeclaration("simple_get_monitors",
            new PointerType(new PointerType(new PrimitiveType(PrimitiveKind.Void))),
            [new Parameter("count", new PointerType(new PrimitiveType(PrimitiveKind.Int)))]));

        var input = Path.Combine(Path.GetTempPath(), "bindgen-smoke", "simple.h");
        var request = new BindingRequest { InputPath = input, OutputDirectory = "unused", Namespace = "Simple" };
        var emitter = new CvoloPackageEmitter();
        var output = emitter.Emit(model, request, new CHeaderProfileProvider().Create(), new DiagnosticBag());
        string Get(string name) => output.Files.Single(f => f.RelativePath == name).Content;
        Assert.True(Get("SimpleApi.cvl").Contains("public unsafe int SimpleAdd(int someValue, int b)"), "public wrapper naming and caller-side unsafe contract");
        Assert.DoesNotContain("[UnsafeBody]", Get("SimpleApi.cvl"));
        Assert.True(Get("SimpleNative.cvl").Contains("[ImportName(\"simple_add\")]"), "native C symbol preserved via ImportName");
        Assert.True(Get("SimpleNative.cvl").Contains("internal int SimpleAdd("), "native Cvolo name is PascalCase");
        var withPaths = emitter.Emit(model,
            request with
            {
                LibraryName = "glfw3",
                LibraryWinPath = "../libraries/glfw3dll.lib",
                LibraryLinuxPath = "../libraries/libglfw3.so",
                LibraryMacPath = "../libraries/libglfw3.dylib"
            }, new CHeaderProfileProvider().Create(), new DiagnosticBag());
        var withPathsNative = withPaths.Files.Single(f => f.RelativePath == "SimpleNative.cvl").Content;
        Assert.True(withPathsNative.Contains("[LibraryImport(\"glfw3\", win: \"../libraries/glfw3dll.lib\", linux: \"../libraries/libglfw3.so\", mac: \"../libraries/libglfw3.dylib\")]"),
            "platform-specific native library paths emitted for all three targets");
        Assert.True(Get("SimpleNative.cvl").Contains("[LibraryImport(\"simple\")]"),
            "legacy library-only import preserved without explicit platform paths");

        Assert.True(Get("SimpleApi.cvl").Contains("Simple.Native.SimpleAdd(someValue, b)"), "wrapper calls renamed native symbol");
        Assert.DoesNotContain("using Native =", Get("SimpleApi.cvl"));
        Assert.True(Get("SimpleTypes.cvl").Contains("public float X;") && Get("SimpleTypes.cvl").Contains("public float SomeValue;"), "field names PascalCase");
        Assert.True(Get("SimpleTypes.cvl").Contains("public struct SimplePoint"), "public API struct stays public");
        Assert.DoesNotContain("[SequentialLayout]", Get("SimpleTypes.cvl"));
        var sequential = emitter.Emit(model, request with { SequentialLayout = true }, new CHeaderProfileProvider().Create(), new DiagnosticBag());
        var sequentialTypes = sequential.Files.Single(f => f.RelativePath == "SimpleTypes.cvl").Content;
        Assert.Contains("[SequentialLayout]\npublic struct SimplePoint", sequentialTypes.Replace("\r\n", "\n"));
        Assert.Contains("[SequentialLayout]\npublic struct PublicPointerData", sequentialTypes.Replace("\r\n", "\n"));
        Assert.Equal(Get("SimpleTypes.cvl"), sequentialTypes.Replace("[SequentialLayout]" + Environment.NewLine, string.Empty));
        Assert.True(Get("SimpleTypes.cvl").Contains("public struct PublicPointerData") && !Get("SimpleTypes.cvl").Contains("unsafe struct"), "pointer-bearing structs use valid Cvolo syntax");
        Assert.True(!Get("SimpleTypes.cvl").Contains("internal alias PrivateId"), "unused ABI type omitted from public namespace");
        Assert.True(Get("SimpleNative.cvl").Contains("[ImportName(\"simple_get_monitors\")]"), "nested pointer native ABI name retained");
        Assert.True(Get("SimpleApi.cvl").Contains("public unsafe nint* SimpleGetMonitors(int* count)"), "nested pointers mapped to address slots");
        Assert.True(!Get("SimpleApi.cvl").Contains("void**"), "no unsupported double pointer syntax");
        Assert.True(Get("SimpleConstants.cvl").Contains("public global int SimpleVersion = 42;"), "constant PascalCase");
        Assert.True(Get("SimpleConstants.cvl").Contains("public global int GlfwKeyLast = 348;"), "symbolic macro folds into compile-time literal");
        Assert.True(Get("SimpleConstants.cvl").Contains("public global int GlfwHatRightUp = 3;"), "bitwise macro expression folded at generation time");
        Assert.True(Get("SimpleConstants.cvl").Contains("public global uint GlfwPositionY = 0x0002000F;"), "hex ending F is uint (PositionY)");
        Assert.True(Get("SimpleConstants.cvl").Contains("public global uint GlfwRefreshRate = 0x0002100F;"), "hex ending F is uint (RefreshRate)");
        Assert.True(Get("SimpleConstants.cvl").Contains("public global uint GlfwPositionYAlias = 0x2000F;"), "hex alias keeps integer type");
        Assert.True(Get("SimpleConstants.cvl").Contains("public global float FloatSample = 3.5f;"), "real float suffix still recognized");
        Assert.True(Get("SimpleConstants.cvl").Contains("public global double DoubleSample = 3.5;"), "real double literal still recognized");
        Assert.True(Get("SimpleConstants.cvl").Contains("/// Framebuffer bit depth hint.") &&
              Get("SimpleConstants.cvl").Contains("/// Desired alpha channel bits."), "real macro documentation emitted");
        Assert.True(output.Files.All(f => f.RelativePath != "Exports.cvl"), "no automatic exports");
        Assert.True(output.Files.All(f => f.RelativePath != "binding-model.json"), "model JSON disabled by default");
        Assert.True(Get("SimpleTypes.cvl").Contains("public struct SimplePoint"), "public type in root namespace");
        Assert.True(Get("SimpleNativeTypes.cvl").Contains("namespace Simple.Native;") &&
              Get("SimpleNativeTypes.cvl").Contains("alias PrivateId = uint;"), "internal type in Native namespace");
        Assert.True(output.Files.Where(f => f.RelativePath.EndsWith("Types.cvl", StringComparison.Ordinal))
            .All(f => !System.Text.RegularExpressions.Regex.IsMatch(f.Content, @"\b(?:public|internal|private)\s+alias\b")),
            "type alias declarations omit unsupported visibility modifiers");

        var withPrefix = emitter.Emit(model, request with { EmitModelJson = true },
            new CHeaderProfileProvider().Create("simple_"), new DiagnosticBag());
        Assert.True(withPrefix.Files.Single(f => f.RelativePath == "SimpleApi.cvl").Content.Contains("int Add("), "strip-prefix public method");
        Assert.True(withPrefix.Files.Single(f => f.RelativePath == "SimpleConstants.cvl").Content.Contains("int Version ="), "strip-prefix public constant");
        var json = withPrefix.Files.Single(f => f.RelativePath == "binding-model.json").Content;
        Assert.True(json.Contains("\"FilePath\": \"simple.h\""), "diagnostic JSON has relative path");
        Assert.True(!json.Contains(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase), "diagnostic JSON does not leak absolute path");
    }

    [Theory]
    [InlineData('A')]
    [InlineData('B')]
    [InlineData('C')]
    [InlineData('D')]
    [InlineData('E')]
    [InlineData('F')]
    public void HexadecimalConstantsRemainUnsigned(char finalHexDigit)
    {
        var model = new BindingModel("simple.h", "clang");
        model.Add(new ConstantDeclaration($"HEX_ENDING_{finalHexDigit}", $"0x10{finalHexDigit}"));
        var input = Path.Combine(Path.GetTempPath(), "bindgen-smoke", "simple.h");
        var request = new BindingRequest { InputPath = input, OutputDirectory = "unused", Namespace = "Simple" };
        var emitter = new CvoloPackageEmitter();
        var output = emitter.Emit(model, request, new CHeaderProfileProvider().Create(), new DiagnosticBag());
        var constants = output.Files.Single(f => f.RelativePath == "SimpleConstants.cvl").Content;
        Assert.Contains($"public global uint HexEnding{finalHexDigit} = 0x10{finalHexDigit};", constants);
    }

    [Fact]
    public void LowersEnumSignaturesToNativeStorage()
    {
        var input = Path.Combine(Path.GetTempPath(), "bindgen-smoke", "simple.h");
        var request = new BindingRequest { InputPath = input, OutputDirectory = "unused", Namespace = "Simple" };
        var emitter = new CvoloPackageEmitter();

        // Regression for CVLF2050: native enum return/argument types must be represented
        // by their integer ABI storage. Public signatures must retain typed enums and
        // cross the boundary via explicit unsafe casts, not implicit conversions.
        var enumModel = new BindingModel("miniaudio-fixture.h", "clang");
        enumModel.Add(new EnumDeclaration("ma_result", new PrimitiveType(PrimitiveKind.Int),
            [new EnumValue("ma_success", "0"), new EnumValue("ma_error", "-1")]));
        enumModel.Add(new EnumDeclaration("ma_format", new PrimitiveType(PrimitiveKind.UInt),
            [new EnumValue("ma_format_unknown", "0"), new EnumValue("ma_format_f32", "5")]));
        enumModel.Add(new AliasDeclaration("ma_result_alias", new NamedType("ma_result")));
        enumModel.Add(new FunctionDeclaration("ma_device_start", new NamedType("ma_result"),
            [new Parameter("device", new PointerType(new PrimitiveType(PrimitiveKind.Void)))]));
        enumModel.Add(new FunctionDeclaration("ma_convert", new NamedType("ma_result_alias"),
            [new Parameter("format", new NamedType("ma_format")),
             new Parameter("bytes", new PrimitiveType(PrimitiveKind.UInt))]));
        enumModel.Add(new CallbackDeclaration("ma_on_format_proc", new NamedType("ma_result"),
            [new Parameter("format", new NamedType("ma_format"))]));
        enumModel.Add(new FunctionDeclaration("ma_accept_callback", new PrimitiveType(PrimitiveKind.Void),
            [new Parameter("cb", new NamedType("ma_on_format_proc"))]));
        var enumOut = emitter.Emit(enumModel, request with { Namespace = "Miniaudio" },
            new CHeaderProfileProvider().Create("ma_"), new DiagnosticBag());
        string EGet(string name) => enumOut.Files.Single(f => f.RelativePath == name).Content;
        Assert.True(EGet("MiniaudioNative.cvl").Contains("internal int DeviceStart(void* device)"),
            "C ABI: enum return lowered to int");
        Assert.True(EGet("MiniaudioNative.cvl").Contains("internal int Convert(uint format, uint bytes)"),
            "C ABI: enum argument lowered to uint and typedef enum return to int");
        Assert.True(EGet("MiniaudioApi.cvl").Contains("public unsafe Result DeviceStart(void* device)"),
            "public API keeps enum result and marks checked-boundary conversion unsafe");
        Assert.True(EGet("MiniaudioApi.cvl").Contains("return (Result)Miniaudio.Native.DeviceStart(device);"),
            "public wrapper casts native integer result explicitly");
        Assert.True(EGet("MiniaudioApi.cvl").Contains("Miniaudio.Native.Convert((uint)format, bytes)"),
            "public wrapper casts enum argument to ABI integer explicitly");
        Assert.True(EGet("MiniaudioTypes.cvl").Contains("delegate int OnFormatProc(uint format)"),
            "native callback signature lowers enum return/argument to integers");
        Assert.True(EGet("MiniaudioTypes.cvl").Contains("public enum Result : int") &&
              EGet("MiniaudioTypes.cvl").Contains("public enum Format : uint"),
            "typed enum declarations preserved for public API");
    }

    [Fact]
    public void PreservesPointersThroughOpaqueAliases()
    {
        var input = Path.Combine(Path.GetTempPath(), "bindgen-smoke", "simple.h");
        var request = new BindingRequest { InputPath = input, OutputDirectory = "unused", Namespace = "Simple" };
        var emitter = new CvoloPackageEmitter();

        // Regression for --allow-partial + opaque typedefs (ma_sound / ma_sound_group):
        // never emit an alias to a missing record, but retain all pointer-only functions.
        var opaqueModel = new BindingModel("opaque-alias.h", "clang");
        opaqueModel.Add(new StructDeclaration("ma_sound", [], IsOpaque: true));
        opaqueModel.Add(new AliasDeclaration("ma_sound_group", new NamedType("ma_sound")));
        opaqueModel.Add(new AliasDeclaration("ma_sound_group_alias", new NamedType("ma_sound_group")));
        opaqueModel.Add(new AliasDeclaration("ma_sound_ptr", new PointerType(new NamedType("ma_sound"))));
        opaqueModel.Add(new FunctionDeclaration("ma_sound_group_start", new PrimitiveType(PrimitiveKind.Int),
            [new Parameter("group", new PointerType(new NamedType("ma_sound_group")))]));
        opaqueModel.Add(new FunctionDeclaration("ma_sound_group_alias_stop", new PrimitiveType(PrimitiveKind.Int),
            [new Parameter("group", new PointerType(new NamedType("ma_sound_group_alias")))]));
        var opaqueDiagnostics = new DiagnosticBag();
        var opaqueOutput = emitter.Emit(opaqueModel, request with { Namespace = "Miniaudio" },
            new CHeaderProfileProvider().Create("ma_"), opaqueDiagnostics);
        string OGet(string name) => opaqueOutput.Files.Single(f => f.RelativePath == name).Content;
        Assert.True(!opaqueDiagnostics.HasErrors, "opaque typedef chains never cause mapping errors during emission");
        Assert.True(!OGet("MiniaudioTypes.cvl").Contains("alias SoundGroup =") &&
              !OGet("MiniaudioTypes.cvl").Contains("alias SoundGroupAlias =") &&
              !OGet("MiniaudioNativeTypes.cvl").Contains("alias SoundGroup =") &&
              !OGet("MiniaudioNativeTypes.cvl").Contains("alias SoundGroupAlias ="),
            "opaque record aliases omitted (no reference to absent struct)");
        Assert.True(OGet("MiniaudioNative.cvl").Contains("int SoundGroupStart(void* group)") &&
              OGet("MiniaudioNative.cvl").Contains("int SoundGroupAliasStop(void* group)"),
            "pointer-to-opaque typedef chains stay in native functions as void*");
        Assert.True(OGet("MiniaudioTypes.cvl").Contains("alias SoundPtr = void*;") ||
              OGet("MiniaudioNativeTypes.cvl").Contains("alias SoundPtr = void*;"),
            "typedef to pointer-to-opaque record is representable");
    }
}
