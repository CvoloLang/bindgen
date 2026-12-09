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

public sealed class ClangRegressionTests
{
    [Fact]
    public async Task PreservesVerifiedAbiAndRejectsUnsupportedLayouts()
    {
        var input = Path.Combine(Path.GetTempPath(), "bindgen-smoke", "simple.h");
        var request = new BindingRequest { InputPath = input, OutputDirectory = "unused", Namespace = "Simple" };
        var emitter = new CvoloPackageEmitter();

        var fixtureDirectory = Directory.CreateTempSubdirectory("cvolo-bindgen-clang-").FullName;
        try
        {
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
                LibraryName = "fixture",
                Target = "x86_64-unknown-linux-gnu"
            };
            var clangDiagnostics = new DiagnosticBag();
            var clangModel = await new ClangBindingSource().ReadAsync(fixtureRequest, clangDiagnostics);
            Assert.True(clangModel.Find<FunctionDeclaration>("internal_helper") is null &&
                  clangModel.Find<FunctionDeclaration>("inline_helper") is null &&
                  clangModel.Find<FunctionDeclaration>("public_function") is not null,
                "Clang: internal-linkage functions are excluded while external declarations are retained");
            Assert.True(clangModel.Find<StructDeclaration>("pack_one") is { IsOpaque: true } &&
                  clangModel.Find<UnionDeclaration>("pack_two") is { IsOpaque: true } &&
                  clangModel.Find<StructDeclaration>("pack_parent") is { IsOpaque: true },
                "Clang: unverified pragma packing makes records and embedding records opaque");
            Assert.True(clangModel.Find<StructDeclaration>("normal_record") is { IsOpaque: false },
                "Clang: pragma pack pop restores ordinary record layout");
            Assert.True(clangDiagnostics.Items.Any(d => d.Id == DiagnosticIds.UnsupportedLayout && d.Message.Contains("'pack_one'")) &&
                  clangDiagnostics.Items.Any(d => d.Id == DiagnosticIds.UnsupportedLayout && d.Message.Contains("'pack_two'")),
                "Clang: unverified packing produces layout diagnostics");
            Assert.True(clangModel.Structs.Count(s => s.NativeName == "engine") == 1,
                "Clang: forward declaration and complete record are canonicalized");
            Assert.True(clangModel.Find<StructDeclaration>("engine") is { IsOpaque: false, Fields.Count: 2 },
                "Clang: complete engine layout used for by-value ABI");
            Assert.True(clangModel.Find<StructDeclaration>("fixture_io_callbacks") is { IsOpaque: false, Fields.Count: 3 },
                "Clang: anonymous typedef struct is materialized");
            Assert.True(clangModel.Find<StructDeclaration>("fixture_nested") is { IsOpaque: true } &&
                  clangModel.Find<StructDeclaration>("fixture_nested_parent") is { IsOpaque: true },
                "Clang: unrepresentable embedded anonymous C layout makes parent opaque transitively");
            Assert.True(clangModel.Callbacks.Count(c => c.NativeName.StartsWith("fixture_io_callbacks_", StringComparison.Ordinal)) == 3,
                "Clang: inline function pointer fields become named native delegates");
            Assert.True(clangModel.Find<EnumDeclaration>("ma_result") is { Values.Count: 2 } &&
                  clangModel.Find<EnumDeclaration>("ma_format") is { Values.Count: 2 } &&
                  clangModel.Find<EnumDeclaration>("ma_dither_mode") is { Values.Count: 1 },
                "Clang: typedef enum tags and enumerators must not be dropped");
            Assert.True(clangModel.Find<EnumDeclaration>("low_level_tag") is { Values.Count: 1 } &&
                  clangModel.Find<AliasDeclaration>("public_level_alias") is not null,
                "Clang: a differently named enum typedef is retained as an alias");
            var clangEmit = emitter.Emit(clangModel, fixtureRequest, new CHeaderProfileProvider().Create(), new DiagnosticBag());
            var clangTypes = clangEmit.Files.Single(f => f.RelativePath == "FixtureTypes.cvl").Content;
            Assert.True(clangTypes.Contains("public struct FixtureIoCallbacks") &&
                  clangTypes.Contains("FixtureIoCallbacksReadProc Read;") &&
                  clangTypes.Contains("public struct Engine"),
                "Emitter: callback struct + complete engine generate resolvable types");
            Assert.True(clangTypes.Contains("delegate int FixtureCollisionCallbacksStatusProc(") &&
                  clangTypes.Contains("enum FixtureCollisionCallbacksStatusProcEnum") &&
                  clangEmit.Files.Single(f => f.RelativePath == "FixtureApi.cvl").Content.Contains("FixtureCollisionCallbacksStatusProcEnum value"),
                "Emitter: callback/enum name collisions are resolved consistently");
            Assert.True(clangEmit.Files.Single(f => f.RelativePath == "FixtureApi.cvl").Content.Contains("void* file"),
                "Emitter: opaque FILE pointer lowers to void*");
            Assert.True(clangModel.Find<AliasDeclaration>("opaque_sound_group_alias") is not null &&
                  clangEmit.Files.Single(f => f.RelativePath == "FixtureApi.cvl").Content.Contains("UseOpaqueGroup(void* group)"),
                "Clang: typedef-of-typedef opaque pointers remain usable");
            Assert.True(clangEmit.Files.Where(f => f.RelativePath.EndsWith("Types.cvl", StringComparison.Ordinal))
                      .All(f => !f.Content.Contains("alias OpaqueSoundGroup =") &&
                                !f.Content.Contains("alias OpaqueSoundGroupAlias =")),
                "Clang: opaque typedefs do not generate aliases to absent types");
            Assert.True(!clangTypes.Contains("(unnamed ") && !clangTypes.Contains("_unnamed") &&
                  clangEmit.Files.Single(f => f.RelativePath == "FixtureApi.cvl").Content.Contains("VisitNested(void* ptr)"),
                "Emitter: no invented anonymous member type; opaque pointer API is preserved");
            Assert.True(clangTypes.Contains("public enum MaResult") &&
                  clangTypes.Contains("public enum MaFormat") &&
                  clangTypes.Contains("public enum MaDitherMode") &&
                  clangEmit.Files.Single(f => f.RelativePath == "FixtureApi.cvl").Content.Contains("MaFormat fmt"),
                "Emitter: miniaudio-style enum signatures have concrete public declarations");
            var fixtureNative = clangEmit.Files.Single(f => f.RelativePath == "FixtureNative.cvl").Content;
            Assert.True(!fixtureNative.Contains("internal_helper") && !fixtureNative.Contains("inline_helper") &&
                  fixtureNative.Contains("[ImportName(\"public_function\")]"),
                "Emitter: native imports exclude internal-linkage functions");
            Assert.True(fixtureNative.Contains("UsePackOne(void* value)") &&
                  fixtureNative.Contains("UsePackTwo(void* value)") &&
                  fixtureNative.Contains("UsePackParent(void* value)"),
                "Emitter: opaque packed records preserve pointer-only imports");
            Assert.True(fixtureNative.Contains("internal int CheckFormat(uint fmt, uint mode)") &&
                  clangEmit.Files.Single(f => f.RelativePath == "FixtureApi.cvl").Content.Contains("Fixture.Native.CheckFormat((uint)fmt, (uint)mode)"),
                "Clang: typedef enum parameters and result use ABI-safe integer native signatures");

            var sourceRegistry = new BindingSourceRegistry([new ClangBindingSource()]);
            var profileRegistry = new BindingProfileRegistry([new CHeaderProfileProvider()]);
            var realPipeline = new BindingPipeline(sourceRegistry, profileRegistry, emitter);
            var strict = await realPipeline.RunAsync(fixtureRequest, writeOutput: false);
            Assert.True(!strict.Success && strict.Diagnostics.Any(d => d.Severity == BindgenDiagnosticSeverity.Error),
                "Strict mode refuses bitfield struct by value");
            var partial = await realPipeline.RunAsync(fixtureRequest with { AllowPartial = true }, writeOutput: true);
            Assert.True(partial.Success && partial.Diagnostics.Any(d => d.Id == DiagnosticIds.PartialAbiSkipped),
                "--allow-partial skips unsupported by-value signatures with diagnostic");
            Assert.True(strict.Diagnostics.Any(d => d.Id == DiagnosticIds.UnsupportedLayout && d.Message.Contains("'new_pack_one'")),
                "Strict mode rejects unverified packed record returns");
            Assert.True(partial.Diagnostics.Any(d => d.Id == DiagnosticIds.PartialAbiSkipped && d.Message.Contains("'new_pack_one'")),
                "--allow-partial reports omitted packed record returns");
            var partialApi = partial.Output!.Files.Single(f => f.RelativePath == "FixtureApi.cvl").Content;
            Assert.True(!partialApi.Contains("NewPackOne(") && partialApi.Contains("UsePackOne(void* value)"),
                "--allow-partial retains packed record pointers but omits by-value returns");
            Assert.True(!partialApi.Contains("NewUnsupported(") && !partialApi.Contains("NewEngine(") &&
                  !partialApi.Contains("NewPair(") && partialApi.Contains("UseCallbacks(") &&
                  partialApi.Contains("VisitNested(void* ptr)"),
                "--allow-partial omits unverified aggregate returns but retains pointer-only C ABI functions");
            Assert.True(File.Exists(Path.Combine(fixtureRequest.OutputDirectory, "FixtureApi.cvl")),
                "--allow-partial writes the safely reduced package");
        }
        finally
        {
            Directory.Delete(fixtureDirectory, recursive: true);
        }
    }
}
