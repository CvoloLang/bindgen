using Cvolo.Bindgen.Clang;
using Cvolo.Bindgen.Clang.Profiles;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Models.Types;
using Cvolo.Bindgen.Core.Output;
using Cvolo.Bindgen.Core.Pipeline;
using Cvolo.Bindgen.Core.Profiles;
using Cvolo.Bindgen.Core.Sources;
using Xunit;

namespace Cvolo.Bindgen.Tests;

public sealed class MacroTests
{
    [Theory]
    [InlineData("x86_64-unknown-linux-gnu", PrimitiveKind.ULong, "ulong", "UL")]
    [InlineData("x86_64-pc-windows-msvc", PrimitiveKind.ULongLong, "ulong", "UL")]
    [InlineData("aarch64-unknown-linux-gnu", PrimitiveKind.ULong, "ulong", "UL")]
    [InlineData("i686-unknown-linux-gnu", PrimitiveKind.UInt, "uint", "U")]
    public async Task NumericMacroResultTypesCanDifferFromOperandCategories(string target, PrimitiveKind sizeKind, string sizeType, string sizeSuffix)
    {
        var input = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Clang", "Macros", "mixed_numeric_values.h");
        var request = new BindingRequest { InputPath = input, OutputDirectory = "unused", Namespace = "Fixture", Target = target };
        var pipeline = new BindingPipeline(new BindingSourceRegistry([new ClangBindingSource()]),
            new BindingProfileRegistry([new CHeaderProfileProvider()]), new CvoloPackageEmitter());
        var result = await pipeline.RunAsync(request, writeOutput: false);

        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        Assert.NotNull(result.Model);
        Assert.NotNull(result.Output);

        var expected = new (string NativeName, string Name, PrimitiveKind Kind, string Type, string Value, string Literal)[]
        {
            ("FLOAT_CAST", "FloatCast", PrimitiveKind.Float, "float", "2.0", "2.0f"),
            ("DOUBLE_CAST", "DoubleCast", PrimitiveKind.Double, "double", "3.0", "3.0"),
            ("TYPEDEF_CAST", "TypedefCast", PrimitiveKind.Float, "float", "5.0", "5.0f"),
            ("FLOAT_CAST_ALIAS", "FloatCastAlias", PrimitiveKind.Float, "float", "2.0", "2.0f"),
            ("INTEGER_CAST", "IntegerCast", PrimitiveKind.Int, "int", "3", "3"),
            ("INTEGER_CAST_ALIAS", "IntegerCastAlias", PrimitiveKind.Int, "int", "3", "3"),
            ("FLOAT_SIZE", "FloatSize", sizeKind, sizeType, "4", "4" + sizeSuffix),
            ("FLOAT_CONDITIONAL", "FloatConditional", PrimitiveKind.Float, "float", "0.25", "0.25f"),
            ("MIXED_CONDITIONAL", "MixedConditional", PrimitiveKind.Double, "double", "2.0", "2.0"),
            ("AFTER_INVALID", "AfterInvalid", PrimitiveKind.Float, "float", "7.0", "7.0f")
        };

        var constants = result.Output.Files.Single(file => file.RelativePath == "FixtureConstants.cvl").Content;
        foreach (var (nativeName, name, kind, type, value, literal) in expected)
        {
            var constant = Assert.Single(result.Model.Constants, item => item.NativeName == nativeName);
            Assert.Equal(new PrimitiveType(kind), constant.Type);
            Assert.Equal(value, constant.EvaluatedValue);
            Assert.Contains($"public global {type} {name} = {literal};", constants);
            Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedMacro &&
                diagnostic.Message.Contains($"'{nativeName}'"));
        }

