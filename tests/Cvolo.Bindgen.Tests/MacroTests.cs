using Cvolo.Bindgen.Clang;
using Cvolo.Bindgen.Clang.Profiles;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Output;
using Cvolo.Bindgen.Core.Pipeline;
using Cvolo.Bindgen.Core.Profiles;
using Cvolo.Bindgen.Core.Sources;
using Xunit;

namespace Cvolo.Bindgen.Tests;

public sealed class MacroTests
{
    [Fact]
    public async Task PreservesMacroIdentifiersAndQuotedTextWhenNormalizingSuffixes()
    {
        var input = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Clang", "Macros", "suffixes.h");
        var request = new BindingRequest { InputPath = input, OutputDirectory = "unused", Namespace = "Fixture", Target = "x86_64-unknown-linux-gnu" };
        var pipeline = new BindingPipeline(new BindingSourceRegistry([new ClangBindingSource()]),
            new BindingProfileRegistry([new CHeaderProfileProvider()]), new CvoloPackageEmitter());
        var result = await pipeline.RunAsync(request, writeOutput: false);

        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Select(d => d.Message)));
        Assert.NotNull(result.Model);
        Assert.NotNull(result.Output);

        Assert.Equal("42ULL", result.Model.Constants.Single(c => c.NativeName == "FULL_VALUE").Value);
        Assert.Equal("FULL_VALUE", result.Model.Constants.Single(c => c.NativeName == "FULL_ALIAS").Value);
        Assert.Equal("\"FULL_VALUE\"", result.Model.Constants.Single(c => c.NativeName == "FULL_TEXT").Value);
        Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedMacro);

        var constants = result.Output.Files.Single(file => file.RelativePath == "FixtureConstants.cvl").Content;
        Assert.Contains("public global ulong FullValue = 42UL;", constants);
        Assert.Contains("public global ulong FullAlias = 42;", constants);
        Assert.Contains("public global ulong ReverseSuffix = 43UL;", constants);
        Assert.Contains("public global ulong HexSuffix = 0x2aUL;", constants);
        Assert.Contains("public global long SignedSuffix = 44L;", constants);
        Assert.Contains("public global string FullText = \"FULL_VALUE\";", constants);
        Assert.Contains("public global string NullText = \"NULL\";", constants);
        Assert.Contains("public global string TextAlias = \"FULL_VALUE\";", constants);
        Assert.Contains("public global string SuffixText = \"FULL_VALUE + 42ULL\";", constants);
    }

    [Theory]
    [InlineData("OctalMode", "int", "493")]
    [InlineData("OctalNegative", "int", "-8")]
    [InlineData("OctalWide", "long", "63L")]
    [InlineData("OctalAlias", "int", "493")]
    [InlineData("OctalSum", "int", "15")]
    [InlineData("OctalMask", "int", "11")]
    [InlineData("OctalReference", "int", "45")]
    [InlineData("DecimalMode", "int", "755")]
    [InlineData("HexMode", "uint", "0x755")]
    public async Task PreservesOctalMacroValues(string name, string type, string value)
    {
        var input = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Clang", "Macros", "octal.h");
        var request = new BindingRequest { InputPath = input, OutputDirectory = "unused", Namespace = "Fixture", Target = "x86_64-unknown-linux-gnu" };
        var pipeline = new BindingPipeline(new BindingSourceRegistry([new ClangBindingSource()]),
            new BindingProfileRegistry([new CHeaderProfileProvider()]), new CvoloPackageEmitter());
        var result = await pipeline.RunAsync(request, writeOutput: false);

        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Select(d => d.Message)));
        Assert.NotNull(result.Model);
        Assert.NotNull(result.Output);
        Assert.Equal("0755", result.Model.Constants.Single(constant => constant.NativeName == "OCTAL_MODE").Value);
        Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedMacro);

        var constants = result.Output.Files.Single(file => file.RelativePath == "FixtureConstants.cvl").Content;
        Assert.Contains($"public global {type} {name} = {value};", constants);
    }
}
