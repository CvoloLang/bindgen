using Cvolo.Bindgen.Clang;
using Cvolo.Bindgen.Clang.Profiles;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Mapping;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Types;
using Cvolo.Bindgen.Core.Output;
using Cvolo.Bindgen.Core.Pipeline;
using Cvolo.Bindgen.Core.Profiles;
using Cvolo.Bindgen.Core.Sources;
using Xunit;

namespace Cvolo.Bindgen.Tests;

public sealed class IncludedTypedefTests
{
    [Theory]
    [InlineData("x86_64-unknown-linux-gnu", "ulong")]
    [InlineData("x86_64-pc-windows-msvc", "uint")]
    public async Task ResolvesIncludedScalarTypedefsAndPreservesOpaqueLayouts(string target, string storage)
    {
        var directory = Directory.CreateTempSubdirectory("cvolo-bindgen-included-").FullName;
        try
        {
            await File.WriteAllTextAsync(Path.Combine(directory, "platform.h"), """
                typedef unsigned long platform_word;
                typedef platform_word platform_word_alias;
                typedef union { long alignment; char bytes[40]; } platform_lock;
                typedef platform_lock platform_lock_alias;
                """);

            var input = Path.Combine(directory, "api.h");
            await File.WriteAllTextAsync(input, """
                #include "platform.h"
                typedef platform_word_alias api_word;
                struct state { platform_lock_alias lock; int count; };
                struct parent { struct state value; };
                struct ordinary { platform_word_alias word; };
                platform_word_alias read_word(platform_word value);
                void use_lock(platform_lock_alias* value);
                void use_state(struct state* value);
                void use_parent(struct parent* value);
                void use_ordinary(struct ordinary* value);
                platform_lock_alias unsupported(void);
                """);

            var request = new BindingRequest { InputPath = input, OutputDirectory = directory, Namespace = "Fixture", Target = target };
            var pipeline = new BindingPipeline(new BindingSourceRegistry([new ClangBindingSource()]),
                new BindingProfileRegistry([new CHeaderProfileProvider()]), new CvoloPackageEmitter());

            var strict = await pipeline.RunAsync(request, writeOutput: false);
            Assert.False(strict.Success);

            var partial = await pipeline.RunAsync(request with { AllowPartial = true }, writeOutput: false);
            Assert.True(partial.Success, string.Join(Environment.NewLine, partial.Diagnostics.Select(d => d.Message)));
            Assert.True(partial.Model!.Find<StructDeclaration>("state")!.IsOpaque);
            Assert.True(partial.Model.Find<StructDeclaration>("parent")!.IsOpaque);
            Assert.False(partial.Model.Find<StructDeclaration>("ordinary")!.IsOpaque);
            Assert.Contains(partial.Diagnostics, d => d.Id == DiagnosticIds.PartialAbiSkipped && d.Message.Contains("'unsupported'"));

            var native = partial.Output!.Files.Single(file => file.RelativePath == "FixtureNative.cvl").Content;
            var types = partial.Output.Files.Single(file => file.RelativePath == "FixtureTypes.cvl").Content;
            Assert.Contains($"internal {storage} ReadWord({storage} value)", native);
            Assert.Contains("UseLock(void* value)", native);
            Assert.Contains("UseState(void* value)", native);
            Assert.Contains("UseParent(void* value)", native);
            Assert.Contains("UseOrdinary(Ordinary* value)", native);
            Assert.Contains($"{storage} Word;", types);
            Assert.DoesNotContain("Unsupported(", native);
            Assert.DoesNotContain("PlatformLock", types);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void UnknownByValueTypesAreErrorsButPointersRemainUsable()
    {
        var model = new BindingModel("api.h", "clang");
        var mapper = new CAbiTypeMapper();
        var diagnostics = new DiagnosticBag();
        var type = new NamedType("unresolved_native_type");

        Assert.Equal("void*", mapper.Map(new PointerType(type), model, TypeUsage.Parameter, diagnostics).Text);
        Assert.False(diagnostics.HasErrors);

        mapper.Map(type, model, TypeUsage.Parameter, diagnostics);
        Assert.True(diagnostics.HasErrors);
    }
}
