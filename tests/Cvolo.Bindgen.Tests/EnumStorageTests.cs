using Cvolo.Bindgen.Clang;
using Cvolo.Bindgen.Clang.Profiles;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Types;
using Cvolo.Bindgen.Core.Output;
using Cvolo.Bindgen.Core.Pipeline;
using Xunit;

namespace Cvolo.Bindgen.Tests;

public sealed class EnumStorageTests
{
    [Theory]
    [InlineData("x86_64-unknown-linux-gnu", false, PrimitiveKind.UInt, PrimitiveKind.Int, "uint", "int")]
    [InlineData("x86_64-unknown-linux-gnu", true, PrimitiveKind.Byte, PrimitiveKind.SByte, "byte", "sbyte")]
    [InlineData("x86_64-pc-windows-msvc", false, PrimitiveKind.Int, PrimitiveKind.Int, "int", "int")]
    public async Task UsesTargetEnumStorage(string target, bool shortEnums, PrimitiveKind unsignedStorage, PrimitiveKind signedStorage, string nativeUnsigned, string nativeSigned)
    {
        var directory = Directory.CreateTempSubdirectory("cvolo-bindgen-enums-test-").FullName;
        try
        {
            var input = Path.Combine(directory, "enums.h");
            await File.WriteAllTextAsync(input, """
                typedef enum { SMALL_ZERO = 0, SMALL_ONE = 1 } small_enum;
                enum signed_enum { SIGNED_NEGATIVE = -1, SIGNED_POSITIVE = 2 };
                typedef enum signed_enum signed_alias;
                struct enum_record { small_enum first; enum signed_enum second; };
                small_enum read_enum(signed_alias value);
                int use_record(struct enum_record* record);
                """);

            var request = new BindingRequest
            {
                InputPath = input,
                OutputDirectory = directory,
                Namespace = "Fixture",
                Target = target,
                ClangArgs = shortEnums ? "-fshort-enums" : null
            };

            var diagnostics = new DiagnosticBag();
            var model = await new ClangBindingSource().ReadAsync(request, diagnostics);
            Assert.Equal(new PrimitiveType(unsignedStorage), model.Find<EnumDeclaration>("small_enum")!.StorageType);
            Assert.Equal(new PrimitiveType(signedStorage), model.Find<EnumDeclaration>("signed_enum")!.StorageType);

            var output = new CvoloPackageEmitter().Emit(model, request, new CHeaderProfileProvider().Create(), diagnostics);
            Assert.False(diagnostics.HasErrors);
            var types = output.Files.Single(file => file.RelativePath == "FixtureTypes.cvl").Content;
            var native = output.Files.Single(file => file.RelativePath == "FixtureNative.cvl").Content;
            Assert.Contains($"public enum SmallEnum : {nativeUnsigned}", types);
            Assert.Contains($"public enum SignedEnum : {nativeSigned}", types);
            Assert.Contains("SmallEnum First;", types);
            Assert.Contains("SignedEnum Second;", types);
            Assert.Contains($"internal {nativeUnsigned} ReadEnum({nativeSigned} value)", native);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("x86_64-unknown-linux-gnu", PrimitiveKind.ULong)]
    [InlineData("i686-unknown-linux-gnu", PrimitiveKind.ULongLong)]
    public async Task PreservesWideEnumStorageAcrossTargets(string target, PrimitiveKind expectedStorage)
    {
        var directory = Directory.CreateTempSubdirectory("cvolo-bindgen-enums-test-").FullName;
        try
        {
            var input = Path.Combine(directory, "wide.h");
            await File.WriteAllTextAsync(input, "enum wide_enum { WIDE = 0x100000000ULL };");
            var request = new BindingRequest { InputPath = input, OutputDirectory = directory, Target = target };
            var model = await new ClangBindingSource().ReadAsync(request, new DiagnosticBag());

            Assert.Equal(new PrimitiveType(expectedStorage), model.Find<EnumDeclaration>("wide_enum")!.StorageType);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task AnonymousTagNamesAreNotReplacedByReferencingTypedefs()
    {
        var directory = Directory.CreateTempSubdirectory("cvolo-bindgen-tag-test-").FullName;
        try
        {
            var input = Path.Combine(directory, "tags.h");
            await File.WriteAllTextAsync(input, """
                typedef enum { RESULT_OK = 0, RESULT_ERROR = -1 } result;
                typedef result (*result_callback)(void);
                typedef result result_alias;
                typedef struct { int value; } data;
                typedef data* data_pointer;
                typedef data data_alias;
                result_alias read_result(result_callback callback);
                void use_data(data_pointer pointer);
                """);

            var request = new BindingRequest { InputPath = input, OutputDirectory = directory, Target = "x86_64-unknown-linux-gnu" };
            var diagnostics = new DiagnosticBag();
            var model = await new ClangBindingSource().ReadAsync(request, diagnostics);

            Assert.Equal("result", Assert.Single(model.Enums).NativeName);
            Assert.Equal("data", Assert.Single(model.Structs).NativeName);
            Assert.Equal(new NamedType("result"), Assert.Single(model.Callbacks).ReturnType);
            Assert.Equal(new NamedType("result"), model.Find<AliasDeclaration>("result_alias")!.TargetType);
            Assert.Equal(new PointerType(new NamedType("data")), model.Find<AliasDeclaration>("data_pointer")!.TargetType);
            Assert.Equal(new NamedType("data"), model.Find<AliasDeclaration>("data_alias")!.TargetType);
            Assert.False(diagnostics.HasErrors);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
