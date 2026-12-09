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
using Cvolo.Bindgen.Core.Pipeline;
using Cvolo.Bindgen.Core.Diagnostics;

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception("FAILED: " + message);
    Console.WriteLine("PASS " + message);
}

var naming = new DefaultNamingPolicy();
var glfw = new DefaultNamingPolicy("GLFW");
Check(glfw.Constant(new ConstantDeclaration("GLFW_ACCUM_ALPHA_BITS", "42")) == "AccumAlphaBits", "namespace-prefixed constant");
Check(glfw.Function(new FunctionDeclaration("glfwInit", new PrimitiveType(PrimitiveKind.Int), [])) == "Init", "namespace-prefixed method");
Check(CvoloIdentifier.PascalCase("simple_add") == "SimpleAdd", "snake_case -> PascalCase");
Check(CvoloIdentifier.PascalCase("SIMPLE_VERSION") == "SimpleVersion", "C macros -> PascalCase");
Check(CvoloIdentifier.CamelCase("some_value") == "someValue", "parameters -> camelCase");
Check(CvoloIdentifier.PascalCase("SimplePoint") == "SimplePoint", "existing PascalCase preserved");
Check(CvoloIdentifier.PascalCase("GLFWerrorfun") == "GlfwErrorfun", "uppercase vendor prefix normalization");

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
foreach (var finalHexDigit in "ABCDEF")
    model.Add(new ConstantDeclaration($"HEX_ENDING_{finalHexDigit}", $"0x10{finalHexDigit}"));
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
Check(Get("SimpleApi.cvl").Contains("public int SimpleAdd(int someValue, int b)"), "public wrapper naming");
Check(Get("SimpleNative.cvl").Contains("[ImportName(\"simple_add\")]"), "native C symbol preserved via ImportName");
Check(Get("SimpleNative.cvl").Contains("internal int SimpleAdd("), "native Cvolo name is PascalCase");
var withPaths = emitter.Emit(model,
    request with
    {
        LibraryName = "glfw3",
        LibraryWinPath = "../libraries/glfw3dll.lib",
        LibraryLinuxPath = "../libraries/libglfw3.so",
        LibraryMacPath = "../libraries/libglfw3.dylib"
    }, new CHeaderProfileProvider().Create(), new DiagnosticBag());
var withPathsNative = withPaths.Files.Single(f => f.RelativePath == "SimpleNative.cvl").Content;
Check(withPathsNative.Contains("[LibraryImport(\"glfw3\", win: \"../libraries/glfw3dll.lib\", linux: \"../libraries/libglfw3.so\", mac: \"../libraries/libglfw3.dylib\")]"),
    "platform-specific native library paths emitted for all three targets");
Check(Get("SimpleNative.cvl").Contains("[LibraryImport(\"simple\")]"),
    "legacy library-only import preserved without explicit platform paths");

Check(Get("SimpleApi.cvl").Contains("Native.SimpleAdd(someValue, b)"), "wrapper calls renamed native symbol");
Check(Get("SimpleTypes.cvl").Contains("public float X;") && Get("SimpleTypes.cvl").Contains("public float SomeValue;"), "field names PascalCase");
Check(Get("SimpleTypes.cvl").Contains("public struct SimplePoint"), "public API struct stays public");
Check(Get("SimpleTypes.cvl").Contains("public struct PublicPointerData") && !Get("SimpleTypes.cvl").Contains("unsafe struct"), "pointer-bearing structs use valid Cvolo syntax");
Check(!Get("SimpleTypes.cvl").Contains("internal alias PrivateId"), "unused ABI type omitted from public namespace");
Check(Get("SimpleNative.cvl").Contains("[ImportName(\"simple_get_monitors\")]"), "nested pointer native ABI name retained");
Check(Get("SimpleApi.cvl").Contains("public unsafe nint* SimpleGetMonitors(int* count)"), "nested pointers mapped to address slots");
Check(!Get("SimpleApi.cvl").Contains("void**"), "no unsupported double pointer syntax");
Check(Get("SimpleConstants.cvl").Contains("public global int SimpleVersion = 42;"), "constant PascalCase");
Check(Get("SimpleConstants.cvl").Contains("public global int GlfwKeyLast = 348;"), "symbolic macro folds into compile-time literal");
Check(Get("SimpleConstants.cvl").Contains("public global int GlfwHatRightUp = 3;"), "bitwise macro expression folded at generation time");
Check(Get("SimpleConstants.cvl").Contains("public global uint GlfwPositionY = 0x0002000F;"), "hex ending F is uint (PositionY)");
Check(Get("SimpleConstants.cvl").Contains("public global uint GlfwRefreshRate = 0x0002100F;"), "hex ending F is uint (RefreshRate)");
Check(Get("SimpleConstants.cvl").Contains("public global uint GlfwPositionYAlias = 0x2000F;"), "hex alias keeps integer type");
foreach (var finalHexDigit in "ABCDEF")
    Check(Get("SimpleConstants.cvl").Contains($"public global uint HexEnding{finalHexDigit} = 0x10{finalHexDigit};"), $"hex ending {finalHexDigit} is uint");
