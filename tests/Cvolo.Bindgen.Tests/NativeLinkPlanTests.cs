using System.Text.Json;
using Cvolo.Bindgen.Clang;
using Cvolo.Bindgen.Clang.Profiles;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Types;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Output;
using Cvolo.Bindgen.Core.Pipeline;
using Cvolo.Bindgen.Core.Profiles;
using Cvolo.Bindgen.Core.Sources;
using Xunit;

namespace Cvolo.Bindgen.Tests;

public sealed class NativeLinkPlanTests
{
    [Theory]
    [InlineData("./native/libexample.a", "file", "./native/libexample.a")]
    [InlineData("./native libs/libexample.so", "file", "./native libs/libexample.so")]
    [InlineData("native\\example.lib", "file", "native\\example.lib")]
    [InlineData("example.lib", "search", "example")]
    [InlineData("example.so", "search", "example")]
    [InlineData(null, "search", "example")]
    [InlineData(" ", "search", "example")]
    public void DescribesDirectImportWithoutChangingGeneratedSources(string? linuxPath, string kind, string value)
    {
        var model = new BindingModel("example.h", "clang");
        model.Metadata["target"] = "x86_64-unknown-linux-gnu";
        model.Add(new FunctionDeclaration("add", new PrimitiveType(PrimitiveKind.Int), []));
        var request = new BindingRequest
        {
            InputPath = "example.h",
            OutputDirectory = "unused",
            Namespace = "Example",
            LibraryWinPath = "./native/example.lib",
            LibraryLinuxPath = linuxPath,
            LibraryMacPath = "System"
        };
        var profile = new CHeaderProfileProvider().Create();
        var emitter = new CvoloPackageEmitter();
        var diagnostics = new DiagnosticBag();
        var plain = emitter.Emit(model, request, profile, diagnostics);
        var planned = emitter.Emit(model, request with { EmitNativeLinkPlan = true }, profile, diagnostics);

        Assert.False(diagnostics.HasErrors);
        Assert.DoesNotContain(plain.Files, file => file.RelativePath == "native-link-plan.json");
        Assert.Equal(plain.Files.ToArray(), planned.Files.Where(file => file.RelativePath != "native-link-plan.json").ToArray());
        using var document = JsonDocument.Parse(planned.Files.Single(file => file.RelativePath == "native-link-plan.json").Content);
        Assert.Equal(1, document.RootElement.GetProperty("version").GetInt32());
        Assert.Equal("x86_64-unknown-linux-gnu", document.RootElement.GetProperty("target").GetString());
        var import = Assert.Single(document.RootElement.GetProperty("imports").EnumerateArray());
        Assert.Equal("example", import.GetProperty("library").GetString());
        Assert.Equal("file", import.GetProperty("windows").GetProperty("kind").GetString());
        Assert.Equal("./native/example.lib", import.GetProperty("windows").GetProperty("value").GetString());
        Assert.Equal("search", import.GetProperty("macos").GetProperty("kind").GetString());
        Assert.Equal("System", import.GetProperty("macos").GetProperty("value").GetString());
        Assert.Equal(kind, import.GetProperty("linux").GetProperty("kind").GetString());
        Assert.Equal(value, import.GetProperty("linux").GetProperty("value").GetString());
    }

    [Theory]
    [InlineData(null, null, null)]
    [InlineData(null, "aarch64-unknown-linux-gnu", "aarch64-unknown-linux-gnu")]
    [InlineData("x86_64-pc-windows-msvc", "aarch64-unknown-linux-gnu", "x86_64-pc-windows-msvc")]
    public void PrefersModelTargetAndPreservesUnknownTarget(string? modelTarget, string? requestedTarget, string? expectedTarget)
    {
        var model = new BindingModel("example.h", "clang");
        if (modelTarget is not null)
        {
            model.Metadata["target"] = modelTarget;
        }

        var request = new BindingRequest
        {
            InputPath = "example.h",
            OutputDirectory = "unused",
            Target = requestedTarget,
            EmitNativeLinkPlan = true
        };
        var diagnostics = new DiagnosticBag();
        var output = new CvoloPackageEmitter().Emit(model, request, new CHeaderProfileProvider().Create(), diagnostics);

        Assert.False(diagnostics.HasErrors);
        using var document = JsonDocument.Parse(output.Files.Single(file => file.RelativePath == "native-link-plan.json").Content);
        Assert.Equal(expectedTarget, document.RootElement.GetProperty("target").GetString());
    }

    [Fact]
    public void EmitsNoImportsForTypesOnly()
    {
        var model = new BindingModel("example.h", "clang");
        model.Add(new ConstantDeclaration("VERSION", "1", new PrimitiveType(PrimitiveKind.Int)));
        var request = new BindingRequest { InputPath = "example.h", OutputDirectory = "unused", EmitNativeLinkPlan = true };
        var diagnostics = new DiagnosticBag();
        var result = new CvoloPackageEmitter().Emit(model, request, new CHeaderProfileProvider().Create(), diagnostics);

        Assert.False(diagnostics.HasErrors);
        using var document = JsonDocument.Parse(result.Files.Single(file => file.RelativePath == "native-link-plan.json").Content);
        Assert.Empty(document.RootElement.GetProperty("imports").EnumerateArray());
    }

    [Fact]
    public async Task PipelineIncludesOnlyRetainedDirectImportsWithoutWritingDuringInspection()
    {
        var directory = Directory.CreateTempSubdirectory("cvolo-bindgen-native-link-plan-").FullName;
        try
        {
            var header = Path.Combine(directory, "example.h");
            var output = Path.Combine(directory, "generated");
            await File.WriteAllTextAsync(header, "int add(int a, int b);\nextern int counter;\n");
            var request = new BindingRequest
            {
                InputPath = header,
                OutputDirectory = output,
                Api = "c",
                Target = "x86_64-unknown-linux-gnu",
                LibraryName = "example",
                LibraryLinuxPath = "./libexample.a",
                EmitNativeLinkPlan = true,
                Symbols = "counter",
                EmitWrappers = false
            };
            var pipeline = new BindingPipeline(new BindingSourceRegistry([new ClangBindingSource()]),
                new BindingProfileRegistry([new CHeaderProfileProvider()]), new CvoloPackageEmitter());
            var result = await pipeline.RunAsync(request, writeOutput: false);

            Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.Message)));
            Assert.False(Directory.Exists(output));
            Assert.Empty(result.Model!.Functions);
            Assert.Single(result.Model.Globals);
            using var document = JsonDocument.Parse(result.Output!.Files.Single(file => file.RelativePath == "native-link-plan.json").Content);
            var import = Assert.Single(document.RootElement.GetProperty("imports").EnumerateArray());
            Assert.Equal("./libexample.a", import.GetProperty("linux").GetProperty("value").GetString());

            var generated = await pipeline.RunAsync(request, writeOutput: true);
            Assert.True(generated.Success);
            Assert.True(File.Exists(Path.Combine(output, "native-link-plan.json")));
            var regenerated = await pipeline.RunAsync(request with { EmitNativeLinkPlan = false }, writeOutput: true);
            Assert.True(regenerated.Success);
            Assert.False(File.Exists(Path.Combine(output, "native-link-plan.json")));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
