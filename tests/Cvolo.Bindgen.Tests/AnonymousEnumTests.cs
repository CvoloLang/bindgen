using Cvolo.Bindgen.Clang;
using Cvolo.Bindgen.Clang.Profiles;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Models.Types;
using Cvolo.Bindgen.Core.Output;
using Cvolo.Bindgen.Core.Pipeline;
using Xunit;

namespace Cvolo.Bindgen.Tests;

public sealed class AnonymousEnumTests
{
    [Fact]
    public async Task UntaggedEnumeratorsAreExposedAsConstants()
    {
        var directory = Directory.CreateTempSubdirectory("cvolo-bindgen-anonymous-enum-").FullName;
        try
        {
            var input = Path.Combine(directory, "api.h");
            await File.WriteAllTextAsync(input, """
                enum { API_DEFAULT, API_RGB = 3, API_RGBA };
                enum { API_NEGATIVE = -4, API_NEXT };
                typedef enum { API_TYPED = 1 } api_kind;
                enum named { API_NAMED = 2 };
                int api_load(int channels);
                """);

            var request = new BindingRequest { InputPath = input, OutputDirectory = directory, Namespace = "Fixture", Target = "x86_64-unknown-linux-gnu" };
            var diagnostics = new DiagnosticBag();
            var model = await new ClangBindingSource().ReadAsync(request, diagnostics);

            Assert.Equal(2, model.Enums.Count());
            Assert.Equal(5, model.Constants.Count());
            Assert.All(model.Constants, constant => Assert.Equal(new PrimitiveType(PrimitiveKind.Int), constant.Type));

            var output = new CvoloPackageEmitter().Emit(model, request, new CHeaderProfileProvider().Create("API_"), diagnostics);
            Assert.False(diagnostics.HasErrors);
            var constants = output.Files.Single(file => file.RelativePath == "FixtureConstants.cvl").Content;
            Assert.Contains("public global int Default = 0;", constants);
            Assert.Contains("public global int Rgb = 3;", constants);
            Assert.Contains("public global int Rgba = 4;", constants);
            Assert.Contains("public global int Negative = -4;", constants);
            Assert.Contains("public global int Next = -3;", constants);
            Assert.DoesNotContain("Typed =", constants);
            Assert.DoesNotContain("Named =", constants);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