Check(Get("SimpleConstants.cvl").Contains("public global float FloatSample = 3.5f;"), "real float suffix still recognized");
Check(Get("SimpleConstants.cvl").Contains("public global double DoubleSample = 3.5;"), "real double literal still recognized");
Check(Get("SimpleConstants.cvl").Contains("/// Framebuffer bit depth hint.") &&
      Get("SimpleConstants.cvl").Contains("/// Desired alpha channel bits."), "real macro documentation emitted");
Check(output.Files.All(f => f.RelativePath != "Exports.cvl"), "no automatic exports");
Check(output.Files.All(f => f.RelativePath != "binding-model.json"), "model JSON disabled by default");
Check(Get("SimpleTypes.cvl").Contains("public struct SimplePoint"), "public type in root namespace");
Check(Get("SimpleNativeTypes.cvl").Contains("namespace Simple.Native;") &&
      Get("SimpleNativeTypes.cvl").Contains("alias PrivateId = uint;"), "internal type in Native namespace");
Check(output.Files.Where(f => f.RelativePath.EndsWith("Types.cvl", StringComparison.Ordinal))
    .All(f => !System.Text.RegularExpressions.Regex.IsMatch(f.Content, @"\b(?:public|internal|private)\s+alias\b")),
    "type alias declarations omit unsupported visibility modifiers");

var withPrefix = emitter.Emit(model, request with { EmitModelJson = true },
    new CHeaderProfileProvider().Create("simple_"), new DiagnosticBag());
Check(withPrefix.Files.Single(f => f.RelativePath == "SimpleApi.cvl").Content.Contains("int Add("), "strip-prefix public method");
Check(withPrefix.Files.Single(f => f.RelativePath == "SimpleConstants.cvl").Content.Contains("int Version ="), "strip-prefix public constant");
var json = withPrefix.Files.Single(f => f.RelativePath == "binding-model.json").Content;
Check(json.Contains("\"FilePath\": \"simple.h\""), "diagnostic JSON has relative path");
Check(!json.Contains(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase), "diagnostic JSON does not leak absolute path");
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
Check(EGet("MiniaudioNative.cvl").Contains("internal int DeviceStart(void* device)"),
    "C ABI: enum return lowered to int");
Check(EGet("MiniaudioNative.cvl").Contains("internal int Convert(uint format, uint bytes)"),
    "C ABI: enum argument lowered to uint and typedef enum return to int");
Check(EGet("MiniaudioApi.cvl").Contains("public unsafe Result DeviceStart(void* device)"),
    "public API keeps enum result and marks checked-boundary conversion unsafe");
Check(EGet("MiniaudioApi.cvl").Contains("return (Result)Native.DeviceStart(device);"),
    "public wrapper casts native integer result explicitly");
Check(EGet("MiniaudioApi.cvl").Contains("Native.Convert((uint)format, bytes)"),
    "public wrapper casts enum argument to ABI integer explicitly");
Check(EGet("MiniaudioTypes.cvl").Contains("delegate int OnFormatProc(uint format)"),
    "native callback signature lowers enum return/argument to integers");
Check(EGet("MiniaudioTypes.cvl").Contains("public enum Result : int") &&
      EGet("MiniaudioTypes.cvl").Contains("public enum Format : uint"),
    "typed enum declarations preserved for public API");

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
Check(!opaqueDiagnostics.HasErrors, "opaque typedef chains never cause mapping errors during emission");
Check(!OGet("MiniaudioTypes.cvl").Contains("alias SoundGroup =") &&
      !OGet("MiniaudioTypes.cvl").Contains("alias SoundGroupAlias =") &&
      !OGet("MiniaudioNativeTypes.cvl").Contains("alias SoundGroup =") &&
      !OGet("MiniaudioNativeTypes.cvl").Contains("alias SoundGroupAlias ="),
    "opaque record aliases omitted (no reference to absent struct)");
Check(OGet("MiniaudioNative.cvl").Contains("int SoundGroupStart(void* group)") &&
      OGet("MiniaudioNative.cvl").Contains("int SoundGroupAliasStop(void* group)"),
    "pointer-to-opaque typedef chains stay in native functions as void*");
