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
    [Theory]
    [InlineData("x86_64-unknown-linux-gnu", "ulong", "18446744073709551615")]
    [InlineData("x86_64-pc-windows-msvc", "uint", "4294967295")]
    [InlineData("aarch64-unknown-linux-gnu", "ulong", "18446744073709551615")]
    public async Task EvaluatesIntegerExpressionsWithClang(string target, string nativeUnsignedLong, string longMask)
    {
        var input = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Clang", "Macros", "integer_expressions.h");
        var request = new BindingRequest { InputPath = input, OutputDirectory = "unused", Namespace = "Fixture", Target = target };
        var pipeline = new BindingPipeline(new BindingSourceRegistry([new ClangBindingSource()]),
            new BindingProfileRegistry([new CHeaderProfileProvider()]), new CvoloPackageEmitter());
        var result = await pipeline.RunAsync(request, writeOutput: false);

        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Select(d => d.Message)));
        Assert.NotNull(result.Model);
        Assert.NotNull(result.Output);

        var ungrouped = result.Model.Constants.Single(constant => constant.NativeName == "UNGROUPED");
        Assert.Equal("(BASE * 3)", ungrouped.Value);
        Assert.Equal("7", ungrouped.EvaluatedValue);
        var constants = result.Output.Files.Single(file => file.RelativePath == "FixtureConstants.cvl").Content;
        Assert.Contains("public global int Base = 3;", constants);
        Assert.Contains("public global int Ungrouped = 7;", constants);
        Assert.Contains("public global int Grouped = 9;", constants);
        Assert.Contains("public global int Paren = 3;", constants);
        Assert.Contains("public global uint UnsignedMask = 4294967295;", constants);
        Assert.Contains("public global uint Wrap = 0;", constants);
        Assert.Contains($"public global {nativeUnsignedLong} WideMask = {longMask};", constants);
        Assert.Contains($"public global {nativeUnsignedLong} WideShift = 2147483648;", constants);
        Assert.Contains("public global ulong HugeMask = 18446744073709551615;", constants);
        Assert.Contains("public global int Mixed = 0;", constants);
        Assert.Contains("public global int Continued = 3;", constants);
        Assert.Contains("public global int ValidAfter = 12;", constants);
        Assert.Contains("public global string TextAlias = \"value\";", constants);

        foreach (var name in new[] { "OVERFLOW", "BAD_SHIFT", "BAD_DIVISION", "BAD_ALIAS" })
        {
            Assert.DoesNotContain(result.Model.Constants, constant => constant.NativeName == name);
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedMacro &&
                diagnostic.Message.Contains($"'{name}'") && diagnostic.Message.Contains("Clang"));
        }

        Assert.DoesNotContain(result.Model.Constants, constant => constant.NativeName is "FUNCTION" or "ALIAS_FUNCTION");
        Assert.DoesNotContain("public global int Overflow", constants);
        Assert.DoesNotContain("public global int BadShift", constants);
    }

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
