using Cvolo.Bindgen.Clang;
using Cvolo.Bindgen.Clang.Profiles;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Output;
using Cvolo.Bindgen.Core.Pipeline;
using Cvolo.Bindgen.Core.Profiles;
using Cvolo.Bindgen.Core.Sources;
using Xunit;

namespace Cvolo.Bindgen.Tests;

public sealed class PipelineExtensionTests
{
    [Fact]
    public async Task RegisteredStagesRunInPhaseOrderAndAreNotSharedWithEarlierRegistrations()
    {
        var initial = new BindingPipelineExtensions();
        var first = initial.WithModelStage(new MetadataStage("first"));
        var extended = first.WithModelStage(new MetadataStage("second"))
            .WithOutputStage(new ReportStage("first.txt"))
            .WithOutputStage(new ReportStage("second.txt"));

        var request = CreateRequest();
        var original = await CreatePipeline(initial).RunAsync(request, writeOutput: false);
        var partial = await CreatePipeline(first).RunAsync(request, writeOutput: false);
        var pipeline = CreatePipeline(extended);
        var result = await pipeline.RunAsync(request, writeOutput: false);
        var repeated = await pipeline.RunAsync(request, writeOutput: false);

        Assert.True(original.Success);
        Assert.True(partial.Success);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        Assert.True(repeated.Success);
        Assert.False(original.Model!.Metadata.ContainsKey("test.extension"));
        Assert.Equal("first", partial.Model!.Metadata["test.extension"]);
        Assert.Equal("first,second", result.Model!.Metadata["test.extension"]);
        Assert.Equal("first,second", repeated.Model!.Metadata["test.extension"]);
        Assert.DoesNotContain(partial.Output!.Files, file => file.RelativePath == "first.txt");
        Assert.Equal("first,second", result.Output!.Files.Single(file => file.RelativePath == "first.txt").Content);
        Assert.Equal("first,second", result.Output.Files.Single(file => file.RelativePath == "second.txt").Content);
        Assert.Equal(new[] { "first.txt", "second.txt" }, result.Output.Files.TakeLast(2).Select(file => file.RelativePath));
        Assert.Equal(result.Output.Files, repeated.Output!.Files);
        Assert.Equal(original.Output!.Files.Single(file => file.RelativePath == "FixtureNative.cvl").Content,
            result.Output.Files.Single(file => file.RelativePath == "FixtureNative.cvl").Content);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExtensionErrorsStopLaterStagesAndPreventWriting(bool modelError)
    {
        var directory = Directory.CreateTempSubdirectory("bindgen-stage-error-").FullName;
        try
        {
            var report = new ReportStage("not-written.txt");
            var extensions = new BindingPipelineExtensions();
            if (modelError)
                extensions = extensions.WithModelStage(new FailingModelStage()).WithModelStage(new MetadataStage("not-run"));
            else
                extensions = extensions.WithOutputStage(new FailingOutputStage());

            extensions = extensions.WithOutputStage(report);
            var result = await CreatePipeline(extensions).RunAsync(CreateRequest() with { OutputDirectory = directory });
            Assert.False(result.Success);
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.ToolFailure && diagnostic.Message == "Extension rejected generation.");
            Assert.NotNull(result.Model);
            Assert.False(result.Model.Metadata.ContainsKey("test.extension"));
            Assert.NotNull(result.Output);
            Assert.DoesNotContain(result.Output.Files, file => file.RelativePath == "not-written.txt");
            Assert.Empty(Directory.EnumerateFileSystemEntries(directory));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>
    /// Uses a real C header so both mandatory emission and optional
    /// extensions are exercised without replacing the native pipeline.
    /// </summary>
    private static BindingRequest CreateRequest()
    {
        return new BindingRequest
        {
            InputPath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Clang", "Functions", "typed_handles.h"),
            OutputDirectory = "unused",
            Namespace = "Fixture",
            Target = "x86_64-unknown-linux-gnu",
            Symbols = "create_database;close_database",
            TypedHandles = true
        };
    }

    private static BindingPipeline CreatePipeline(BindingPipelineExtensions extensions)
    {
        return new BindingPipeline(new BindingSourceRegistry([new ClangBindingSource()]),
            new BindingProfileRegistry([new CHeaderProfileProvider()]), new CvoloPackageEmitter(), extensions);
    }

    private sealed class MetadataStage(string marker) : IBindingModelStage
    {
        public BindingModel Transform(BindingModel model, BindingRequest request, BindingProfile profile, DiagnosticBag diagnostics)
        {
            model.Metadata["test.extension"] = model.Metadata.TryGetValue("test.extension", out var previous)
                ? previous + "," + marker
                : marker;

            return model;
        }
    }

    private sealed class ReportStage(string path) : IBindingOutputStage
    {
        public void Append(BindingModel model, BindingRequest request, BindingProfile profile, DiagnosticBag diagnostics, OutputPackage output)
        {
            Assert.Contains(output.Files, file => file.RelativePath == "FixtureNative.cvl");
            Assert.Contains(output.Files, file => file.RelativePath == "typed-handles.cvl");
            output.Add(path, model.Metadata["test.extension"]);
        }
    }

    private sealed class FailingModelStage : IBindingModelStage
    {
        public BindingModel Transform(BindingModel model, BindingRequest request, BindingProfile profile, DiagnosticBag diagnostics)
        {
            diagnostics.Error(DiagnosticIds.ToolFailure, "Extension rejected generation.");
            return model;
        }
    }

    private sealed class FailingOutputStage : IBindingOutputStage
    {
        public void Append(BindingModel model, BindingRequest request, BindingProfile profile, DiagnosticBag diagnostics, OutputPackage output)
        {
            diagnostics.Error(DiagnosticIds.ToolFailure, "Extension rejected generation.");
        }
    }
}