Check(OGet("MiniaudioTypes.cvl").Contains("alias SoundPtr = void*;") ||
      OGet("MiniaudioNativeTypes.cvl").Contains("alias SoundPtr = void*;"),
    "typedef to pointer-to-opaque record is representable");

Console.WriteLine("All naming/output smoke assertions passed.");

// Regression: OpenGL 4.6 loader used to emit two 657-part && chains.
// Cvolo's recursive BuildExpression overflowed its stack on these chains.
var glModel = new BindingModel("gl.xml", "khronos");
for (var i = 0; i < 657; i++)
    glModel.Add(new FunctionDeclaration($"glSmokeFunction{i}", new PrimitiveType(PrimitiveKind.Void), []));
var glProfile = new Cvolo.Bindgen.Khronos.OpenGL.OpenGLProfileProvider().Create();
var loaderText = glProfile.Loader.Build(glModel,
    request with { Namespace = "OpenGL" },
    glProfile.Naming, glProfile.TypeMapper, new DiagnosticBag())!;
Check(!loaderText.Contains(" && "), "OpenGL loader contains no deep logical-and chain");
Check(loaderText.Split("if (Native.", StringSplitOptions.None).Length - 1 == 2 * 657,
    "OpenGL Load + IsLoaded each independently validate all 657 entry points");
Check(loaderText.Split("return true;", StringSplitOptions.None).Length - 1 == 2,
    "both loader methods succeed when all pointers are present");
Check(loaderText.Contains("Native.SmokeFunction656 == null"),
    "last OpenGL entry point is validated");


