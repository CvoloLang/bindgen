using Cvolo.Bindgen.Clang;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Mapping;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Types;
using Cvolo.Bindgen.Core.Pipeline;
using Xunit;

namespace Cvolo.Bindgen.Tests;

public sealed class TargetAbiTests
{
    [Theory]
    [InlineData("x86_64-unknown-linux-gnu", "long", "ulong")]
    [InlineData("x86_64-pc-windows-msvc", "int", "uint")]
    [InlineData("i686-unknown-linux-gnu", "int", "uint")]
    public async Task MapsActualFastIntegerTypedefsFromIncludedHeader(string target, string signed, string unsigned)
    {
        var directory = Directory.CreateTempSubdirectory("cvolo-bindgen-abi-").FullName;
        try
        {
            var types = Path.Combine(directory, "types.h");
            await File.WriteAllTextAsync(types, """
                typedef signed long native_signed;
                typedef native_signed int_fast16_t;
                typedef unsigned long uint_fast32_t;
                """);

            var input = Path.Combine(directory, "api.h");
            await File.WriteAllTextAsync(input, """
                #include "types.h"
                int_fast16_t convert(uint_fast32_t value);
                """);

            var request = new BindingRequest { InputPath = input, OutputDirectory = directory, Target = target };
            var diagnostics = new DiagnosticBag();
            var model = await new ClangBindingSource().ReadAsync(request, diagnostics);
            var function = Assert.Single(model.Functions);
            var mapper = new CAbiTypeMapper();

            Assert.Equal(signed, mapper.Map(function.ReturnType, model, TypeUsage.Return, diagnostics).Text);
            Assert.Equal(unsigned, mapper.Map(Assert.Single(function.Parameters).Type, model, TypeUsage.Parameter, diagnostics).Text);
            Assert.False(diagnostics.HasErrors);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("2")]
    [InlineData("16")]
    public void RejectsUnverifiedLongWidth(string? width)
    {
        var model = new BindingModel("test.h", "clang");
        if (width is not null)
        {
            model.Metadata["sizeof.long"] = width;
        }

        var diagnostics = new DiagnosticBag();
        new CAbiTypeMapper().Map(new PrimitiveType(PrimitiveKind.Long), model, TypeUsage.Parameter, diagnostics);
        Assert.Contains(diagnostics.Items, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedType &&
            diagnostic.Severity == BindgenDiagnosticSeverity.Error);
    }

    [Fact]
    public void RejectsFastIntegerWithoutNativeTypedef()
    {
        var model = new BindingModel("test.h", "clang");
        var diagnostics = new DiagnosticBag();

        new CAbiTypeMapper().Map(new NamedType("int_fast16_t"), model, TypeUsage.Parameter, diagnostics);
        Assert.Contains(diagnostics.Items, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedType &&
            diagnostic.Severity == BindgenDiagnosticSeverity.Error);
    }
}