        foreach (var name in new[] { "BAD_FLOAT_CAST", "BAD_LITERAL_CAST", "FLOAT_COMPARISON", "LONG_DOUBLE_VALUE", "NONFINITE_VALUE" })
        {
            Assert.DoesNotContain(result.Model.Constants, item => item.NativeName == name);
            Assert.Single(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedMacro &&
                diagnostic.Message.Contains($"'{name}'"));
        }
    }

    [Theory]
    [InlineData("x86_64-unknown-linux-gnu", PrimitiveKind.ULong, PrimitiveKind.Long, PrimitiveKind.ULong, "18446744073709551615", "ulong", "UL", 8)]
    [InlineData("x86_64-pc-windows-msvc", PrimitiveKind.ULongLong, PrimitiveKind.LongLong, PrimitiveKind.ULongLong, "18446744073709551615", "ulong", "UL", 8)]
    [InlineData("aarch64-unknown-linux-gnu", PrimitiveKind.ULong, PrimitiveKind.Long, PrimitiveKind.ULong, "18446744073709551615", "ulong", "UL", 8)]
    [InlineData("i686-unknown-linux-gnu", PrimitiveKind.ULongLong, PrimitiveKind.LongLong, PrimitiveKind.UInt, "4294967295", "uint", "U", 4)]
    public async Task ResolvesIncludedAndStandardMacroDependencies(string target, PrimitiveKind uint64Kind, PrimitiveKind int64Kind, PrimitiveKind sizeKind, string sizeMax, string sizeType, string sizeSuffix, int pointerSize)
    {
        var input = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Clang", "Macros", "included_constants.h");
        // Clang's freestanding stdint.h supplies target-specific definitions
        // without requiring host libc or cross-target system SDK headers.
        var request = new BindingRequest { InputPath = input, OutputDirectory = "unused", Namespace = "Fixture", Target = target, ClangArgs = "-ffreestanding" };
        var pipeline = new BindingPipeline(new BindingSourceRegistry([new ClangBindingSource()]),
            new BindingProfileRegistry([new CHeaderProfileProvider()]), new CvoloPackageEmitter());
        var result = await pipeline.RunAsync(request, writeOutput: false);

        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        Assert.NotNull(result.Model);
        Assert.NotNull(result.Output);

        var constants = result.Output.Files.Single(file => file.RelativePath == "FixtureConstants.cvl").Content;
        foreach (var (nativeName, name, kind, type, value, literal) in new[]
        {
            ("LOCAL_CHAIN", "LocalChain", PrimitiveKind.Int, "int", "26", "26"),
            ("LOCAL_FLOAT", "LocalFloat", PrimitiveKind.Float, "float", "0.75", "0.75f"),
            ("LOCAL_MAX32", "LocalMax32", PrimitiveKind.UInt, "uint", "4294967295", "4294967295U"),
            ("LOCAL_MAX64", "LocalMax64", uint64Kind, "ulong", "18446744073709551615", "18446744073709551615UL"),
            ("LOCAL_MIN64", "LocalMin64", int64Kind, "long", "-9223372036854775808", "(-9223372036854775807L - 1L)"),
            ("LOCAL_SIZE_MAX", "LocalSizeMax", sizeKind, sizeType, sizeMax, sizeMax + sizeSuffix),
            ("LOCAL_UINT64", "LocalUint64", uint64Kind, "ulong", "65535", "65535UL"),
            ("LOCAL_INT64", "LocalInt64", int64Kind, "long", "42", "42L"),
            ("LOCAL_UINT32", "LocalUint32", PrimitiveKind.UInt, "uint", "4000000000", "4000000000U"),
            ("LOCAL_MAX", "LocalMax", uint64Kind, "ulong", "99", "99UL"),
            ("LOCAL_BUILTIN", "LocalBuiltin", PrimitiveKind.Int, "int", pointerSize.ToString(System.Globalization.CultureInfo.InvariantCulture), pointerSize.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            ("LOCAL_AFTER", "LocalAfter", PrimitiveKind.Int, "int", "17", "17")
        })
        {
            var constant = result.Model.Constants.SingleOrDefault(item => item.NativeName == nativeName);
            Assert.True(constant is not null, $"Missing {nativeName}: {string.Join("; ", result.Diagnostics.Select(diagnostic => diagnostic.Message))}");
            Assert.Equal(new PrimitiveType(kind), constant.Type);
            Assert.Equal(value, constant.EvaluatedValue);
            Assert.Contains($"public global {type} {name} = {literal};", constants);
        }

        Assert.Contains("public string LocalText()", constants);
        Assert.Contains("    return \"included text\";", constants);
        Assert.DoesNotContain("public global string LocalText", constants);
        Assert.Equal("UINT64_C(0xffff)", result.Model.Constants.Single(item => item.NativeName == "LOCAL_UINT64").Value);
        Assert.All(result.Model.Constants, item => Assert.StartsWith("LOCAL_", item.NativeName));
        Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedMacro &&
            diagnostic.Message.Contains("'INCLUDED_", StringComparison.Ordinal));

        foreach (var name in new[] { "LOCAL_BAD", "LOCAL_CALL", "LOCAL_RUNTIME", "LOCAL_LINE", "LOCAL_UNKNOWN", "LOCAL_INVALID" })
        {
            Assert.DoesNotContain(result.Model.Constants, item => item.NativeName == name);
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedMacro &&
                diagnostic.Message.Contains($"'{name}'"));
        }
    }

    [Theory]
    [InlineData("x86_64-unknown-linux-gnu", PrimitiveKind.ULong, "ulong", "UL", 8, 8, 16, 8)]
    [InlineData("x86_64-pc-windows-msvc", PrimitiveKind.ULongLong, "ulong", "UL", 4, 8, 8, 4)]
    [InlineData("aarch64-unknown-linux-gnu", PrimitiveKind.ULong, "ulong", "UL", 8, 8, 16, 8)]
    [InlineData("i686-unknown-linux-gnu", PrimitiveKind.UInt, "uint", "U", 4, 4, 8, 4)]
    public async Task EvaluatesTypedIntegerMacroExpressions(string target, PrimitiveKind sizeKind, string sizeType, string suffix, int longSize, int pointerSize, int recordSize, int recordAlignment)
    {
        var input = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Clang", "Macros", "typed_expressions.h");
        var request = new BindingRequest { InputPath = input, OutputDirectory = "unused", Namespace = "Fixture", Target = target };
        var pipeline = new BindingPipeline(new BindingSourceRegistry([new ClangBindingSource()]),
            new BindingProfileRegistry([new CHeaderProfileProvider()]), new CvoloPackageEmitter());
        var result = await pipeline.RunAsync(request, writeOutput: false);

        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        Assert.NotNull(result.Model);
        Assert.NotNull(result.Output);

        var constants = result.Output.Files.Single(file => file.RelativePath == "FixtureConstants.cvl").Content;
        foreach (var (nativeName, name, value) in new[]
        {
            ("LONG_SIZE", "LongSize", longSize),
            ("POINTER_SIZE", "PointerSize", pointerSize),
            ("RECORD_SIZE", "RecordSize", recordSize),
            ("RECORD_ALIGNMENT", "RecordAlignment", recordAlignment),
            ("WORD_SIZE", "WordSize", 2),
            ("SIZE_ALIAS", "SizeAlias", recordSize + 2),
            ("AFTER_INVALID", "AfterInvalid", 5)
        })
        {
            var constant = result.Model.Constants.SingleOrDefault(item => item.NativeName == nativeName);
            Assert.True(constant is not null, $"Missing {nativeName}: {string.Join("; ", result.Diagnostics.Select(diagnostic => diagnostic.Message))}");
            Assert.Equal(new PrimitiveType(sizeKind), constant.Type);
            Assert.Equal(value.ToString(System.Globalization.CultureInfo.InvariantCulture), constant.EvaluatedValue);
            Assert.Contains($"public global {sizeType} {name} = {value}{suffix};", constants);
        }

        foreach (var (nativeName, name, kind, type, value, literal) in new[]
        {
            ("CAST_UINT", "CastUint", PrimitiveKind.UInt, "uint", "4294967295", "4294967295U"),
            ("CAST_BYTE", "CastByte", PrimitiveKind.Byte, "byte", "1", "1"),
            ("CAST_SBYTE", "CastSbyte", PrimitiveKind.SByte, "sbyte", "-1", "-1"),
            ("CAST_WORD", "CastWord", PrimitiveKind.UShort, "ushort", "1", "1"),
            ("CAST_SHORT", "CastShort", PrimitiveKind.Short, "short", "-7", "-7"),
            ("ENUM_ALIAS", "EnumAlias", PrimitiveKind.Int, "int", "3", "3"),
            ("ENUM_SUM", "EnumSum", PrimitiveKind.Int, "int", "5", "5"),
            ("ANON_ALIAS", "AnonAlias", PrimitiveKind.Int, "int", "12", "12")
        })
        {
            var constant = result.Model.Constants.SingleOrDefault(item => item.NativeName == nativeName);
            Assert.True(constant is not null, $"Missing {nativeName}: {string.Join("; ", result.Diagnostics.Select(diagnostic => diagnostic.Message))}");
            Assert.Equal(new PrimitiveType(kind), constant.Type);
            Assert.Equal(value, constant.EvaluatedValue);
            Assert.Contains($"public global {type} {name} = {literal};", constants);
        }

        var castLong = Assert.Single(result.Model.Constants, item => item.NativeName == "CAST_LONG");
        Assert.Equal(new PrimitiveType(PrimitiveKind.ULong), castLong.Type);
        Assert.Equal(longSize == 8 ? "18446744073709551615" : "4294967295", castLong.EvaluatedValue);
        Assert.Contains(longSize == 8 ? "public global ulong CastLong = 18446744073709551615UL;"
            : "public global uint CastLong = 4294967295U;", constants);

        foreach (var name in new[] { "INCOMPLETE_SIZE", "INVALID_VOID_SIZE", "RUNTIME_CALL", "RUNTIME_DATA", "UNKNOWN_NAME" })
        {
            Assert.DoesNotContain(result.Model.Constants, item => item.NativeName == name);
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedMacro &&
                diagnostic.Message.Contains($"'{name}'"));
        }
    }

    [Theory]
    [InlineData("x86_64-unknown-linux-gnu")]
    [InlineData("x86_64-pc-windows-msvc")]
    [InlineData("aarch64-unknown-linux-gnu")]
    public async Task PreservesNarrowStringMacroTextWithoutLosingBytes(string target)
    {
        var input = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Clang", "Macros", "string_values.h");
        var request = new BindingRequest { InputPath = input, OutputDirectory = "unused", Namespace = "Fixture", Target = target };
        var pipeline = new BindingPipeline(new BindingSourceRegistry([new ClangBindingSource()]),
            new BindingProfileRegistry([new CHeaderProfileProvider()]), new CvoloPackageEmitter());
        var result = await pipeline.RunAsync(request, writeOutput: false);

        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        Assert.NotNull(result.Model);
        Assert.NotNull(result.Output);

        var expected = new (string NativeName, string Name, string Literal)[]
        {
            ("EMPTY", "Empty", "\"\""),
            ("PREFIX", "Prefix", "\"hello\""),
            ("CONCAT", "Concat", "\"hello, world\""),
            ("PAREN_TEXT", "ParenText", "\"hello, world\""),
            ("TEXT_ALIAS", "TextAlias", "\"hello, world\""),
            ("ESCAPES", "Escapes", "\"a\\nb\\tc\\r\\\"\\\\\""),
            ("OCTAL_TEXT", "OctalText", "\"AB\""),
            ("HEX_TEXT", "HexText", "\"AB\""),
            ("UTF8_TEXT", "Utf8Text", "\"é\""),
            ("UNICODE_TEXT", "UnicodeText", "\"Привет\""),
            ("PUNCTUATION", "Punctuation", "\"#{} __name(x) sizeof defined\""),
            ("QUOTED_TEXT", "QuotedText", "\"it's 'A'\""),
            ("AFTER_INVALID", "AfterInvalid", "\"ok\"")
        };

        var constants = result.Output.Files.Single(file => file.RelativePath == "FixtureConstants.cvl").Content;
        foreach (var (nativeName, name, literal) in expected)
        {
            var constant = result.Model.Constants.SingleOrDefault(item => item.NativeName == nativeName);
            Assert.True(constant is not null, $"Missing {nativeName}: {string.Join("; ", result.Diagnostics.Select(diagnostic => diagnostic.Message))}");
            Assert.Null(constant.Type);
            Assert.Equal(literal, constant.EvaluatedValue);
            Assert.Contains($"public string {name}()", constants);
            Assert.Contains($"    return {literal};", constants);
            Assert.DoesNotContain($"public global string {name}", constants);
        }

        Assert.Equal("PREFIX \", \" \"world\"", result.Model.Constants.Single(item => item.NativeName == "CONCAT").Value);
        Assert.Contains("public global int Number = 7;", constants);
        foreach (var name in new[] { "EMBEDDED_NUL", "BINARY_TEXT", "CONTROL_TEXT", "WIDE_TEXT", "BAD_ESCAPE", "POINTER_EXPR", "BAD_ALIAS" })
        {
            Assert.DoesNotContain(result.Model.Constants, item => item.NativeName == name);
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedMacro &&
                diagnostic.Message.Contains($"'{name}'"));
        }
    }

    [Theory]
    [InlineData("x86_64-unknown-linux-gnu", null, "-1")]
    [InlineData("x86_64-pc-windows-msvc", null, "-1")]
    [InlineData("aarch64-unknown-linux-gnu", null, "255")]
    [InlineData("x86_64-unknown-linux-gnu", "-funsigned-char", "255")]
    [InlineData("aarch64-unknown-linux-gnu", "-fsigned-char", "-1")]
    public async Task PreservesOrdinaryCCharacterConstantValues(string target, string? clangArgs, string highByte)
    {
        var input = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Clang", "Macros", "character_values.h");
        var request = new BindingRequest { InputPath = input, OutputDirectory = "unused", Namespace = "Fixture", Target = target, ClangArgs = clangArgs };
        var pipeline = new BindingPipeline(new BindingSourceRegistry([new ClangBindingSource()]),
            new BindingProfileRegistry([new CHeaderProfileProvider()]), new CvoloPackageEmitter());
        var result = await pipeline.RunAsync(request, writeOutput: false);

        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Select(d => d.Message)));
        Assert.NotNull(result.Model);
        Assert.NotNull(result.Output);

        var expected = new (string NativeName, string Name, string Value)[]
        {
            ("LETTER", "Letter", "65"),
            ("NEWLINE", "Newline", "10"),
            ("OCTAL_CHAR", "OctalChar", "65"),
            ("HEX_CHAR", "HexChar", "65"),
            ("HIGH_BYTE", "HighByte", highByte),
            ("ZERO_CHAR", "ZeroChar", "0"),
            ("APOSTROPHE", "Apostrophe", "39"),
            ("BACKSLASH", "Backslash", "92"),
            ("DOUBLE_QUOTE", "DoubleQuote", "34"),
            ("HASH_CHAR", "HashChar", "35"),
            ("BRACE_CHAR", "BraceChar", "123"),
            ("DOT_CHAR", "DotChar", "46"),
            ("CHAR_ALIAS", "CharAlias", "65"),
            ("CHAR_EXPRESSION", "CharExpression", "66"),
            ("AFTER_CHAR", "AfterChar", "90")
        };

        var constants = result.Output.Files.Single(file => file.RelativePath == "FixtureConstants.cvl").Content;
        foreach (var (nativeName, name, value) in expected)
        {
            var constant = result.Model.Constants.SingleOrDefault(item => item.NativeName == nativeName);
            Assert.True(constant is not null, $"Missing {nativeName}: {string.Join("; ", result.Diagnostics.Select(diagnostic => diagnostic.Message))}");
            Assert.Equal(new PrimitiveType(PrimitiveKind.Int), constant.Type);
            Assert.Equal(value, constant.EvaluatedValue);
            Assert.Contains($"public global int {name} = {value};", constants);
        }

        Assert.Equal("'A'", result.Model.Constants.Single(item => item.NativeName == "LETTER").Value);
        Assert.Contains("public global double CharFloat = 65.5;", constants);
        Assert.Contains("public string QuotedText()", constants);
        Assert.Contains("    return \"it's 'A'\";", constants);
        Assert.DoesNotContain("public global string QuotedText", constants);
        foreach (var name in new[] { "MULTI_CHAR", "FOUR_CHAR", "WIDE_CHAR", "BAD_ESCAPE" })
        {
            Assert.DoesNotContain(result.Model.Constants, item => item.NativeName == name);
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedMacro &&
                diagnostic.Message.Contains($"'{name}'"));
        }
    }

    [Theory]
    [InlineData("x86_64-unknown-linux-gnu")]
    [InlineData("x86_64-pc-windows-msvc")]
    [InlineData("aarch64-unknown-linux-gnu")]
    [InlineData("i686-unknown-linux-gnu")]
    public async Task PreservesRoundedFloatingMacroValues(string target)
    {
        var input = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Clang", "Macros", "floating_values.h");
        var request = new BindingRequest { InputPath = input, OutputDirectory = "unused", Namespace = "Fixture", Target = target };
        var pipeline = new BindingPipeline(new BindingSourceRegistry([new ClangBindingSource()]),
            new BindingProfileRegistry([new CHeaderProfileProvider()]), new CvoloPackageEmitter());
        var result = await pipeline.RunAsync(request, writeOutput: false);

        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Select(d => d.Message)));
        Assert.NotNull(result.Model);
        Assert.NotNull(result.Output);

        var expected = new (string NativeName, string Name, PrimitiveKind Kind, string Value)[]
        {
            ("SINGLE", "Single", PrimitiveKind.Float, "1.25"),
            ("DOUBLE_VALUE", "DoubleValue", PrimitiveKind.Double, "1.25"),
            ("EXPONENT", "Exponent", PrimitiveKind.Double, "1000.0"),
            ("SINGLE_EXPONENT", "SingleExponent", PrimitiveKind.Float, "0.002"),
            ("LEADING_DOT", "LeadingDot", PrimitiveKind.Float, "0.5"),
            ("TRAILING_DOT", "TrailingDot", PrimitiveKind.Double, "2.0"),
            ("HEX_FLOAT", "HexFloat", PrimitiveKind.Float, "0.140625"),
            ("HEX_DOUBLE", "HexDouble", PrimitiveKind.Double, "6.0"),
            ("FLOAT_BASE", "FloatBase", PrimitiveKind.Float, "0.1"),
            ("FLOAT_SUM", "FloatSum", PrimitiveKind.Float, "0.3"),
            ("DOUBLE_SUM", "DoubleSum", PrimitiveKind.Double, "0.30000000000000004"),
            ("MIXED_SUM", "MixedSum", PrimitiveKind.Double, "3.0"),
            ("FLOAT_ALIAS", "FloatAlias", PrimitiveKind.Float, "0.140625"),
            ("NEGATIVE_ZERO", "NegativeZero", PrimitiveKind.Float, "-0.0"),
            ("NEGATIVE_DOUBLE_ZERO", "NegativeDoubleZero", PrimitiveKind.Double, "-0.0"),
            ("AFTER_INVALID", "AfterInvalid", PrimitiveKind.Float, "1.5")
        };

        var constants = result.Output.Files.Single(file => file.RelativePath == "FixtureConstants.cvl").Content;
        foreach (var (nativeName, name, kind, value) in expected)
        {
            var constant = result.Model.Constants.SingleOrDefault(item => item.NativeName == nativeName);
            Assert.True(constant is not null, $"Missing {nativeName}: {string.Join("; ", result.Diagnostics.Select(diagnostic => diagnostic.Message))}");
            Assert.Equal(new PrimitiveType(kind), constant.Type);
            Assert.Equal(value, constant.EvaluatedValue);

            var type = kind == PrimitiveKind.Float ? "float" : "double";
            var suffix = kind == PrimitiveKind.Float ? "f" : "";
            Assert.Contains($"public global {type} {name} = {value}{suffix};", constants);
        }

        Assert.Equal("0x1.2p-3f", result.Model.Constants.Single(item => item.NativeName == "HEX_FLOAT").Value);
        Assert.Contains("public global int IntegerHex = 0x1e3;", constants);
        Assert.Contains("public string TextAlias()", constants);
        Assert.Contains("    return \"1e3\";", constants);
        Assert.DoesNotContain("public global string TextAlias", constants);
        foreach (var name in new[] { "LONG_DOUBLE", "INFINITY_VALUE", "OVERFLOW_VALUE", "FLOAT_COMPARISON" })
        {
            Assert.DoesNotContain(result.Model.Constants, item => item.NativeName == name);
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedMacro &&
                diagnostic.Message.Contains($"'{name}'"));
        }
    }

    [Theory]
    [InlineData("x86_64-unknown-linux-gnu", true)]
    [InlineData("x86_64-pc-windows-msvc", false)]
    [InlineData("aarch64-unknown-linux-gnu", true)]
    [InlineData("i686-unknown-linux-gnu", false)]
    public async Task PreservesTargetIntegerLiteralTypesAndLimits(string target, bool longIs64Bit)
    {
        var input = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Clang", "Macros", "integer_limits.h");
        var request = new BindingRequest { InputPath = input, OutputDirectory = "unused", Namespace = "Fixture", Target = target };
        var pipeline = new BindingPipeline(new BindingSourceRegistry([new ClangBindingSource()]),
            new BindingProfileRegistry([new CHeaderProfileProvider()]), new CvoloPackageEmitter());
        var result = await pipeline.RunAsync(request, writeOutput: false);

        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Select(d => d.Message)));
        Assert.NotNull(result.Model);
        Assert.NotNull(result.Output);

        var nativeLong = longIs64Bit ? "long" : "int";
        var nativeUnsignedLong = longIs64Bit ? "ulong" : "uint";
        var signedLongSuffix = longIs64Bit ? "L" : "";
        var unsignedLongSuffix = longIs64Bit ? "UL" : "U";
        var longMax = longIs64Bit ? "18446744073709551615" : "4294967295";

        var expected = new (string NativeName, string Name, PrimitiveKind Kind, string Type, string Value, string Initializer)[]
        {
            ("UNSIGNED", "Unsigned", PrimitiveKind.UInt, "uint", "42", "42U"),
            ("SIGNED_LONG", "SignedLong", PrimitiveKind.Long, nativeLong, "42", "42" + signedLongSuffix),
            ("UNSIGNED_LONG", "UnsignedLong", PrimitiveKind.ULong, nativeUnsignedLong, "42", "42" + unsignedLongSuffix),
            ("SIGNED_LONG_LONG", "SignedLongLong", PrimitiveKind.LongLong, "long", "42", "42L"),
            ("UNSIGNED_LONG_LONG", "UnsignedLongLong", PrimitiveKind.ULongLong, "ulong", "42", "42UL"),
            ("SMALL_HEX", "SmallHex", PrimitiveKind.Int, "int", "1877", "0x755"),
            ("UINT_MAXIMUM", "UintMaximum", PrimitiveKind.UInt, "uint", "4294967295", "0xffffffffU"),
            ("WIDE_DECIMAL", "WideDecimal", longIs64Bit ? PrimitiveKind.Long : PrimitiveKind.LongLong, "long", "2147483648", "2147483648L"),
            ("WIDE_UNSIGNED", "WideUnsigned", longIs64Bit ? PrimitiveKind.ULong : PrimitiveKind.ULongLong, "ulong", "4294967296", "4294967296UL"),
            ("NEGATIVE_UNSIGNED", "NegativeUnsigned", PrimitiveKind.UInt, "uint", "4294967295", "4294967295U"),
            ("NEGATIVE_UNSIGNED_LONG", "NegativeUnsignedLong", PrimitiveKind.ULong, nativeUnsignedLong, longMax, longMax + unsignedLongSuffix),
            ("UINT64_MAXIMUM", "Uint64Maximum", PrimitiveKind.ULongLong, "ulong", "18446744073709551615", "18446744073709551615UL"),
            ("INT64_MINIMUM", "Int64Minimum", PrimitiveKind.LongLong, "long", "-9223372036854775808", "(-9223372036854775807L - 1L)"),
            ("INT32_MINIMUM", "Int32Minimum", PrimitiveKind.Int, "int", "-2147483648", "(-2147483647 - 1)"),
            ("OCTAL_WIDE", "OctalWide", PrimitiveKind.LongLong, "long", "63", "63L"),
            ("LONG_ALIAS", "LongAlias", PrimitiveKind.Long, nativeLong, "42", "42" + signedLongSuffix),
            ("UINT64_ALIAS", "Uint64Alias", PrimitiveKind.ULongLong, "ulong", "18446744073709551615", "18446744073709551615UL"),
            ("AFTER_INVALID", "AfterInvalid", PrimitiveKind.UInt, "uint", "17", "17U")
        };

        var constants = result.Output.Files.Single(file => file.RelativePath == "FixtureConstants.cvl").Content;
        foreach (var (nativeName, name, kind, type, value, initializer) in expected)
        {
            var constant = Assert.Single(result.Model.Constants, item => item.NativeName == nativeName);
            Assert.Equal(new PrimitiveType(kind), constant.Type);
            Assert.Equal(value, constant.EvaluatedValue);
            Assert.Contains($"public global {type} {name} = {initializer};", constants);
        }

        Assert.Equal("42UL", result.Model.Constants.Single(constant => constant.NativeName == "UNSIGNED_LONG").Value);
        foreach (var name in new[] { "TOO_LARGE", "DECIMAL_OUT_OF_RANGE", "INVALID_OCTAL" })
        {
            Assert.DoesNotContain(result.Model.Constants, constant => constant.NativeName == name);
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedMacro &&
                diagnostic.Message.Contains($"'{name}'"));
        }
    }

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
        Assert.Contains("public global uint UnsignedMask = 4294967295U;", constants);
        Assert.Contains("public global uint Wrap = 0U;", constants);
        var unsignedLongSuffix = nativeUnsignedLong == "uint" ? "U" : "UL";
        Assert.Contains($"public global {nativeUnsignedLong} WideMask = {longMask}{unsignedLongSuffix};", constants);
        Assert.Contains($"public global {nativeUnsignedLong} WideShift = 2147483648{unsignedLongSuffix};", constants);
        Assert.Contains("public global ulong HugeMask = 18446744073709551615UL;", constants);
        Assert.Contains("public global int Mixed = 0;", constants);
        Assert.Contains("public global int Continued = 3;", constants);
        Assert.Contains("public global int ValidAfter = 12;", constants);
        Assert.Contains("public string TextAlias()", constants);
        Assert.Contains("    return \"value\";", constants);
        Assert.DoesNotContain("public global string TextAlias", constants);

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
        Assert.Contains("public global ulong FullAlias = 42UL;", constants);
        Assert.Contains("public global ulong ReverseSuffix = 43UL;", constants);
        Assert.Contains("public global ulong HexSuffix = 0x2aUL;", constants);
        Assert.Contains("public global long SignedSuffix = 44L;", constants);
        Assert.Contains("public string FullText()", constants);
        Assert.Contains("    return \"FULL_VALUE\";", constants);
        Assert.DoesNotContain("public global string FullText", constants);
        Assert.Contains("public string NullText()", constants);
        Assert.Contains("    return \"NULL\";", constants);
        Assert.DoesNotContain("public global string NullText", constants);
        Assert.Contains("public string TextAlias()", constants);
        Assert.Contains("    return \"FULL_VALUE\";", constants);
        Assert.DoesNotContain("public global string TextAlias", constants);
        Assert.Contains("public string SuffixText()", constants);
        Assert.Contains("    return \"FULL_VALUE + 42ULL\";", constants);
        Assert.DoesNotContain("public global string SuffixText", constants);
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
    [InlineData("HexMode", "int", "0x755")]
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