// Optional real-Clang regression: dotnet run --project tests/Cvolo.Bindgen.Smoke -- --clang-regression
// This fixture models stb_image's anonymous callback aggregate and miniaudio's
// forward/complete record pairs plus a genuinely unsupported bitfield layout.
if (args.Contains("--clang-regression", StringComparer.Ordinal))
{
    var fixtureDirectory = Path.Combine(Path.GetTempPath(), "cvolo-bindgen-clang-regression");
    Directory.CreateDirectory(fixtureDirectory);
    var fixture = Path.Combine(fixtureDirectory, "abi_fixture.h");
    File.WriteAllText(fixture, """
        typedef struct {
            int (*read)(void* user, char* data, int bytes);
            void (*skip)(void* user, int count);
            int (*eof)(void* user);
        } fixture_io_callbacks;
        typedef struct engine engine;
        struct engine { int sample_rate; int channels; };
        typedef struct engine engine;
        // Miniaudio-shaped enums: anonymous typedef enum and tagged enum.
        typedef enum { ma_result_success = 0, ma_result_error = -1 } ma_result;
        typedef enum { ma_format_unknown = 0, ma_format_u8 = 1 } ma_format;
        typedef enum ma_dither_mode { ma_dither_mode_none = 0 } ma_dither_mode;
        typedef enum low_level_tag { LL_A = 1 } low_level_tag;
        typedef enum low_level_tag public_level_alias;
        ma_result check_format(ma_format fmt, ma_dither_mode mode);
        typedef struct {
            int (*status)(int value);
        } fixture_collision_callbacks;
        typedef enum fixture_collision_callbacks_status__proc { fixture_collision_callbacks_status_ok = 0 } fixture_collision_callbacks_status__proc;
        int use_collision_callbacks(fixture_collision_callbacks* callbacks);
        int use_collision_enum(fixture_collision_callbacks_status__proc value);
        typedef struct { int left; int right; } pair;
        typedef struct {
            struct { int x; int y; } embedded;
        } fixture_nested;
        typedef struct { fixture_nested value; } fixture_nested_parent;
        int visit_nested(fixture_nested* ptr);
        typedef struct unsupported { unsigned flags : 3; int value; } unsupported;
        #pragma pack(push, 1)
        struct pack_one { char a; int b; };
        #pragma pack(pop)
        #pragma pack(push, 2)
        union pack_two { char a; int b; };
        #pragma pack(pop)
        struct pack_parent { struct pack_one value; };
        struct normal_record { char a; int b; };
        int use_pack_one(struct pack_one* value);
        int use_pack_two(union pack_two* value);
        int use_pack_parent(struct pack_parent* value);
        struct pack_one new_pack_one(void);
        typedef struct FILE FILE;
        // Opaque pointer-only typedefs (miniaudio ma_sound / ma_sound_group).
        typedef struct opaque_sound opaque_sound;
        typedef opaque_sound opaque_sound_group;
        typedef opaque_sound_group opaque_sound_group_alias;
        int use_opaque_group(opaque_sound_group_alias* group);
        int use_callbacks(fixture_io_callbacks* callbacks);
        int use_file(FILE* file);
        static int internal_helper(int value) { return value; }
        static inline int inline_helper(int value) { return value; }
        int public_function(int value);
        engine new_engine(void);
        pair new_pair(void);
        unsupported new_unsupported(void);
        """);
    var fixtureRequest = request with
    {
        InputPath = fixture,
        Namespace = "Fixture",
        OutputDirectory = Path.Combine(fixtureDirectory, "Generated"),
        LibraryName = "fixture"
    };
    var clangDiagnostics = new DiagnosticBag();
    var clangModel = new ClangBindingSource().ReadAsync(fixtureRequest, clangDiagnostics).GetAwaiter().GetResult();
    Check(clangModel.Find<FunctionDeclaration>("internal_helper") is null &&
          clangModel.Find<FunctionDeclaration>("inline_helper") is null &&
          clangModel.Find<FunctionDeclaration>("public_function") is not null,
        "Clang: internal-linkage functions are excluded while external declarations are retained");
    Check(clangModel.Find<StructDeclaration>("pack_one") is { IsOpaque: true } &&
          clangModel.Find<UnionDeclaration>("pack_two") is { IsOpaque: true } &&
          clangModel.Find<StructDeclaration>("pack_parent") is { IsOpaque: true },
        "Clang: unverified pragma packing makes records and embedding records opaque");
    Check(clangModel.Find<StructDeclaration>("normal_record") is { IsOpaque: false },
        "Clang: pragma pack pop restores ordinary record layout");
    Check(clangDiagnostics.Items.Any(d => d.Id == DiagnosticIds.UnsupportedLayout && d.Message.Contains("'pack_one'")) &&
          clangDiagnostics.Items.Any(d => d.Id == DiagnosticIds.UnsupportedLayout && d.Message.Contains("'pack_two'")),
        "Clang: unverified packing produces layout diagnostics");
    Check(clangModel.Structs.Count(s => s.NativeName == "engine") == 1,
        "Clang: forward declaration and complete record are canonicalized");
    Check(clangModel.Find<StructDeclaration>("engine") is { IsOpaque: false, Fields.Count: 2 },
        "Clang: complete engine layout used for by-value ABI");
    Check(clangModel.Find<StructDeclaration>("fixture_io_callbacks") is { IsOpaque: false, Fields.Count: 3 },
        "Clang: anonymous typedef struct is materialized");
    Check(clangModel.Find<StructDeclaration>("fixture_nested") is { IsOpaque: true } &&
          clangModel.Find<StructDeclaration>("fixture_nested_parent") is { IsOpaque: true },
        "Clang: unrepresentable embedded anonymous C layout makes parent opaque transitively");
    Check(clangModel.Callbacks.Count(c => c.NativeName.StartsWith("fixture_io_callbacks_", StringComparison.Ordinal)) == 3,
        "Clang: inline function pointer fields become named native delegates");
    Check(clangModel.Find<EnumDeclaration>("ma_result") is { Values.Count: 2 } &&
          clangModel.Find<EnumDeclaration>("ma_format") is { Values.Count: 2 } &&
          clangModel.Find<EnumDeclaration>("ma_dither_mode") is { Values.Count: 1 },
        "Clang: typedef enum tags and enumerators must not be dropped");
    Check(clangModel.Find<EnumDeclaration>("low_level_tag") is { Values.Count: 1 } &&
          clangModel.Find<AliasDeclaration>("public_level_alias") is not null,
        "Clang: a differently named enum typedef is retained as an alias");
    var clangEmit = emitter.Emit(clangModel, fixtureRequest, new CHeaderProfileProvider().Create(), new DiagnosticBag());
    var clangTypes = clangEmit.Files.Single(f => f.RelativePath == "FixtureTypes.cvl").Content;
    Check(clangTypes.Contains("public struct FixtureIoCallbacks") &&
          clangTypes.Contains("FixtureIoCallbacksReadProc Read;") &&
          clangTypes.Contains("public struct Engine"),
        "Emitter: callback struct + complete engine generate resolvable types");
    Check(clangTypes.Contains("delegate int FixtureCollisionCallbacksStatusProc(") &&
          clangTypes.Contains("enum FixtureCollisionCallbacksStatusProcEnum") &&
          clangEmit.Files.Single(f => f.RelativePath == "FixtureApi.cvl").Content.Contains("FixtureCollisionCallbacksStatusProcEnum value"),
        "Emitter: callback/enum name collisions are resolved consistently");
    Check(clangEmit.Files.Single(f => f.RelativePath == "FixtureApi.cvl").Content.Contains("void* file"),
        "Emitter: opaque FILE pointer lowers to void*");
    Check(clangModel.Find<AliasDeclaration>("opaque_sound_group_alias") is not null &&
          clangEmit.Files.Single(f => f.RelativePath == "FixtureApi.cvl").Content.Contains("UseOpaqueGroup(void* group)"),
        "Clang: typedef-of-typedef opaque pointers remain usable");
    Check(clangEmit.Files.Where(f => f.RelativePath.EndsWith("Types.cvl", StringComparison.Ordinal))
              .All(f => !f.Content.Contains("alias OpaqueSoundGroup =") &&
                        !f.Content.Contains("alias OpaqueSoundGroupAlias =")),
        "Clang: opaque typedefs do not generate aliases to absent types");
    Check(!clangTypes.Contains("(unnamed ") && !clangTypes.Contains("_unnamed") &&
          clangEmit.Files.Single(f => f.RelativePath == "FixtureApi.cvl").Content.Contains("VisitNested(void* ptr)"),
        "Emitter: no invented anonymous member type; opaque pointer API is preserved");
    Check(clangTypes.Contains("public enum MaResult") &&
          clangTypes.Contains("public enum MaFormat") &&
          clangTypes.Contains("public enum MaDitherMode") &&
          clangEmit.Files.Single(f => f.RelativePath == "FixtureApi.cvl").Content.Contains("MaFormat fmt"),
        "Emitter: miniaudio-style enum signatures have concrete public declarations");
    var fixtureNative = clangEmit.Files.Single(f => f.RelativePath == "FixtureNative.cvl").Content;
    Check(!fixtureNative.Contains("internal_helper") && !fixtureNative.Contains("inline_helper") &&
          fixtureNative.Contains("[ImportName(\"public_function\")]"),
        "Emitter: native imports exclude internal-linkage functions");
    Check(fixtureNative.Contains("UsePackOne(void* value)") &&
          fixtureNative.Contains("UsePackTwo(void* value)") &&
          fixtureNative.Contains("UsePackParent(void* value)"),
        "Emitter: opaque packed records preserve pointer-only imports");
    Check(fixtureNative.Contains("internal int CheckFormat(int fmt, int mode)") &&
          clangEmit.Files.Single(f => f.RelativePath == "FixtureApi.cvl").Content.Contains("Native.CheckFormat((int)fmt, (int)mode)"),
        "Clang: typedef enum parameters and result use ABI-safe integer native signatures");

    var sourceRegistry = new BindingSourceRegistry([new ClangBindingSource()]);
    var profileRegistry = new BindingProfileRegistry([new CHeaderProfileProvider()]);
    var realPipeline = new BindingPipeline(sourceRegistry, profileRegistry, emitter);
    var strict = realPipeline.RunAsync(fixtureRequest, writeOutput: false).GetAwaiter().GetResult();
    Check(!strict.Success && strict.Diagnostics.Any(d => d.Severity == BindgenDiagnosticSeverity.Error),
        "Strict mode refuses bitfield struct by value");
    var partial = realPipeline.RunAsync(fixtureRequest with { AllowPartial = true }, writeOutput: true).GetAwaiter().GetResult();
    Check(partial.Success && partial.Diagnostics.Any(d => d.Id == DiagnosticIds.PartialAbiSkipped),
        "--allow-partial skips unsupported by-value signatures with diagnostic");
    Check(strict.Diagnostics.Any(d => d.Id == DiagnosticIds.UnsupportedLayout && d.Message.Contains("'new_pack_one'")),
        "Strict mode rejects unverified packed record returns");
    Check(partial.Diagnostics.Any(d => d.Id == DiagnosticIds.PartialAbiSkipped && d.Message.Contains("'new_pack_one'")),
        "--allow-partial reports omitted packed record returns");
    var partialApi = partial.Output!.Files.Single(f => f.RelativePath == "FixtureApi.cvl").Content;
    Check(!partialApi.Contains("NewPackOne(") && partialApi.Contains("UsePackOne(void* value)"),
        "--allow-partial retains packed record pointers but omits by-value returns");
    Check(!partialApi.Contains("NewUnsupported(") && !partialApi.Contains("NewEngine(") &&
          !partialApi.Contains("NewPair(") && partialApi.Contains("UseCallbacks(") &&
          partialApi.Contains("VisitNested(void* ptr)"),
        "--allow-partial omits unverified aggregate returns but retains pointer-only C ABI functions");
    Check(File.Exists(Path.Combine(fixtureRequest.OutputDirectory, "FixtureApi.cvl")),
        "--allow-partial writes the safely reduced package");
}
