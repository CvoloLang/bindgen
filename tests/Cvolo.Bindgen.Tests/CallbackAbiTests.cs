using Cvolo.Bindgen.Clang;
using Cvolo.Bindgen.Clang.Profiles;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Output;
using Cvolo.Bindgen.Core.Pipeline;
using Cvolo.Bindgen.Core.Profiles;
using Cvolo.Bindgen.Core.Sources;
using Xunit;

namespace Cvolo.Bindgen.Tests;

public sealed class CallbackAbiTests
{
    [Theory]
    [InlineData("typedef void (*callback)(pair_alias value); void register_callback(callback cb);", "callback")]
    [InlineData("typedef pair (*callback)(int value); void register_callback(callback cb);", "callback")]
    [InlineData("void register_callback(void (*cb)(pair value));", "register_callback")]
    [InlineData("struct holder { pair (*cb)(int value); }; void use_holder(struct holder* value);", "holder_cb_proc")]
    [InlineData("typedef void (*callback)(union number value);", "callback")]
    public async Task RejectsUnverifiedCallbackAggregatesInStrictMode(string declaration, string diagnosticName)
    {
        var directory = Directory.CreateTempSubdirectory("cvolo-bindgen-callback-").FullName;
        try
        {
            var input = Path.Combine(directory, "api.h");
            await File.WriteAllTextAsync(input, $$"""
                typedef struct { int a; int b; } pair;
                typedef pair pair_alias;
                union number { int a; float b; };
                {{declaration}}
                """);

            var request = new BindingRequest { InputPath = input, OutputDirectory = directory, Target = "x86_64-unknown-linux-gnu" };
            var pipeline = new BindingPipeline(new BindingSourceRegistry([new ClangBindingSource()]),
                new BindingProfileRegistry([new CHeaderProfileProvider()]), new CvoloPackageEmitter());

            var result = await pipeline.RunAsync(request, writeOutput: false);
            Assert.False(result.Success);
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedLayout &&
                diagnostic.Severity == BindgenDiagnosticSeverity.Error &&
                diagnostic.Message.Contains($"'{diagnosticName}'") &&
                diagnostic.Message.Contains("callback"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("typedef void (*callback)(pair_alias value); void register_callback(callback cb);", "callback,register_callback")]
    [InlineData("typedef pair (*callback)(int value); void register_callback(callback cb);", "callback,register_callback")]
    [InlineData("void register_callback(void (*cb)(pair value));", "register_callback")]
    [InlineData("struct holder { pair (*cb)(int value); }; void use_holder(struct holder* value);", "holder_cb_proc,holder,use_holder")]
    [InlineData("typedef void (*callback)(union number value);", "callback")]
    [InlineData("typedef void (*callback)(pair value); typedef callback alias; typedef alias* slot; struct holder { slot cb; }; void use_holder(struct holder* value);", "callback,alias,slot,holder,use_holder")]
    [InlineData("typedef void (*callback)(pair value); union holder { callback cb; int value; }; void use_holder(union holder* value);", "callback,holder,use_holder")]
    [InlineData("typedef void (*callback)(pair value); typedef void (*outer)(callback value); void register_callback(outer cb);", "callback,outer,register_callback")]
    public async Task OmitsUnsupportedCallbacksAndDependentsInPartialMode(string declaration, string omittedNames)
    {
        var directory = Directory.CreateTempSubdirectory("cvolo-bindgen-callback-").FullName;
        try
        {
            var input = Path.Combine(directory, "api.h");
            await File.WriteAllTextAsync(input, $$"""
                typedef struct { int a; int b; } pair;
                typedef pair pair_alias;
                union number { int a; float b; };
                {{declaration}}
                typedef int (*safe_callback)(pair* value);
                void register_safe(safe_callback cb);
                int add(int a, int b);
                """);

            var request = new BindingRequest { InputPath = input, OutputDirectory = directory, Namespace = "Fixture", Target = "x86_64-unknown-linux-gnu", AllowPartial = true };
            var pipeline = new BindingPipeline(new BindingSourceRegistry([new ClangBindingSource()]),
                new BindingProfileRegistry([new CHeaderProfileProvider()]), new CvoloPackageEmitter());
            var result = await pipeline.RunAsync(request, writeOutput: false);

            Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Select(d => d.Message)));
            Assert.NotNull(result.Output);
            Assert.NotNull(result.Model);
            foreach (var name in omittedNames.Split(','))
            {
                Assert.DoesNotContain(result.Model.Declarations, item => item.NativeName == name);
                Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.PartialAbiSkipped &&
                    diagnostic.Severity == BindgenDiagnosticSeverity.Warning && diagnostic.Message.Contains($"'{name}'"));
            }

            Assert.Contains(result.Model.Callbacks, callback => callback.NativeName == "safe_callback");
            Assert.Contains(result.Model.Functions, function => function.NativeName == "register_safe");
            Assert.Contains(result.Model.Functions, function => function.NativeName == "add");
            var types = result.Output.Files.Single(file => file.RelativePath == "FixtureTypes.cvl").Content;
            Assert.Contains("delegate int SafeCallback(", types);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task RetainsCallbacksWithRecordPointers()
    {
        var directory = Directory.CreateTempSubdirectory("cvolo-bindgen-callback-").FullName;
        try
        {
            var input = Path.Combine(directory, "api.h");
            await File.WriteAllTextAsync(input, """
                typedef struct { int a; int b; } pair;
                typedef pair* pair_pointer;
                typedef int (*callback)(pair_pointer value);
                void register_callback(callback cb);
                """);

            var request = new BindingRequest { InputPath = input, OutputDirectory = directory, Namespace = "Fixture", Target = "x86_64-unknown-linux-gnu" };
            var pipeline = new BindingPipeline(new BindingSourceRegistry([new ClangBindingSource()]),
                new BindingProfileRegistry([new CHeaderProfileProvider()]), new CvoloPackageEmitter());
            var result = await pipeline.RunAsync(request, writeOutput: false);

            Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Select(d => d.Message)));
            var types = result.Output!.Files.Single(file => file.RelativePath == "FixtureTypes.cvl").Content;
            Assert.Contains("delegate int Callback(PairPointer arg0);", types);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
