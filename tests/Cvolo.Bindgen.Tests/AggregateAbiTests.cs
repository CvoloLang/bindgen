using Cvolo.Bindgen.Clang;
using Cvolo.Bindgen.Clang.Profiles;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Output;
using Cvolo.Bindgen.Core.Pipeline;
using Cvolo.Bindgen.Core.Profiles;
using Cvolo.Bindgen.Core.Sources;
using Xunit;

namespace Cvolo.Bindgen.Tests;

public sealed class AggregateAbiTests
{
    [Theory]
    [InlineData("x86_64-unknown-linux-gnu", "int a; int b;", true)]
    [InlineData("x86_64-unknown-linux-gnu", "int a; int b; int c; int d; int e; int f; int g;", true)]
    [InlineData("x86_64-unknown-linux-gnu", "signed char a; unsigned short b; int c;", true)]
    [InlineData("x86_64-unknown-linux-gnu", "int a; int b; int c;", false)]
    [InlineData("x86_64-unknown-linux-gnu", "long a; long b;", false)]
    [InlineData("x86_64-unknown-linux-gnu", "float a; float b;", false)]
    [InlineData("x86_64-pc-windows-msvc", "int a; int b;", false)]
    [InlineData("i686-unknown-linux-gnu", "int a; int b;", false)]
    public async Task AdmitsOnlyVerifiedNativeAggregateSignatures(string target, string fields, bool supported)
    {
        var directory = Directory.CreateTempSubdirectory("cvolo-bindgen-aggregate-test-").FullName;
        try
        {
            var input = Path.Combine(directory, "aggregate.h");
            await File.WriteAllTextAsync(input, $$"""
                typedef struct { {{fields}} } native_record;
                typedef native_record record_alias;
                record_alias roundtrip(record_alias value);
                int inspect_record(native_record* value);
                """);

            var request = new BindingRequest { InputPath = input, OutputDirectory = directory, Namespace = "Fixture", Target = target };
            var pipeline = new BindingPipeline(new BindingSourceRegistry([new ClangBindingSource()]),
                new BindingProfileRegistry([new CHeaderProfileProvider()]), new CvoloPackageEmitter());

            var strict = await pipeline.RunAsync(request, writeOutput: false);
            Assert.Equal(supported, strict.Success);
            if (!supported)
            {
                Assert.Contains(strict.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedLayout &&
                    diagnostic.Message.Contains("'roundtrip'"));
            }

            var partial = await pipeline.RunAsync(request with { AllowPartial = true }, writeOutput: false);
            Assert.True(partial.Success);
            var api = partial.Output!.Files.Single(file => file.RelativePath == "FixtureApi.cvl").Content;
            Assert.Contains("InspectRecord(", api);
            Assert.Equal(supported, api.Contains("Roundtrip("));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("typedef struct __attribute__((packed)) { int a; int b; } native_record;", "")]
    [InlineData("typedef struct __attribute__((aligned(8))) { int a; int b; } native_record;", "")]
    [InlineData("typedef union __attribute__((packed)) { int a; int b; } native_record;", "")]
    [InlineData("typedef union { float a; float b; } native_record;", "")]
    [InlineData("typedef union { int a[3]; } native_record;", "")]
    [InlineData("typedef struct { int a; int b; } native_record;", "__attribute__((ms_abi))")]
    public async Task RejectsNonDefaultLayoutOrCallingConvention(string declaration, string convention)
    {
        var directory = Directory.CreateTempSubdirectory("cvolo-bindgen-aggregate-test-").FullName;
        try
        {
            var input = Path.Combine(directory, "aggregate.h");
            await File.WriteAllTextAsync(input, $"{declaration}\nnative_record {convention} roundtrip(native_record value);");
            var request = new BindingRequest { InputPath = input, OutputDirectory = directory, Target = "x86_64-unknown-linux-gnu" };
            var pipeline = new BindingPipeline(new BindingSourceRegistry([new ClangBindingSource()]),
                new BindingProfileRegistry([new CHeaderProfileProvider()]), new CvoloPackageEmitter());

            var result = await pipeline.RunAsync(request, writeOutput: false);

            Assert.False(result.Success);
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedLayout &&
                diagnostic.Message.Contains("'roundtrip'"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
