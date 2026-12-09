using Cvolo.Bindgen.Clang;
using Cvolo.Bindgen.Clang.Profiles;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Output;
using Cvolo.Bindgen.Core.Pipeline;
using Xunit;

namespace Cvolo.Bindgen.Tests;

public sealed class RecordLayoutTests
{
    [Theory]
    [InlineData("int count; char bytes[];")]
    [InlineData("int count; char bytes[0];")]
    [InlineData("char first; int second __attribute__((aligned(8)));")]
    [InlineData("char first; int second __attribute__((packed));")]
    public async Task UnsupportedFieldLayoutMakesRecordOpaque(string fields)
    {
        var directory = Directory.CreateTempSubdirectory("cvolo-bindgen-layout-").FullName;
        try
        {
            var input = Path.Combine(directory, "layout.h");
            await File.WriteAllTextAsync(input, $$"""
                struct record { {{fields}} };
                struct ordinary { int count; char bytes[4]; };
                void use_record(struct record* value);
                void use_ordinary(struct ordinary* value);
                """);

            var request = new BindingRequest { InputPath = input, OutputDirectory = directory, Namespace = "Fixture", Target = "x86_64-unknown-linux-gnu" };
            var diagnostics = new DiagnosticBag();
            var model = await new ClangBindingSource().ReadAsync(request, diagnostics);

            Assert.True(model.Find<StructDeclaration>("record")!.IsOpaque);
            Assert.False(model.Find<StructDeclaration>("ordinary")!.IsOpaque);
            Assert.Contains(diagnostics.Items, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedLayout &&
                diagnostic.Message.Contains("'record'"));

            var output = new CvoloPackageEmitter().Emit(model, request, new CHeaderProfileProvider().Create(), diagnostics);
            Assert.False(diagnostics.HasErrors);
            var native = output.Files.Single(file => file.RelativePath == "FixtureNative.cvl").Content;
            var types = output.Files.Single(file => file.RelativePath == "FixtureTypes.cvl").Content;
            Assert.Contains("UseRecord(void* value)", native);
            Assert.Contains("UseOrdinary(Ordinary* value)", native);
            Assert.DoesNotContain("struct Record", types);
            Assert.Contains("char[4] Bytes;", types);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
