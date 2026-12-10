using Cvolo.Bindgen.Clang;
using Cvolo.Bindgen.Clang.Profiles;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Metadata;
using Cvolo.Bindgen.Core.Models.Types;
using Cvolo.Bindgen.Core.Output;
using Cvolo.Bindgen.Core.Pipeline;
using Cvolo.Bindgen.Core.Profiles;
using Cvolo.Bindgen.Core.Sources;
using Xunit;

namespace Cvolo.Bindgen.Tests;

public sealed class CConversionTests
{
    [Theory]
    [InlineData("x86_64-unknown-linux-gnu", "64")]
    [InlineData("x86_64-pc-windows-msvc", "32")]
    [InlineData("i686-unknown-linux-gnu", "32")]
    public async Task EvaluatesIntegerComparisonAndConditionalMacros(string target, string nativeWidth)
    {
        var result = await GenerateAsync("Constants", "conditional_macros.h", target);
        AssertSuccessful(result);

        var expected = new (string NativeName, string PublicName, PrimitiveKind Kind, string Value, string Literal)[]
        {
            ("CHECK_EQ", "CheckEq", PrimitiveKind.Int, "1", "1"),
            ("CHECK_NE", "CheckNe", PrimitiveKind.Int, "0", "0"),
            ("CHECK_LE", "CheckLe", PrimitiveKind.Int, "1", "1"),
            ("CHECK_GE", "CheckGe", PrimitiveKind.Int, "1", "1"),
            ("CHECK_LOGICAL", "CheckLogical", PrimitiveKind.Int, "1", "1"),
            ("NATIVE_WIDTH", "NativeWidth", PrimitiveKind.UInt, nativeWidth, nativeWidth + "U"),
            ("WIDTH_ALIAS", "WidthAlias", PrimitiveKind.UInt, nativeWidth, nativeWidth + "U"),
            ("MIXED_SIGN", "MixedSign", PrimitiveKind.UInt, "4294967295", "4294967295U")
        };

        var source = GetOutput(result, "Constants");
        foreach (var (nativeName, publicName, kind, value, literal) in expected)
        {
            var constant = Assert.Single(result.Model!.Constants, constant => constant.NativeName == nativeName);
            Assert.Equal(kind, Assert.IsType<PrimitiveType>(constant.Type).Kind);
            Assert.Equal(value, constant.EvaluatedValue);
            var type = kind == PrimitiveKind.UInt ? "uint" : "int";
            Assert.Contains($"public global {type} {publicName} = {literal};", source);
        }

        Assert.Contains("?", result.Model!.Constants.Single(constant => constant.NativeName == "NATIVE_WIDTH").Value);
        foreach (var invalid in new[] { "BAD_ASSIGNMENT", "BAD_CONDITIONAL", "BAD_CALL" })
        {
            Assert.DoesNotContain(result.Model.Constants, constant => constant.NativeName == invalid);
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedMacro && diagnostic.Message.Contains($"'{invalid}'"));
        }
    }

    [Theory]
    [InlineData("x86_64-unknown-linux-gnu", "long", "ulong")]
    [InlineData("x86_64-pc-windows-msvc", "int", "uint")]
    [InlineData("i686-unknown-linux-gnu", "int", "uint")]
    public async Task ConvertsScalarTypes(string target, string nativeLong, string nativeUnsignedLong)
    {
        var result = await GenerateAsync("Types", "primitives.h", target);
        AssertSuccessful(result);

        var expected = new (string NativeName, string PublicName, PrimitiveKind Kind, string Type)[]
        {
            ("echo_bool", "EchoBool", PrimitiveKind.Bool, "bool"),
            ("echo_char", "EchoChar", PrimitiveKind.Char, "char"),
            ("echo_signed_char", "EchoSignedChar", PrimitiveKind.SByte, "sbyte"),
            ("echo_unsigned_char", "EchoUnsignedChar", PrimitiveKind.Byte, "byte"),
            ("echo_short", "EchoShort", PrimitiveKind.Short, "short"),
            ("echo_unsigned_short", "EchoUnsignedShort", PrimitiveKind.UShort, "ushort"),
            ("echo_int", "EchoInt", PrimitiveKind.Int, "int"),
            ("echo_unsigned_int", "EchoUnsignedInt", PrimitiveKind.UInt, "uint"),
            ("echo_long", "EchoLong", PrimitiveKind.Long, nativeLong),
            ("echo_unsigned_long", "EchoUnsignedLong", PrimitiveKind.ULong, nativeUnsignedLong),
            ("echo_long_long", "EchoLongLong", PrimitiveKind.LongLong, "long"),
            ("echo_unsigned_long_long", "EchoUnsignedLongLong", PrimitiveKind.ULongLong, "ulong"),
            ("echo_float", "EchoFloat", PrimitiveKind.Float, "float"),
            ("echo_double", "EchoDouble", PrimitiveKind.Double, "double")
        };

        var native = GetOutput(result, "Native");
        var api = GetOutput(result, "Api");
        Assert.Equal(expected.Length + 1, result.Model!.Functions.Count());
        foreach (var (nativeName, publicName, kind, type) in expected)
        {
            var function = Assert.Single(result.Model.Functions, function => function.NativeName == nativeName);
            Assert.Equal(new PrimitiveType(kind), function.ReturnType);
            Assert.Equal(new PrimitiveType(kind), Assert.Single(function.Parameters).Type);
            Assert.Contains($"[ImportName(\"{nativeName}\")]", native);
            Assert.Contains($"{type} {publicName}({type} value)", native);
            Assert.Contains($"{type} {publicName}({type} value)", api);
        }

        var noResult = Assert.Single(result.Model.Functions, function => function.NativeName == "no_result");
        Assert.Equal(new PrimitiveType(PrimitiveKind.Void), noResult.ReturnType);
        Assert.Empty(noResult.Parameters);
        Assert.Contains("void NoResult();", native);
    }

    [Theory]
    [InlineData("x86_64-unknown-linux-gnu", null, "signed")]
    [InlineData("x86_64-pc-windows-msvc", null, "signed")]
    [InlineData("aarch64-unknown-linux-gnu", null, "unsigned")]
    [InlineData("x86_64-unknown-linux-gnu", "-funsigned-char", "unsigned")]
    [InlineData("aarch64-unknown-linux-gnu", "-fsigned-char", "signed")]
    public async Task RetainsPlainCharIdentityAndTargetSignedness(string target, string? clangArgs, string signedness)
    {
        var result = await GenerateAsync("Types", "primitives.h", target, clangArgs: clangArgs);
        AssertSuccessful(result);

        var model = result.Model!;
        Assert.Equal("8", model.Metadata["char.bits"]);
        Assert.Equal(signedness, model.Metadata["char.signedness"]);
        Assert.Equal(new PrimitiveType(PrimitiveKind.Char), model.Find<FunctionDeclaration>("echo_char")!.ReturnType);
        Assert.Equal(new PrimitiveType(PrimitiveKind.SByte), model.Find<FunctionDeclaration>("echo_signed_char")!.ReturnType);
        Assert.Equal(new PrimitiveType(PrimitiveKind.Byte), model.Find<FunctionDeclaration>("echo_unsigned_char")!.ReturnType);

        // INC 10 will change only the plain char spelling after the SDK cutover.
        var native = GetOutput(result, "Native");
        Assert.Contains("char EchoChar(char value)", native);
        Assert.Contains("sbyte EchoSignedChar(sbyte value)", native);
        Assert.Contains("byte EchoUnsignedChar(byte value)", native);
    }

    [Fact]
    public async Task ConvertsPointersAndArrayParameters()
    {
        var result = await GenerateAsync("Types", "pointers.h");
        AssertSuccessful(result);

        var model = result.Model!;
        var integer = new PrimitiveType(PrimitiveKind.Int);
        Assert.Equal(new PointerType(integer, IsConst: true), Assert.Single(model.Find<FunctionDeclaration>("consume")!.Parameters).Type);
        Assert.Equal(new PointerType(new PointerType(integer)), Assert.Single(model.Find<FunctionDeclaration>("output_address")!.Parameters).Type);
        Assert.Equal(new PointerType(new PointerType(new PointerType(new PrimitiveType(PrimitiveKind.Void)))),
            Assert.Single(model.Find<FunctionDeclaration>("output_nested")!.Parameters).Type);
        Assert.Equal(new PointerType(integer, IsConst: true), Assert.Single(model.Find<FunctionDeclaration>("consume_array")!.Parameters).Type);
        Assert.True(model.Find<StructDeclaration>("opaque_handle")!.IsOpaque);

        var native = GetOutput(result, "Native");
        Assert.Contains("Consume(int* values)", native);
        Assert.Contains("OutputAddress(nint* value)", native);
        Assert.Contains("OutputNested(nint* value)", native);
        Assert.Contains("UseHandle(void* handle)", native);
        Assert.Contains("ConsumeArray(int* values)", native);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.PointerIndirectionErased);
    }

    [Fact]
    public async Task PreservesNestedArrayAndPointerTypes()
    {
        var result = await GenerateAsync("Types", "array_declarators.h");
        AssertSuccessful(result);

        var model = result.Model!;
        var integer = new PrimitiveType(PrimitiveKind.Int);
        var fields = model.Find<StructDeclaration>("array_fields")!;
        Assert.False(fields.IsOpaque);
        Assert.Equal(new ArrayType(new ArrayType(integer, 3), 2), fields.Fields[0].Type);
        Assert.Equal(new ArrayType(new ArrayType(new ArrayType(integer, 4), 3), 2), fields.Fields[1].Type);
        Assert.Equal(new ArrayType(new PointerType(integer), 5), fields.Fields[2].Type);
        Assert.Equal(new PointerType(new ArrayType(integer, 4)), fields.Fields[3].Type);
        Assert.Equal(new ArrayType(new PointerType(new ArrayType(integer, 3)), 2), fields.Fields[4].Type);
        Assert.Equal(new ArrayType(new ArrayType(new PointerType(new ArrayType(integer, 3), IsConst: true), 4), 2), fields.Fields[5].Type);
        Assert.Equal(new ArrayType(new PointerType(new PointerType(new ArrayType(integer, 6))), 5), fields.Fields[6].Type);
        Assert.Equal(new ArrayType(new PointerType(new ArrayType(integer, 3)), 2), fields.Fields[7].Type);
        Assert.Equal(new ArrayType(new PointerType(new ArrayType(integer, 3)), 2), model.Find<AliasDeclaration>("row_array")!.TargetType);
        Assert.Equal(new PointerType(new PointerType(new ArrayType(integer, 3))),
            Assert.Single(model.Find<FunctionDeclaration>("consume_rows")!.Parameters).Type);
        Assert.Equal(new PointerType(new PointerType(new ArrayType(integer, 3))),
            Assert.Single(model.Find<FunctionDeclaration>("consume_row_array")!.Parameters).Type);

        Assert.Equal(new PointerType(new ArrayType(integer, 3)),
            Assert.Single(model.Find<FunctionDeclaration>("consume_matrix")!.Parameters).Type);
        Assert.Equal(new PointerType(new ArrayType(integer, 4)),
            Assert.Single(model.Find<FunctionDeclaration>("consume_row")!.Parameters).Type);
        Assert.Equal(new PointerType(new ArrayType(integer, 4), IsConst: true),
            Assert.Single(model.Find<FunctionDeclaration>("consume_const_row")!.Parameters).Type);
        Assert.Equal(new PointerType(new PointerType(new ArrayType(integer, 4))),
            Assert.Single(model.Find<FunctionDeclaration>("consume_row_address")!.Parameters).Type);

        var types = GetOutput(result, "Types");
        Assert.Contains("int[3][2] Matrix;", types);
        Assert.Contains("int[4][3][2] Volume;", types);
        Assert.Contains("int*[5] Addresses;", types);
        Assert.Contains("int[4]* Row;", types);
        Assert.Contains("int[3]*[2] Rows;", types);
        Assert.Contains("int[3]*[4][2] ConstRows;", types);
        Assert.Contains("nint*[5] Slots;", types);
        Assert.Contains("int[3]*[2] Fixed;", types);
        // Array parameter decay removes the named alias from the public
        // signature. Preserve the declaration in the internal type file.
        Assert.DoesNotContain("alias RowArray =", types);
        Assert.Contains("alias RowArray = int[3]*[2];", GetOutput(result, "NativeTypes"));

        var native = GetOutput(result, "Native");
        Assert.Contains("ConsumeMatrix(int[3]* values)", native);
        Assert.Contains("ConsumeRow(int[4]* row)", native);
        Assert.Contains("ConsumeConstRow(int[4]* row)", native);
        Assert.Contains("ConsumeRowAddress(nint* row)", native);
        Assert.Contains("ConsumeRows(nint* rows)", native);
        Assert.Contains("ConsumeRowArray(nint* rows)", native);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.PointerIndirectionErased);
    }

    [Fact]
    public async Task PreservesRecursivelyGroupedArrayPointers()
    {
        var result = await GenerateAsync("Types", "nested_array_pointers.h");
        AssertSuccessful(result);

        var model = result.Model!;
        var integer = new PrimitiveType(PrimitiveKind.Int);
        var row = new PointerType(new ArrayType(integer, 3));
        var table = new PointerType(new ArrayType(row, 2));
        var fields = model.Find<StructDeclaration>("grouped_tables")!;
        Assert.False(fields.IsOpaque);
        Assert.Equal(table, fields.Fields[0].Type);
        Assert.Equal(new PointerType(new ArrayType(new PointerType(new ArrayType(integer, 3), IsConst: true), 2)), fields.Fields[1].Type);
        Assert.Equal(new PointerType(new ArrayType(row, 2), IsConst: true), fields.Fields[2].Type);
        Assert.Equal(new ArrayType(table, 4), fields.Fields[3].Type);
        var deep = new PointerType(new ArrayType(new PointerType(new ArrayType(new PointerType(new ArrayType(integer, 4)), 3)), 2));
        Assert.Equal(deep, fields.Fields[4].Type);
        Assert.Equal(table, model.Find<AliasDeclaration>("row_table")!.TargetType);
        Assert.Equal(table, Assert.Single(model.Find<FunctionDeclaration>("consume_table")!.Parameters).Type);
        Assert.Equal(new NamedType("row_table"), Assert.Single(model.Find<FunctionDeclaration>("consume_table_alias")!.Parameters).Type);
        Assert.Equal(table, model.Find<FunctionDeclaration>("get_table")!.ReturnType);
        Assert.Empty(model.Find<FunctionDeclaration>("get_table")!.Parameters);
        Assert.True(model.Find<FunctionDeclaration>("get_table")!.HasPrototype);

        var types = GetOutput(result, "Types");
        Assert.Contains("int[3]*[2]* Table;", types);
        Assert.Contains("int[3]*[2]* ReadonlyElements;", types);
        Assert.Contains("int[3]*[2]* FixedEntries;", types);
        Assert.Contains("int[3]*[2]*[4] Tables;", types);
        Assert.Contains("int[4]*[3]*[2]* Deep;", types);
        Assert.Contains("alias RowTable = int[3]*[2]*;", types);
        var native = GetOutput(result, "Native");
        Assert.Contains("ConsumeTable(int[3]*[2]* table)", native);
        Assert.Contains("ConsumeTableAlias(RowTable value)", native);
        Assert.Contains("int[3]*[2]* GetTable()", native);
    }

    [Fact]
    public async Task PreservesConstOnTheImmediatePointee()
    {
        var result = await GenerateAsync("Types", "pointer_qualifiers.h");
        AssertSuccessful(result);

        var integer = new PrimitiveType(PrimitiveKind.Int);
        var pointer = new PointerType(integer);
        var readOnly = new PointerType(integer, IsConst: true);
        var row = new ArrayType(integer, 4);
        var fields = result.Model!.Find<StructDeclaration>("qualified_pointers")!.Fields
            .ToDictionary(field => field.Name, field => field.Type);

        Assert.Equal(readOnly, fields["read_only"]);
        Assert.Equal(pointer, fields["fixed_address"]);
        Assert.Equal(new PointerType(pointer, IsConst: true), fields["read_only_address"]);
        Assert.Equal(new PointerType(readOnly, IsConst: true), fields["both_read_only"]);
        Assert.Equal(new PointerType(readOnly), fields["mutable_address"]);
        Assert.Equal(new PointerType(pointer), fields["volatile_address"]);
        Assert.Equal(new PointerType(new PointerType(pointer, IsConst: true), IsConst: true), fields["three_layers"]);
        Assert.Equal(new PointerType(row, IsConst: true), fields["read_only_row"]);
        Assert.Equal(new PointerType(new PointerType(row), IsConst: true), fields["row_address"]);
        Assert.Equal(new PointerType(row), fields["fixed_row"]);
        Assert.Equal(new PointerType(new ArrayType(pointer, 4), IsConst: true), fields["read_only_pointer_row"]);
        Assert.Equal(new PointerType(new ArrayType(readOnly, 4)), fields["mutable_pointer_row"]);

        var qualified = result.Model.Find<FunctionDeclaration>("consume_qualified")!;
        Assert.Equal(new PointerType(readOnly, IsConst: true), Assert.Single(qualified.Parameters).Type);
        var restricted = result.Model.Find<FunctionDeclaration>("consume_restricted")!;
        Assert.Equal(pointer, Assert.Single(restricted.Parameters).Type);

        var native = GetOutput(result, "Native");
        Assert.Contains("ConsumeQualified(nint* value)", native);
        Assert.Contains("ConsumeRestricted(int* value)", native);
    }

    [Fact]
    public async Task ConvertsTypedefChains()
    {
        var result = await GenerateAsync("Types", "aliases.h");
        AssertSuccessful(result);

        var model = result.Model!;
        Assert.Equal(new PrimitiveType(PrimitiveKind.UInt), model.Find<AliasDeclaration>("item_id")!.TargetType);
        Assert.Equal(new NamedType("item_id"), model.Find<AliasDeclaration>("item_alias")!.TargetType);
        var function = model.Find<FunctionDeclaration>("next_item")!;
        Assert.Equal(new NamedType("item_alias"), function.ReturnType);
        Assert.Equal(new NamedType("item_id"), Assert.Single(function.Parameters).Type);

        var types = GetOutput(result, "Types");
        Assert.Contains("alias ItemId = uint;", types);
        Assert.Contains("alias ItemAlias = ItemId;", types);
        Assert.Contains("ItemAlias NextItem(ItemId value)", GetOutput(result, "Native"));
    }

    [Theory]
    [InlineData("x86_64-unknown-linux-gnu", "ulong")]
    [InlineData("x86_64-pc-windows-msvc", "uint")]
    [InlineData("aarch64-unknown-linux-gnu", "ulong")]
    public async Task ResolvesReferencedIncludedPointerTypedefs(string target, string nativeLong)
    {
        const string symbols = "get_words;use_chain;use_chain_address;use_const_slot;use_fields;use_local";
        var result = await GenerateAsync("Types", "included_pointer_types.h", target, symbols: symbols);
        AssertSuccessful(result);

        var model = result.Model!;
        var integer = new PrimitiveType(PrimitiveKind.Int);
        var readOnly = new PointerType(integer, IsConst: true);
        Assert.Equal(new PointerType(new PrimitiveType(PrimitiveKind.ULong)), model.Find<AliasDeclaration>("included_words")!.TargetType);
        Assert.Equal(readOnly, model.Find<AliasDeclaration>("included_chain")!.TargetType);
        Assert.Equal(new PointerType(readOnly), model.Find<AliasDeclaration>("included_slot")!.TargetType);
        Assert.Equal(new PointerType(readOnly, IsConst: true), model.Find<AliasDeclaration>("included_const_slot")!.TargetType);
        Assert.Equal(new NamedType("included_chain"), model.Find<AliasDeclaration>("local_chain")!.TargetType);
        Assert.Equal(new NamedType("included_chain"), model.Find<FunctionDeclaration>("use_chain")!.Parameters[0].Type);
        Assert.False(model.Find<StructDeclaration>("included_fields")!.IsOpaque);
        Assert.Null(model.Find<AliasDeclaration>("included_unused"));
        Assert.Null(model.Find<FunctionDeclaration>("dependency_function"));

        var types = GetOutput(result, "Types");
        Assert.Contains($"alias IncludedWords = {nativeLong}*;", types);
        Assert.Contains("alias IncludedChain = int*;", types);
        Assert.Contains("alias IncludedSlot = nint*;", types);
        Assert.Contains("alias IncludedConstSlot = nint*;", types);
        Assert.Contains("alias LocalChain = IncludedChain;", types);
        Assert.Contains("IncludedChain Data;", types);
        Assert.Contains("IncludedSlot Slots;", types);
        var native = GetOutput(result, "Native");
        Assert.Contains("IncludedWords GetWords()", native);
        Assert.Contains("UseChain(IncludedChain value)", native);
        Assert.Contains("UseChainAddress(nint* value)", native);
        Assert.Contains("UseConstSlot(IncludedConstSlot value)", native);
        Assert.Contains("public unsafe void UseChain(IncludedChain value)", GetOutput(result, "Api"));
    }

    [Theory]
    [InlineData("unsupported_aligned", "included_aligned_chain")]
    public async Task DoesNotInventUnsupportedIncludedTypedefs(string symbol, string alias)
    {
        var result = await GenerateAsync("Types", "included_pointer_types.h", symbols: symbol);
        Assert.False(result.Success);
        Assert.NotNull(result.Model);
        Assert.Null(result.Model.Find<AliasDeclaration>(alias));
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedType &&
            diagnostic.Message.Contains($"'{alias}'"));
    }

    [Theory]
    [InlineData("x86_64-unknown-linux-gnu")]
    [InlineData("x86_64-pc-windows-msvc")]
    [InlineData("aarch64-unknown-linux-gnu")]
    public async Task ResolvesIncludedNamedRecordPointerTypedefsWithoutImportingLayout(string target)
    {
        const string symbols = "create_context;read_context;use_context_slot;use_const_slot;get_payload;get_complete;use_outer";
        var result = await GenerateAsync("Types", "included_record_pointer_types.h", target, symbols: symbols);
        AssertSuccessful(result);

        var model = result.Model!;
        var context = new PointerType(new NamedType("external_context"));
        Assert.Equal(context, model.Find<AliasDeclaration>("context_handle")!.TargetType);
        Assert.Equal(new PointerType(new NamedType("external_context"), IsConst: true), model.Find<AliasDeclaration>("context_view")!.TargetType);
        Assert.Equal(new PointerType(context), model.Find<AliasDeclaration>("context_slot")!.TargetType);
        Assert.Equal(new PointerType(context, IsConst: true), model.Find<AliasDeclaration>("context_const_slot")!.TargetType);
        Assert.Equal(new PointerType(new NamedType("external_payload")), model.Find<AliasDeclaration>("payload_pointer")!.TargetType);
        Assert.Equal(new PointerType(new NamedType("external_complete")), model.Find<AliasDeclaration>("complete_pointer")!.TargetType);

        Assert.Null(model.Find<StructDeclaration>("external_context"));
        Assert.Null(model.Find<StructDeclaration>("external_complete"));
        Assert.Null(model.Find<UnionDeclaration>("external_payload"));
        Assert.Null(model.Find<AliasDeclaration>("unused_pointer"));
        Assert.Null(model.Find<AliasDeclaration>("context_type"));
        Assert.False(model.Find<StructDeclaration>("outer")!.IsOpaque);

        var types = GetOutput(result, "Types");
        Assert.Contains("alias ContextHandle = void*;", types);
        Assert.Contains("alias ContextView = void*;", types);
        Assert.Contains("alias ContextSlot = nint*;", types);
        Assert.Contains("alias ContextConstSlot = nint*;", types);
        Assert.Contains("alias PayloadPointer = void*;", types);
        Assert.Contains("alias CompletePointer = void*;", types);
        Assert.Contains("ContextHandle Context;", types);
        Assert.Contains("PayloadPointer Payload;", types);
        Assert.DoesNotContain("struct ExternalComplete", types);
        Assert.DoesNotContain("union ExternalPayload", types);

        var native = GetOutput(result, "Native");
        Assert.Contains("ContextHandle CreateContext()", native);
        Assert.Contains("ReadContext(ContextView value)", native);
        Assert.Contains("UseContextSlot(ContextSlot value)", native);
        Assert.Contains("UseConstSlot(ContextConstSlot value)", native);
        Assert.Contains("PayloadPointer GetPayload()", native);
        Assert.Contains("CompletePointer GetComplete()", native);
        Assert.Contains("public unsafe ContextHandle CreateContext()", GetOutput(result, "Api"));
    }

    [Fact]
    public async Task KeepsIncludedRecordByValueAndUnnamedRecordPointersUnsupported()
    {
        var byValue = await GenerateAsync("Types", "included_record_pointer_types.h", symbols: "bad_value");
        Assert.False(byValue.Success);
        Assert.NotNull(byValue.Model);
        Assert.Null(byValue.Model.Find<StructDeclaration>("external_complete"));
        Assert.Contains(byValue.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedLayout &&
            diagnostic.Message.Contains("'bad_value'"));

        var unnamed = await GenerateAsync("Types", "included_record_pointer_types.h", symbols: "bad_anonymous");
        Assert.False(unnamed.Success);
        Assert.NotNull(unnamed.Model);
        Assert.Null(unnamed.Model.Find<AliasDeclaration>("anonymous_pointer"));
        Assert.Contains(unnamed.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedType &&
            diagnostic.Message.Contains("'anonymous_pointer'"));
    }

    [Fact]
    public async Task ImportsPreviouslyUnsupportedIncludedCallback()
    {
        var result = await GenerateAsync("Types", "included_pointer_types.h", symbols: "use_included_callback");
        AssertSuccessful(result);
        Assert.NotNull(result.Model!.Find<CallbackDeclaration>("included_callback"));
        Assert.Contains("delegate int IncludedCallback(int arg0);", GetOutput(result, "Types"));
        Assert.Contains("UseIncludedCallback(IncludedCallback callback)", GetOutput(result, "Native"));
    }

    [Theory]
    [InlineData("x86_64-unknown-linux-gnu")]
    [InlineData("x86_64-pc-windows-msvc")]
    [InlineData("aarch64-unknown-linux-gnu")]
    public async Task ResolvesIncludedCallbackTypedefsAndPreservesAliases(string target)
    {
        const string symbols = "register_handler;get_handler;register_slot;register_function_pointer;use_table";
        var result = await GenerateAsync("Functions", "included_callbacks.h", target, symbols: symbols);
        AssertSuccessful(result);

        var model = result.Model!;
        var integer = new PrimitiveType(PrimitiveKind.Int);
        var handler = model.Find<CallbackDeclaration>("external_handler")!;
        Assert.Equal(integer, handler.ReturnType);
        Assert.Equal(new PointerType(integer, IsConst: true), handler.Parameters[0].Type);
        Assert.Equal(new PointerType(new NamedType("callback_context")), handler.Parameters[1].Type);
        Assert.Equal(CallingConvention.C, handler.CallingConvention);
        Assert.True(handler.HasPrototype);
        Assert.False(handler.IsVariadic);
        Assert.Equal(new NamedType("external_handler"), model.Find<AliasDeclaration>("external_handler_alias")!.TargetType);
        Assert.Equal(new NamedType("external_handler_alias"), model.Find<AliasDeclaration>("external_handler_chain")!.TargetType);
        var slot = Assert.IsType<PointerType>(model.Find<AliasDeclaration>("external_handler_slot")!.TargetType);
        Assert.IsType<FunctionPointerType>(slot.ElementType);
        Assert.NotNull(model.Find<CallbackDeclaration>("external_function_pointer"));
        Assert.Null(model.Find<CallbackDeclaration>("external_function"));
        Assert.Null(model.Find<CallbackDeclaration>("external_unused"));
        Assert.Null(model.Find<StructDeclaration>("callback_context"));
        Assert.Equal(2, model.Callbacks.Count());

        var types = GetOutput(result, "Types");
        Assert.Contains("public unsafe \"C\" delegate int ExternalHandler(int* arg0, void* arg1);", types);
        Assert.Contains("alias ExternalHandlerAlias = ExternalHandler;", types);
        Assert.Contains("alias ExternalHandlerChain = ExternalHandlerAlias;", types);
        Assert.Contains("alias ExternalHandlerSlot = nint*;", types);
        Assert.Contains("delegate int ExternalFunctionPointer(int arg0);", types);
        Assert.Contains("ExternalHandlerAlias Callback;", types);
        var native = GetOutput(result, "Native");
        Assert.Contains("RegisterHandler(ExternalHandlerChain value)", native);
        Assert.Contains("ExternalHandler GetHandler()", native);
        Assert.Contains("RegisterSlot(ExternalHandlerSlot value)", native);
        Assert.Contains("RegisterFunctionPointer(ExternalFunctionPointer value)", native);
    }

    [Theory]
    [InlineData("register_legacy", "external_legacy", DiagnosticIds.UnsupportedDeclaration)]
    [InlineData("register_variadic", "external_variadic", DiagnosticIds.UnsupportedDeclaration)]
    [InlineData("register_aggregate", "external_aggregate", DiagnosticIds.UnsupportedLayout)]
    [InlineData("register_fastcall", "external_fastcall", DiagnosticIds.UnsupportedDeclaration)]
    public async Task RejectsUnsupportedIncludedCallbacksThroughSharedValidator(string symbol, string callbackName, string diagnosticId)
    {
        var result = await GenerateAsync("Functions", "included_callbacks.h", "i686-pc-windows-msvc", symbols: symbol + ";independent");
        Assert.False(result.Success);
        Assert.NotNull(result.Model);
        Assert.NotNull(result.Model.Find<CallbackDeclaration>(callbackName));
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == diagnosticId &&
            diagnostic.Severity == BindgenDiagnosticSeverity.Error && diagnostic.Message.Contains($"'{callbackName}'"));
    }

    [Fact]
    public async Task ResolvesIncludedStdcallFromEffectiveClangType()
    {
        var result = await GenerateAsync("Functions", "included_callbacks.h", "i686-pc-windows-msvc", symbols: "register_stdcall");
        AssertSuccessful(result);
        Assert.Equal(CallingConvention.System, result.Model!.Find<CallbackDeclaration>("external_stdcall")!.CallingConvention);
        Assert.Contains("public unsafe \"system\" delegate int ExternalStdcall(int arg0);", GetOutput(result, "Types"));
    }

    [Theory]
    [InlineData("x86_64-unknown-linux-gnu", "long")]
    [InlineData("x86_64-pc-windows-msvc", "int")]
    [InlineData("aarch64-unknown-linux-gnu", "long")]
    public async Task ResolvesNestedIncludedCallbackSignatures(string target, string nativeLong)
    {
        const string symbols = "use_named;use_inline;use_factory;use_slots";
        var result = await GenerateAsync("Functions", "included_nested_callbacks.h", target, symbols: symbols);
        AssertSuccessful(result);

        var model = result.Model!;
        var integer = new PrimitiveType(PrimitiveKind.Int);
        var leaf = model.Find<CallbackDeclaration>("nested_leaf")!;
        Assert.Equal(integer, leaf.ReturnType);
        Assert.Equal(integer, Assert.Single(leaf.Parameters).Type);
        Assert.Equal(new NamedType("nested_leaf"), model.Find<AliasDeclaration>("nested_leaf_alias")!.TargetType);

        var named = model.Find<CallbackDeclaration>("named_factory")!;
        Assert.Equal(new NamedType("nested_leaf_alias"), named.ReturnType);
        Assert.Equal(new NamedType("nested_leaf"), Assert.Single(named.Parameters).Type);

        var consumer = model.Find<CallbackDeclaration>("inline_consumer")!;
        var inline = Assert.IsType<FunctionPointerType>(Assert.Single(consumer.Parameters).Type);
        Assert.Equal(integer, inline.ReturnType);
        Assert.Equal(integer, Assert.Single(inline.Parameters).Type);

        var factory = model.Find<CallbackDeclaration>("inline_factory")!;
        Assert.Equal(new PrimitiveType(PrimitiveKind.Short), Assert.Single(factory.Parameters).Type);
        var returned = Assert.IsType<FunctionPointerType>(factory.ReturnType);
        Assert.Equal(integer, returned.ReturnType);
        Assert.Equal(new PrimitiveType(PrimitiveKind.Long), Assert.Single(returned.Parameters).Type);

        var slots = model.Find<CallbackDeclaration>("nested_slots")!;
        var slot = Assert.IsType<PointerType>(Assert.Single(slots.Parameters).Type);
        Assert.IsType<FunctionPointerType>(slot.ElementType);
        Assert.Equal(5, model.Callbacks.Count());
        Assert.Null(model.Find<CallbackDeclaration>("bad_leaf"));

        var types = GetOutput(result, "Types");
        Assert.Contains("delegate int NestedLeaf(int arg0);", types);
        Assert.Contains("alias NestedLeafAlias = NestedLeaf;", types);
        Assert.Contains("delegate NestedLeafAlias NamedFactory(NestedLeaf arg0);", types);
        Assert.Contains("delegate int InlineConsumerArg0Proc(int arg0);", types);
        Assert.Contains("delegate void InlineConsumer(InlineConsumerArg0Proc arg0);", types);
        Assert.Contains($"delegate int InlineFactoryReturnProc({nativeLong} arg0);", types);
        Assert.Contains("delegate InlineFactoryReturnProc InlineFactory(short arg0);", types);
        Assert.Contains("delegate void NestedSlots(nint* arg0);", types);
        Assert.DoesNotContain("fn*(", types);
        var native = GetOutput(result, "Native");
        Assert.Contains("UseNamed(NamedFactory value)", native);
        Assert.Contains("UseInline(InlineConsumer value)", native);
        Assert.Contains("UseFactory(InlineFactory value)", native);
        Assert.Contains("UseSlots(NestedSlots value)", native);
    }

    [Theory]
    [InlineData("use_bad_named", "bad_leaf", DiagnosticIds.UnsupportedDeclaration)]
    [InlineData("use_bad_inline", "bad_inline", DiagnosticIds.UnsupportedDeclaration)]
    [InlineData("use_bad_aggregate", "bad_aggregate", DiagnosticIds.UnsupportedLayout)]
    public async Task RejectsInvalidNestedIncludedCallbacks(string symbol, string callback, string diagnosticId)
    {
        var result = await GenerateAsync("Functions", "included_nested_callbacks.h", symbols: symbol);
        Assert.False(result.Success);
        Assert.NotNull(result.Model);
        Assert.NotNull(result.Model.Find<CallbackDeclaration>(callback));
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == diagnosticId &&
            diagnostic.Severity == BindgenDiagnosticSeverity.Error && diagnostic.Message.Contains($"'{callback}'"));
    }

    [Fact]
    public async Task PartialSelectionRemovesInvalidNestedCallbackDependencies()
    {
        // Explicitly requested unsupported functions still produce a missing
        // symbol error. Inspect the retained model rather than relaxing it.
        var result = await GenerateAsync("Functions", "included_nested_callbacks.h", allowPartial: true,
            symbols: "use_bad_named;use_bad_inline;use_bad_aggregate;independent");
        Assert.False(result.Success);
        Assert.NotNull(result.Model);
        foreach (var name in new[] { "bad_leaf", "bad_named", "bad_inline", "bad_aggregate" })
        {
            Assert.Null(result.Model.Find<CallbackDeclaration>(name));
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.PartialAbiSkipped &&
                diagnostic.Message.Contains($"'{name}'"));
        }

        Assert.Single(result.Model.Functions, function => function.NativeName == "independent");
        Assert.DoesNotContain(result.Model.Functions, function => function.NativeName.StartsWith("use_bad_", StringComparison.Ordinal));
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.MissingSymbol);
    }

    [Fact]
    public async Task PreservesIndependentConventionsOfNestedIncludedCallbacks()
    {
        var result = await GenerateAsync("Functions", "included_nested_callbacks.h", "i686-pc-windows-msvc", symbols: "use_system");
        AssertSuccessful(result);
        var model = result.Model!;
        Assert.Equal(CallingConvention.System, model.Find<CallbackDeclaration>("system_leaf")!.CallingConvention);
        var consumer = model.Find<CallbackDeclaration>("system_consumer")!;
        Assert.Equal(CallingConvention.C, consumer.CallingConvention);
        Assert.Equal(new NamedType("system_leaf"), Assert.Single(consumer.Parameters).Type);
        var types = GetOutput(result, "Types");
        Assert.Contains("public unsafe \"system\" delegate int SystemLeaf(int arg0);", types);
        Assert.Contains("public unsafe \"C\" delegate void SystemConsumer(SystemLeaf arg0);", types);
    }

    [Theory]
    [InlineData("x86_64-unknown-linux-gnu", "ulong")]
    [InlineData("x86_64-pc-windows-msvc", "uint")]
    [InlineData("aarch64-unknown-linux-gnu", "ulong")]
    [InlineData("i686-unknown-linux-gnu", "uint")]
    public async Task ResolvesIncludedArrayTypedefsWithNativeExtents(string target, string nativeLong)
    {
        const string symbols = "use_holder;consume_words;consume_grid;consume_readonly;consume_row;consume_fixed_row;consume_local";
        var result = await GenerateAsync("Types", "included_array_types.h", target, symbols: symbols);
        AssertSuccessful(result);

        var model = result.Model!;
        var integer = new PrimitiveType(PrimitiveKind.Int);
        var words = new ArrayType(new PrimitiveType(PrimitiveKind.ULong), 4);
        Assert.Equal(words, model.Find<AliasDeclaration>("included_words")!.TargetType);
        Assert.Equal(words, model.Find<AliasDeclaration>("words_alias")!.TargetType);
        Assert.Equal(new ArrayType(words, 2), model.Find<AliasDeclaration>("included_grid")!.TargetType);
        Assert.Equal(new ArrayType(new PointerType(integer), 5), model.Find<AliasDeclaration>("included_slots")!.TargetType);
        Assert.Equal(new PointerType(words), model.Find<AliasDeclaration>("included_row")!.TargetType);
        Assert.Equal(new PointerType(words, IsConst: true), model.Find<AliasDeclaration>("included_fixed_row")!.TargetType);
        Assert.Equal(new ArrayType(new PointerType(words), 2), model.Find<AliasDeclaration>("included_rows")!.TargetType);
        Assert.Equal(new NamedType("included_words"), model.Find<AliasDeclaration>("local_words")!.TargetType);
        Assert.False(model.Find<StructDeclaration>("array_holder")!.IsOpaque);
        Assert.Null(model.Find<AliasDeclaration>("included_unused_array"));
        Assert.Null(model.Find<AliasDeclaration>("included_readonly"));
        Assert.Null(model.Find<FunctionDeclaration>("dependency_function"));

        Assert.Equal(new PointerType(new PrimitiveType(PrimitiveKind.ULong)),
            Assert.Single(model.Find<FunctionDeclaration>("consume_words")!.Parameters).Type);
        Assert.Equal(new PointerType(new NamedType("included_words")),
            Assert.Single(model.Find<FunctionDeclaration>("consume_grid")!.Parameters).Type);
        Assert.Equal(new PointerType(integer, IsConst: true),
            Assert.Single(model.Find<FunctionDeclaration>("consume_readonly")!.Parameters).Type);

        var types = GetOutput(result, "Types");
        Assert.Contains($"alias IncludedWords = {nativeLong}[4];", types);
        Assert.Contains($"alias WordsAlias = {nativeLong}[4];", types);
        Assert.Contains($"alias IncludedGrid = {nativeLong}[4][2];", types);
        Assert.Contains("alias IncludedSlots = int*[5];", types);
        Assert.Contains($"alias IncludedRows = {nativeLong}[4]*[2];", types);
        Assert.Contains($"alias IncludedRow = {nativeLong}[4]*;", types);
        Assert.Contains($"alias IncludedFixedRow = {nativeLong}[4]*;", types);
        Assert.Contains("alias LocalWords = IncludedWords;", types);
        Assert.Contains("WordsAlias Words;", types);
        Assert.Contains("IncludedGrid Grid;", types);
        Assert.Contains("IncludedRows Rows;", types);
        var native = GetOutput(result, "Native");
        Assert.Contains($"ConsumeWords({nativeLong}* value)", native);
        Assert.Contains("ConsumeGrid(IncludedWords* value)", native);
        Assert.Contains("ConsumeReadonly(int* value)", native);
        Assert.Contains("ConsumeRow(IncludedRow value)", native);
        Assert.Contains("ConsumeFixedRow(IncludedFixedRow value)", native);
        Assert.Contains("ConsumeLocal(LocalWords* value)", native);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IncludedIncompleteArraysDoNotInventInlineStorage(bool allowPartial)
    {
        const string symbols = "use_flexible;use_zero;use_tail;use_zero_array";
        var result = await GenerateAsync("Types", "included_array_types.h", allowPartial: allowPartial, symbols: symbols);
        AssertSuccessful(result);

        var model = result.Model!;
        var element = new PrimitiveType(PrimitiveKind.Byte);
        Assert.Equal(new ArrayType(element, null), model.Find<AliasDeclaration>("included_tail")!.TargetType);
        Assert.Equal(new ArrayType(element, 0), model.Find<AliasDeclaration>("included_zero")!.TargetType);
        Assert.True(model.Find<StructDeclaration>("flexible_holder")!.IsOpaque);
        Assert.True(model.Find<StructDeclaration>("zero_holder")!.IsOpaque);
        var types = string.Join("\n", result.Output!.Files.Where(file => file.RelativePath.EndsWith("Types.cvl", StringComparison.Ordinal))
            .Select(file => file.Content));
        Assert.DoesNotContain("alias IncludedTail", types);
        Assert.DoesNotContain("alias IncludedZero", types);
        var native = GetOutput(result, "Native");
        Assert.Contains("UseFlexible(void* value)", native);
        Assert.Contains("UseZero(void* value)", native);
        Assert.Contains("UseTail(void* value)", native);
        Assert.Contains("UseZeroArray(void* value)", native);
    }

    [Theory]
    [InlineData("get_flexible")]
    [InlineData("get_zero")]
    public async Task RejectsRecordsEmbeddingIncludedIncompleteArraysByValue(string symbol)
    {
        var result = await GenerateAsync("Types", "included_array_types.h", symbols: symbol);
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedLayout &&
            diagnostic.Severity == BindgenDiagnosticSeverity.Error && diagnostic.Message.Contains($"'{symbol}'"));
    }

    [Fact]
    public async Task DoesNotImportAttributedIncludedArrayTypedef()
    {
        var result = await GenerateAsync("Types", "included_array_types.h", symbols: "unsupported_aligned");
        AssertSuccessful(result);
        Assert.Null(result.Model!.Find<AliasDeclaration>("included_aligned_array"));
        Assert.Contains("UnsupportedAligned(void* value)", GetOutput(result, "Native"));
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedType &&
            diagnostic.Message.Contains("'included_aligned_array'"));
    }

    [Theory]
    [InlineData("x86_64-unknown-linux-gnu")]
    [InlineData("x86_64-pc-windows-msvc")]
    [InlineData("aarch64-unknown-linux-gnu")]
    [InlineData("i686-unknown-linux-gnu")]
    public async Task ResolvesIncludedCallbackArraysWithInlineStorage(string target)
    {
        const string symbols = "use_storage;consume_entries;consume_matrix;consume_table;consume_inline_table";
        var result = await GenerateAsync("Functions", "included_callback_arrays.h", target, symbols: symbols);
        AssertSuccessful(result);

        var model = result.Model!;
        Assert.Single(model.Callbacks);
        Assert.NotNull(model.Find<CallbackDeclaration>("external_entry"));
        Assert.Equal(new NamedType("external_entry"), model.Find<AliasDeclaration>("external_entry_alias")!.TargetType);

        var entries = new ArrayType(new NamedType("external_entry_alias"), 3);
        Assert.Equal(entries, model.Find<AliasDeclaration>("external_entries")!.TargetType);
        Assert.Equal(new ArrayType(entries, 2), model.Find<AliasDeclaration>("external_matrix")!.TargetType);
        var slots = Assert.IsType<ArrayType>(model.Find<AliasDeclaration>("external_slots")!.TargetType);
        Assert.Equal(4L, slots.Length);
        Assert.IsType<FunctionPointerType>(Assert.IsType<PointerType>(slots.ElementType).ElementType);

        var inline = Assert.IsType<ArrayType>(model.Find<AliasDeclaration>("external_inline_entries")!.TargetType);
        Assert.Equal(2L, inline.Length);
        var callback = Assert.IsType<FunctionPointerType>(inline.ElementType);
        Assert.Equal(new PrimitiveType(PrimitiveKind.Int), callback.ReturnType);
        Assert.Equal(new PrimitiveType(PrimitiveKind.Int), Assert.Single(callback.Parameters).Type);

        Assert.Equal(new PointerType(new NamedType("external_entries")), model.Find<AliasDeclaration>("external_table")!.TargetType);
        Assert.Equal(new PointerType(new NamedType("external_inline_entries")), model.Find<AliasDeclaration>("external_inline_table")!.TargetType);
        Assert.Equal(new PointerType(new NamedType("external_entry_alias")),
            Assert.Single(model.Find<FunctionDeclaration>("consume_entries")!.Parameters).Type);
        Assert.Equal(new PointerType(new NamedType("external_entries")),
            Assert.Single(model.Find<FunctionDeclaration>("consume_matrix")!.Parameters).Type);
        Assert.False(model.Find<StructDeclaration>("callback_storage")!.IsOpaque);
        Assert.Null(model.Find<AliasDeclaration>("unused_entries"));
        Assert.Null(model.Find<CallbackDeclaration>("unused_entry"));

        var types = GetOutput(result, "Types");
        Assert.Contains("delegate int ExternalEntry(int arg0);", types);
        Assert.Contains("alias ExternalEntryAlias = ExternalEntry;", types);
        Assert.Contains("alias ExternalEntries = ExternalEntryAlias[3];", types);
        Assert.Contains("alias ExternalMatrix = ExternalEntryAlias[3][2];", types);
        Assert.Contains("alias ExternalSlots = nint*[4];", types);
        Assert.Contains("delegate int ExternalInlineEntriesProc(int arg0);", types);
        Assert.Contains("alias ExternalInlineEntries = ExternalInlineEntriesProc[2];", types);
        Assert.Contains("alias ExternalTable = ExternalEntries*;", types);
        Assert.Contains("alias ExternalInlineTable = ExternalInlineEntries*;", types);
        Assert.Contains("ExternalEntries Entries;", types);
        Assert.Contains("ExternalMatrix Matrix;", types);
        Assert.Contains("ExternalSlots Slots;", types);
        Assert.Contains("ExternalInlineEntries InlineEntries;", types);
        Assert.DoesNotContain("fn*(", types);
        var native = GetOutput(result, "Native");
        Assert.Contains("ConsumeEntries(nint* value)", native);
        Assert.Contains("ConsumeMatrix(ExternalEntries* value)", native);
        Assert.Contains("ConsumeTable(ExternalTable value)", native);
        Assert.Contains("ConsumeInlineTable(ExternalInlineTable value)", native);
    }

    [Theory]
    [InlineData("use_bad", "bad_entry")]
    [InlineData("use_bad_inline", "bad_inline_entries")]
    [InlineData("use_legacy", "legacy_entries")]
    public async Task RejectsInvalidIncludedCallbackArrayElements(string symbol, string declaration)
    {
        var result = await GenerateAsync("Functions", "included_callback_arrays.h", symbols: symbol);
        Assert.False(result.Success);
        Assert.NotNull(result.Model);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedDeclaration &&
            diagnostic.Severity == BindgenDiagnosticSeverity.Error && diagnostic.Message.Contains($"'{declaration}'"));
    }

    [Fact]
    public async Task PartialSelectionOmitsInvalidIncludedCallbackArrayDependencies()
    {
        var result = await GenerateAsync("Functions", "included_callback_arrays.h", allowPartial: true,
            symbols: "use_bad;use_bad_inline;use_legacy;independent");
        Assert.False(result.Success);
        Assert.NotNull(result.Model);
        foreach (var name in new[] { "bad_entry", "bad_entries", "bad_inline_entries", "legacy_entries", "bad_storage", "bad_inline_storage", "legacy_storage" })
        {
            Assert.DoesNotContain(result.Model.Declarations, declaration => declaration.NativeName == name);
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.PartialAbiSkipped &&
                diagnostic.Message.Contains($"'{name}'"));
        }

        var function = Assert.Single(result.Model.Functions);
        Assert.Equal("independent", function.NativeName);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.MissingSymbol);
    }

    [Fact]
    public async Task ImportsOnlyExplicitIncludedDeclarationHeaders()
    {
        var baseline = await GenerateAsync("Types", "multi_header.h");
        AssertSuccessful(baseline);
        Assert.Null(baseline.Model!.Find<FunctionDeclaration>("library_read"));
        Assert.Null(baseline.Model.Find<StructDeclaration>("library_record"));

        var result = await GenerateAsync("Types", "multi_header.h", includeHeaders: "multi_header_types.h;multi_header_api.h;./multi_header_types.h");
        AssertSuccessful(result);

        var model = result.Model!;
        Assert.NotNull(model.Find<FunctionDeclaration>("entry_function"));
        var read = model.Find<FunctionDeclaration>("library_read")!;
        Assert.Equal(new NamedType("library_result"), read.ReturnType);
        Assert.Equal(new PointerType(new NamedType("library_record")), Assert.Single(read.Parameters).Type);
        Assert.EndsWith("multi_header_api.h", read.Location!.FilePath);
        var record = model.Find<StructDeclaration>("library_record")!;
        Assert.False(record.IsOpaque);
        Assert.EndsWith("multi_header_types.h", record.Location!.FilePath);
        Assert.NotNull(model.Find<EnumDeclaration>("library_result"));
        Assert.NotNull(model.Find<CallbackDeclaration>("library_callback"));
        Assert.Null(model.Find<FunctionDeclaration>("external_function"));
        Assert.Null(model.Find<FunctionDeclaration>("library_internal"));
        Assert.Null(model.Find<StructDeclaration>("external_record"));
        var included = model.Find<ConstantDeclaration>("INCLUDED_MACRO")!;
        Assert.Equal("29", included.EvaluatedValue);
        Assert.EndsWith("multi_header_types.h", included.Location!.FilePath);
        Assert.NotNull(model.Find<ConstantDeclaration>("ENTRY_MACRO"));
        Assert.Null(baseline.Model.Find<ConstantDeclaration>("INCLUDED_MACRO"));

        var types = GetOutput(result, "Types");
        Assert.Contains("struct LibraryRecord", types);
        Assert.Contains("delegate int LibraryCallback(int arg0);", types);
        Assert.Contains("LibraryCallback Callback;", types);
        var api = GetOutput(result, "Api");
        Assert.Contains("LibraryResult LibraryRead(LibraryRecord* value)", api);
        Assert.DoesNotContain("ExternalFunction(", api);
        Assert.DoesNotContain("LibraryInternal(", api);
    }

    [Fact]
    public async Task ExportsActiveMacrosFromSelectedHeadersIncludingMacroOnlyFiles()
    {
        var result = await GenerateAsync("Types", "multi_header.h",
            includeHeaders: "multi_header_types.h;multi_header_constants.h");
        AssertSuccessful(result);

        var model = result.Model!;
        var expected = new (string Name, string Value)[]
        {
            ("ENTRY_MACRO", "17"),
            ("INCLUDED_MACRO", "29"),
            ("LIBRARY_LIMIT", "42"),
            ("LIBRARY_WIDE", "64"),
            ("LIBRARY_REDEFINED", "31")
        };
        foreach (var (name, value) in expected)
        {
            Assert.Equal(value, model.Find<ConstantDeclaration>(name)!.EvaluatedValue);
        }

        Assert.Equal(new PrimitiveType(PrimitiveKind.ULong), model.Find<ConstantDeclaration>("LIBRARY_WIDE")!.Type);
        Assert.EndsWith("multi_header_constants.h", model.Find<ConstantDeclaration>("LIBRARY_LIMIT")!.Location!.FilePath);
        Assert.EndsWith("multi_header_constants.h", model.Find<ConstantDeclaration>("LIBRARY_REDEFINED")!.Location!.FilePath);
        Assert.Contains("public string LibraryLabel()", GetOutput(result, "Constants"));
        Assert.Contains("return \"multi-header\";", GetOutput(result, "Constants"));

        foreach (var name in new[] { "LIBRARY_REMOVED", "LIBRARY_FOREIGN", "LIBRARY_INACTIVE", "EXTERNAL_BASE", "LIBRARY_TEMPORARY", "LIBRARY_FUNCTION" })
        {
            Assert.Null(model.Find<ConstantDeclaration>(name));
        }
    }

    [Fact]
    public async Task SelectsMacroOnlyHeaderConstantByNativeName()
    {
        var result = await GenerateAsync("Types", "multi_header.h", symbols: "LIBRARY_LIMIT",
            includeHeaders: "multi_header_constants.h");
        AssertSuccessful(result);
        Assert.Equal("LIBRARY_LIMIT", Assert.Single(result.Model!.Constants).NativeName);
        Assert.Empty(result.Model.Functions);
    }

    [Fact]
    public async Task SelectsIncludedSymbolsWithTheirTypeDependencies()
    {
        var result = await GenerateAsync("Types", "multi_header.h", symbols: "library_read",
            includeHeaders: "multi_header_types.h;multi_header_api.h");
        AssertSuccessful(result);
        var model = result.Model!;
        Assert.Equal("library_read", Assert.Single(model.Functions).NativeName);
        Assert.NotNull(model.Find<StructDeclaration>("library_record"));
        Assert.NotNull(model.Find<CallbackDeclaration>("library_callback"));
        Assert.NotNull(model.Find<EnumDeclaration>("library_result"));
    }

    [Theory]
    [InlineData(";", "requires at least one")]
    [InlineData("missing.h", "was not found")]
    [InlineData("included_array_types.h", "not present in the Clang preprocessor trace")]
    public async Task RejectsUnavailableIncludedDeclarationHeaders(string headers, string message)
    {
        var result = await GenerateAsync("Types", "multi_header.h", includeHeaders: headers);
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Message.Contains(message, StringComparison.Ordinal));
    }

    [Fact]
    public async Task RejectsMultiHeaderLayoutPreviewUntilSourceCoordinatesAreVerified()
    {
        var result = await GenerateAsync("Types", "multi_header.h", previewLayout: true, includeHeaders: "multi_header_types.h");
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Message.Contains("--include-headers cannot yet be combined with --preview-layout"));
    }

    [Theory]
    [InlineData("scalar_add", "public unsafe int ScalarAdd(int left, int right)", "return Fixture.Native.ScalarAdd(left, right);")]
    [InlineData("scalar_reset", "public unsafe void ScalarReset()", "Fixture.Native.ScalarReset();")]
    [InlineData("scalar_get", "public unsafe int ScalarGet()", "return Fixture.Native.ScalarGet();")]
    public async Task NativeScalarWrappersRequireExplicitUnsafe(string symbol, string signature, string forwarding)
    {
        var result = await GenerateAsync("Functions", "scalar_safety.h", symbols: symbol);
        AssertSuccessful(result);
        var api = GetOutput(result, "Api");
        Assert.Contains(signature, api);
        Assert.Contains(forwarding, api);
        Assert.DoesNotContain("[UnsafeBody]", api);
    }

    [Fact]
    public async Task PreservesPointerTypedefNamesAndSafety()
    {
        var result = await GenerateAsync("Types", "pointer_aliases.h");
        AssertSuccessful(result);

        var model = result.Model!;
        Assert.Equal(new PointerType(new PrimitiveType(PrimitiveKind.Int)), model.Find<AliasDeclaration>("int_pointer")!.TargetType);
        Assert.Equal(new NamedType("int_pointer"), model.Find<AliasDeclaration>("pointer_alias")!.TargetType);
        Assert.Equal(new PointerType(new NamedType("pointer_alias")), model.Find<AliasDeclaration>("pointer_slot")!.TargetType);
        Assert.Equal(new PointerType(new NamedType("pointer_alias"), IsConst: true),
            Assert.Single(model.Find<FunctionDeclaration>("output_const_pointer")!.Parameters).Type);

        var types = GetOutput(result, "Types");
        Assert.Contains("alias IntPointer = int*;", types);
        Assert.Contains("alias PointerAlias = IntPointer;", types);
        Assert.Contains("alias PointerSlot = nint*;", types);
        Assert.Contains("alias RowValues = int[4];", types);

        var native = GetOutput(result, "Native");
        Assert.Contains("PointerAlias AcquirePointer()", native);
        Assert.Contains("UsePointer(PointerAlias value)", native);
        Assert.Contains("UseSlot(PointerSlot slot)", native);
        Assert.Contains("OutputPointer(nint* value)", native);
        Assert.Contains("OutputConstPointer(nint* value)", native);
        Assert.Contains("UseRow(RowValues* row)", native);

        var api = GetOutput(result, "Api");
        Assert.Contains("public unsafe PointerAlias AcquirePointer()", api);
        Assert.Contains("public unsafe void UsePointer(PointerAlias value)", api);
        Assert.Contains("public unsafe void UseSlot(PointerSlot slot)", api);
        Assert.Contains("public unsafe void OutputPointer(nint* value)", api);
        Assert.Contains("public unsafe void OutputConstPointer(nint* value)", api);
        Assert.Contains("public unsafe ItemId NextId(ItemId value)", api);
        Assert.DoesNotContain("[UnsafeBody]", api);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.PointerIndirectionErased &&
            diagnostic.Message.Contains("'output_pointer'"));
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.PointerIndirectionErased &&
            diagnostic.Message.Contains("'pointer_slot'"));
    }

    [Fact]
    public async Task ConvertsRecordsAndFixedArrays()
    {
        var result = await GenerateAsync("Records", "aggregates.h");
        AssertSuccessful(result);

        var model = result.Model!;
        var container = model.Find<StructDeclaration>("container")!;
        Assert.False(container.IsOpaque);
        Assert.Equal(new NamedType("point"), container.Fields[0].Type);
        Assert.Equal(new ArrayType(new PrimitiveType(PrimitiveKind.Int), 4), container.Fields[1].Type);
        var union = model.Find<UnionDeclaration>("number")!;
        Assert.False(union.IsOpaque);
        Assert.Equal(new PrimitiveType(PrimitiveKind.Int), union.Fields[0].Type);
        Assert.Equal(new PrimitiveType(PrimitiveKind.Float), union.Fields[1].Type);

        var types = GetOutput(result, "Types");
        Assert.Contains("public struct Point", types);
        Assert.Contains("public struct Container", types);
        Assert.Contains("Point Origin;", types);
        Assert.Contains("int[4] Values;", types);
        Assert.Contains("public unsafe union Number", types);
        Assert.Contains("int Integer;", types);
        Assert.Contains("float Real;", types);
        var native = GetOutput(result, "Native");
        Assert.Contains("ReadContainer(Container* value)", native);
        Assert.Contains("ReadNumber(Number* value)", native);
    }

    [Fact]
    public async Task ImportsNamedTagsDeclaredInsideRecords()
    {
        var result = await GenerateAsync("Records", "nested_named_tags.h");
        AssertSuccessful(result);

        var model = result.Model!;
        var envelope = model.Find<StructDeclaration>("envelope")!;
        var payload = model.Find<StructDeclaration>("payload")!;
        var point = model.Find<StructDeclaration>("point")!;
        Assert.False(envelope.IsOpaque);
        Assert.False(payload.IsOpaque);
        Assert.False(point.IsOpaque);
        Assert.Equal(new NamedType("payload"), envelope.Fields[0].Type);
        Assert.Equal(new NamedType("number"), envelope.Fields[1].Type);
        Assert.Equal(new NamedType("status"), envelope.Fields[2].Type);
        Assert.Equal(new NamedType("point"), payload.Fields[0].Type);
        Assert.Equal(2, point.Fields.Count);
        Assert.False(model.Find<UnionDeclaration>("number")!.IsOpaque);
        Assert.Equal(2, model.Find<EnumDeclaration>("status")!.Values.Count);

        var types = GetOutput(result, "Types");
        Assert.Contains("public struct Point", types);
        Assert.Contains("Point Origin;", types);
        Assert.Contains("Payload Data;", types);
        Assert.Contains("Number Value;", types);
        Assert.Contains("Status State;", types);
        Assert.True(types.IndexOf("struct Point", StringComparison.Ordinal) < types.IndexOf("struct Payload", StringComparison.Ordinal));
        Assert.True(types.IndexOf("struct Payload", StringComparison.Ordinal) < types.IndexOf("struct Envelope", StringComparison.Ordinal));
        Assert.True(types.IndexOf("union Number", StringComparison.Ordinal) < types.IndexOf("struct Envelope", StringComparison.Ordinal));
        Assert.True(types.IndexOf("enum Status", StringComparison.Ordinal) < types.IndexOf("struct Envelope", StringComparison.Ordinal));

        var native = GetOutput(result, "Native");
        Assert.Contains("UseEnvelope(Envelope* value)", native);
        Assert.Contains("UsePayload(Payload* value)", native);
        Assert.Contains("UsePoint(Point* value)", native);
        Assert.Contains("UseNumber(Number* value)", native);
    }

    [Fact]
    public async Task MaterializesAnonymousRecordsWithNamedFields()
    {
        var result = await GenerateAsync("Records", "anonymous_named_fields.h");
        AssertSuccessful(result);

        var model = result.Model!;
        var envelope = model.Find<StructDeclaration>("envelope")!;
        var point = model.Find<StructDeclaration>("envelope_point_record_2")!;
        var items = model.Find<UnionDeclaration>("envelope_items_record")!;
        var box = model.Find<StructDeclaration>("box")!;
        Assert.False(envelope.IsOpaque);
        Assert.False(point.IsOpaque);
        Assert.False(items.IsOpaque);
        Assert.False(box.IsOpaque);
        Assert.Equal(new NamedType("envelope_point_record_2"), envelope.Fields[0].Type);
        Assert.Equal(new NamedType("envelope_point_record_2_value_record"), point.Fields[1].Type);
        Assert.Equal(new ArrayType(new NamedType("envelope_items_record"), 3), envelope.Fields[1].Type);
        Assert.Equal(new NamedType("envelope_items_record"), envelope.Fields[2].Type);
        Assert.Equal(new PointerType(new NamedType("envelope_pointer_record")), envelope.Fields[3].Type);
        Assert.Equal(new NamedType("box_embedded_record"), Assert.Single(box.Fields).Type);
        Assert.Equal("existing", Assert.Single(model.Find<StructDeclaration>("envelope_point_record")!.Fields).Name);
        Assert.Single(model.Unions, union => union.NativeName == "envelope_items_record");
        Assert.True(model.Find<StructDeclaration>("unsupported")!.IsOpaque);
        Assert.True(model.Find<StructDeclaration>("bad_child_bits_record")!.IsOpaque);
        Assert.True(model.Find<StructDeclaration>("bad_child")!.IsOpaque);
        Assert.True(model.Find<StructDeclaration>("bad_parent")!.IsOpaque);

        var types = GetOutput(result, "Types");
        Assert.Contains("EnvelopePointRecord2 Point;", types);
        Assert.Contains("EnvelopePointRecord2ValueRecord Value;", types);
        Assert.Contains("EnvelopeItemsRecord[3] Items;", types);
        Assert.Contains("EnvelopeItemsRecord Item;", types);
        Assert.Contains("EnvelopePointerRecord* Pointer;", types);
        Assert.Contains("BoxEmbeddedRecord Embedded;", types);
        Assert.DoesNotContain("(unnamed ", types);
        Assert.DoesNotContain("(anonymous ", types);
        Assert.True(types.IndexOf("union EnvelopePointRecord2ValueRecord", StringComparison.Ordinal) <
            types.IndexOf("struct EnvelopePointRecord2", StringComparison.Ordinal));

        var native = GetOutput(result, "Native");
        Assert.Contains("UseEnvelope(Envelope* value)", native);
        Assert.Contains("UseBox(Box* value)", native);
        Assert.Contains("UseUnsupported(void* value)", native);
        Assert.Contains("UseBadParent(void* value)", native);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedLayout &&
            diagnostic.Message.Contains("'unsupported'"));
    }

    [Theory]
    [InlineData("x86_64-unknown-linux-gnu", false)]
    [InlineData("x86_64-unknown-linux-gnu", true)]
    [InlineData("x86_64-pc-windows-msvc", true)]
    [InlineData("aarch64-unknown-linux-gnu", true)]
    public async Task PreservesBitFieldFactsWithoutEmittingUnsupportedStorage(string target, bool previewLayout)
    {
        var result = await GenerateAsync("Records", "bitfield_facts.h", target, allowPartial: true, previewLayout: previewLayout);
        AssertSuccessful(result);

        var model = result.Model!;
        var bits = model.Find<StructDeclaration>("bits")!;
        var variants = model.Find<UnionDeclaration>("variants")!;
        var unnamed = model.Find<StructDeclaration>("only_unnamed")!;
        var unsigned = new PrimitiveType(PrimitiveKind.UInt);

        Assert.Equal(new[]
        {
            new Field("first", unsigned, 3),
            new Field("", unsigned, 5),
            new Field("", unsigned, 0),
            new Field("second", new PrimitiveType(PrimitiveKind.Int), 7),
            new Field("active", new PrimitiveType(PrimitiveKind.Bool), 1),
            new Field("bitfield_1", unsigned)
        }, bits.Fields.ToArray());
        Assert.Equal(new[]
        {
            new Field("word", unsigned, 9),
            new Field("", unsigned, 2),
            new Field("whole", new PrimitiveType(PrimitiveKind.Int))
        }, variants.Fields.ToArray());
        Assert.Equal(new[]
        {
            new Field("", unsigned, 3),
            new Field("", unsigned, 0)
        }, unnamed.Fields.ToArray());

        Assert.All(bits.Fields.Take(5), field => Assert.True(field.IsBitField));
        Assert.False(bits.Fields[^1].IsBitField);
        Assert.All(bits.Fields.Concat(variants.Fields).Concat(unnamed.Fields), field => Assert.False(field.IsAnonymous));
        Assert.True(bits.IsOpaque);
        Assert.True(variants.IsOpaque);
        Assert.True(unnamed.IsOpaque);
        Assert.True(model.Find<StructDeclaration>("embedded")!.IsOpaque);
        Assert.Null(bits.NativeLayout);
        Assert.Null(variants.NativeLayout);
        Assert.Null(unnamed.NativeLayout);
        Assert.Null(bits.PreviewLayout);
        Assert.Null(variants.PreviewLayout);

        var ordinary = model.Find<StructDeclaration>("ordinary")!;
        Assert.False(ordinary.IsOpaque);
        if (previewLayout)
            Assert.NotNull(ordinary.NativeLayout);

        var native = GetOutput(result, "Native");
        Assert.Contains("UseBits(void* value)", native);
        Assert.Contains("UseVariants(void* value)", native);
        Assert.Contains("UseOnlyUnnamed(void* value)", native);
        Assert.Contains("UseEmbedded(void* value)", native);
        Assert.Contains("UseOrdinary(Ordinary* value)", native);
        Assert.DoesNotContain("GetBits(", native);
        Assert.DoesNotContain("GetVariants(", native);
        Assert.DoesNotContain("GetOnlyUnnamed(", native);
        Assert.Null(model.Find<FunctionDeclaration>("get_bits"));
        Assert.Null(model.Find<FunctionDeclaration>("get_variants"));
        Assert.Null(model.Find<FunctionDeclaration>("get_only_unnamed"));

        foreach (var name in new[] { "bits", "variants", "only_unnamed" })
        {
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedLayout &&
                diagnostic.Message.Contains($"'{name}'") && diagnostic.Message.Contains("bitfields"));
        }
    }

    [Fact]
    public async Task RejectsBitFieldRecordsByValueInStrictMode()
    {
        var result = await GenerateAsync("Records", "bitfield_facts.h");
        Assert.False(result.Success);
        Assert.NotNull(result.Model);

        foreach (var name in new[] { "get_bits", "get_variants", "get_only_unnamed" })
        {
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedLayout &&
                diagnostic.Severity == BindgenDiagnosticSeverity.Error && diagnostic.Message.Contains($"'{name}'"));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RejectsIncompleteArrayStorageThroughAliases(bool previewLayout)
    {
        var result = await GenerateAsync("Records", "array_alias_layout.h", allowPartial: true, previewLayout: previewLayout);
        AssertSuccessful(result);

        var model = result.Model!;
        Assert.Equal(new ArrayType(new PrimitiveType(PrimitiveKind.Byte), null), model.Find<AliasDeclaration>("tail")!.TargetType);
        Assert.Equal(new ArrayType(new PrimitiveType(PrimitiveKind.Byte), 0), model.Find<AliasDeclaration>("empty")!.TargetType);
        Assert.Equal(new NamedType("tail"), model.Find<AliasDeclaration>("tail_alias")!.TargetType);
        Assert.Equal(new NamedType("empty"), model.Find<AliasDeclaration>("empty_alias")!.TargetType);

        foreach (var name in new[] { "flexible", "zero" })
        {
            var record = model.Find<StructDeclaration>(name)!;
            Assert.True(record.IsOpaque);
            Assert.Null(record.NativeLayout);
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedLayout &&
                diagnostic.Message.Contains($"'{name}'"));
        }

        var ordinary = model.Find<StructDeclaration>("ordinary")!;
        Assert.False(ordinary.IsOpaque);
        Assert.False(model.Find<StructDeclaration>("pointers")!.IsOpaque);
        if (previewLayout)
        {
            Assert.NotNull(ordinary.NativeLayout);
            Assert.Equal(8, ordinary.NativeLayout.Size);
            Assert.Equal(new NativeFieldLayout("bytes", 4, 4, 1), ordinary.NativeLayout.Fields[1]);
            Assert.NotNull(ordinary.PreviewLayout);
            Assert.Contains("v0.6.0", model.Metadata["layout.preview"]);
        }

        var types = string.Join("\n", result.Output!.Files.Where(file =>
            file.RelativePath.EndsWith("Types.cvl", StringComparison.Ordinal)).Select(file => file.Content));
        Assert.Contains("alias Fixed = byte[4];", types);
        Assert.Contains("Fixed Bytes;", types);
        Assert.Contains("void* Flexible;", types);
        Assert.Contains("void* Zero;", types);
        Assert.Contains("void* Tail;", types);
        Assert.Contains("void* Empty;", types);
        Assert.DoesNotContain("alias Tail", types);
        Assert.DoesNotContain("alias Empty", types);

        var native = GetOutput(result, "Native");
        Assert.Contains("UseFlexible(void* value)", native);
        Assert.Contains("UseZero(void* value)", native);
        Assert.Contains("UseOrdinary(Ordinary* value)", native);
        Assert.Contains("UsePointers(Pointers* value)", native);
        Assert.Contains("UseTail(void* value)", native);
        Assert.Contains("UseEmpty(void* value)", native);
        Assert.DoesNotContain("GetFlexible(", native);
        Assert.DoesNotContain("GetZero(", native);
        Assert.Null(model.Find<FunctionDeclaration>("get_flexible"));
        Assert.Null(model.Find<FunctionDeclaration>("get_zero"));
    }

    [Fact]
    public async Task RejectsIncompleteArrayAliasRecordsByValueInStrictMode()
    {
        var result = await GenerateAsync("Records", "array_alias_layout.h");
        Assert.False(result.Success);
        Assert.NotNull(result.Model);
        foreach (var name in new[] { "get_flexible", "get_zero" })
        {
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedLayout &&
                diagnostic.Severity == BindgenDiagnosticSeverity.Error && diagnostic.Message.Contains($"'{name}'"));
        }
    }

    [Fact]
    public async Task EmitsSeparateCompilerLayoutChecksWithFinalTypeNames()
    {
        var result = await GenerateAsync("Records", "sdk_layout_checks.h", previewLayout: true);
        AssertSuccessful(result);

        var output = result.Output!;
        var checks = Assert.Single(output.Files, file => file.RelativePath == "layout-checks.cvl.txt").Content;
        Assert.Contains("int Main()", checks);
        Assert.Contains("if (sizeof<nuint>() != 8)", checks);
        Assert.Contains("if (sizeof<Fixture.SdkRecord>() != 8)", checks);
        Assert.Contains("if (alignof<Fixture.SdkRecord>() != 4)", checks);
        Assert.Contains("if (offsetof<Fixture.SdkRecord>(Tag) != 0)", checks);
        Assert.Contains("if (offsetof<Fixture.SdkRecord>(Value) != 4)", checks);
        Assert.Contains("if (sizeof<Fixture.Native.SdkRecord>() != 8)", checks);
        Assert.Contains("if (alignof<Fixture.Native.SdkRecord>() != 8)", checks);
        Assert.Contains("if (offsetof<Fixture.Native.SdkRecord>(Value) != 0)", checks);
        Assert.Contains("if (sizeof<Fixture.MixedFields>() != 12)", checks);
        Assert.Contains("if (offsetof<Fixture.MixedFields>(PackedValue) != 1)", checks);
        Assert.Contains("if (offsetof<Fixture.MixedFields>(Value) != 8)", checks);
        Assert.Contains("Layout mismatch: Fixture.MixedFields.PackedValue: offset; expected 1.", checks);
        Assert.Contains("Omitted: unsupported", checks);
        Assert.DoesNotContain("sizeof<Fixture.Unsupported>", checks);
        Assert.Contains("Layout checks passed for 3 records; 1 omitted.", checks);
        Assert.Contains("return 1;", checks);
        Assert.Contains("return 0;", checks);
        Assert.Contains("public struct SdkRecord", GetOutput(result, "Types"));
        Assert.Contains("internal struct SdkRecord", GetOutput(result, "NativeTypes"));
        Assert.DoesNotContain(output.Files.Where(file => file.RelativePath.EndsWith(".cvl", StringComparison.Ordinal)),
            file => file.Content.Contains("int Main()", StringComparison.Ordinal));

        var normal = await GenerateAsync("Records", "sdk_layout_checks.h");
        AssertSuccessful(normal);
        Assert.DoesNotContain(normal.Output!.Files, file => file.RelativePath == "layout-checks.cvl.txt");
    }

    [Fact]
    public async Task EmptyLayoutCheckCannotReportSuccess()
    {
        var result = await GenerateAsync("Types", "primitives.h", previewLayout: true);
        AssertSuccessful(result);

        var checks = Assert.Single(result.Output!.Files, file => file.RelativePath == "layout-checks.cvl.txt").Content;
        Assert.Contains("No complete target layout checks available.", checks);
        Assert.Contains("return 1;", checks);
        Assert.DoesNotContain("return 0;", checks);
    }

    [Theory]
    [InlineData("x86_64-unknown-linux-gnu", 8, 8)]
    [InlineData("x86_64-pc-windows-msvc", 4, 8)]
    [InlineData("aarch64-unknown-linux-gnu", 8, 8)]
    [InlineData("i686-unknown-linux-gnu", 4, 4)]
    public async Task ChecksMappedFieldWidthsInLayoutPreview(string target, long longSize, long pointerSize)
    {
        var result = await GenerateAsync("Records", "mapped_storage_widths.h", target, allowPartial: true, previewLayout: true);
        AssertSuccessful(result);

        var model = result.Model!;
        var valid = model.Find<StructDeclaration>("valid")!;
        Assert.False(valid.IsOpaque);
        Assert.NotNull(valid.PreviewLayout);
        Assert.Equal(longSize * 2, valid.NativeLayout!.Fields[0].Size);
        Assert.Equal(4, valid.NativeLayout.Fields[1].Size);
        Assert.Equal(pointerSize, valid.NativeLayout.Fields[2].Size);
        Assert.Equal(pointerSize, valid.NativeLayout.Fields[3].Size);

        foreach (var name in new[] { "wrong", "wrong_array", "embedding" })
        {
            var record = model.Find<StructDeclaration>(name)!;
            Assert.True(record.IsOpaque);
            Assert.Null(record.PreviewLayout);
            Assert.NotNull(record.NativeLayout);
        }

        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedLayout &&
            diagnostic.Message.Contains("'wrong.code'") && diagnostic.Message.Contains("measured size 2 bytes") &&
            diagnostic.Message.Contains("mapped storage size is 1 bytes"));
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedLayout &&
            diagnostic.Message.Contains("'wrong_array.values'") && diagnostic.Message.Contains("measured size 6 bytes") &&
            diagnostic.Message.Contains("mapped storage size is 3 bytes"));
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedLayout &&
            diagnostic.Message.Contains("'embedding.value'") && diagnostic.Message.Contains("unknown"));

        Assert.False(model.Find<StructDeclaration>("pointer_only")!.IsOpaque);
        var types = GetOutput(result, "Types");
        Assert.Contains("NativeLongAlias[2] Values;", types);
        Assert.Contains("Handler Callback;", types);
        Assert.Contains("void* Value;", types);

        var native = GetOutput(result, "Native");
        Assert.Contains("UseValid(Valid* value)", native);
        Assert.Contains("UseWrong(void* value)", native);
        Assert.Contains("UseWrongArray(void* value)", native);
        Assert.Contains("UseEmbedding(void* value)", native);
        Assert.Contains("UsePointerOnly(PointerOnly* value)", native);
        Assert.DoesNotContain("GetWrong(", native);
        Assert.Null(model.Find<FunctionDeclaration>("get_wrong"));
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.PartialAbiSkipped &&
            diagnostic.Message.Contains("'get_wrong'"));
    }

    [Theory]
    [InlineData("x86_64-unknown-linux-gnu")]
    [InlineData("x86_64-pc-windows-msvc")]
    [InlineData("aarch64-unknown-linux-gnu")]
    public async Task MeasuresAnonymousTypesThroughNamedFieldDesignators(string target)
    {
        var result = await GenerateAsync("Records", "anonymous_layout_facts.h", target, previewLayout: true);
        AssertSuccessful(result);

        var model = result.Model!;
        void AssertMeasured(NativeRecordLayout? layout, long size, long alignment, params NativeFieldLayout[] fields)
        {
            Assert.NotNull(layout);
            Assert.Equal(size, layout.Size);
            Assert.Equal(alignment, layout.Alignment);
            Assert.Equal(fields, layout.Fields.ToArray());
        }

        var envelope = model.Find<StructDeclaration>("envelope")!;
        var payload = model.Find<StructDeclaration>("envelope_payload_record")!;
        var items = model.Find<UnionDeclaration>("envelope_items_record")!;
        var pointer = model.Find<StructDeclaration>("envelope_pointer_record")!;
        var inner = model.Find<StructDeclaration>("envelope_pointer_record_inner_record")!;
        var box = model.Find<StructDeclaration>("box")!;
        var point = model.Find<StructDeclaration>("box_point_record")!;

        foreach (var record in new[] { envelope, payload, pointer, inner, box, point })
        {
            Assert.False(record.IsOpaque);
            Assert.NotNull(record.PreviewLayout);
        }

        Assert.False(items.IsOpaque);
        Assert.Equal(new NativeLayoutDirective(1, Size: 5), payload.PreviewLayout);
        Assert.Equal(new NativeLayoutDirective(Align: 8, Size: 8), items.PreviewLayout);
        AssertMeasured(payload.NativeLayout, 5, 1,
            new NativeFieldLayout("kind", 0, 1, 1), new NativeFieldLayout("value", 1, 4, 4));
        AssertMeasured(items.NativeLayout, 8, 8,
            new NativeFieldLayout("integer", 0, 4, 4), new NativeFieldLayout("real", 0, 4, 4));
        AssertMeasured(pointer.NativeLayout, 8, 4,
            new NativeFieldLayout("tag", 0, 1, 1), new NativeFieldLayout("inner", 4, 4, 4));
        AssertMeasured(inner.NativeLayout, 4, 4, new NativeFieldLayout("value", 0, 4, 4));
        AssertMeasured(point.NativeLayout, 8, 4,
            new NativeFieldLayout("x", 0, 4, 4), new NativeFieldLayout("y", 4, 4, 4));
        AssertMeasured(box.NativeLayout, 8, 4, new NativeFieldLayout("point", 0, 8, 4));
        AssertMeasured(envelope.NativeLayout, 64, 8,
            new NativeFieldLayout("tag", 0, 1, 1), new NativeFieldLayout("payload", 1, 5, 1),
            new NativeFieldLayout("items", 8, 48, 8), new NativeFieldLayout("pointer", 56, 8, 8));

        var hidden = model.Find<StructDeclaration>("hidden")!;
        Assert.False(hidden.IsOpaque);
        AssertMeasured(hidden.NativeLayout, 4, 4, new NativeFieldLayout("anonymous_1", 0, 4, 4));
        Assert.False(model.Find<UnionDeclaration>("hidden_anonymous_1_record")!.IsOpaque);

        var types = GetOutput(result, "Types").Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Contains("[Layout(Pack = 1, Size = 5)]\npublic struct EnvelopePayloadRecord", types);
        Assert.Contains("[Layout(Align = 8, Size = 8)]\npublic unsafe union EnvelopeItemsRecord", types);
        Assert.Contains("EnvelopeItemsRecord[3][2] Items;", types);
        Assert.Contains("EnvelopePointerRecord* Pointer;", types);
        Assert.Contains("BoxPointRecord Point;", types);
        Assert.DoesNotContain("__typeof__", types);
        Assert.Contains("HiddenAnonymous1Record Anonymous1;", types);

        var native = GetOutput(result, "Native");
        Assert.Contains("UseEnvelope(Envelope* value)", native);
        Assert.Contains("UseBox(Box* value)", native);
        Assert.Contains("UseHidden(Hidden* value)", native);
        Assert.DoesNotContain(model.Metadata.Keys, key => key.StartsWith("abi.aggregate.verified.", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("x86_64-unknown-linux-gnu")]
    [InlineData("x86_64-pc-windows-msvc")]
    [InlineData("aarch64-unknown-linux-gnu")]
    public async Task MeasuresPhysicalAnonymousMembersInLayoutPreview(string target)
    {
        var result = await GenerateAsync("Records", "anonymous_members.h", target, previewLayout: true);
        AssertSuccessful(result);

        var model = result.Model!;
        var envelope = model.Find<StructDeclaration>("envelope")!;
        var number = model.Find<UnionDeclaration>("envelope_anonymous_2_record")!;
        var halvesType = Assert.IsType<NamedType>(number.Fields[1].Type);
        var halves = model.Find<StructDeclaration>(halvesType.Name)!;
        var point = model.Find<StructDeclaration>("envelope_anonymous_3_record")!;
        var overlay = model.Find<UnionDeclaration>("overlay")!;
        var overlayChild = model.Find<StructDeclaration>("overlay_anonymous_1_record")!;
        Assert.False(envelope.IsOpaque);
        Assert.False(number.IsOpaque);
        Assert.False(halves.IsOpaque);
        Assert.False(point.IsOpaque);
        Assert.False(overlay.IsOpaque);
        Assert.False(overlayChild.IsOpaque);

        void AssertLayout(NativeRecordLayout? layout, long size, long alignment, params NativeFieldLayout[] fields)
        {
            Assert.NotNull(layout);
            Assert.Equal(size, layout.Size);
            Assert.Equal(alignment, layout.Alignment);
            Assert.Equal(fields, layout.Fields.ToArray());
        }

        AssertLayout(envelope.NativeLayout, 20, 4, new NativeFieldLayout("tag", 0, 1, 1),
            new NativeFieldLayout("anonymous_2", 4, 4, 4), new NativeFieldLayout("anonymous_3", 8, 8, 4),
            new NativeFieldLayout("anonymous_1", 16, 4, 4));
        AssertLayout(number.NativeLayout, 4, 4, new NativeFieldLayout("integer", 0, 4, 4),
            new NativeFieldLayout(number.Fields[1].Name, 0, 4, 2));
        AssertLayout(halves.NativeLayout, 4, 2, new NativeFieldLayout("low", 0, 2, 2), new NativeFieldLayout("high", 2, 2, 2));
        AssertLayout(point.NativeLayout, 8, 4, new NativeFieldLayout("x", 0, 4, 4), new NativeFieldLayout("y", 4, 4, 4));
        AssertLayout(overlay.NativeLayout, 8, 8, new NativeFieldLayout("anonymous_1", 0, 8, 4), new NativeFieldLayout("whole", 0, 8, 8));
        AssertLayout(overlayChild.NativeLayout, 8, 4, new NativeFieldLayout("first", 0, 4, 4), new NativeFieldLayout("second", 4, 4, 4));

        Assert.True(model.Find<StructDeclaration>("bad")!.IsOpaque);
        Assert.True(model.Find<StructDeclaration>("bad_parent")!.IsOpaque);
        Assert.True(model.Find<StructDeclaration>("unnamed_bitfield")!.IsOpaque);
        var types = GetOutput(result, "Types");
        Assert.Contains("EnvelopeAnonymous2Record Anonymous2;", types);
        Assert.Contains("EnvelopeAnonymous3Record Anonymous3;", types);
        Assert.Contains("OverlayAnonymous1Record Anonymous1;", types);
        var native = GetOutput(result, "Native");
        Assert.Contains("UseEnvelope(Envelope* value)", native);
        Assert.Contains("UseOverlay(Overlay* value)", native);
        Assert.Contains("UseBadParent(void* value)", native);
        Assert.Contains("UseUnnamedBitfield(void* value)", native);
        Assert.DoesNotContain(model.Metadata.Keys, key => key.StartsWith("abi.aggregate.verified.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PreservesStorageOfAnonymousAggregateMembers()
    {
        var result = await GenerateAsync("Records", "anonymous_members.h");
        AssertSuccessful(result);

        var model = result.Model!;
        var envelope = model.Find<StructDeclaration>("envelope")!;
        Assert.False(envelope.IsOpaque);
        Assert.Equal(4, envelope.Fields.Count);
        Assert.Equal("tag", envelope.Fields[0].Name);
        Assert.False(envelope.Fields[0].IsAnonymous);
        Assert.Equal("anonymous_2", envelope.Fields[1].Name);
        Assert.True(envelope.Fields[1].IsAnonymous);
        Assert.Equal(new NamedType("envelope_anonymous_2_record"), envelope.Fields[1].Type);
        Assert.Equal("anonymous_3", envelope.Fields[2].Name);
        Assert.True(envelope.Fields[2].IsAnonymous);
        Assert.Equal(new NamedType("envelope_anonymous_3_record"), envelope.Fields[2].Type);
        Assert.Equal("anonymous_1", envelope.Fields[3].Name);
        Assert.False(envelope.Fields[3].IsAnonymous);

        var number = model.Find<UnionDeclaration>("envelope_anonymous_2_record")!;
        Assert.False(number.IsOpaque);
        Assert.Equal(2, number.Fields.Count);
        Assert.Equal("integer", number.Fields[0].Name);
        Assert.True(number.Fields[1].IsAnonymous);
        var halvesType = Assert.IsType<NamedType>(number.Fields[1].Type);
        var halves = model.Find<StructDeclaration>(halvesType.Name)!;
        Assert.Equal(new[] { "low", "high" }, halves.Fields.Select(field => field.Name));
        var point = model.Find<StructDeclaration>("envelope_anonymous_3_record")!;
        Assert.Equal(new[] { "x", "y" }, point.Fields.Select(field => field.Name));

        var overlay = model.Find<UnionDeclaration>("overlay")!;
        Assert.False(overlay.IsOpaque);
        Assert.Equal(2, overlay.Fields.Count);
        Assert.True(overlay.Fields[0].IsAnonymous);
        Assert.Equal(new NamedType("overlay_anonymous_1_record"), overlay.Fields[0].Type);
        Assert.Equal("whole", overlay.Fields[1].Name);
        Assert.True(model.Find<StructDeclaration>("bad")!.IsOpaque);
        Assert.True(model.Find<StructDeclaration>("bad_parent")!.IsOpaque);
        Assert.True(model.Find<StructDeclaration>("unnamed_bitfield")!.IsOpaque);

        var types = GetOutput(result, "Types");
        Assert.Contains("EnvelopeAnonymous2Record Anonymous2;", types);
        Assert.Contains("EnvelopeAnonymous3Record Anonymous3;", types);
        Assert.Contains("int Anonymous1;", types);
        Assert.Contains("OverlayAnonymous1Record Anonymous1;", types);
        Assert.DoesNotContain("(anonymous ", types);
        Assert.DoesNotContain("(unnamed ", types);

        var native = GetOutput(result, "Native");
        Assert.Contains("UseEnvelope(Envelope* value)", native);
        Assert.Contains("UseOverlay(Overlay* value)", native);
        Assert.Contains("UseBadParent(void* value)", native);
        Assert.Contains("UseUnnamedBitfield(void* value)", native);
    }

    [Fact]
    public async Task PreservesRecursiveRecordsAndForwardDeclarations()
    {
        var result = await GenerateAsync("Records", "recursive_records.h");
        AssertSuccessful(result);

        var model = result.Model!;
        var node = Assert.Single(model.Structs, record => record.NativeName == "node");
        var parent = Assert.Single(model.Structs, record => record.NativeName == "parent");
        var child = Assert.Single(model.Structs, record => record.NativeName == "child");
        var handle = Assert.Single(model.Structs, record => record.NativeName == "handle");

        Assert.False(node.IsOpaque);
        Assert.False(parent.IsOpaque);
        Assert.False(child.IsOpaque);
        Assert.False(handle.IsOpaque);
        Assert.True(model.Find<StructDeclaration>("incomplete")!.IsOpaque);

        Assert.Equal(new PointerType(new NamedType("node")), node.Fields[1].Type);
        Assert.Equal(new PointerType(new NamedType("child")), Assert.Single(parent.Fields).Type);
        Assert.Equal(new PointerType(new NamedType("parent")), Assert.Single(child.Fields).Type);
        Assert.Equal(new PointerType(new NamedType("incomplete")), Assert.Single(handle.Fields).Type);

        var types = GetOutput(result, "Types");
        Assert.Contains("Node* Next;", types);
        Assert.Contains("Child* First;", types);
        Assert.Contains("Parent* Owner;", types);
        Assert.Contains("void* Context;", types);
        Assert.DoesNotContain("alias Node = Node;", types);

        var native = GetOutput(result, "Native");
        Assert.Contains("UseNode(Node* value)", native);
        Assert.Contains("UseParent(Parent* value)", native);
        Assert.Contains("UseHandle(Handle* value)", native);

        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedDeclaration &&
            (diagnostic.Message.Contains("child -> parent -> child") || diagnostic.Message.Contains("parent -> child -> parent")));
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedDeclaration &&
            (diagnostic.Message.Contains("visit_proc -> visitor_node -> visit_proc") || diagnostic.Message.Contains("visitor_node -> visit_proc -> visitor_node")));
        Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedDeclaration &&
            diagnostic.Message.Contains("'node'") && diagnostic.Message.Contains("declaration cycle"));

        var visitor = model.Find<StructDeclaration>("visitor_node")!;
        Assert.False(visitor.IsOpaque);
        Assert.Equal(new NamedType("visit_proc"), Assert.Single(visitor.Fields).Type);
        var callback = model.Find<CallbackDeclaration>("visit_proc")!;
        Assert.Equal(new PointerType(new NamedType("visitor_node")), Assert.Single(callback.Parameters).Type);
        Assert.Contains("delegate int VisitProc(VisitorNode* arg0);", types);
        Assert.Contains("VisitProc Visit;", types);
    }

    [Fact]
    public async Task ConvertsCallbackTypedefsAndFields()
    {
        var result = await GenerateAsync("Functions", "callbacks.h");
        AssertSuccessful(result);

        var model = result.Model!;
        var callback = model.Find<CallbackDeclaration>("notify_proc")!;
        Assert.Equal(new PrimitiveType(PrimitiveKind.Int), callback.ReturnType);
        Assert.Equal(new PrimitiveType(PrimitiveKind.Int), callback.Parameters[0].Type);
        Assert.Equal(new PointerType(new PrimitiveType(PrimitiveKind.Void)), callback.Parameters[1].Type);
        var field = Assert.Single(model.Find<StructDeclaration>("callbacks")!.Fields);
        Assert.Equal(new NamedType("callbacks_read_proc"), field.Type);
        Assert.NotNull(model.Find<CallbackDeclaration>("callbacks_read_proc"));

        var types = GetOutput(result, "Types");
        Assert.Contains("delegate int NotifyProc(int arg0, void* arg1);", types);
        Assert.Contains("delegate int CallbacksReadProc(void* arg0, int arg1);", types);
        Assert.Contains("CallbacksReadProc Read;", types);
        Assert.Contains("RegisterNotify(NotifyProc callback)", GetOutput(result, "Native"));
    }

    [Fact]
    public async Task PreservesFunctionPointerIndirection()
    {
        var result = await GenerateAsync("Functions", "callback_indirection.h");
        AssertSuccessful(result);

        var model = result.Model!;
        var integer = new PrimitiveType(PrimitiveKind.Int);
        var table = model.Find<StructDeclaration>("handler_table")!;
        Assert.False(table.IsOpaque);
        Assert.Equal(new ArrayType(new NamedType("handler"), 3), table.Fields[0].Type);
        Assert.Equal(new ArrayType(new NamedType("handler_alias"), 2), table.Fields[1].Type);
        Assert.Equal(new PointerType(new NamedType("handler")), table.Fields[2].Type);

        void AssertCallbackSlot(BindingType type, bool isConst)
        {
            var pointer = Assert.IsType<PointerType>(type);
            Assert.Equal(isConst, pointer.IsConst);
            var callback = Assert.IsType<FunctionPointerType>(pointer.ElementType);
            Assert.Equal(integer, callback.ReturnType);
            Assert.Equal(integer, Assert.Single(callback.Parameters).Type);
        }

        AssertCallbackSlot(table.Fields[3].Type, false);
        AssertCallbackSlot(model.Find<AliasDeclaration>("handler_slot")!.TargetType, false);
        AssertCallbackSlot(model.Find<AliasDeclaration>("const_handler_slot")!.TargetType, true);
        AssertCallbackSlot(Assert.Single(model.Find<FunctionDeclaration>("use_direct_slot")!.Parameters).Type, false);
        AssertCallbackSlot(Assert.Single(model.Find<FunctionDeclaration>("use_const_slot")!.Parameters).Type, true);
        Assert.Equal(new NamedType("handler"), model.Find<FunctionDeclaration>("get_handler")!.ReturnType);

        var types = GetOutput(result, "Types");
        Assert.Contains("delegate int Handler(int arg0);", types);
        Assert.Contains("Handler[3] Entries;", types);
        Assert.Contains("HandlerAlias[2] Aliases;", types);
        Assert.Contains("nint* Slot;", types);
        Assert.Contains("nint* DirectSlot;", types);
        Assert.Contains("alias HandlerSlot = nint*;", types);
        Assert.Contains("alias ConstHandlerSlot = nint*;", types);

        var native = GetOutput(result, "Native");
        Assert.Contains("UseNamedSlot(nint* slot)", native);
        Assert.Contains("UseAliasSlot(nint* slot)", native);
        Assert.Contains("UseDirectSlot(nint* slot)", native);
        Assert.Contains("UseConstSlot(nint* slot)", native);
        Assert.Contains("UseTypedefSlot(HandlerSlot slot)", native);
        Assert.Contains("UseConstTypedefSlot(ConstHandlerSlot slot)", native);
        Assert.Contains("Handler GetHandler()", native);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.PointerIndirectionErased &&
            diagnostic.Message.Contains("'use_named_slot'"));
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.PointerIndirectionErased &&
            diagnostic.Message.Contains("'use_direct_slot'"));
    }

    [Fact]
    public async Task MaterializesInlineCallbacksInCallableSignatures()
    {
        var result = await GenerateAsync("Functions", "inline_callbacks.h");
        AssertSuccessful(result);

        var model = result.Model!;
        var inline = model.Find<FunctionDeclaration>("register_inline")!;
        var callback = Assert.IsType<FunctionPointerType>(inline.Parameters[0].Type);
        Assert.Equal(new PrimitiveType(PrimitiveKind.Int), callback.ReturnType);
        Assert.Equal(new PointerType(new PrimitiveType(PrimitiveKind.Void)), callback.Parameters[1].Type);
        Assert.Null(model.Find<CallbackDeclaration>("register_inline_callback_proc_2"));

        var nested = model.Find<FunctionDeclaration>("register_nested")!;
        var outer = Assert.IsType<FunctionPointerType>(Assert.Single(nested.Parameters).Type);
        Assert.IsType<FunctionPointerType>(outer.Parameters[0].Type);
        var named = model.Find<CallbackDeclaration>("nested_handler")!;
        Assert.IsType<FunctionPointerType>(Assert.Single(named.Parameters).Type);

        var types = GetOutput(result, "Types");
        Assert.Contains("alias RegisterInlineCallbackProc = int;", types);
        Assert.Contains("delegate int RegisterInlineCallbackProc2(int arg0, void* arg1);", types);
        Assert.Contains("delegate int RegisterNestedOuterProcArg0Proc(int arg0);", types);
        Assert.Contains("delegate int RegisterNestedOuterProc(RegisterNestedOuterProcArg0Proc arg0, int arg1);", types);
        Assert.Contains("delegate void NestedHandlerArg0Proc(int arg0);", types);
        Assert.Contains("delegate void NestedHandler(NestedHandlerArg0Proc arg0);", types);
        Assert.True(types.IndexOf("delegate int RegisterNestedOuterProcArg0Proc(", StringComparison.Ordinal) <
            types.IndexOf("delegate int RegisterNestedOuterProc(", StringComparison.Ordinal));

        var native = GetOutput(result, "Native");
        var api = GetOutput(result, "Api");
        Assert.Contains("RegisterInline(RegisterInlineCallbackProc2 callback, void* context)", native);
        Assert.Contains("RegisterInline(RegisterInlineCallbackProc2 callback, void* context)", api);
        Assert.Contains("RegisterNested(RegisterNestedOuterProc outer)", native);
        Assert.Contains("RegisterNamed(NestedHandler handler)", native);
        Assert.DoesNotContain("fn*(", types);
        Assert.DoesNotContain("fn*(", native);
        Assert.DoesNotContain("fn*(", api);
    }

    [Fact]
    public async Task ConvertsAnonymousCallbackArrays()
    {
        var result = await GenerateAsync("Functions", "callback_arrays.h");
        AssertSuccessful(result);

        var model = result.Model!;
        var alias = Assert.IsType<ArrayType>(model.Find<AliasDeclaration>("handler_array")!.TargetType);
        Assert.Equal(3L, alias.Length);
        Assert.IsType<FunctionPointerType>(alias.ElementType);

        var record = model.Find<StructDeclaration>("callback_arrays")!;
        Assert.False(record.IsOpaque);
        var outer = Assert.IsType<ArrayType>(record.Fields[0].Type);
        Assert.Equal(2L, outer.Length);
        var inner = Assert.IsType<ArrayType>(outer.ElementType);
        Assert.Equal(3L, inner.Length);
        var callback = Assert.IsType<FunctionPointerType>(inner.ElementType);
        Assert.Equal(new PrimitiveType(PrimitiveKind.Int), callback.ReturnType);
        Assert.Equal(new PrimitiveType(PrimitiveKind.Int), Assert.Single(callback.Parameters).Type);

        var slots = Assert.IsType<ArrayType>(record.Fields[1].Type);
        Assert.Equal(4L, slots.Length);
        Assert.IsType<FunctionPointerType>(Assert.IsType<PointerType>(slots.ElementType).ElementType);

        var types = GetOutput(result, "Types");
        Assert.Contains("delegate int HandlerArrayProc(int arg0);", types);
        Assert.Contains("alias HandlerArray = HandlerArrayProc[3];", types);
        Assert.Contains("delegate int CallbackArraysEntriesProc(int arg0);", types);
        Assert.Contains("CallbackArraysEntriesProc[3][2] Entries;", types);
        Assert.Contains("nint*[4] Slots;", types);
        Assert.DoesNotContain("fn*(", types);
    }

    [Fact]
    public async Task PreservesNestedCallbackReturnDeclarators()
    {
        var result = await GenerateAsync("Functions", "nested_callback_returns.h");
        AssertSuccessful(result);

        var model = result.Model!;
        var integer = new PrimitiveType(PrimitiveKind.Int);
        var noValue = new PrimitiveType(PrimitiveKind.Void);
        var factory = model.Find<CallbackDeclaration>("factory")!;
        Assert.Equal(integer, Assert.Single(factory.Parameters).Type);
        var returned = Assert.IsType<FunctionPointerType>(factory.ReturnType);
        Assert.Equal(noValue, returned.ReturnType);
        Assert.Empty(returned.Parameters);
        Assert.True(returned.HasPrototype);

        var triple = model.Find<CallbackDeclaration>("triple")!;
        Assert.Equal(new PrimitiveType(PrimitiveKind.Short), Assert.Single(triple.Parameters).Type);
        var second = Assert.IsType<FunctionPointerType>(triple.ReturnType);
        Assert.Equal(integer, Assert.Single(second.Parameters).Type);
        var third = Assert.IsType<FunctionPointerType>(second.ReturnType);
        Assert.Equal(new PrimitiveType(PrimitiveKind.Long), Assert.Single(third.Parameters).Type);
        Assert.Equal(integer, third.ReturnType);

        var record = model.Find<StructDeclaration>("callbacks")!;
        Assert.Equal(new NamedType("callbacks_select_proc"), record.Fields[0].Type);
        var select = model.Find<CallbackDeclaration>("callbacks_select_proc")!;
        Assert.Equal(integer, Assert.Single(select.Parameters).Type);
        var selectedReturn = Assert.IsType<FunctionPointerType>(select.ReturnType);
        Assert.Equal(noValue, selectedReturn.ReturnType);
        Assert.Empty(selectedReturn.Parameters);
        var slots = Assert.IsType<ArrayType>(record.Fields[1].Type);
        Assert.Equal(2L, slots.Length);
        AssertFactory(slots.ElementType);

        var global = model.Find<GlobalDeclaration>("fixed_factory")!;
        Assert.True(global.IsReadOnly);
        AssertFactory(global.Type);

        var getter = model.Find<FunctionDeclaration>("get_factory")!;
        Assert.True(getter.HasPrototype);
        Assert.Empty(getter.Parameters);
        AssertFactory(getter.ReturnType);
        var consume = model.Find<FunctionDeclaration>("consume")!;
        Assert.Equal(noValue, consume.ReturnType);
        AssertFactory(Assert.Single(consume.Parameters).Type);

        var types = GetOutput(result, "Types");
        Assert.Contains("delegate void FactoryReturnProc();", types);
        Assert.Contains("delegate FactoryReturnProc Factory(int arg0);", types);
        Assert.Contains("delegate GetFactoryReturnProcReturnProc GetFactoryReturnProc(int arg0);", types);
        var native = GetOutput(result, "Native");
        Assert.Contains("GetFactoryReturnProc GetFactory()", native);
        Assert.Contains("public global FixedFactoryProc FixedFactory;", native);
        Assert.DoesNotContain("fn*(", native);
        Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Message.Contains("Native pointer target 'void ("));

        void AssertFactory(BindingType type)
        {
            var outer = Assert.IsType<FunctionPointerType>(type);
            Assert.Equal(integer, Assert.Single(outer.Parameters).Type);
            var inner = Assert.IsType<FunctionPointerType>(outer.ReturnType);
            Assert.Equal(noValue, inner.ReturnType);
            Assert.Empty(inner.Parameters);
            Assert.True(inner.HasPrototype);
        }
    }

    [Fact]
    public async Task ConvertsFunctionsReturningAnonymousPointers()
    {
        var result = await GenerateAsync("Functions", "callback_returns.h");
        AssertSuccessful(result);

        var model = result.Model!;
        var integer = new PrimitiveType(PrimitiveKind.Int);
        var function = model.Find<FunctionDeclaration>("get_handler")!;
        var callback = Assert.IsType<FunctionPointerType>(function.ReturnType);
        Assert.Equal(integer, callback.ReturnType);
        Assert.Equal(integer, Assert.Single(callback.Parameters).Type);
        Assert.Equal(integer, Assert.Single(function.Parameters).Type);

        var nested = model.Find<FunctionDeclaration>("get_nested_handler")!;
        Assert.IsType<FunctionPointerType>(nested.ReturnType);
        Assert.IsType<FunctionPointerType>(Assert.Single(nested.Parameters).Type);

        var slot = model.Find<FunctionDeclaration>("get_slot")!;
        Assert.IsType<FunctionPointerType>(Assert.IsType<PointerType>(slot.ReturnType).ElementType);
        Assert.Empty(slot.Parameters);
        Assert.Equal(new PointerType(new ArrayType(integer, 4)), model.Find<FunctionDeclaration>("get_row")!.ReturnType);

        var types = GetOutput(result, "Types");
        Assert.Contains("delegate int GetHandlerReturnProc(int arg0);", types);
        Assert.Contains("delegate int GetNestedHandlerReturnProc(int arg0);", types);
        Assert.Contains("delegate void GetNestedHandlerNotifyProc(int arg0);", types);

        var native = GetOutput(result, "Native");
        Assert.Contains("GetHandlerReturnProc GetHandler(int value)", native);
        Assert.Contains("GetNestedHandlerReturnProc GetNestedHandler(GetNestedHandlerNotifyProc notify)", native);
        Assert.Contains("nint* GetSlot()", native);
        Assert.Contains("int[4]* GetRow()", native);
        Assert.DoesNotContain("fn*(", native);
        Assert.DoesNotContain("fn*(", GetOutput(result, "Api"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreservesNativePointerAndCallbackGlobals(bool allowPartial)
    {
        var result = await GenerateAsync("Functions", "pointer_globals.h", allowPartial: allowPartial);
        Assert.Equal(allowPartial, result.Success);
        Assert.NotNull(result.Model);

        var model = result.Model;
        var integer = new PrimitiveType(PrimitiveKind.Int);
        var target = model.Find<GlobalDeclaration>("readonly_target")!;
        Assert.False(target.IsReadOnly);
        Assert.Equal(new PointerType(integer, IsConst: true), target.Type);
        var slot = model.Find<GlobalDeclaration>("readonly_slot")!;
        Assert.True(slot.IsReadOnly);
        Assert.Equal(new PointerType(integer), slot.Type);
        Assert.True(model.Find<GlobalDeclaration>("typedef_fixed")!.IsReadOnly);
        Assert.Equal(new NamedType("handler"), model.Find<GlobalDeclaration>("hook")!.Type);
        Assert.Equal(new NamedType("handler"), model.Find<GlobalDeclaration>("alias_hook")!.Type);
        Assert.True(model.Find<GlobalDeclaration>("fixed_hook")!.IsReadOnly);
        Assert.Equal(new NamedType("handler"), model.Find<GlobalDeclaration>("fixed_hook")!.Type);
        var inline = model.Find<GlobalDeclaration>("inline_fixed")!;
        Assert.True(inline.IsReadOnly);
        var callback = Assert.IsType<FunctionPointerType>(inline.Type);
        Assert.Equal(new PointerType(integer, IsConst: true), Assert.Single(callback.Parameters).Type);

        foreach (var name in new[] { "matrix", "volatile_slot" })
        {
            Assert.Null(model.Find<GlobalDeclaration>(name));
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedDeclaration &&
                diagnostic.Message.Contains($"'{name}'"));
        }

        if (!allowPartial)
        {
            Assert.False(Assert.IsType<FunctionPointerType>(model.Find<GlobalDeclaration>("legacy")!.Type).HasPrototype);
            Assert.True(Assert.IsType<FunctionPointerType>(model.Find<GlobalDeclaration>("variadic")!.Type).IsVariadic);
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedDeclaration &&
                diagnostic.Severity == BindgenDiagnosticSeverity.Error && diagnostic.Message.Contains("'legacy'"));
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedDeclaration &&
                diagnostic.Severity == BindgenDiagnosticSeverity.Error && diagnostic.Message.Contains("'variadic'"));
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedLayout &&
                diagnostic.Severity == BindgenDiagnosticSeverity.Error && diagnostic.Message.Contains("'aggregate_callback'"));
            return;
        }

        AssertSuccessful(result);
        foreach (var name in new[] { "legacy", "variadic", "aggregate_callback" })
        {
            Assert.Null(model.Find<GlobalDeclaration>(name));
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.PartialAbiSkipped &&
                diagnostic.Message.Contains($"'{name}'"));
        }

        var native = GetOutput(result, "Native");
        var types = GetOutput(result, "Types");
        Assert.Contains("public global var int* Writable;", native);
        Assert.Contains("public global var int* ReadonlyTarget;", native);
        Assert.Contains("public global int* ReadonlySlot;", native);
        Assert.Contains("public global int* TypedefFixed;", native);
        Assert.Contains("public global var nint* Nested;", native);
        Assert.Contains("public global var void* Handle;", native);
        Assert.Contains("public global var Pair* PairPointer;", native);
        Assert.Contains("public global var Handler Hook;", native);
        Assert.Contains("public global var Handler AliasHook;", native);
        Assert.Contains("public global Handler FixedHook;", native);
        Assert.Contains("public global var InlineHookProc InlineHook;", native);
        Assert.Contains("public global InlineFixedProc InlineFixed;", native);
        Assert.Contains("public global var int Unrelated;", native);
        Assert.Contains("public struct Pair", types);
        Assert.Contains("public unsafe \"C\" delegate int Handler(int arg0);", types);
        Assert.Contains("public unsafe \"C\" delegate int InlineFixedProc(int* arg0);", types);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.PointerIndirectionErased &&
            diagnostic.Message.Contains("'nested'"));
    }

    [Theory]
    [InlineData("x86_64-unknown-linux-gnu", true)]
    [InlineData("x86_64-pc-windows-msvc", false)]
    [InlineData("aarch64-unknown-linux-gnu", false)]
    public async Task ImportsOnlyVerifiedNativeStructureGlobals(string target, bool verified)
    {
        var result = await GenerateAsync("Functions", "record_globals.h", target, allowPartial: true);
        AssertSuccessful(result);
        var model = result.Model!;
        var native = GetOutput(result, "Native");

        foreach (var name in new[] { "live", "readonly_pair", "three", "with_padding" })
        {
            Assert.Equal(verified, model.Find<GlobalDeclaration>(name) is not null);
            Assert.Equal(verified, model.Metadata.ContainsKey("abi.global.verified." + name));
            if (!verified)
                Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedLayout &&
                    diagnostic.Message.Contains($"'{name}'"));
        }

        foreach (var name in new[] { "floating", "const_member", "volatile_field", "unaligned", "unknown" })
        {
            Assert.Null(model.Find<GlobalDeclaration>(name));
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedLayout &&
                diagnostic.Message.Contains($"'{name}'"));
        }

        Assert.Null(model.Find<GlobalDeclaration>("ambiguous"));
        Assert.Null(model.Find<FunctionDeclaration>("by_value"));
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.PartialAbiSkipped &&
            diagnostic.Message.Contains("'by_value'"));
        Assert.False(model.Metadata.ContainsKey("abi.aggregate.verified.by_value"));

        if (!verified)
            return;

        Assert.Equal(new NamedType("pair"), model.Find<GlobalDeclaration>("live")!.Type);
        Assert.True(model.Find<GlobalDeclaration>("readonly_pair")!.IsReadOnly);
        Assert.Contains("public global var Pair Live;", native);
        Assert.Contains("public global Pair ReadonlyPair;", native);
        Assert.Contains("public global var Twelve Three;", native);
        Assert.Contains("public global var Padded WithPadding;", native);
        Assert.Contains("public struct Pair", GetOutput(result, "Types"));
    }

    [Theory]
    [InlineData("x86_64-unknown-linux-gnu", "ulong")]
    [InlineData("x86_64-pc-windows-msvc", "uint")]
    [InlineData("aarch64-unknown-linux-gnu", "ulong")]
    public async Task ImportsFixedScalarGlobalArrays(string target, string nativeLong)
    {
        var result = await GenerateAsync("Functions", "array_globals.h", target);
        AssertSuccessful(result);
        var model = result.Model!;
        var native = GetOutput(result, "Native");
        var integer = new PrimitiveType(PrimitiveKind.Int);

        var values = Assert.Single(model.Globals, global => global.NativeName == "values");
        Assert.Equal(new ArrayType(integer, 4), values.Type);
        Assert.False(values.IsReadOnly);
        foreach (var name in new[] { "readonly_values", "aliased" })
        {
            var global = model.Find<GlobalDeclaration>(name)!;
            Assert.Equal(new ArrayType(integer, 3), global.Type);
            Assert.True(global.IsReadOnly);
        }

        Assert.Equal(new ArrayType(new PrimitiveType(PrimitiveKind.ULong), 2), model.Find<GlobalDeclaration>("words")!.Type);
        Assert.Equal(new ArrayType(integer, 2), model.Find<GlobalDeclaration>("completed")!.Type);
        Assert.Contains("[ImportName(\"values\")]", native);
        Assert.Contains("public global var int[4] Values;", native);
        Assert.Contains("public global int[3] ReadonlyValues;", native);
        Assert.Contains("public global int[3] Aliased;", native);
        Assert.Contains($"public global var {nativeLong}[2] Words;", native);
        Assert.Contains("public global var double[2] Ratios;", native);
        Assert.Contains("public global var byte[8] Bytes;", native);
        Assert.Contains("public global var int[2] Completed;", native);
        Assert.DoesNotContain("global var int* Values;", native);
        Assert.Null(model.Find<GlobalDeclaration>("hidden"));

        foreach (var name in new[] { "incomplete", "zero", "oversized", "matrix", "slots", "unresolved", "volatile_values", "row" })
        {
            Assert.Null(model.Find<GlobalDeclaration>(name));
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedDeclaration &&
                diagnostic.Message.Contains($"'{name}'"));
        }
    }

    [Theory]
    [InlineData("x86_64-unknown-linux-gnu", "ulong")]
    [InlineData("x86_64-pc-windows-msvc", "uint")]
    [InlineData("aarch64-unknown-linux-gnu", "ulong")]
    public async Task ImportsExternallyLinkedScalarGlobals(string target, string nativeLong)
    {
        var result = await GenerateAsync("Functions", "native_globals.h", target);
        AssertSuccessful(result);

        var model = result.Model!;
        var version = model.Find<GlobalDeclaration>("version")!;
        Assert.True(version.IsReadOnly);
        Assert.Equal(new PrimitiveType(PrimitiveKind.Int), version.Type);
        var counter = Assert.Single(model.Globals, global => global.NativeName == "counter");
        Assert.False(counter.IsReadOnly);
        var alias = model.Find<GlobalDeclaration>("alias_const")!;
        Assert.True(alias.IsReadOnly);
        Assert.Equal("read_only", alias.NativeTypeSpelling);
        Assert.Equal(new PrimitiveType(PrimitiveKind.Int), alias.Type);
        Assert.Equal(new PrimitiveType(PrimitiveKind.ULong), model.Find<GlobalDeclaration>("total")!.Type);
        Assert.Null(model.Find<GlobalDeclaration>("hidden"));
        Assert.Null(model.Find<FunctionDeclaration>("hidden_function"));

        var native = GetOutput(result, "Native");
        Assert.Contains("[ImportName(\"version\")]", native);
        Assert.Contains("public global int Version;", native);
        Assert.Contains("public global var int Counter;", native);
        Assert.Contains("public global int AliasConst;", native);
        Assert.Contains($"public global var {nativeLong} Total;", native);
        Assert.Contains("public global var double Ratio;", native);
        Assert.Contains("public global var byte Small;", native);
        Assert.Contains("public global var int Tentative;", native);
        Assert.Contains("int ReadCounter()", native);
        Assert.Contains("[ImportName(\"read__counter\")]", native);
        Assert.Contains("public global var int ReadCounterGlobal;", native);
        Assert.DoesNotContain("Hidden", native);
        Assert.DoesNotContain("Version =", GetOutput(result, "Constants"));
        Assert.DoesNotContain("Counter =", GetOutput(result, "Constants"));

        Assert.False(model.Find<GlobalDeclaration>("pointer")!.IsReadOnly);
        Assert.True(model.Find<GlobalDeclaration>("fixed_pointer")!.IsReadOnly);
        Assert.Contains("public global var int* Pointer;", native);
        Assert.Contains("public global int* FixedPointer;", native);

        Assert.Equal(new ArrayType(new PrimitiveType(PrimitiveKind.Int), 4), model.Find<GlobalDeclaration>("data")!.Type);
        Assert.Contains("public global var int[4] Data;", native);

        if (target == "x86_64-unknown-linux-gnu")
        {
            Assert.Equal(new NamedType("payload"), model.Find<GlobalDeclaration>("object")!.Type);
            Assert.True(model.Metadata.ContainsKey("abi.global.verified.object"));
        }
        else
        {
            Assert.Null(model.Find<GlobalDeclaration>("object"));
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedLayout &&
                diagnostic.Message.Contains("'object'"));
        }

        foreach (var name in new[] { "status", "atomic_count", "tls_count", "extended", "renamed" })
        {
            Assert.Null(model.Find<GlobalDeclaration>(name));
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedDeclaration &&
                diagnostic.Message.Contains($"'{name}'") && diagnostic.Message.Contains("fixed scalar array storage"));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RejectsUnspecifiedCParameterLists(bool allowPartial)
    {
        var result = await GenerateAsync("Functions", "nonprototype.h", allowPartial: allowPartial);
        Assert.Equal(allowPartial, result.Success);
        Assert.NotNull(result.Model);

        var model = result.Model;
        Assert.True(model.Find<FunctionDeclaration>("modern")!.HasPrototype);
        Assert.Empty(model.Find<FunctionDeclaration>("modern")!.Parameters);
        var upgraded = Assert.Single(model.Functions, function => function.NativeName == "upgraded");
        Assert.True(upgraded.HasPrototype);
        Assert.Equal(new PrimitiveType(PrimitiveKind.Int), Assert.Single(upgraded.Parameters).Type);
        Assert.True(model.Find<FunctionDeclaration>("reverse")!.HasPrototype);
        Assert.True(model.Find<FunctionDeclaration>("modern_factory")!.HasPrototype);
        Assert.True(Assert.IsType<FunctionPointerType>(model.Find<FunctionDeclaration>("modern_factory")!.ReturnType).HasPrototype);
        Assert.True(model.Find<CallbackDeclaration>("modern_callback")!.HasPrototype);

        if (!allowPartial)
        {
            Assert.False(model.Find<FunctionDeclaration>("legacy")!.HasPrototype);
            Assert.False(model.Find<FunctionDeclaration>("legacy_factory")!.HasPrototype);
            Assert.True(model.Find<FunctionDeclaration>("legacy_return")!.HasPrototype);
            Assert.False(Assert.IsType<FunctionPointerType>(model.Find<FunctionDeclaration>("legacy_return")!.ReturnType).HasPrototype);
            Assert.False(model.Find<CallbackDeclaration>("legacy_callback")!.HasPrototype);
            Assert.False(model.Find<CallbackDeclaration>("legacy_inline_callback_proc")!.HasPrototype);
            Assert.False(Assert.IsType<FunctionPointerType>(Assert.Single(model.Find<FunctionDeclaration>("register_inline")!.Parameters).Type).HasPrototype);

            foreach (var name in new[] { "legacy", "legacy_factory", "legacy_return", "legacy_callback", "legacy_inline_callback_proc", "register_inline", "register_nested" })
            {
                Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedDeclaration &&
                    diagnostic.Severity == BindgenDiagnosticSeverity.Error && diagnostic.Message.Contains($"'{name}'") &&
                    diagnostic.Message.Contains("unspecified parameter list"));
            }

            return;
        }

        AssertSuccessful(result);
        foreach (var name in new[] { "legacy", "legacy_factory", "legacy_return", "legacy_callback", "legacy_alias", "legacy_holder",
            "legacy_inline", "legacy_inline_callback_proc", "use_legacy", "use_holder", "use_inline_holder", "register_inline", "register_nested" })
        {
            Assert.DoesNotContain(model.Declarations, declaration => declaration.NativeName == name);
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.PartialAbiSkipped &&
                diagnostic.Message.Contains($"'{name}'"));
        }

        var native = GetOutput(result, "Native");
        Assert.Contains("Modern()", native);
        Assert.Contains("Upgraded(int value)", native);
        Assert.Contains("Reverse(int value)", native);
        Assert.Contains("UseModern(ModernCallback callback)", native);
        Assert.Contains("Independent(int value)", native);
        Assert.DoesNotContain("Legacy()", native);
        Assert.DoesNotContain("RegisterInline(", native);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RejectsVariadicCallbacksWithoutMisclassifyingOuterFunctions(bool allowPartial)
    {
        var result = await GenerateAsync("Functions", "variadic_callbacks.h", allowPartial: allowPartial);
        Assert.Equal(allowPartial, result.Success);
        Assert.NotNull(result.Model);

        var model = result.Model;
        var message = model.Find<FunctionDeclaration>("log_message")!;
        Assert.True(message.IsVariadic);
        Assert.Single(message.Parameters);
        Assert.False(model.Find<FunctionDeclaration>("register_plain")!.IsVariadic);

        if (!allowPartial)
        {
            var named = model.Find<CallbackDeclaration>("log_callback")!;
            Assert.True(named.IsVariadic);
            Assert.Single(named.Parameters);
            var inline = model.Find<FunctionDeclaration>("register_inline")!;
            Assert.False(inline.IsVariadic);
            var callback = Assert.IsType<FunctionPointerType>(Assert.Single(inline.Parameters).Type);
            Assert.True(callback.IsVariadic);
            Assert.Single(callback.Parameters);
            var outer = Assert.IsType<FunctionPointerType>(Assert.Single(model.Find<FunctionDeclaration>("register_nested")!.Parameters).Type);
            Assert.False(outer.IsVariadic);
            Assert.True(Assert.IsType<FunctionPointerType>(Assert.Single(outer.Parameters).Type).IsVariadic);
            var getter = model.Find<FunctionDeclaration>("get_logger")!;
            Assert.False(getter.IsVariadic);
            Assert.True(Assert.IsType<FunctionPointerType>(getter.ReturnType).IsVariadic);

            foreach (var name in new[] { "log_callback", "log_array", "log_table_write_proc", "register_inline", "register_nested", "get_logger" })
            {
                Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedDeclaration &&
                    diagnostic.Severity == BindgenDiagnosticSeverity.Error && diagnostic.Message.Contains($"'{name}'") &&
                    diagnostic.Message.Contains("variadic callback"));
            }

            return;
        }

        AssertSuccessful(result);
        foreach (var name in new[] { "log_callback", "log_alias", "log_array", "log_table_write_proc", "log_table", "register_named", "register_inline",
            "register_nested", "use_array", "use_table", "get_logger" })
        {
            Assert.DoesNotContain(model.Declarations, declaration => declaration.NativeName == name);
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.PartialAbiSkipped &&
                diagnostic.Message.Contains($"'{name}'"));
        }

        var native = GetOutput(result, "Native");
        Assert.Contains("LogMessage(char* format, ...)", native);
        Assert.Contains("RegisterPlain(PlainCallback callback)", native);
        Assert.Contains("Add(int left, int right)", native);
        Assert.DoesNotContain("RegisterInline(", native);
        Assert.DoesNotContain("GetLogger(", native);
        Assert.DoesNotContain("LogMessage(", GetOutput(result, "Api"));
    }

    [Fact]
    public async Task PreservesCallingConventionOfEachCallable()
    {
        var result = await GenerateAsync("Functions", "calling_conventions.h", "i686-pc-windows-msvc");
        AssertSuccessful(result);

        var model = result.Model!;
        Assert.Equal(CallingConvention.C, model.Find<FunctionDeclaration>("c_call")!.CallingConvention);
        Assert.Equal(CallingConvention.System, model.Find<FunctionDeclaration>("system_call")!.CallingConvention);
        Assert.Equal(CallingConvention.C, model.Find<FunctionDeclaration>("echo_count")!.CallingConvention);
        Assert.Equal(CallingConvention.System, model.Find<CallbackDeclaration>("system_handler")!.CallingConvention);
        var inline = model.Find<FunctionDeclaration>("register_inline")!;
        Assert.Equal(CallingConvention.C, inline.CallingConvention);
        Assert.Equal(CallingConvention.System, Assert.IsType<FunctionPointerType>(Assert.Single(inline.Parameters).Type).CallingConvention);
        var system = model.Find<FunctionDeclaration>("register_system")!;
        Assert.Equal(CallingConvention.System, system.CallingConvention);
        Assert.Equal(CallingConvention.C, Assert.IsType<FunctionPointerType>(Assert.Single(system.Parameters).Type).CallingConvention);
        var outer = model.Find<CallbackDeclaration>("outer_handler")!;
        Assert.Equal(CallingConvention.C, outer.CallingConvention);
        Assert.Equal(CallingConvention.System, Assert.IsType<FunctionPointerType>(Assert.Single(outer.Parameters).Type).CallingConvention);

        var types = GetOutput(result, "Types");
        Assert.Contains("unsafe \"system\" delegate int RegisterInlineCallbackProc(int arg0);", types);
        Assert.Contains("unsafe \"C\" delegate int RegisterSystemCallbackProc(int arg0);", types);
        Assert.Contains("unsafe \"system\" delegate int OuterHandlerArg0Proc(int arg0);", types);
        Assert.Contains("unsafe \"C\" delegate void OuterHandler(OuterHandlerArg0Proc arg0);", types);
        var native = GetOutput(result, "Native");
        Assert.Contains("extern \"C\"", native);
        Assert.Contains("extern \"system\"", native);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RejectsUnsupportedCallingConventions(bool allowPartial)
    {
        var result = await GenerateAsync("Functions", "unsupported_conventions.h", "i686-pc-windows-msvc", allowPartial);
        Assert.Equal(allowPartial, result.Success);
        Assert.NotNull(result.Model);

        var model = result.Model;
        var unsupported = new[] { "fast_handler", "fast_call", "register_inline_fast", "nested_fast", "get_handler" };
        Assert.NotNull(model.Find<FunctionDeclaration>("independent"));

        if (!allowPartial)
        {
            Assert.Equal(CallingConvention.Unsupported, model.Find<FunctionDeclaration>("fast_call")!.CallingConvention);
            Assert.Equal(CallingConvention.Unsupported, model.Find<CallbackDeclaration>("fast_handler")!.CallingConvention);
            Assert.Equal(CallingConvention.Unsupported, model.Find<FunctionDeclaration>("get_handler")!.CallingConvention);
            foreach (var name in unsupported)
            {
                Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedDeclaration &&
                    diagnostic.Severity == BindgenDiagnosticSeverity.Error && diagnostic.Message.Contains($"'{name}'") &&
                    diagnostic.Message.Contains("calling convention"));
            }

            return;
        }

        AssertSuccessful(result);
        foreach (var name in unsupported.Concat(new[] { "fast_alias", "register_fast", "register_nested" }))
        {
            Assert.DoesNotContain(model.Declarations, declaration => declaration.NativeName == name);
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.PartialAbiSkipped &&
                diagnostic.Message.Contains($"'{name}'"));
        }

        Assert.Contains("Independent(int value)", GetOutput(result, "Native"));
        Assert.DoesNotContain("FastCall(", GetOutput(result, "Native"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RetainsExternalAndVariadicDeclarations(bool emitWrappers)
    {
        var result = await GenerateAsync("Functions", "linkage.h", emitWrappers: emitWrappers);
        AssertSuccessful(result);

        var model = result.Model!;
        Assert.Null(model.Find<FunctionDeclaration>("internal_helper"));
        Assert.False(model.Find<FunctionDeclaration>("public_function")!.IsVariadic);
        Assert.True(model.Find<FunctionDeclaration>("log_message")!.IsVariadic);
        var native = GetOutput(result, "Native");
        Assert.Contains("internal int PublicFunction(int value);", native);
        Assert.Contains("internal int LogMessage(char* format, ...);", native);
        Assert.DoesNotContain("public int LogMessage(", native);
        Assert.DoesNotContain("public int PublicFunction(", native);
        Assert.Contains("[ImportName(\"log_message\")]", native);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.VariadicArgumentPromotions &&
            diagnostic.Message.Contains("'log_message'") && diagnostic.Message.Contains("default argument promotions"));
        Assert.DoesNotContain("InternalHelper", native);
        if (emitWrappers)
        {
            Assert.DoesNotContain("LogMessage(", GetOutput(result, "Api"));
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.VariadicWrapperSkipped);
        }
        else
        {
            Assert.DoesNotContain(result.Output!.Files, file => file.RelativePath == "FixtureApi.cvl");
        }
    }

    [Theory]
    [InlineData("x86_64-unknown-linux-gnu")]
    [InlineData("x86_64-pc-windows-msvc")]
    [InlineData("aarch64-unknown-linux-gnu")]
    public async Task MeasuresRecordStorageWithoutChangingNativeEmission(string target)
    {
        var normal = await GenerateAsync("Records", "native_layout_facts.h", target);
        var measured = await GenerateAsync("Records", "native_layout_facts.h", target, measureLayout: true);
        AssertSuccessful(normal);
        AssertSuccessful(measured);

        var model = measured.Model!;
        var ordinary = model.Find<StructDeclaration>("ordinary")!;
        var packed = model.Find<StructDeclaration>("packed_record")!;
        var pragma = model.Find<StructDeclaration>("pragma_record")!;
        Assert.False(ordinary.IsOpaque);
        Assert.True(packed.IsOpaque);
        Assert.True(pragma.IsOpaque);
        Assert.Null(ordinary.PreviewLayout);
        Assert.Null(packed.PreviewLayout);
        Assert.Null(pragma.PreviewLayout);
        Assert.NotNull(ordinary.NativeLayout);
        Assert.Equal(8, ordinary.NativeLayout.Size);
        Assert.Equal(4, ordinary.NativeLayout.Alignment);
        Assert.Equal(new NativeFieldLayout("value", 4, 4, 4), ordinary.NativeLayout.Fields[1]);
        Assert.NotNull(packed.NativeLayout);
        Assert.Equal(5, packed.NativeLayout.Size);
        Assert.Equal(1, packed.NativeLayout.Alignment);
        Assert.Equal(new NativeFieldLayout("value", 1, 4, 4), packed.NativeLayout.Fields[1]);
        Assert.NotNull(pragma.NativeLayout);
        Assert.Equal(6, pragma.NativeLayout.Size);
        Assert.Equal(2, pragma.NativeLayout.Alignment);
        Assert.Equal(new NativeFieldLayout("value", 2, 4, 4), pragma.NativeLayout.Fields[1]);
        Assert.Null(model.Find<StructDeclaration>("flexible")!.NativeLayout);
        Assert.Null(model.Find<StructDeclaration>("bit_fields")!.NativeLayout);
        Assert.Null(model.Find<StructDeclaration>("incomplete")!.NativeLayout);
        Assert.Null(normal.Model!.Find<StructDeclaration>("ordinary")!.NativeLayout);
        Assert.False(model.Metadata.ContainsKey("layout.preview"));
        Assert.DoesNotContain(measured.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnverifiedLayoutPreview);

        Assert.Equal(normal.Output!.Files.Select(file => (file.RelativePath, file.Content)),
            measured.Output!.Files.Select(file => (file.RelativePath, file.Content)));
    }

    [Theory]
    [InlineData("x86_64-unknown-linux-gnu", 8)]
    [InlineData("x86_64-pc-windows-msvc", 4)]
    [InlineData("aarch64-unknown-linux-gnu", 8)]
    public async Task MeasuresFlexibleArrayStorageWithoutChangingEmission(string target, long longSize)
    {
        var normal = await GenerateAsync("Records", "flexible_layout.h", target);
        var measured = await GenerateAsync("Records", "flexible_layout.h", target, measureLayout: true);
        AssertSuccessful(normal);
        AssertSuccessful(measured);

        var model = measured.Model!;
        AssertLayout("bytes", new NativeFlexibleArrayLayout(4, 4, "data", 4, 1, 1));
        AssertLayout("padded", new NativeFlexibleArrayLayout(16, 8, "data", 9, 1, 1));
        AssertLayout("numbers", new NativeFlexibleArrayLayout(longSize, longSize, "data", longSize, longSize, longSize));
        AssertLayout("packed", new NativeFlexibleArrayLayout(1, 1, "data", 1, 4, 4));
        Assert.Null(model.Find<StructDeclaration>("zero")!.NativeFlexibleLayout);
        Assert.Null(model.Find<StructDeclaration>("fixed_array")!.NativeFlexibleLayout);
        Assert.NotNull(model.Find<StructDeclaration>("fixed_array")!.NativeLayout);
        Assert.Null(normal.Model!.Find<StructDeclaration>("bytes")!.NativeFlexibleLayout);

        Assert.Equal(normal.Output!.Files.Select(file => (file.RelativePath, file.Content)),
            measured.Output!.Files.Select(file => (file.RelativePath, file.Content)));

        void AssertLayout(string name, NativeFlexibleArrayLayout expected)
        {
            var record = model.Find<StructDeclaration>(name)!;
            Assert.True(record.IsOpaque);
            Assert.Null(record.NativeLayout);
            Assert.Null(record.PreviewLayout);
            Assert.Equal(expected, record.NativeFlexibleLayout);
        }
    }

    [Theory]
    [InlineData("x86_64-unknown-linux-gnu", 8, 40, 3, 16)]
    [InlineData("x86_64-pc-windows-msvc", 12, 64, 5, 32)]
    [InlineData("aarch64-unknown-linux-gnu", 8, 40, 3, 16)]
    public async Task MeasuresNativeBitfieldPositionsWithoutChangingEmission(string target, long size, long tagOffset, long packedSize, long packedTagOffset)
    {
        var normal = await GenerateAsync("Records", "bitfield_layout.h", target);
        var measured = await GenerateAsync("Records", "bitfield_layout.h", target, measureLayout: true);
        AssertSuccessful(normal);
        AssertSuccessful(measured);

        var model = measured.Model!;
        var record = model.Find<StructDeclaration>("bit_record")!;
        var union = model.Find<UnionDeclaration>("bit_union")!;
        var packed = model.Find<StructDeclaration>("bit_packed")!;
        Assert.True(record.IsOpaque);
        Assert.True(union.IsOpaque);
        Assert.True(packed.IsOpaque);
        Assert.Null(record.NativeLayout);
        Assert.Null(record.PreviewLayout);
        Assert.Null(normal.Model!.Find<StructDeclaration>("bit_record")!.NativeBitLayout);

        AssertLayout(record.NativeBitLayout, size, 4,
            new NativeBitFieldLayout("low", 0, 3),
            new NativeBitFieldLayout("", 3, 2),
            new NativeBitFieldLayout("high", 5, 5),
            new NativeBitFieldLayout("", 32, 0),
            new NativeBitFieldLayout("tail", 32, 4),
            new NativeBitFieldLayout("tag", tagOffset, null));
        AssertLayout(union.NativeBitLayout, 4, 4,
            new NativeBitFieldLayout("first", 0, 3),
            new NativeBitFieldLayout("second", 0, 7),
            new NativeBitFieldLayout("whole", 0, null));
        AssertLayout(packed.NativeBitLayout, packedSize, 1,
            new NativeBitFieldLayout("low", 0, 3),
            new NativeBitFieldLayout("high", 3, 6),
            new NativeBitFieldLayout("tag", packedTagOffset, null));

        Assert.Equal(normal.Output!.Files.Select(file => (file.RelativePath, file.Content)),
            measured.Output!.Files.Select(file => (file.RelativePath, file.Content)));

        static void AssertLayout(NativeBitRecordLayout? layout, long expectedSize, long alignment, params NativeBitFieldLayout[] fields)
        {
            Assert.NotNull(layout);
            Assert.Equal(expectedSize, layout.Size);
            Assert.Equal(alignment, layout.Alignment);
            Assert.Equal(fields, layout.Fields.ToArray());
        }
    }

    [Theory]
    [InlineData("x86_64-unknown-linux-gnu", 17, 1, 1)]
    [InlineData("x86_64-pc-windows-msvc", 32, 16, 16)]
    [InlineData("aarch64-unknown-linux-gnu", 17, 1, 1)]
    public async Task MeasuresNativeRecordStorageForTarget(string target, long outerSize, long outerAlignment, long outerOffset)
    {
        var result = await GenerateAsync("Records", "native_layout_facts.h", target, previewLayout: true);
        AssertSuccessful(result);

        var model = result.Model!;
        void AssertLayout(NativeRecordLayout? layout, long size, long alignment, params NativeFieldLayout[] fields)
        {
            Assert.NotNull(layout);
            Assert.Equal(size, layout.Size);
            Assert.Equal(alignment, layout.Alignment);
            Assert.Equal(fields, layout.Fields.ToArray());
        }

        AssertLayout(model.Find<StructDeclaration>("ordinary")!.NativeLayout, 8, 4,
            new NativeFieldLayout("tag", 0, 1, 1), new NativeFieldLayout("value", 4, 4, 4));
        AssertLayout(model.Find<StructDeclaration>("packed_record")!.NativeLayout, 5, 1,
            new NativeFieldLayout("tag", 0, 1, 1), new NativeFieldLayout("value", 1, 4, 4));
        var pragma = model.Find<StructDeclaration>("pragma_record")!;
        Assert.False(pragma.IsOpaque);
        Assert.True(pragma.HasPragmaPacking);
        Assert.Equal(new NativeLayoutDirective(2, Size: 6), pragma.PreviewLayout);
        AssertLayout(pragma.NativeLayout, 6, 2,
            new NativeFieldLayout("tag", 0, 1, 1), new NativeFieldLayout("value", 2, 4, 4));
        AssertLayout(model.Find<StructDeclaration>("packed_aligned_record")!.NativeLayout, 8, 8,
            new NativeFieldLayout("tag", 0, 1, 1), new NativeFieldLayout("value", 1, 4, 4));
        AssertLayout(model.Find<UnionDeclaration>("aligned_union")!.NativeLayout, 16, 16,
            new NativeFieldLayout("value", 0, 4, 4), new NativeFieldLayout("real", 0, 4, 4));
        AssertLayout(model.Find<StructDeclaration>("outer")!.NativeLayout, outerSize, outerAlignment,
            new NativeFieldLayout("tag", 0, 1, 1), new NativeFieldLayout("value", outerOffset, 16, 16));
        AssertLayout(model.Find<StructDeclaration>("native_pair")!.NativeLayout, 16, 8,
            new NativeFieldLayout("tag", 0, 1, 1), new NativeFieldLayout("value", 8, 8, 8));
        AssertLayout(model.Find<StructDeclaration>("record_array")!.NativeLayout, 32, 8,
            new NativeFieldLayout("values", 0, 32, 8));

        var outer = model.Find<StructDeclaration>("outer")!;
        Assert.Equal(new NativeLayoutDirective(outerAlignment == 1 ? 1 : null, Size: outerSize), outer.PreviewLayout);
        var types = GetOutput(result, "Types").Replace("\r\n", "\n", StringComparison.Ordinal);
        var outerDirective = outerAlignment == 1 ? "[Layout(Pack = 1, Size = 17)]" : "[Layout(Size = 32)]";
        Assert.Contains(outerDirective + "\npublic struct Outer", types);
        Assert.Contains("[Layout(Pack = 2, Size = 6)]\npublic struct PragmaRecord", types);
        Assert.Contains("[Layout(Pack = 4, Size = 12)]\npublic struct PragmaFour", types);
        Assert.Contains("[Layout(Pack = 2, Size = 4)]\npublic unsafe union PragmaUnion", types);
        Assert.Contains("UsePragma(PragmaRecord* value)", GetOutput(result, "Native"));

        Assert.Null(model.Find<StructDeclaration>("flexible")!.NativeLayout);
        Assert.Null(model.Find<StructDeclaration>("bit_fields")!.NativeLayout);
        Assert.Null(model.Find<StructDeclaration>("incomplete")!.NativeLayout);
        Assert.DoesNotContain(model.Metadata.Keys, key => key.StartsWith("abi.aggregate.verified.", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreviewsInc119LayoutWithoutAdmittingCustomByValueCalls(bool allowPartial)
    {
        var result = await GenerateAsync("Records", "record_layout_attributes.h", allowPartial: allowPartial, previewLayout: true);
        Assert.Equal(allowPartial, result.Success);
        Assert.NotNull(result.Model);
        Assert.NotNull(result.Output);

        var model = result.Model;
        Assert.Contains("unverified", model.Metadata["layout.preview"]);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnverifiedLayoutPreview &&
            diagnostic.Severity == BindgenDiagnosticSeverity.Warning);

        foreach (var name in new[] { "ordinary", "packed_record", "aligned_record", "packed_aligned_record", "embedding", "array_embedding", "references" })
        {
            Assert.False(model.Find<StructDeclaration>(name)!.IsOpaque);
        }

        Assert.False(model.Find<UnionDeclaration>("packed_union")!.IsOpaque);
        Assert.False(model.Find<UnionDeclaration>("aligned_union")!.IsOpaque);
        Assert.False(model.Find<StructDeclaration>("pragma_record")!.IsOpaque);
        Assert.True(model.Find<StructDeclaration>("pragma_record")!.HasPragmaPacking);

        var types = GetOutput(result, "Types").Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Contains("[Layout]\npublic struct Ordinary", types);
        Assert.Contains("[Layout(Pack = 1, Size = 5)]\npublic struct PackedRecord", types);
        Assert.Contains("[Layout(Align = 16, Size = 16)]\npublic struct AlignedRecord", types);
        Assert.Contains("[Layout(Pack = 1, Align = 8, Size = 8)]\npublic struct PackedAlignedRecord", types);
        Assert.Contains("[Layout(Pack = 1, Size = 4)]\npublic unsafe union PackedUnion", types);
        Assert.Contains("[Layout(Align = 16, Size = 16)]\npublic unsafe union AlignedUnion", types);
        Assert.Contains("PackedRecord Record;", types);
        Assert.Contains("AlignedUnion[2] Values;", types);
        Assert.Contains("PackedRecord* Record;", types);
        Assert.Contains("AlignedUnion* Value;", types);
        Assert.Contains("native storage and SDK support are not verified", types);
        Assert.DoesNotContain("[Packed]", types);
        Assert.DoesNotContain("[Align(", types);

        var native = GetOutput(result, "Native");
        Assert.Contains("UsePacked(PackedRecord* value)", native);
        Assert.Contains("UseAlignedUnion(AlignedUnion* value)", native);
        Assert.Contains("UsePragma(PragmaRecord* value)", native);

        foreach (var name in new[] { "get_packed", "get_aligned_union" })
        {
            Assert.False(model.Metadata.ContainsKey("abi.aggregate.verified." + name));
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id ==
                (allowPartial ? DiagnosticIds.PartialAbiSkipped : DiagnosticIds.UnsupportedLayout) &&
                diagnostic.Message.Contains($"'{name}'"));
        }

        if (allowPartial)
        {
            Assert.Null(model.Find<FunctionDeclaration>("get_packed"));
            Assert.Null(model.Find<FunctionDeclaration>("get_aligned_union"));
            Assert.DoesNotContain("GetPacked(", native);
            Assert.DoesNotContain("GetAlignedUnion(", native);
        }
    }

    [Theory]
    [InlineData("x86_64-unknown-linux-gnu")]
    [InlineData("x86_64-pc-windows-msvc")]
    [InlineData("aarch64-unknown-linux-gnu")]
    public async Task PreviewsMeasuredExplicitFieldPlacement(string target)
    {
        var result = await GenerateAsync("Records", "explicit_layout.h", target, allowPartial: true, previewLayout: true);
        AssertSuccessful(result);

        var model = result.Model!;
        var packed = model.Find<StructDeclaration>("field_packed")!;
        var aligned = model.Find<StructDeclaration>("field_aligned")!;
        var mixed = model.Find<StructDeclaration>("mixed_fields")!;
        Assert.False(packed.IsOpaque);
        Assert.False(aligned.IsOpaque);
        Assert.False(mixed.IsOpaque);
        Assert.True(packed.Fields[1].HasLayoutAttributes);
        Assert.True(aligned.Fields[1].HasLayoutAttributes);
        Assert.True(mixed.Fields[1].HasLayoutAttributes);
        Assert.False(mixed.Fields[2].HasLayoutAttributes);

        Assert.Equal(new NativeLayoutDirective(1, Size: 5), packed.PreviewLayout);
        Assert.Equal(new NativeLayoutDirective(Align: 16, Size: 32) { IsExplicit = true }, aligned.PreviewLayout);
        Assert.Equal(new NativeLayoutDirective(1, 4, 12) { IsExplicit = true }, mixed.PreviewLayout);
        Assert.Equal(new[] { new NativeFieldLayout("tag", 0, 1, 1), new NativeFieldLayout("value", 16, 4, 4) },
            aligned.NativeLayout!.Fields.ToArray());
        Assert.Equal(new[] { new NativeFieldLayout("tag", 0, 1, 1), new NativeFieldLayout("packed_value", 1, 4, 4), new NativeFieldLayout("value", 8, 4, 4) },
            mixed.NativeLayout!.Fields.ToArray());
        Assert.False(model.Find<StructDeclaration>("embedding")!.IsOpaque);

        var types = GetOutput(result, "Types").Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Contains("[Layout(Pack = 1, Size = 5)]\npublic struct FieldPacked", types);
        Assert.Contains("[Layout(LayoutKind.Explicit, Align = 16, Size = 32)]\npublic struct FieldAligned\n{\n    [FieldOffset(0)]\n    public char Tag;\n    [FieldOffset(16)]\n    public int Value;\n}", types);
        Assert.Contains("[Layout(LayoutKind.Explicit, Pack = 1, Align = 4, Size = 12)]\npublic struct MixedFields\n{\n    [FieldOffset(0)]\n    public byte Tag;\n    [FieldOffset(1)]\n    public int PackedValue;\n    [FieldOffset(8)]\n    public int Value;\n}", types);
        Assert.Contains("MixedFields[2] Items;", types);

        var native = GetOutput(result, "Native");
        Assert.Contains("UseFieldPacked(FieldPacked* value)", native);
        Assert.Contains("UseFieldAligned(FieldAligned* value)", native);
        Assert.Contains("UseMixed(MixedFields* value)", native);
        Assert.DoesNotContain("GetMixed(", native);
        Assert.Null(model.Find<FunctionDeclaration>("get_mixed"));
        Assert.False(model.Metadata.ContainsKey("abi.aggregate.verified.get_mixed"));
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.PartialAbiSkipped &&
            diagnostic.Message.Contains("'get_mixed'"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExplicitLayoutDoesNotChangeDefaultFallback(bool allowPartial)
    {
        var result = await GenerateAsync("Records", "explicit_layout.h", allowPartial: allowPartial);
        Assert.Equal(allowPartial, result.Success);
        Assert.NotNull(result.Model);

        foreach (var name in new[] { "field_packed", "field_aligned", "mixed_fields", "embedding" })
        {
            var record = result.Model.Find<StructDeclaration>(name)!;
            Assert.True(record.IsOpaque);
            Assert.Null(record.PreviewLayout);
        }

        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id ==
            (allowPartial ? DiagnosticIds.PartialAbiSkipped : DiagnosticIds.UnsupportedLayout) &&
            diagnostic.Message.Contains("'get_mixed'"));

        if (allowPartial)
        {
            AssertSuccessful(result);
            Assert.Contains("UseMixed(void* value)", GetOutput(result, "Native"));
            Assert.DoesNotContain("[FieldOffset(", GetOutput(result, "Types"));
        }
    }

    [Fact]
    public async Task LayoutPreviewDoesNotExposeUnsupportedFieldLayouts()
    {
        var result = await GenerateAsync("Records", "preview_unsupported_fields.h", previewLayout: true);
        AssertSuccessful(result);

        var model = result.Model!;
        foreach (var name in new[] { "field_packed", "field_aligned" })
        {
            Assert.True(model.Find<UnionDeclaration>(name)!.IsOpaque);
        }

        foreach (var name in new[] { "flexible", "bit_fields" })
        {
            Assert.True(model.Find<StructDeclaration>(name)!.IsOpaque);
        }

        var native = GetOutput(result, "Native");
        Assert.Contains("UseFieldPacked(void* value)", native);
        Assert.Contains("UseFieldAligned(void* value)", native);
        Assert.Contains("UseFlexible(void* value)", native);
        Assert.Contains("UseBitFields(void* value)", native);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreservesUnsupportedRecordLayoutAttributes(bool allowPartial)
    {
        var result = await GenerateAsync("Records", "record_layout_attributes.h", allowPartial: allowPartial);
        Assert.Equal(allowPartial, result.Success);
        Assert.NotNull(result.Model);

        var model = result.Model;
        var ordinary = model.Find<StructDeclaration>("ordinary")!;
        var packed = model.Find<StructDeclaration>("packed_record")!;
        var aligned = model.Find<StructDeclaration>("aligned_record")!;
        var combined = model.Find<StructDeclaration>("packed_aligned_record")!;
        var packedUnion = model.Find<UnionDeclaration>("packed_union")!;
        var alignedUnion = model.Find<UnionDeclaration>("aligned_union")!;

        Assert.False(ordinary.IsOpaque);
        Assert.True(packed.IsOpaque);
        Assert.True(packed.IsPacked);
        Assert.Null(packed.ExplicitAlignment);
        Assert.Equal(2, packed.Fields.Count);
        Assert.True(aligned.IsOpaque);
        Assert.False(aligned.IsPacked);
        Assert.Equal(16, aligned.ExplicitAlignment);
        Assert.True(combined.IsOpaque);
        Assert.True(combined.IsPacked);
        Assert.Equal(8, combined.ExplicitAlignment);
        Assert.True(packedUnion.IsOpaque);
        Assert.True(packedUnion.IsPacked);
        Assert.True(alignedUnion.IsOpaque);
        Assert.Equal(16, alignedUnion.ExplicitAlignment);
        Assert.True(model.Find<StructDeclaration>("pragma_record")!.IsOpaque);
        Assert.True(model.Find<StructDeclaration>("embedding")!.IsOpaque);
        Assert.True(model.Find<StructDeclaration>("array_embedding")!.IsOpaque);
        Assert.False(model.Find<StructDeclaration>("references")!.IsOpaque);

        foreach (var name in new[] { "packed_record", "aligned_record", "packed_aligned_record", "packed_union", "aligned_union", "pragma_record", "embedding", "array_embedding" })
        {
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedLayout &&
                diagnostic.Message.Contains($"'{name}'"));
        }

        if (!allowPartial)
        {
            foreach (var name in new[] { "get_packed", "get_aligned_union" })
            {
                Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedLayout &&
                    diagnostic.Severity == BindgenDiagnosticSeverity.Error && diagnostic.Message.Contains($"'{name}'"));
            }

            return;
        }

        AssertSuccessful(result);
        foreach (var name in new[] { "get_packed", "get_aligned_union" })
        {
            Assert.Null(model.Find<FunctionDeclaration>(name));
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.PartialAbiSkipped &&
                diagnostic.Message.Contains($"'{name}'"));
        }

        var types = GetOutput(result, "Types");
        Assert.Contains("public struct Ordinary", types);
        Assert.Contains("public struct References", types);
        Assert.Contains("void* Record;", types);
        Assert.Contains("void* Value;", types);
        Assert.All(result.Output!.Files.Where(file => file.RelativePath.EndsWith(".cvl")), file =>
        {
            Assert.DoesNotContain("[Packed]", file.Content);
            Assert.DoesNotContain("[Align(", file.Content);
        });

        var native = GetOutput(result, "Native");
        Assert.Contains("UseOrdinary(Ordinary* value)", native);
        Assert.Contains("UseReferences(References* value)", native);
        foreach (var name in new[] { "UsePacked", "UseAligned", "UsePackedAligned", "UsePackedUnion", "UseAlignedUnion", "UsePragma", "UseEmbedding", "UseArrayEmbedding" })
        {
            Assert.Contains($"{name}(void* value)", native);
        }
    }

    [Theory]
    [InlineData("x86_64-unknown-linux-gnu", true)]
    [InlineData("x86_64-pc-windows-msvc", false)]
    [InlineData("aarch64-unknown-linux-gnu", false)]
    public async Task VerifiesIntegerTypedefFieldsInNativeAggregateCalls(string target, bool verified)
    {
        var result = await GenerateAsync("Records", "aggregate_aliases.h", target, allowPartial: true);
        AssertSuccessful(result);
        var model = result.Model!;
        var native = GetOutput(result, "Native");

        foreach (var name in new[] { "bump_alias_pair", "bump_alias_large", "bump_alias_pointer" })
        {
            Assert.Equal(verified, model.Metadata.ContainsKey("abi.aggregate.verified." + name));
            Assert.Equal(verified, model.Find<FunctionDeclaration>(name) is not null);
        }

        foreach (var name in new[] { "bump_alias_split", "bump_alias_float", "bump_alias_packed" })
        {
            Assert.False(model.Metadata.ContainsKey("abi.aggregate.verified." + name));
            Assert.Null(model.Find<FunctionDeclaration>(name));
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.PartialAbiSkipped &&
                diagnostic.Message.Contains($"'{name}'"));
        }

        if (verified)
        {
            Assert.Contains("AliasPair BumpAliasPair(AliasPair value);", native);
            Assert.Contains("AliasLarge BumpAliasLarge(AliasLarge value);", native);
            var types = GetOutput(result, "Types");
            Assert.Contains("alias SignedWord = int;", types);
            Assert.Contains("alias WordAlias = SignedWord;", types);
            Assert.Contains("WordAlias A;", types);
            Assert.Contains("PointerWord Value;", types);
            Assert.Contains("AliasPointer BumpAliasPointer(AliasPointer value);", native);
        }
    }

    [Theory]
    [InlineData("x86_64-unknown-linux-gnu", true)]
    [InlineData("x86_64-pc-windows-msvc", false)]
    [InlineData("aarch64-unknown-linux-gnu", false)]
    public async Task VerifiesDataPointerFieldsInNativeAggregateCalls(string target, bool verified)
    {
        var result = await GenerateAsync("Records", "aggregate_aliases.h", target, allowPartial: true);
        AssertSuccessful(result);
        var model = result.Model!;

        foreach (var name in new[] { "bump_pointer_large", "bump_opaque_pointer", "bump_void_pointer", "bump_callback_field" })
        {
            Assert.Equal(verified, model.Metadata.ContainsKey("abi.aggregate.verified." + name));
            Assert.Equal(verified, model.Find<FunctionDeclaration>(name) is not null);
        }

        foreach (var name in new[] { "bump_pointer_split", "bump_nested_pointer", "bump_array_pointer" })
        {
            Assert.False(model.Metadata.ContainsKey("abi.aggregate.verified." + name));
            Assert.Null(model.Find<FunctionDeclaration>(name));
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.PartialAbiSkipped &&
                diagnostic.Message.Contains($"'{name}'"));
        }

        Assert.False(model.Metadata.ContainsKey("abi.global.verified.pointer_global"));
        Assert.Null(model.Find<GlobalDeclaration>("pointer_global"));

        if (verified)
        {
            var types = GetOutput(result, "Types");
            Assert.Contains("int* Data;", types);
            Assert.Contains("void* Context;", types);
            Assert.Contains("void* Handle;", types);
            Assert.Contains("PointerLarge BumpPointerLarge(PointerLarge value);", GetOutput(result, "Native"));
        }
    }

    [Theory]
    [InlineData("x86_64-unknown-linux-gnu", true)]
    [InlineData("x86_64-pc-windows-msvc", false)]
    [InlineData("aarch64-unknown-linux-gnu", false)]
    public async Task VerifiesNestedStructStorageBeforeClassifyingNativeCalls(string target, bool verified)
    {
        var result = await GenerateAsync("Records", "aggregate_nested.h", target, allowPartial: true);
        AssertSuccessful(result);
        var model = result.Model!;

        foreach (var name in new[] { "bump_nested_small", "bump_nested_large", "bump_nested_deep", "bump_nested_pointer", "bump_nested_array", "bump_nested_union" })
        {
            Assert.Equal(verified, model.Metadata.ContainsKey("abi.aggregate.verified." + name));
            Assert.Equal(verified, model.Find<FunctionDeclaration>(name) is not null);
        }

        foreach (var name in new[] { "bump_inner_twelve", "bump_nested_split", "bump_nested_float", "bump_nested_packed" })
        {
            Assert.False(model.Metadata.ContainsKey("abi.aggregate.verified." + name));
            Assert.Null(model.Find<FunctionDeclaration>(name));
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.PartialAbiSkipped &&
                diagnostic.Message.Contains($"'{name}'"));
        }

        Assert.False(model.Metadata.ContainsKey("abi.global.verified.nested_global"));
        Assert.Null(model.Find<GlobalDeclaration>("nested_global"));

        if (verified)
        {
            var native = GetOutput(result, "Native");
            Assert.Contains("NestedSmall BumpNestedSmall(NestedSmall value);", native);
            Assert.Contains("NestedLarge BumpNestedLarge(NestedLarge value);", native);
            Assert.Contains("NestedDeep BumpNestedDeep(NestedDeep value);", native);
            var types = GetOutput(result, "Types");
            Assert.Contains("InnerAlias First;", types);
            Assert.Contains("InnerAlias Second;", types);
            Assert.Contains("InnerTwelve Inner;", types);
            Assert.Contains("NestedLarge Value;", types);
        }
    }

    [Theory]
    [InlineData("x86_64-unknown-linux-gnu", true)]
    [InlineData("x86_64-pc-windows-msvc", false)]
    [InlineData("aarch64-unknown-linux-gnu", false)]
    public async Task VerifiesFixedArrayFieldsInNativeAggregateCalls(string target, bool verified)
    {
        var result = await GenerateAsync("Records", "aggregate_arrays.h", target, allowPartial: true);
        AssertSuccessful(result);
        var model = result.Model!;

        foreach (var name in new[] { "bump_array_small", "bump_array_large", "bump_array_alias" })
        {
            Assert.Equal(verified, model.Metadata.ContainsKey("abi.aggregate.verified." + name));
            Assert.Equal(verified, model.Find<FunctionDeclaration>(name) is not null);
        }

        foreach (var name in new[] { "bump_array_split", "bump_array_float", "bump_array_flexible", "bump_array_zero", "bump_array_matrix", "bump_array_pointers" })
        {
            Assert.False(model.Metadata.ContainsKey("abi.aggregate.verified." + name));
            Assert.Null(model.Find<FunctionDeclaration>(name));
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.PartialAbiSkipped &&
                diagnostic.Message.Contains($"'{name}'"));
        }

        Assert.False(model.Metadata.ContainsKey("abi.global.verified.array_global"));
        Assert.Null(model.Find<GlobalDeclaration>("array_global"));

        if (verified)
        {
            var types = GetOutput(result, "Types");
            Assert.Contains("int[2] Values;", types);
            Assert.Contains("ArrayElement[3] Values;", types);
            Assert.Contains("WordArray Values;", types);
            Assert.Contains("ArrayLarge BumpArrayLarge(ArrayLarge value);", GetOutput(result, "Native"));
        }
    }

    [Theory]
    [InlineData("x86_64-unknown-linux-gnu", null, true)]
    [InlineData("x86_64-unknown-linux-gnu", "-fshort-enums", true)]
    [InlineData("x86_64-pc-windows-msvc", null, false)]
    [InlineData("aarch64-unknown-linux-gnu", null, false)]
    public async Task VerifiesEnumFieldsInNativeAggregateCalls(string target, string? clangArgs, bool verified)
    {
        var result = await GenerateAsync("Records", "aggregate_enums.h", target, allowPartial: true, clangArgs: clangArgs);
        AssertSuccessful(result);
        var model = result.Model!;
        foreach (var name in new[] { "bump_enum_signed", "bump_enum_unsigned", "bump_enum_array" })
        {
            Assert.Equal(verified, model.Metadata.ContainsKey("abi.aggregate.verified." + name));
            Assert.Equal(verified, model.Find<FunctionDeclaration>(name) is not null);
        }

        foreach (var name in new[] { "bump_enum_split", "bump_enum_packed" })
        {
            Assert.False(model.Metadata.ContainsKey("abi.aggregate.verified." + name));
            Assert.Null(model.Find<FunctionDeclaration>(name));
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.PartialAbiSkipped &&
                diagnostic.Message.Contains($"'{name}'"));
        }

        Assert.False(model.Metadata.ContainsKey("abi.global.verified.enum_global"));
        Assert.Null(model.Find<GlobalDeclaration>("enum_global"));

        if (verified)
        {
            var shortEnums = clangArgs is not null;
            Assert.Equal(new PrimitiveType(shortEnums ? PrimitiveKind.SByte : PrimitiveKind.Int), model.Find<EnumDeclaration>("signed_mode")!.StorageType);
            Assert.Equal(new PrimitiveType(shortEnums ? PrimitiveKind.Byte : PrimitiveKind.UInt), model.Find<EnumDeclaration>("unsigned_mode")!.StorageType);
            var types = GetOutput(result, "Types");
            Assert.Contains(shortEnums ? "enum SignedMode : sbyte" : "enum SignedMode : int", types);
            Assert.Contains(shortEnums ? "enum UnsignedMode : byte" : "enum UnsignedMode : uint", types);
            Assert.Contains("SignedMode Mode;", types);
            Assert.Contains("ModeAlias Mode;", types);
            Assert.Contains("SignedMode[8] Modes;", types);
            Assert.Contains("EnumSigned BumpEnumSigned(EnumSigned value);", GetOutput(result, "Native"));
        }
    }

    [Theory]
    [InlineData("x86_64-unknown-linux-gnu", true)]
    [InlineData("x86_64-pc-windows-msvc", false)]
    [InlineData("aarch64-unknown-linux-gnu", false)]
    public async Task ClassifiesFloatingPointAggregateCalls(string target, bool verified)
    {
        var result = await GenerateAsync("Records", "aggregate_floating.h", target, allowPartial: true);
        AssertSuccessful(result);
        var model = result.Model!;

        foreach (var name in new[] { "bump_mixed", "bump_nested_mixed", "bump_large_float", "bump_large_double", "bump_large_array" })
        {
            Assert.Equal(verified, model.Metadata.ContainsKey("abi.aggregate.verified." + name));
            Assert.Equal(verified, model.Find<FunctionDeclaration>(name) is not null);
        }

        foreach (var name in new[] { "bump_pure_float", "bump_pure_double", "bump_pure_array", "bump_nested_pure", "bump_split", "bump_pure_split", "bump_packed" })
        {
            Assert.False(model.Metadata.ContainsKey("abi.aggregate.verified." + name));
            Assert.Null(model.Find<FunctionDeclaration>(name));
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.PartialAbiSkipped &&
                diagnostic.Message.Contains($"'{name}'"));
        }

        Assert.False(model.Metadata.ContainsKey("abi.global.verified.mixed_global"));
        Assert.Null(model.Find<GlobalDeclaration>("mixed_global"));

        if (verified)
        {
            var types = GetOutput(result, "Types");
            Assert.Contains("RealWord Value;", types);
            Assert.Contains("double A;", types);
            Assert.Contains("double[3] Values;", types);
            var native = GetOutput(result, "Native");
            Assert.Contains("Mixed BumpMixed(Mixed value);", native);
            Assert.Contains("LargeDouble BumpLargeDouble(LargeDouble value);", native);
        }
    }

    [Theory]
    [InlineData("x86_64-unknown-linux-gnu", true)]
    [InlineData("x86_64-pc-windows-msvc", false)]
    [InlineData("aarch64-unknown-linux-gnu", false)]
    public async Task VerifiesNativeCallbackFieldsInAggregateCalls(string target, bool verified)
    {
        var result = await GenerateAsync("Records", "aggregate_callbacks.h", target, allowPartial: true);
        AssertSuccessful(result);
        var model = result.Model!;

        foreach (var name in new[] { "use_callback", "use_inline", "use_callback_alias", "use_callback_array", "use_callback_large", "use_pointer_callback" })
        {
            Assert.Equal(verified, model.Metadata.ContainsKey("abi.aggregate.verified." + name));
            Assert.Equal(verified, model.Find<FunctionDeclaration>(name) is not null);
        }

        foreach (var name in new[] { "use_callback_split", "use_variadic", "use_legacy", "use_aggregate", "use_packed" })
        {
            Assert.False(model.Metadata.ContainsKey("abi.aggregate.verified." + name));
            Assert.Null(model.Find<FunctionDeclaration>(name));
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.PartialAbiSkipped &&
                diagnostic.Message.Contains($"'{name}'"));
        }

        if (verified)
        {
            var types = GetOutput(result, "Types");
            Assert.Contains("delegate int Transform(int arg0);", types);
            Assert.Contains("Transform Callback;", types);
            Assert.Contains("Transform[3] Callbacks;", types);
            Assert.Contains("CallbackBox UseCallback(CallbackBox value);", GetOutput(result, "Native"));
        }
    }

    [Theory]
    [InlineData("x86_64-unknown-linux-gnu", true)]
    [InlineData("x86_64-pc-windows-msvc", false)]
    [InlineData("aarch64-unknown-linux-gnu", false)]
    public async Task VerifiesOverlappingUnionStorageInAggregateCalls(string target, bool verified)
    {
        var result = await GenerateAsync("Records", "aggregate_unions.h", target, allowPartial: true);
        AssertSuccessful(result);
        var model = result.Model!;

        foreach (var name in new[] { "bump_number", "bump_nested", "bump_alias" })
        {
            Assert.Equal(verified, model.Metadata.ContainsKey("abi.aggregate.verified." + name));
            Assert.Equal(verified, model.Find<FunctionDeclaration>(name) is not null);
        }

        foreach (var name in new[] { "bump_large", "bump_large_alias", "bump_sse", "bump_split", "bump_packed", "bump_aligned", "bump_bits" })
        {
            Assert.False(model.Metadata.ContainsKey("abi.aggregate.verified." + name));
            Assert.Null(model.Find<FunctionDeclaration>(name));
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.PartialAbiSkipped &&
                diagnostic.Message.Contains($"'{name}'"));
        }

        Assert.False(model.Metadata.ContainsKey("abi.global.verified.number_global"));
        Assert.Null(model.Find<GlobalDeclaration>("number_global"));

        if (verified)
        {
            var types = GetOutput(result, "Types");
            Assert.Contains("public unsafe union Number", types);
            Assert.Contains("long Integer;", types);
            Assert.Contains("double Real;", types);
            Assert.Contains("Number Payload;", types);
            var native = GetOutput(result, "Native");
            Assert.Contains("Number BumpNumber(Number value);", native);
            Assert.DoesNotContain("BumpLarge(", native);
            Assert.Contains("BumpLargeInPlace(Large* value)", native);
        }
    }

    [Fact]
    public async Task UnionAggregateCallsPassStrictValidation()
    {
        var result = await GenerateAsync("Records", "aggregate_unions.h",
            symbols: "bump_number;bump_nested;bump_alias;bump_large_in_place");
        AssertSuccessful(result);
        foreach (var name in new[] { "bump_number", "bump_nested", "bump_alias" })
        {
            Assert.True(result.Model!.Metadata.ContainsKey("abi.aggregate.verified." + name));
        }
    }

    [Theory]
    [InlineData("bump_large")]
    [InlineData("bump_large_alias")]
    public async Task RejectsDirectLargeUnionTransportInPinnedSdk(string symbol)
    {
        var result = await GenerateAsync("Records", "aggregate_unions.h", symbols: symbol);
        Assert.False(result.Success);
        Assert.NotNull(result.Model);
        Assert.False(result.Model!.Metadata.ContainsKey("abi.aggregate.verified." + symbol));
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedLayout &&
            diagnostic.Message.Contains($"'{symbol}'"));
    }

    [Fact]
    public async Task NativeCallbackAggregateCallsPassStrictValidation()
    {
        var result = await GenerateAsync("Records", "aggregate_callbacks.h",
            symbols: "use_callback;use_inline;use_callback_alias;use_callback_array;use_callback_large;use_pointer_callback");
        AssertSuccessful(result);
        foreach (var name in new[] { "use_callback", "use_inline", "use_callback_alias", "use_callback_array", "use_callback_large", "use_pointer_callback" })
        {
            Assert.True(result.Model!.Metadata.ContainsKey("abi.aggregate.verified." + name));
        }
    }

    [Fact]
    public async Task FloatingPointAggregateCallsPassStrictValidation()
    {
        var result = await GenerateAsync("Records", "aggregate_floating.h",
            symbols: "bump_mixed;bump_nested_mixed;bump_large_float;bump_large_double;bump_large_array");
        AssertSuccessful(result);
        foreach (var name in new[] { "bump_mixed", "bump_nested_mixed", "bump_large_float", "bump_large_double", "bump_large_array" })
        {
            Assert.True(result.Model!.Metadata.ContainsKey("abi.aggregate.verified." + name));
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("-fshort-enums")]
    public async Task EnumAggregateCallsPassStrictValidation(string? clangArgs)
    {
        var result = await GenerateAsync("Records", "aggregate_enums.h",
            symbols: "bump_enum_signed;bump_enum_unsigned;bump_enum_array", clangArgs: clangArgs);
        AssertSuccessful(result);
        foreach (var name in new[] { "bump_enum_signed", "bump_enum_unsigned", "bump_enum_array" })
        {
            Assert.True(result.Model!.Metadata.ContainsKey("abi.aggregate.verified." + name));
        }
    }

    [Fact]
    public async Task FixedArrayAggregateCallsPassStrictValidation()
    {
        var result = await GenerateAsync("Records", "aggregate_arrays.h",
            symbols: "bump_array_small;bump_array_large;bump_array_alias");
        AssertSuccessful(result);
        foreach (var name in new[] { "bump_array_small", "bump_array_large", "bump_array_alias" })
        {
            Assert.True(result.Model!.Metadata.ContainsKey("abi.aggregate.verified." + name));
        }
    }

    [Fact]
    public async Task NestedAggregateCallsPassStrictValidation()
    {
        var result = await GenerateAsync("Records", "aggregate_nested.h",
            symbols: "bump_nested_small;bump_nested_large;bump_nested_deep;bump_nested_pointer;bump_nested_array;bump_nested_union");
        AssertSuccessful(result);
        foreach (var name in new[] { "bump_nested_small", "bump_nested_large", "bump_nested_deep", "bump_nested_pointer", "bump_nested_array", "bump_nested_union" })
        {
            Assert.True(result.Model!.Metadata.ContainsKey("abi.aggregate.verified." + name));
        }
    }

    [Fact]
    public async Task DataPointerAggregateCallsPassStrictValidation()
    {
        var result = await GenerateAsync("Records", "aggregate_aliases.h",
            symbols: "bump_alias_pointer;bump_pointer_large;bump_opaque_pointer;bump_void_pointer");
        AssertSuccessful(result);
        foreach (var name in new[] { "bump_alias_pointer", "bump_pointer_large", "bump_opaque_pointer", "bump_void_pointer" })
        {
            Assert.True(result.Model!.Metadata.ContainsKey("abi.aggregate.verified." + name));
        }
    }

    [Fact]
    public async Task IntegerTypedefAggregateCallsPassStrictValidation()
    {
        var result = await GenerateAsync("Records", "aggregate_aliases.h", symbols: "bump_alias_pair;bump_alias_large");
        AssertSuccessful(result);
        Assert.True(result.Model!.Metadata.ContainsKey("abi.aggregate.verified.bump_alias_pair"));
        Assert.True(result.Model.Metadata.ContainsKey("abi.aggregate.verified.bump_alias_large"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RejectsOrOmitsUnverifiedByValueLayouts(bool allowPartial)
    {
        var result = await GenerateAsync("Records", "unsupported_layout.h", allowPartial: allowPartial);
        Assert.Equal(allowPartial, result.Success);
        Assert.NotNull(result.Model);
        Assert.True(result.Model.Structs.Single(record => record.NativeName == "flags").IsOpaque);

        if (allowPartial)
        {
            Assert.Null(result.Model.Find<FunctionDeclaration>("make_flags"));
            Assert.NotNull(result.Model.Find<FunctionDeclaration>("read_flags"));
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.PartialAbiSkipped &&
                diagnostic.Message.Contains("'make_flags'"));
            Assert.Contains("ReadFlags(void* value)", GetOutput(result, "Native"));
            Assert.DoesNotContain("MakeFlags(", GetOutput(result, "Native"));
        }
        else
        {
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedLayout &&
                diagnostic.Severity == BindgenDiagnosticSeverity.Error && diagnostic.Message.Contains("'make_flags'"));
        }
    }

    [Fact]
    public async Task SelectsNativeSymbolsWithTransitiveTypeDependencies()
    {
        var full = await GenerateAsync("Functions", "symbol_selection.h");
        Assert.False(full.Success);

        var result = await GenerateAsync("Functions", "symbol_selection.h",
            symbols: "read_item; SELECTED_CODE; selected_global;read_item");
        AssertSuccessful(result);
        var model = result.Model!;
        Assert.Equal("read_item;SELECTED_CODE;selected_global", model.Metadata["selection.symbols"]);
        Assert.Equal("read_item", Assert.Single(model.Functions).NativeName);
        Assert.Equal("selected_global", Assert.Single(model.Globals).NativeName);
        Assert.Equal("SELECTED_CODE", Assert.Single(model.Constants).NativeName);
        Assert.NotNull(model.Find<StructDeclaration>("item"));
        Assert.NotNull(model.Find<StructDeclaration>("child"));
        Assert.NotNull(model.Find<AliasDeclaration>("item_alias"));
        Assert.NotNull(model.Find<CallbackDeclaration>("visitor"));
        Assert.NotNull(model.Find<EnumDeclaration>("status"));
        Assert.Null(model.Find<CallbackDeclaration>("legacy"));
        Assert.Null(model.Find<StructDeclaration>("unrelated"));

        var native = GetOutput(result, "Native");
        Assert.Contains("ReadItem(Item", native);
        Assert.Contains("SelectedGlobal;", native);
        Assert.DoesNotContain("Unrelated", native);
        Assert.Contains("SelectedCode = 42;", GetOutput(result, "Constants"));
    }

    [Theory]
    [InlineData("visitor", "public unsafe \"C\" delegate int Visitor(Child* arg0);", "public struct Child")]
    [InlineData("item", "public struct Item", "public struct Child")]
    [InlineData("status", "public enum Status", null)]
    public async Task ExplicitlySelectedTypesArePublicApiRoots(string symbol, string declaration, string? dependency)
    {
        var result = await GenerateAsync("Functions", "symbol_selection.h", symbols: symbol);
        AssertSuccessful(result);
        Assert.Empty(result.Model!.Functions);
        var types = GetOutput(result, "Types");
        Assert.Contains(declaration, types);
        if (dependency is not null)
            Assert.Contains(dependency, types);

        Assert.DoesNotContain("Unrelated", types);
    }

    [Fact]
    public async Task ExplicitCallbackSelectionDoesNotRequireFixedParameterUse()
    {
        var result = await GenerateAsync("Functions", "persistent_callbacks.h",
            symbols: "event_callback;unsubscribe_variadic", emitWrappers: false);
        AssertSuccessful(result);

        Assert.Contains("public unsafe \"C\" delegate int EventCallback(int arg0, void* arg1);", GetOutput(result, "Types"));
        Assert.Contains("internal int UnsubscribeVariadic(void* token, ...);", GetOutput(result, "Native"));
        Assert.Null(result.Model!.Find<CallbackDeclaration>("reverse_callback"));
    }

    [Theory]
    [InlineData("not_present", false)]
    [InlineData("READ_ITEM", false)]
    [InlineData(" ; ", false)]
    [InlineData("legacy", true)]
    public async Task RejectsMissingOrOmittedRequestedSymbols(string symbols, bool allowPartial)
    {
        var result = await GenerateAsync("Functions", "symbol_selection.h", allowPartial: allowPartial, symbols: symbols);
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.MissingSymbol &&
            diagnostic.Severity == BindgenDiagnosticSeverity.Error);
    }

    [Fact]
    public async Task SelectedUnsupportedCallbackStillFailsStrictValidation()
    {
        var result = await GenerateAsync("Functions", "symbol_selection.h", symbols: "use_legacy");
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.UnsupportedDeclaration &&
            diagnostic.Severity == BindgenDiagnosticSeverity.Error && diagnostic.Message.Contains("unspecified parameter list"));
    }

    [Fact]
    public async Task NativeApiContractMatchesExplicitSymbolSelection()
    {
        var directory = Directory.CreateTempSubdirectory("bindgen-contract-").FullName;
        try
        {
            var path = Path.Combine(directory, "fixture.json");
            await File.WriteAllTextAsync(path, """
                {
                    "version": 1,
                    "symbols": ["read_item", "SELECTED_CODE", "selected_global", "read_item"]
                }
                """);

            var result = await GenerateAsync("Functions", "symbol_selection.h", contractPath: path);
            var explicitSelection = await GenerateAsync("Functions", "symbol_selection.h",
                symbols: "read_item;SELECTED_CODE;selected_global");
            AssertSuccessful(result);
            AssertSuccessful(explicitSelection);
            Assert.Equal("1", result.Model!.Metadata["selection.contract.version"]);
            Assert.Equal(explicitSelection.Model!.Metadata["selection.symbols"], result.Model.Metadata["selection.symbols"]);
            Assert.Equal(explicitSelection.Model.Declarations.Select(declaration => declaration.NativeName),
                result.Model.Declarations.Select(declaration => declaration.NativeName));

            foreach (var kind in new[] { "Native", "Types", "Api", "Constants" })
            {
                Assert.Equal(GetOutput(explicitSelection, kind), GetOutput(result, kind));
            }

            Assert.All(result.Output!.Files, file => Assert.DoesNotContain(directory, file.Content));

            var conflicting = await GenerateAsync("Functions", "symbol_selection.h", symbols: "read_item", contractPath: path);
            Assert.False(conflicting.Success);
            Assert.Contains(conflicting.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.ToolFailure &&
                diagnostic.Message.Contains("--contract and --symbols cannot be combined"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("[]", "JSON object")]
    [InlineData("""{"symbols":["read_item"]}""", "requires version 1")]
    [InlineData("""{"version":10,"symbols":["read_item"]}""", "Unsupported native API contract version")]
    [InlineData("""{"version":9,"symbols":["read_item"]}""", "requires at least one persistent callback")]
    [InlineData("""{"version":1,"symbols":["read_item"],"persistentCallbacks":{}}""", "persistentCallbacks requires version 9")]
    [InlineData("""{"version":9,"symbols":["read_item"],"persistentCallbacks":{"read_item":{"callback":0,"userdata":0,"callbackUserdata":1}}}""", "distinct nonnegative")]
    [InlineData("""{"version":9,"symbols":["read_item"],"persistentCallbacks":{"read_item":{"callback":0,"userdata":1,"callbackUserdata":1}}}""", "exact unregister identifier")]
    [InlineData("""{"version":9,"symbols":["read_item"],"persistentCallbacks":{"read_item":{"callback":0,"userdata":1,"callbackUserdata":1,"unregister":"stop","unregisterSuccessCode":0}}}""", "requires registration lifetime/thread")]
    [InlineData("""{"version":9,"symbols":["read_item"],"persistentCallbacks":{"read_item":{"callback":0,"userdata":1,"callbackUserdata":1,"unregister":"stop","unregisterSuccessCode":0,"lifetime":"registration","thread":"registration","callbackNull":"forbidden","registerFailure":"notRetained","unregisterFailure":"retained","quiescence":"onSuccess"}}}""", "must both be selected")]
    [InlineData("""{"version":8,"symbols":["read_item"]}""", "requires at least one callback")]
    [InlineData("""{"version":1,"symbols":["read_item"],"callbacks":{}}""", "callbacks requires version 8")]
    [InlineData("""{"version":8,"symbols":["read_item"],"callbacks":{"read_item":{"callback":0,"userdata":0,"callbackUserdata":1}}}""", "distinct nonnegative")]
    [InlineData("""{"version":8,"symbols":["read_item"],"callbacks":{"read_item":{"callback":0,"userdata":1,"callbackUserdata":0,"lifetime":"retained","thread":"caller","callbackNull":"forbidden"}}}""", "requires lifetime call")]
    [InlineData("""{"version":8,"symbols":["read_item"],"callbacks":{"other":{"callback":0,"userdata":1,"callbackUserdata":0,"lifetime":"call","thread":"caller","callbackNull":"forbidden"}}}""", "must be selected")]
    [InlineData("""{"version":8,"symbols":["read_item"],"inputBuffers":{"read_item":{"pointer":0,"length":1,"unit":"bytes","lifetime":"call","empty":"null"}},"callbacks":{"read_item":{"callback":2,"userdata":0,"callbackUserdata":0,"lifetime":"call","thread":"caller","callbackNull":"forbidden"}}}""", "must not share input buffer parameters")]
    [InlineData("""{"version":7,"symbols":["read_item"]}""", "requires at least one output buffer")]
    [InlineData("""{"version":1,"symbols":["read_item"],"outputBuffers":{}}""", "outputBuffers requires version 7")]
    [InlineData("""{"version":7,"symbols":["read_item"],"outputBuffers":{"read_item":{"pointer":0,"capacity":1,"written":1}}}""", "distinct nonnegative")]
    [InlineData("""{"version":7,"symbols":["read_item"],"outputBuffers":{"read_item":{"pointer":0,"capacity":1,"written":2}}}""", "explicit integer success code")]
    [InlineData("""{"version":7,"symbols":["read_item"],"outputBuffers":{"read_item":{"pointer":0,"capacity":1,"written":2,"successCode":0,"unit":"bytes","lifetime":"call","empty":"null","writtenOn":"always"}}}""", "writtenOn success")]
    [InlineData("""{"version":7,"symbols":["read_item"],"outputBuffers":{"other":{"pointer":0,"capacity":1,"written":2,"successCode":0,"unit":"bytes","lifetime":"call","empty":"null","writtenOn":"success"}}}""", "must be selected")]
    [InlineData("""{"version":7,"symbols":["read_item"],"inputBuffers":{"read_item":{"pointer":0,"length":1,"unit":"bytes","lifetime":"call","empty":"null"}},"outputBuffers":{"read_item":{"pointer":2,"capacity":1,"written":3,"successCode":0,"unit":"bytes","lifetime":"call","empty":"null","writtenOn":"success"}}}""", "must not share parameters")]
    [InlineData("""{"version":6,"symbols":["read_item"]}""", "requires at least one input buffer")]
    [InlineData("""{"version":5,"symbols":["read_item"],"borrowedReturns":{},"inputBuffers":{}}""", "requires at least one borrowed return")]
    [InlineData("""{"version":1,"symbols":["read_item"],"inputBuffers":{}}""", "inputBuffers requires version 6")]
    [InlineData("""{"version":6,"symbols":["read_item"],"inputBuffers":{"read_item":{"pointer":0,"length":0,"unit":"bytes","lifetime":"call","empty":"null"}}}""", "distinct nonnegative")]
    [InlineData("""{"version":6,"symbols":["read_item"],"inputBuffers":{"read_item":{"pointer":0,"length":1,"unit":"bytes","lifetime":"retained","empty":"null"}}}""", "requires unit bytes, lifetime call and empty null")]
    [InlineData("""{"version":6,"symbols":["read_item"],"inputBuffers":{"other":{"pointer":0,"length":1,"unit":"bytes","lifetime":"call","empty":"null"}}}""", "must be selected")]
    [InlineData("""{"version":5,"symbols":["read_item"]}""", "requires at least one borrowed return")]
    [InlineData("""{"version":4,"symbols":["read_item"],"borrowedReturns":{},"resourceParents":{"read_item":{"acquire":"open","parameter":0}}}""", "borrowedReturns requires version 5")]
    [InlineData("""{"version":5,"symbols":["read_item"],"borrowedReturns":[]}""", "borrowedReturns must be an object")]
    [InlineData("""{"version":5,"symbols":["read_item"],"borrowedReturns":{"read_item":{"owner":"open","owner":"open"}}}""", "Duplicate borrowed return property")]
    [InlineData("""{"version":5,"symbols":["read_item"],"borrowedReturns":{"read_item":{"unknown":0}}}""", "Unknown borrowed return property")]
    [InlineData("""{"version":5,"symbols":["read_item"],"borrowedReturns":{"read_item":{"owner":"open","parameter":-1}}}""", "nonnegative owner parameter index")]
    [InlineData("""{"version":5,"symbols":["read_item"],"borrowedReturns":{"read_item":{"owner":"open","parameter":0,"invalidatedBy":{"close":0,"close":1}}}}""", "Duplicate borrow invalidation function")]
    [InlineData("""{"version":4,"symbols":["read_item"]}""", "requires at least one resource parent")]
    [InlineData("""{"version":1,"symbols":["read_item"],"resourceParents":{}}""", "resourceParents requires version 4")]
    [InlineData("""{"version":4,"symbols":["read_item"],"resourceParents":[]}""", "resourceParents must be an object")]
    [InlineData("""{"version":4,"symbols":["read_item"],"resourceParents":{"read_item":{"acquire":"open","parameter":0,"parameter":1}}}""", "Duplicate resource parent property")]
    [InlineData("""{"version":4,"symbols":["read_item"],"resourceParents":{"read_item":{"unknown":0}}}""", "Unknown resource parent property")]
    [InlineData("""{"version":4,"symbols":["read_item"],"resourceParents":{"read_item":{"acquire":"open","parameter":-1}}}""", "nonnegative parameter index")]
    [InlineData("""{"version":4,"symbols":["read_item"],"resourceParents":{"read_item":{"acquire":"open","parameter":0}}}""", "both be owned acquisitions")]
    [InlineData("""{"version":3,"symbols":["read_item"]}""", "requires at least one owned output")]
    [InlineData("""{"version":1,"symbols":["read_item"],"ownedOutputs":{}}""", "ownedOutputs requires version 3")]
    [InlineData("""{"version":3,"symbols":["read_item"],"ownedOutputs":[]}""", "ownedOutputs must be an object")]
    [InlineData("""{"version":3,"symbols":["read_item"],"ownedOutputs":{"read_item":{"parameter":0,"parameter":1}}}""", "Duplicate owned output property")]
    [InlineData("""{"version":3,"symbols":["read_item"],"ownedOutputs":{"read_item":{"unknown":0}}}""", "Unknown owned output property")]
    [InlineData("""{"version":3,"symbols":["read_item"],"ownedOutputs":{"read_item":{"parameter":-1,"successCode":0,"releaseSuccessCode":0,"release":"release","releaseConsumes":"always"}}}""", "nonnegative parameter index")]
    [InlineData("""{"version":3,"symbols":["read_item"],"ownedOutputs":{"read_item":{"parameter":0,"successCode":0,"release":"release","releaseConsumes":"always"}}}""", "explicit integer status codes")]
    [InlineData("""{"version":3,"symbols":["read_item"],"ownedOutputs":{"read_item":{"parameter":0,"successCode":0,"releaseSuccessCode":0,"release":"release","releaseConsumes":"unknown"}}}""", "releaseConsumes to be always or onSuccess")]
    [InlineData("""{"version":3,"symbols":["read_item"],"ownedOutputs":{"read_item":{"parameter":0,"successCode":0,"releaseSuccessCode":0,"release":"release","releaseConsumes":"always"}}}""", "must both be selected")]
    [InlineData("""{"version":2,"symbols":["read_item"]}""", "requires at least one owned return")]
    [InlineData("""{"version":1,"symbols":["read_item"],"ownedReturns":{}}""", "ownedReturns requires version 2")]
    [InlineData("""{"version":2,"symbols":["read_item"],"ownedReturns":{"read_item":"release"}}""", "must both be selected")]
    [InlineData("""{"version":2,"symbols":["read_item"],"ownedReturns":{"read_item":"read_item"}}""", "distinct release")]
    [InlineData("""{"version":2,"symbols":["read_item"],"ownedReturns":[]}""", "ownedReturns must be an object")]
    [InlineData("""{"version":2,"symbols":["read_item"],"ownedReturns":{"read_item":null}}""", "exact C function identifiers")]
    [InlineData("""{"version":2,"symbols":["read_item"],"ownedReturns":{"read_item":"release","read_item":"release"}}""", "Duplicate owned return function")]
    [InlineData("""{"version":"1","symbols":["read_item"]}""", "Unsupported native API contract version")]
    [InlineData("""{"version":1,"version":1,"symbols":["read_item"]}""", "Duplicate native API contract property")]
    [InlineData("""{"version":1,"symbols":["read_item"],"ownership":{}}""", "Unknown native API contract property")]
    [InlineData("""{"version":1,"symbols":"read_item"}""", "symbols must be an array")]
    [InlineData("""{"version":1,"symbols":[]}""", "requires at least one symbol")]
    [InlineData("""{"version":1,"symbols":["read_item;legacy"]}""", "exact C identifiers")]
    [InlineData("""{"version":1,"symbols":[null]}""", "exact C identifiers")]
    public async Task RejectsInvalidNativeApiContracts(string json, string message)
    {
        var directory = Directory.CreateTempSubdirectory("bindgen-invalid-contract-").FullName;
        try
        {
            var path = Path.Combine(directory, "fixture.json");
            await File.WriteAllTextAsync(path, json);
            var result = await GenerateAsync("Functions", "symbol_selection.h", contractPath: path);
            Assert.False(result.Success);
            Assert.Null(result.Output);
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.ToolFailure &&
                diagnostic.Message.Contains(message));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("not_present", false)]
    [InlineData("legacy", true)]
    public async Task ContractDoesNotSilentlyOmitRequestedSymbols(string symbol, bool allowPartial)
    {
        var directory = Directory.CreateTempSubdirectory("bindgen-contract-symbol-").FullName;
        try
        {
            var path = Path.Combine(directory, "fixture.json");
            await File.WriteAllTextAsync(path, System.Text.Json.JsonSerializer.Serialize(new { version = 1, symbols = new[] { symbol } }));
            var result = await GenerateAsync("Functions", "symbol_selection.h", allowPartial: allowPartial, contractPath: path);
            Assert.False(result.Success);
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.MissingSymbol);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("create_item", "release_item", true, null)]
    [InlineData("create_alias", "release_item", true, null)]
    [InlineData("create_item", "release_other", false, "exactly the owned pointer type")]
    [InlineData("create_item", "release_status", false, "must return void")]
    [InlineData("create_item", "release_extra", false, "exactly the owned pointer type")]
    [InlineData("create_item", "release_variadic", false, "nonvariadic C prototypes")]
    [InlineData("get_number", "release_item", false, "mutable object pointer")]
    [InlineData("get_const_item", "release_item", false, "mutable object pointer")]
    [InlineData("create_item", "selected_global", false, "available native functions")]
    public async Task ValidatesOwnedReturnContractAgainstNativeTypes(string acquire, string release, bool success, string? message)
    {
        var directory = Directory.CreateTempSubdirectory("bindgen-ownership-").FullName;
        try
        {
            var path = Path.Combine(directory, "fixture.json");
            var json = System.Text.Json.JsonSerializer.Serialize(new
            {
                version = 2,
                symbols = new[] { acquire, release },
                ownedReturns = new Dictionary<string, string> { [acquire] = release }
            });
            await File.WriteAllTextAsync(path, json);

            var result = await GenerateAsync("Functions", "owned_returns.h", contractPath: path);
            Assert.Equal(success, result.Success);
            if (!success)
            {
                Assert.Null(result.Output);
                Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.ToolFailure &&
                    diagnostic.Message.Contains(message!));
                return;
            }

            AssertSuccessful(result);
            Assert.Equal("2", result.Model!.Metadata["selection.contract.version"]);
            Assert.Equal(release, result.Model.Metadata["ownership.return." + acquire]);

            var helper = result.Output!.Files.Single(file => file.RelativePath == "ownership-slots.cvl").Content;
            var name = acquire == "create_item" ? "ReleaseCreateItemSlot" : "ReleaseCreateAliasSlot";
            Assert.Contains($"public unsafe void {name}(nint* slot)", helper);
            Assert.Contains("if (*slot == 0)", helper);
            Assert.Contains("return;", helper);
            Assert.Contains("Fixture.Native.ReleaseItem((void*)*slot);", helper);
            Assert.Contains("*slot = 0;", helper);
            Assert.DoesNotContain("val status", helper);

            var ordinary = await GenerateAsync("Functions", "owned_returns.h", symbols: acquire + ";" + release);
            AssertSuccessful(ordinary);
            Assert.DoesNotContain(ordinary.Output!.Files, file => file.RelativePath == "ownership-slots.cvl");
            foreach (var kind in new[] { "Native", "Types", "Api", "Constants" })
            {
                Assert.Equal(GetOutput(ordinary, kind), GetOutput(result, kind));
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("open_item", "close_item", 1, "onSuccess", null)]
    [InlineData("open_alias", "close_item", 0, "always", null)]
    [InlineData("open_item", "close_item", 0, "always", "writable pointer-to-pointer")]
    [InlineData("open_item", "close_item", 2, "always", "out of range")]
    [InlineData("open_const_item", "close_item", 0, "always", "writable pointer-to-pointer")]
    [InlineData("open_const_slot", "close_item", 0, "always", "writable pointer-to-pointer")]
    [InlineData("open_triple", "close_item", 0, "always", "writable pointer-to-pointer")]
    [InlineData("open_item", "close_other", 1, "always", "exactly the owned pointer type")]
    [InlineData("open_item", "close_void", 1, "always", "native int status codes")]
    [InlineData("open_void", "close_item", 0, "always", "native int status codes")]
    [InlineData("open_item", "close_extra", 1, "always", "exactly the owned pointer type")]
    [InlineData("open_item", "close_variadic", 1, "always", "nonvariadic C prototypes")]
    public async Task ValidatesOwnedOutputContractAgainstNativeTypes(string acquire, string release, int parameter, string consumes, string? message)
    {
        var directory = Directory.CreateTempSubdirectory("bindgen-owned-output-").FullName;
        try
        {
            var path = Path.Combine(directory, "fixture.json");
            var json = System.Text.Json.JsonSerializer.Serialize(new
            {
                version = 3,
                symbols = new[] { acquire, release },
                ownedOutputs = new Dictionary<string, object>
                {
                    [acquire] = new { parameter, successCode = -1, release, releaseSuccessCode = 2, releaseConsumes = consumes }
                }
            });
            await File.WriteAllTextAsync(path, json);

            var result = await GenerateAsync("Functions", "owned_outputs.h", contractPath: path);
            if (message is not null)
            {
                Assert.False(result.Success);
                Assert.Null(result.Output);
                Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.ToolFailure &&
                    diagnostic.Message.Contains(message));
                return;
            }

            AssertSuccessful(result);
            var metadata = result.Model!.Metadata;
            var prefix = "ownership.output." + acquire + ".";
            Assert.Equal("3", metadata["selection.contract.version"]);
            Assert.Equal(parameter.ToString(System.Globalization.CultureInfo.InvariantCulture), metadata[prefix + "parameter"]);
            Assert.Equal("-1", metadata[prefix + "successCode"]);
            Assert.Equal(release, metadata[prefix + "release"]);
            Assert.Equal("2", metadata[prefix + "releaseSuccessCode"]);
            Assert.Equal(consumes, metadata[prefix + "releaseConsumes"]);

            var helper = result.Output!.Files.Single(file => file.RelativePath == "ownership-slots.cvl").Content;
            var name = acquire == "open_item" ? "ReleaseOpenItemSlot" : "ReleaseOpenAliasSlot";
            Assert.Contains($"public unsafe int {name}(nint* slot)", helper);
            Assert.Contains("if (*slot == 0)", helper);
            Assert.Contains("return 2;", helper);
            Assert.Contains("Fixture.Native.CloseItem((void*)*slot)", helper);
            Assert.Contains("*slot = 0;", helper);
            Assert.Equal(consumes == "onSuccess", helper.Contains("if (status == 2)"));

            var ordinary = await GenerateAsync("Functions", "owned_outputs.h", symbols: acquire + ";" + release);
            AssertSuccessful(ordinary);
            Assert.DoesNotContain(ordinary.Output!.Files, file => file.RelativePath == "ownership-slots.cvl");
            foreach (var kind in new[] { "Native", "Types", "Api", "Constants" })
            {
                Assert.Equal(GetOutput(ordinary, kind), GetOutput(result, kind));
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("open_child", "open_parent", 0, null)]
    [InlineData("open_child", "create_parent", 0, null)]
    [InlineData("create_child", "open_parent", 0, null)]
    [InlineData("create_child", "create_parent", 0, null)]
    [InlineData("open_child", "open_parent", 1, "cannot be its owned output slot")]
    [InlineData("open_child", "open_parent", 2, "out of range")]
    [InlineData("create_child", "create_other", 0, "must match the typed native parent pointer")]
    [InlineData("create_child", "create_child", 0, "cycle")]
    [InlineData("create_child", "not_owned", 0, "both be owned acquisitions")]
    public async Task ValidatesResourceParentsAgainstNativeTypes(string child, string parent, int parameter, string? message)
    {
        var directory = Directory.CreateTempSubdirectory("bindgen-resource-parent-").FullName;
        try
        {
            var path = Path.Combine(directory, "fixture.json");
            var symbols = new[] { "open_parent", "close_parent", "open_child", "close_child", "create_parent",
                "destroy_parent", "create_child", "destroy_child", "create_other", "destroy_other" };
            var json = System.Text.Json.JsonSerializer.Serialize(new
            {
                version = 4,
                symbols,
                ownedReturns = new Dictionary<string, string>
                {
                    ["create_parent"] = "destroy_parent",
                    ["create_child"] = "destroy_child",
                    ["create_other"] = "destroy_other"
                },
                ownedOutputs = new Dictionary<string, object>
                {
                    ["open_parent"] = new { parameter = 0, successCode = 0, release = "close_parent", releaseSuccessCode = 0, releaseConsumes = "onSuccess" },
                    ["open_child"] = new { parameter = 1, successCode = 0, release = "close_child", releaseSuccessCode = 0, releaseConsumes = "always" }
                },
                resourceParents = new Dictionary<string, object>
                {
                    [child] = new { acquire = parent, parameter }
                }
            });
            await File.WriteAllTextAsync(path, json);

            var result = await GenerateAsync("Functions", "resource_parents.h", contractPath: path);
            if (message is not null)
            {
                Assert.False(result.Success);
                Assert.Null(result.Output);
                Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.ToolFailure &&
                    diagnostic.Message.Contains(message));
                return;
            }

            AssertSuccessful(result);
            var metadata = result.Model!.Metadata;
            var prefix = "ownership.parent." + child + ".";
            Assert.Equal("4", metadata["selection.contract.version"]);
            Assert.Equal(parent, metadata[prefix + "acquire"]);
            Assert.Equal(parameter.ToString(System.Globalization.CultureInfo.InvariantCulture), metadata[prefix + "parameter"]);

            var ordinary = await GenerateAsync("Functions", "resource_parents.h", symbols: string.Join(";", symbols));
            AssertSuccessful(ordinary);
            foreach (var kind in new[] { "Native", "Types", "Api", "Constants" })
            {
                Assert.Equal(GetOutput(ordinary, kind), GetOutput(result, kind));
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task RejectsTransitiveResourceParentCycle()
    {
        var directory = Directory.CreateTempSubdirectory("bindgen-resource-cycle-").FullName;
        try
        {
            var path = Path.Combine(directory, "fixture.json");
            await File.WriteAllTextAsync(path, """
                {
                    "version": 4,
                    "symbols": ["create_parent", "destroy_parent", "create_child", "destroy_child"],
                    "ownedReturns": {
                        "create_parent": "destroy_parent",
                        "create_child": "destroy_child"
                    },
                    "resourceParents": {
                        "create_parent": { "acquire": "create_child", "parameter": 0 },
                        "create_child": { "acquire": "create_parent", "parameter": 0 }
                    }
                }
                """);
            var result = await GenerateAsync("Functions", "resource_parents.h", contractPath: path);
            Assert.False(result.Success);
            Assert.Null(result.Output);
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.ToolFailure &&
                diagnostic.Message.Contains("Resource parent cycle"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("read_text", "create_owner", 0, "destroy_owner", "advance", 1, null)]
    [InlineData("read_text", "open_owner", 0, "close_owner", "advance", 1, null)]
    [InlineData("read_const_owner", "create_owner", 0, "destroy_owner", "read_const_owner", 0, null)]
    [InlineData("read_int_view", "create_owner", 0, "destroy_owner", "advance", 1, null)]
    [InlineData("read_mutable", "create_owner", 0, "destroy_owner", "advance", 1, "typed read-only single-level pointer")]
    [InlineData("read_scalar", "create_owner", 0, "destroy_owner", "advance", 1, "typed read-only single-level pointer")]
    [InlineData("read_nested", "create_owner", 0, "destroy_owner", "advance", 1, "typed read-only single-level pointer")]
    [InlineData("read_other", "create_owner", 0, "destroy_owner", "advance", 1, "typed native owner pointer")]
    [InlineData("read_text", "create_owner", 1, "destroy_owner", "advance", 1, "typed native owner pointer")]
    [InlineData("read_text", "create_owner", 2, "destroy_owner", "advance", 1, "out of range")]
    [InlineData("read_text", "create_owner", 0, "destroy_owner", "advance", 0, "typed native owner pointer")]
    [InlineData("read_text", "create_owner", 0, "destroy_owner", "change_other", 0, "typed native owner pointer")]
    [InlineData("read_text", "create_owner", 0, "destroy_owner", "advance", 2, "out of range")]
    [InlineData("read_text", "create_owner", 0, "destroy_owner", "missing", 0, "must be selected")]
    [InlineData("read_text", "create_owner", 0, "close_owner", "advance", 1, "must invalidate on owner release")]
    [InlineData("read_text", "not_owned", 0, "destroy_owner", "advance", 1, "requires an owned acquisition")]
    [InlineData("create_owner", "create_owner", 0, "destroy_owner", "advance", 1, "both ownership and a borrowed return")]
    [InlineData("read_text", "create_owner", 0, "destroy_owner", "advance_variadic", 0, "nonvariadic C prototype")]
    public async Task ValidatesBorrowedReturnsAgainstNativeTypes(string borrow, string owner, int parameter, string release, string invalidator, int index, string? message)
    {
        var directory = Directory.CreateTempSubdirectory("bindgen-borrow-").FullName;
        try
        {
            var path = Path.Combine(directory, "fixture.json");
            var symbols = new[] { "create_owner", "destroy_owner", "open_owner", "close_owner", "read_text",
                "read_const_owner", "read_int_view", "read_mutable", "read_scalar", "read_nested", "read_other", "advance", "change_other", "advance_variadic", "try_copy_borrowed_bytes" };
            var json = System.Text.Json.JsonSerializer.Serialize(new
            {
                version = 5,
                symbols,
                ownedReturns = new Dictionary<string, string> { ["create_owner"] = "destroy_owner" },
                ownedOutputs = new Dictionary<string, object>
                {
                    ["open_owner"] = new { parameter = 0, successCode = 0, release = "close_owner", releaseSuccessCode = 0, releaseConsumes = "onSuccess" }
                },
                borrowedReturns = new Dictionary<string, object>
                {
                    [borrow] = new { owner, parameter, invalidatedBy = new Dictionary<string, int> { [release] = 0, [invalidator] = index } }
                }
            });
            await File.WriteAllTextAsync(path, json);

            var result = await GenerateAsync("Functions", "borrowed_returns.h", contractPath: path);
            if (message is not null)
            {
                Assert.False(result.Success);
                Assert.Null(result.Output);
                Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.ToolFailure &&
                    diagnostic.Message.Contains(message));
                return;
            }

            AssertSuccessful(result);
            var metadata = result.Model!.Metadata;
            var prefix = "ownership.borrow." + borrow + ".";
            Assert.Equal("5", metadata["selection.contract.version"]);
            Assert.Equal(owner, metadata[prefix + "owner"]);
            Assert.Equal("0", metadata[prefix + "parameter"]);
            Assert.Equal("0", metadata[prefix + "invalidatedBy." + release]);
            Assert.Equal(index.ToString(System.Globalization.CultureInfo.InvariantCulture), metadata[prefix + "invalidatedBy." + invalidator]);

            if (borrow == "read_int_view")
            {
                Assert.DoesNotContain(result.Output!.Files, file => file.RelativePath == "borrowed-bytes.cvl");
            }
            else
            {
                var helper = result.Output!.Files.Single(file => file.RelativePath == "borrowed-bytes.cvl").Content;
                Assert.Contains("public unsafe bool TryCopyBorrowedBytesFunction(byte* source, int byteCount, byte* destination, int capacity)", helper);
                Assert.Contains("if (byteCount < 0 || capacity < 0 || byteCount > capacity)", helper);
                Assert.Contains("if (byteCount == 0)", helper);
                Assert.Contains("if (source == null || destination == null)", helper);
                Assert.Contains("*(destination + index) = *(source + index);", helper);
                Assert.Contains("index < byteCount", helper);
            }

            var ordinary = await GenerateAsync("Functions", "borrowed_returns.h", symbols: string.Join(";", symbols));
            AssertSuccessful(ordinary);
            Assert.DoesNotContain(ordinary.Output!.Files, file => file.RelativePath == "borrowed-bytes.cvl");
            foreach (var kind in new[] { "Native", "Types", "Api", "Constants" })
            {
                Assert.Equal(GetOutput(ordinary, kind), GetOutput(result, kind));
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("read_bytes", 0, 1, true, null)]
    [InlineData("read_reversed", 1, 0, true, null)]
    [InlineData("read_alias", 0, 1, true, null)]
    [InlineData("write_bytes", 0, 1, false, "read-only single-level byte pointer")]
    [InlineData("read_words", 0, 1, false, "read-only single-level byte pointer")]
    [InlineData("read_unsigned", 0, 1, false, "native int byte count")]
    [InlineData("read_nested", 0, 1, false, "read-only single-level byte pointer")]
    [InlineData("read_variadic", 0, 1, false, "nonvariadic C prototype")]
    [InlineData("read_bytes", 0, 2, false, "out of range")]
    public async Task ValidatesInputBufferContracts(string function, int pointer, int length, bool success, string? message)
    {
        var directory = Directory.CreateTempSubdirectory("bindgen-input-buffer-").FullName;
        try
        {
            var path = Path.Combine(directory, "fixture.json");
            await File.WriteAllTextAsync(path, System.Text.Json.JsonSerializer.Serialize(new
            {
                version = 6,
                symbols = new[] { function },
                inputBuffers = new Dictionary<string, object>
                {
                    [function] = new { pointer, length, unit = "bytes", lifetime = "call", empty = "null" }
                }
            }));

            var result = await GenerateAsync("Functions", "input_buffers.h", contractPath: path);
            if (!success)
            {
                Assert.False(result.Success);
                Assert.Null(result.Output);
                Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Message.Contains(message!));
                return;
            }

            AssertSuccessful(result);
            var ordinary = await GenerateAsync("Functions", "input_buffers.h", symbols: function);
            AssertSuccessful(ordinary);
            var prefix = "buffer.input." + function + ".";
            Assert.Equal("6", result.Model!.Metadata["selection.contract.version"]);
            Assert.Equal(pointer.ToString(), result.Model.Metadata[prefix + "pointer"]);
            Assert.Equal(length.ToString(), result.Model.Metadata[prefix + "length"]);
            Assert.Equal("bytes", result.Model.Metadata[prefix + "unit"]);
            Assert.Equal("call", result.Model.Metadata[prefix + "lifetime"]);
            Assert.Equal("null", result.Model.Metadata[prefix + "empty"]);
            if (function is "read_bytes" or "read_reversed")
            {
                var helper = result.Output!.Files.Single(file => file.RelativePath == "input-buffers.cvl").Content;
                var name = function == "read_bytes" ? "ReadBytes" : "ReadReversed";
                var type = function == "read_bytes" ? "byte*" : "char*";
                var arguments = function == "read_bytes" ? "source, length" : "length, source";
                Assert.Contains($"public unsafe {name}BufferResult {name}Buffer({type} data, int length)", helper);
                Assert.Contains("if (length < 0 || (length > 0 && data == null))", helper);
                Assert.Contains($"source = ({type})null;", helper);
                Assert.Contains($"val value = Fixture.Native.{name}({arguments});", helper);
                Assert.Contains("Called: false, Value: 0", helper);
                Assert.Contains("Called: true, Value: value", helper);
            }

            Assert.DoesNotContain(ordinary.Output!.Files, file => file.RelativePath == "input-buffers.cvl");
            var disabled = await GenerateAsync("Functions", "input_buffers.h", contractPath: path, emitWrappers: false);
            AssertSuccessful(disabled);
            Assert.DoesNotContain(disabled.Output!.Files, file => file.RelativePath == "input-buffers.cvl");
            foreach (var kind in new[] { "Native", "Types", "Api", "Constants" })
            {
                Assert.Equal(GetOutput(ordinary, kind), GetOutput(result, kind));
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InputBufferAdaptersForwardAdditionalParameters(bool typedHandles)
    {
        var directory = Directory.CreateTempSubdirectory("bindgen-input-buffer-arguments-").FullName;
        try
        {
            var path = Path.Combine(directory, "fixture.json");
            var symbols = new[] { "create_context", "read_context", "read_unknown" };
            await File.WriteAllTextAsync(path, System.Text.Json.JsonSerializer.Serialize(new
            {
                version = 6,
                symbols,
                inputBuffers = new Dictionary<string, object>
                {
                    ["read_context"] = new { pointer = 3, length = 1, unit = "bytes", lifetime = "call", empty = "null" },
                    ["read_unknown"] = new { pointer = 0, length = 1, unit = "bytes", lifetime = "call", empty = "null" }
                }
            }));

            var result = await GenerateAsync("Functions", "input_buffers.h", contractPath: path, typedHandles: typedHandles);
            var ordinary = await GenerateAsync("Functions", "input_buffers.h", symbols: string.Join(";", symbols), typedHandles: typedHandles);
            AssertSuccessful(result);
            AssertSuccessful(ordinary);

            var source = result.Output!.Files.Single(file => file.RelativePath == "input-buffers.cvl").Content;
            var handleType = typedHandles ? "BufferContextHandle" : "void*";
            var handleArgument = typedHandles ? "(void*)Fixture.BufferContextHandleAddress(context)" : "context";
            Assert.Contains($"public unsafe ReadContextBufferResult ReadContextBuffer(byte* data, int length, {handleType} context, int valueValue)", source);
            Assert.Contains($"val value = Fixture.Native.ReadContext({handleArgument}, length, valueValue, source);", source);
            Assert.DoesNotContain("ReadUnknownBuffer", source);
            foreach (var kind in new[] { "Native", "Types", "Api", "Constants" })
            {
                Assert.Equal(GetOutput(ordinary, kind), GetOutput(result, kind));
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("fill_bytes", 0, 1, 2, true, null)]
    [InlineData("fill_reversed", 2, 1, 0, true, null)]
    [InlineData("fill_alias", 0, 1, 2, true, null)]
    [InlineData("fill_readonly", 0, 1, 2, false, "writable single-level byte pointer")]
    [InlineData("fill_words", 0, 1, 2, false, "writable single-level byte pointer")]
    [InlineData("fill_unsigned", 0, 1, 2, false, "native int byte capacity")]
    [InlineData("fill_const_count", 0, 1, 2, false, "writable native int pointer")]
    [InlineData("fill_wrong_count", 0, 1, 2, false, "writable native int pointer")]
    [InlineData("fill_void", 0, 1, 2, false, "native int status result")]
    [InlineData("fill_variadic", 0, 1, 2, false, "nonvariadic C prototype")]
    [InlineData("fill_bytes", 0, 1, 3, false, "out of range")]
    public async Task ValidatesOutputBufferContracts(string function, int pointer, int capacity, int written, bool success, string? message)
    {
        var directory = Directory.CreateTempSubdirectory("bindgen-output-buffer-").FullName;
        try
        {
            var path = Path.Combine(directory, "fixture.json");
            await File.WriteAllTextAsync(path, System.Text.Json.JsonSerializer.Serialize(new
            {
                version = 7,
                symbols = new[] { function },
                outputBuffers = new Dictionary<string, object>
                {
                    [function] = new { pointer, capacity, written, successCode = -1, unit = "bytes", lifetime = "call", empty = "null", writtenOn = "success" }
                }
            }));

            var result = await GenerateAsync("Functions", "output_buffers.h", contractPath: path);
            if (!success)
            {
                Assert.False(result.Success);
                Assert.Null(result.Output);
                Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Message.Contains(message!));
                return;
            }

            AssertSuccessful(result);
            var ordinary = await GenerateAsync("Functions", "output_buffers.h", symbols: function);
            AssertSuccessful(ordinary);
            var prefix = "buffer.output." + function + ".";
            Assert.Equal("7", result.Model!.Metadata["selection.contract.version"]);
            Assert.Equal(pointer.ToString(), result.Model.Metadata[prefix + "pointer"]);
            Assert.Equal(capacity.ToString(), result.Model.Metadata[prefix + "capacity"]);
            Assert.Equal(written.ToString(), result.Model.Metadata[prefix + "written"]);
            Assert.Equal("-1", result.Model.Metadata[prefix + "successCode"]);
            Assert.Equal("bytes", result.Model.Metadata[prefix + "unit"]);
            Assert.Equal("call", result.Model.Metadata[prefix + "lifetime"]);
            Assert.Equal("null", result.Model.Metadata[prefix + "empty"]);
            Assert.Equal("success", result.Model.Metadata[prefix + "writtenOn"]);
            if (function is "fill_bytes" or "fill_reversed")
            {
                var helper = result.Output!.Files.Single(file => file.RelativePath == "output-buffers.cvl").Content;
                var name = function == "fill_bytes" ? "FillBytes" : "FillReversed";
                var type = function == "fill_bytes" ? "byte*" : "char*";
                var arguments = function == "fill_bytes" ? "destination, capacity, &written" : "&written, capacity, destination";
                Assert.Contains($"public unsafe {name}BufferResult {name}Buffer({type} data, int capacity)", helper);
                Assert.Contains("if (capacity < 0 || (capacity > 0 && data == null))", helper);
                Assert.Contains("var int written = -1;", helper);
                Assert.Contains($"val status = Fixture.Native.{name}({arguments});", helper);
                Assert.Contains("if (status != -1 || written < 0 || written > capacity)", helper);
                Assert.Contains("Called: false, Status: 0, Valid: false, Written: 0", helper);
                Assert.Contains("Called: true, Status: status, Valid: false, Written: 0", helper);
                Assert.Contains("Called: true, Status: status, Valid: true, Written: written", helper);
            }

            Assert.DoesNotContain(ordinary.Output!.Files, file => file.RelativePath == "output-buffers.cvl");
            var disabled = await GenerateAsync("Functions", "output_buffers.h", contractPath: path, emitWrappers: false);
            AssertSuccessful(disabled);
            Assert.DoesNotContain(disabled.Output!.Files, file => file.RelativePath == "output-buffers.cvl");
            foreach (var kind in new[] { "Native", "Types", "Api", "Constants" })
            {
                Assert.Equal(GetOutput(ordinary, kind), GetOutput(result, kind));
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CombinesInputAndOutputBufferContractsWithAdditionalParameters(bool typedHandles)
    {
        var directory = Directory.CreateTempSubdirectory("bindgen-combined-buffer-").FullName;
        try
        {
            var path = Path.Combine(directory, "fixture.json");
            var symbols = new[] { "create_context", "transform_bytes", "fill_unknown" };
            await File.WriteAllTextAsync(path, System.Text.Json.JsonSerializer.Serialize(new
            {
                version = 7,
                symbols,
                inputBuffers = new Dictionary<string, object>
                {
                    ["transform_bytes"] = new { pointer = 2, length = 4, unit = "bytes", lifetime = "call", empty = "null" }
                },
                outputBuffers = new Dictionary<string, object>
                {
                    ["transform_bytes"] = new { pointer = 3, capacity = 1, written = 5, successCode = 0, unit = "bytes", lifetime = "call", empty = "null", writtenOn = "success" },
                    ["fill_unknown"] = new { pointer = 0, capacity = 1, written = 2, successCode = 0, unit = "bytes", lifetime = "call", empty = "null", writtenOn = "success" }
                }
            }));

            var result = await GenerateAsync("Functions", "output_buffers.h", contractPath: path, typedHandles: typedHandles);
            var ordinary = await GenerateAsync("Functions", "output_buffers.h", symbols: string.Join(";", symbols), typedHandles: typedHandles);
            AssertSuccessful(result);
            AssertSuccessful(ordinary);

            var source = result.Output!.Files.Single(file => file.RelativePath == "output-buffers.cvl").Content;
            var contextType = typedHandles ? "BufferContextHandle" : "void*";
            var contextArgument = typedHandles ? "(void*)Fixture.BufferContextHandleAddress(context)" : "context";
            Assert.Contains($"TransformBytesBuffer(byte* data, int capacity, byte* source, int length, {contextType} context, int statusValue)", source);
            Assert.Contains("length < 0 || (length > 0 && source == null)", source);
            Assert.Contains("inputData = (byte*)null;", source);
            Assert.Contains($"val status = Fixture.Native.TransformBytes({contextArgument}, capacity, inputData, destination, length, &written, statusValue);", source);
            Assert.DoesNotContain("FillUnknownBuffer", source);
            foreach (var kind in new[] { "Native", "Types", "Api", "Constants" })
            {
                Assert.Equal(GetOutput(ordinary, kind), GetOutput(result, kind));
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("invoke", 0, 1, 1, true, null)]
    [InlineData("invoke_reversed", 1, 0, 0, true, null)]
    [InlineData("invoke_alias_context", 0, 1, 1, true, null)]
    [InlineData("invoke_scalar", 0, 1, 1, false, "named nonvariadic C callback")]
    [InlineData("invoke_const_context", 0, 1, 1, false, "mutable void pointer userdata")]
    [InlineData("invoke_typed_context", 0, 1, 1, false, "mutable void pointer userdata")]
    [InlineData("invoke_const_callback", 0, 1, 1, false, "mutable void pointer userdata")]
    [InlineData("invoke", 0, 1, 0, false, "mutable void pointer userdata")]
    [InlineData("invoke", 0, 1, 2, false, "callbackUserdata index is out of range")]
    [InlineData("invoke", 0, 2, 1, false, "parameter index is out of range")]
    [InlineData("invoke_variadic", 0, 1, 1, false, "available nonvariadic C prototype")]
    public async Task ValidatesCallCallbackContracts(string function, int callback, int userdata, int callbackUserdata, bool success, string? message)
    {
        var directory = Directory.CreateTempSubdirectory("bindgen-call-callback-").FullName;
        try
        {
            var path = Path.Combine(directory, "fixture.json");
            await File.WriteAllTextAsync(path, System.Text.Json.JsonSerializer.Serialize(new
            {
                version = 8,
                symbols = new[] { function },
                callbacks = new Dictionary<string, object>
                {
                    [function] = new { callback, userdata, callbackUserdata, lifetime = "call", thread = "caller", callbackNull = "forbidden" }
                }
            }));

            var result = await GenerateAsync("Functions", "call_callbacks.h", contractPath: path);
            if (!success)
            {
                Assert.False(result.Success);
                Assert.Null(result.Output);
                Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Message.Contains(message!));
                return;
            }

            AssertSuccessful(result);
            var ordinary = await GenerateAsync("Functions", "call_callbacks.h", symbols: function);
            AssertSuccessful(ordinary);
            var prefix = "callback.call." + function + ".";
            Assert.Equal("8", result.Model!.Metadata["selection.contract.version"]);
            Assert.Equal(callback.ToString(), result.Model.Metadata[prefix + "callback"]);
            Assert.Equal(userdata.ToString(), result.Model.Metadata[prefix + "userdata"]);
            Assert.Equal(callbackUserdata.ToString(), result.Model.Metadata[prefix + "callbackUserdata"]);
            Assert.Equal("call", result.Model.Metadata[prefix + "lifetime"]);
            Assert.Equal("caller", result.Model.Metadata[prefix + "thread"]);
            Assert.Equal("forbidden", result.Model.Metadata[prefix + "callbackNull"]);
            foreach (var kind in new[] { "Native", "Types", "Api", "Constants" })
            {
                Assert.Equal(GetOutput(ordinary, kind), GetOutput(result, kind));
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("subscribe", "unsubscribe", 0, 1, 1, true, null)]
    [InlineData("subscribe_reversed", "unsubscribe_alias", 1, 0, 0, true, null)]
    [InlineData("subscribe", "unsubscribe_other", 0, 1, 1, false, "exactly the registration token type")]
    [InlineData("subscribe", "unsubscribe_void", 0, 1, 1, false, "native int status")]
    [InlineData("subscribe", "unsubscribe_const", 0, 1, 1, false, "exactly the registration token type")]
    [InlineData("subscribe", "unsubscribe_extra", 0, 1, 1, false, "exactly the registration token type")]
    [InlineData("subscribe", "unsubscribe_variadic", 0, 1, 1, false, "nonvariadic C prototype")]
    [InlineData("subscribe_raw", "unsubscribe", 0, 1, 1, false, "typed registration token pointer")]
    [InlineData("subscribe_extra", "unsubscribe", 0, 1, 1, false, "exactly callback and userdata parameters")]
    [InlineData("subscribe", "unsubscribe", 0, 1, 0, false, "mutable void pointer userdata")]
    public async Task ValidatesPersistentCallbackContracts(string function, string unregister, int callback, int userdata, int callbackUserdata, bool success, string? message)
    {
        var directory = Directory.CreateTempSubdirectory("bindgen-persistent-callback-").FullName;
        try
        {
            var path = Path.Combine(directory, "fixture.json");
            var symbols = new[] { function, unregister, "unregister_subscribe_slot" };
            await File.WriteAllTextAsync(path, System.Text.Json.JsonSerializer.Serialize(new
            {
                version = 9,
                symbols,
                persistentCallbacks = new Dictionary<string, object>
                {
                    [function] = new
                    {
                        callback, userdata, callbackUserdata, unregister, unregisterSuccessCode = -7,
                        lifetime = "registration", thread = "registration", callbackNull = "forbidden",
                        registerFailure = "notRetained", unregisterFailure = "retained", quiescence = "onSuccess"
                    }
                }
            }));

            var result = await GenerateAsync("Functions", "persistent_callbacks.h", contractPath: path);
            if (!success)
            {
                Assert.False(result.Success);
                Assert.Null(result.Output);
                Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Message.Contains(message!));
                return;
            }

            AssertSuccessful(result);
            var ordinary = await GenerateAsync("Functions", "persistent_callbacks.h", symbols: string.Join(";", symbols));
            AssertSuccessful(ordinary);
            var prefix = "callback.persistent." + function + ".";
            Assert.Equal("9", result.Model!.Metadata["selection.contract.version"]);
            Assert.Equal(callback.ToString(), result.Model.Metadata[prefix + "callback"]);
            Assert.Equal(userdata.ToString(), result.Model.Metadata[prefix + "userdata"]);
            Assert.Equal(callbackUserdata.ToString(), result.Model.Metadata[prefix + "callbackUserdata"]);
            Assert.Equal(unregister, result.Model.Metadata[prefix + "unregister"]);
            Assert.Equal("-7", result.Model.Metadata[prefix + "unregisterSuccessCode"]);
            Assert.Equal("registration", result.Model.Metadata[prefix + "lifetime"]);
            Assert.Equal("registration", result.Model.Metadata[prefix + "thread"]);
            Assert.Equal("forbidden", result.Model.Metadata[prefix + "callbackNull"]);
            Assert.Equal("notRetained", result.Model.Metadata[prefix + "registerFailure"]);
            Assert.Equal("retained", result.Model.Metadata[prefix + "unregisterFailure"]);
            Assert.Equal("onSuccess", result.Model.Metadata[prefix + "quiescence"]);
            var helper = result.Output!.Files.Single(file => file.RelativePath == "persistent-callback-slots.cvl").Content;
            var helperName = function == "subscribe" ? "UnregisterSubscribeSlotFunction" : "UnregisterSubscribeReversedSlot";
            var nativeName = unregister == "unsubscribe" ? "Unsubscribe" : "UnsubscribeAlias";
            Assert.Contains($"public unsafe int {helperName}(nint* slot)", helper);
            Assert.Contains("if (*slot == 0)\n    {\n        return -7;", helper.Replace("\r\n", "\n"));
            Assert.Contains($"val status = Fixture.Native.{nativeName}((void*)*slot);", helper);
            Assert.Contains("if (status == -7)\n    {\n        *slot = 0;", helper.Replace("\r\n", "\n"));
            Assert.Contains("return status;", helper);
            Assert.DoesNotContain(ordinary.Output!.Files, file => file.RelativePath == "persistent-callback-slots.cvl");

            var typed = await GenerateAsync("Functions", "persistent_callbacks.h", contractPath: path, typedHandles: true, handleMethods: true);
            AssertSuccessful(typed);
            var typedSource = typed.Output!.Files.Single(file => file.RelativePath == "typed-handles.cvl").Content;
            var registration = function == "subscribe" ? "Subscribe" : "SubscribeReversed";
            var parameters = function == "subscribe" ? "EventCallback callback, void* context" : "void* context, ReverseCallback callback";
            Assert.Contains("public struct SubscriptionHandle", typedSource);
            Assert.Contains($"public unsafe SubscriptionHandle {registration}Typed({parameters})", typedSource);
            Assert.Contains($"public unsafe int Unregister{registration}Handle(refvar SubscriptionHandle handle)", typedSource);
            Assert.Contains($"val status = Fixture.{helperName}(&address);", typedSource);
            Assert.Contains("handle.Address = address;", typedSource);
            var methods = typed.Output!.Files.Single(file => file.RelativePath == "handle-methods.cvl").Content;
            Assert.Contains("public unsafe int Unregister(refvar this)", methods);
            Assert.Contains($"return Fixture.Unregister{registration}Handle(this);", methods);
            Assert.DoesNotContain($"int {nativeName}(ref this)", methods);
            foreach (var kind in new[] { "Native", "Types", "Api", "Constants" })
            {
                Assert.Equal(GetOutput(result, kind), GetOutput(typed, kind));
            }

            var disabled = await GenerateAsync("Functions", "persistent_callbacks.h", contractPath: path, emitWrappers: false);
            AssertSuccessful(disabled);
            Assert.DoesNotContain(disabled.Output!.Files, file => file.RelativePath == "persistent-callback-slots.cvl");
            foreach (var kind in new[] { "Native", "Types", "Api", "Constants" })
            {
                Assert.Equal(GetOutput(ordinary, kind), GetOutput(result, kind));
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task TypedHandlesPreserveDistinctNativeTypesWithoutChangingAbi()
    {
        var result = await GenerateAsync("Functions", "typed_handles.h", typedHandles: true);
        var ordinary = await GenerateAsync("Functions", "typed_handles.h");
        AssertSuccessful(result);
        AssertSuccessful(ordinary);

        var helper = result.Output!.Files.Single(file => file.RelativePath == "typed-handles.cvl").Content;
        Assert.Contains("public struct DatabaseHandle", helper);
        Assert.Contains("public struct StatementHandleType", helper);
        Assert.Contains("private nint Address;", helper);
        Assert.Contains("public unsafe DatabaseHandle CreateDatabaseTyped()", helper);
        Assert.Contains("public unsafe int ReadStatementTyped(StatementHandleType value, int index)", helper);
        Assert.Contains("public unsafe int CompareTyped(DatabaseHandle database, StatementHandleType statement)", helper);
        Assert.Contains("Fixture.Compare((void*)database.Address, (void*)statement.Address)", helper);
        Assert.Contains("public unsafe void CloseDatabaseTyped(DatabaseHandle value)", helper);
        Assert.DoesNotContain("PrepareTyped", helper);
        Assert.DoesNotContain("RawTyped", helper);
        Assert.DoesNotContain("VariadicTyped", helper);
        Assert.DoesNotContain("~DatabaseHandle", helper);
        Assert.DoesNotContain("ReleaseCreateDatabaseHandle(", helper);

        Assert.DoesNotContain(ordinary.Output!.Files, file => file.RelativePath == "typed-handles.cvl");
        foreach (var kind in new[] { "Native", "Types", "Api", "Constants" })
        {
            Assert.Equal(GetOutput(ordinary, kind), GetOutput(result, kind));
        }
    }

    [Theory]
    [InlineData("DatabaseHandle", "DatabaseHandleType", "CreateDatabaseTyped")]
    [InlineData("Vendor.DatabaseHandle", "DatabaseHandleType", "CreateDatabaseTyped")]
    [InlineData("CreateDatabaseTyped", "DatabaseHandle", "CreateDatabaseTypedFunction")]
    public async Task TypedHandlesReserveNamespaceNames(string namespaceName, string handleName, string adapterName)
    {
        var result = await GenerateAsync("Functions", "typed_handles.h", typedHandles: true, handleMethods: true, namespaceName: namespaceName);
        var ordinary = await GenerateAsync("Functions", "typed_handles.h", namespaceName: namespaceName);
        AssertSuccessful(result);
        AssertSuccessful(ordinary);

        var helper = result.Output!.Files.Single(file => file.RelativePath == "typed-handles.cvl").Content;
        Assert.Contains($"namespace {namespaceName};", helper);
        Assert.Contains($"public struct {handleName}", helper);
        Assert.Contains($"public unsafe {handleName} {adapterName}()", helper);
        Assert.Contains($"return {handleName} {{ Address: (nint){namespaceName}.CreateDatabase() }};", helper);
        Assert.Contains($"public unsafe void CloseDatabaseTyped({handleName} value)", helper);
        Assert.Contains($"{namespaceName}.CloseDatabase((void*)value.Address);", helper);

        var methods = result.Output!.Files.Single(file => file.RelativePath == "handle-methods.cvl").Content;
        Assert.Contains($"public extension {handleName}", methods);
        Assert.Contains($"{namespaceName}.CloseDatabaseTyped(this);", methods);

        foreach (var file in ordinary.Output!.Files)
        {
            Assert.Equal(file.Content, result.Output!.Files.Single(candidate => candidate.RelativePath == file.RelativePath).Content);
        }
    }

    [Fact]
    public async Task TypedOwnedOutputsPreserveStatusAndAddressWithoutChangingAbi()
    {
        var directory = Directory.CreateTempSubdirectory("bindgen-typed-output-").FullName;
        try
        {
            var path = Path.Combine(directory, "fixture.json");
            await File.WriteAllTextAsync(path, """
                {
                    "version": 3,
                    "symbols": ["open_database", "close_database_status", "prepare_query", "finalize_statement", "prepare", "release_open_database_slot", "read_statement"],
                    "ownedOutputs": {
                        "open_database": { "parameter": 1, "successCode": 0, "release": "close_database_status", "releaseSuccessCode": 0, "releaseConsumes": "onSuccess" },
                        "prepare_query": { "parameter": 3, "successCode": 0, "release": "finalize_statement", "releaseSuccessCode": 0, "releaseConsumes": "always" }
                    }
                }
                """);

            var result = await GenerateAsync("Functions", "typed_handles.h", contractPath: path, typedHandles: true, cStringInputs: "open_database:0", handleMethods: true);
            var ordinary = await GenerateAsync("Functions", "typed_handles.h", contractPath: path);
            AssertSuccessful(result);
            AssertSuccessful(ordinary);

            var helper = result.Output!.Files.Single(file => file.RelativePath == "typed-handles.cvl").Content;
            Assert.Contains("public struct OpenDatabaseTypedResult", helper);
            Assert.Contains("public DatabaseHandle Handle;", helper);
            Assert.Contains("public int Status;", helper);
            Assert.Contains("public unsafe OpenDatabaseTypedResult OpenDatabaseTyped(char* filename)", helper);
            Assert.Contains("public unsafe OpenDatabaseTypedResult OpenDatabaseTypedString(string filename)", helper);
            Assert.Contains("return Fixture.OpenDatabaseTyped((char*)filename);", helper);
            Assert.DoesNotContain("PrepareQueryTypedString", helper);
            Assert.Contains("var nint address = 0;", helper);
            Assert.Contains("val status = Fixture.OpenDatabase(filename, &address);", helper);
            Assert.Contains("return OpenDatabaseTypedResult { Status: status, Handle: handle };", helper);
            Assert.Contains("public unsafe PrepareQueryTypedResult PrepareQueryTyped(DatabaseHandle value, char* query, int status, nint* tail)", helper);
            Assert.Contains("val statusValue = Fixture.PrepareQuery((void*)value.Address, query, status, &address, tail);", helper);
            Assert.Contains("return PrepareQueryTypedResult { Status: statusValue, Handle: handle };", helper);
            Assert.DoesNotContain("PrepareTyped(", helper);
            var methods = result.Output!.Files.Single(file => file.RelativePath == "handle-methods.cvl").Content;
            Assert.Contains("public unsafe int ReadStatement(ref this, int index)", methods);
            Assert.Contains("public extension DatabaseHandle", methods);
            Assert.Contains("public unsafe int Release(refvar this)", methods);
            Assert.Contains("return Fixture.ReleaseOpenDatabaseHandle(this);", methods);
            Assert.Contains("return Fixture.ReleasePrepareQueryHandle(this);", methods);
            Assert.DoesNotContain("CloseDatabaseStatus(", methods);
            Assert.DoesNotContain("FinalizeStatement(", methods);
            Assert.DoesNotContain("OpenDatabase(", methods);
            Assert.DoesNotContain("PrepareQuery(", methods);
            Assert.Contains("public unsafe int ReleaseOpenDatabaseHandle(refvar DatabaseHandle handle)", helper);
            Assert.Contains("public unsafe int ReleasePrepareQueryHandle(refvar StatementHandle handle)", helper);
            Assert.Contains("val status = Fixture.ReleaseOpenDatabaseSlotFunction(&address);", helper);
            Assert.Contains("val status = Fixture.ReleasePrepareQuerySlot(&address);", helper);
            Assert.Contains("handle.Address = address;", helper);
            Assert.DoesNotContain("ReleaseCreateDatabaseHandle(", helper);
            Assert.DoesNotContain(ordinary.Output!.Files, file => file.RelativePath == "typed-handles.cvl");
            foreach (var kind in new[] { "Native", "Types", "Api", "Constants" })
            {
                Assert.Equal(GetOutput(ordinary, kind), GetOutput(result, kind));
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task SemanticApiStageCanBeDisabledWithoutChangingNativeImports()
    {
        var directory = Directory.CreateTempSubdirectory("bindgen-semantic-stage-").FullName;
        try
        {
            var path = Path.Combine(directory, "fixture.json");
            await File.WriteAllTextAsync(path, """
                {
                    "version": 5,
                    "symbols": ["create_owner", "destroy_owner", "read_text", "advance"],
                    "ownedReturns": { "create_owner": "destroy_owner" },
                    "borrowedReturns": {
                        "read_text": {
                            "owner": "create_owner",
                            "parameter": 0,
                            "invalidatedBy": { "destroy_owner": 0, "advance": 1 }
                        }
                    }
                }
                """);

            var enabled = await GenerateAsync("Functions", "borrowed_returns.h", contractPath: path, typedHandles: true);
            var disabled = await GenerateAsync("Functions", "borrowed_returns.h", contractPath: path, emitWrappers: false);
            AssertSuccessful(enabled);
            AssertSuccessful(disabled);

            var typed = enabled.Output!.Files.Single(file => file.RelativePath == "typed-handles.cvl").Content;
            Assert.Contains("public unsafe void ReleaseCreateOwnerHandle(refvar OwnerHandle handle)", typed);
            Assert.Contains("Fixture.ReleaseCreateOwnerSlot(&address);", typed);
            Assert.Contains("handle.Address = address;", typed);

            var optionalFiles = new[] { "ownership-slots.cvl", "borrowed-bytes.cvl", "typed-handles.cvl", "typed-borrowed-bytes.cvl" };
            foreach (var file in optionalFiles)
            {
                Assert.Contains(enabled.Output!.Files, output => output.RelativePath == file);
                Assert.DoesNotContain(disabled.Output!.Files, output => output.RelativePath == file);
            }

            Assert.DoesNotContain(disabled.Output!.Files, output => output.RelativePath == "FixtureApi.cvl");
            // Raw imports retain internal visibility in both modes.
            // Disabling wrappers does not change the native ABI.
            var enabledNative = GetOutput(enabled, "Native");
            var disabledNative = GetOutput(disabled, "Native");
            Assert.Equal(enabledNative, disabledNative);
            foreach (var signature in new[] { "void* CreateOwner()", "void DestroyOwner(void* value)", "byte* ReadText(void* value, int index)", "void Advance(int flags, void* value)" })
            {
                Assert.Contains(signature, enabledNative);
                Assert.Contains(signature, disabledNative);
            }
            foreach (var kind in new[] { "Types", "Constants" })
            {
                Assert.Equal(GetOutput(enabled, kind), GetOutput(disabled, kind));
            }

            Assert.Equal("create_owner", disabled.Model!.Metadata["ownership.borrow.read_text.owner"]);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task TypedBorrowedCopiesUseAllocatedNamesAndDoNotExposeNativePointers()
    {
        var directory = Directory.CreateTempSubdirectory("bindgen-typed-borrowed-").FullName;
        try
        {
            var path = Path.Combine(directory, "fixture.json");
            await File.WriteAllTextAsync(path, """
                {
                    "version": 5,
                    "symbols": ["create_owner", "destroy_owner", "read_text", "read_int_view", "advance", "try_copy_borrowed_bytes", "owner_handle_address", "try_copy_read_text_bytes"],
                    "ownedReturns": { "create_owner": "destroy_owner" },
                    "borrowedReturns": {
                        "read_text": {
                            "owner": "create_owner",
                            "parameter": 0,
                            "invalidatedBy": { "destroy_owner": 0, "advance": 1 }
                        },
                        "read_int_view": {
                            "owner": "create_owner",
                            "parameter": 0,
                            "invalidatedBy": { "destroy_owner": 0 }
                        }
                    }
                }
                """);

            var result = await GenerateAsync("Functions", "borrowed_returns.h", contractPath: path, typedHandles: true);
            var ordinary = await GenerateAsync("Functions", "borrowed_returns.h", contractPath: path);
            AssertSuccessful(result);
            AssertSuccessful(ordinary);

            var source = result.Output!.Files.Single(file => file.RelativePath == "typed-borrowed-bytes.cvl").Content;
            Assert.Contains("public unsafe bool TryCopyReadTextBytesFunction(OwnerHandle value, int index, int byteCount, byte* destination, int capacity)", source);
            Assert.Contains("val address = Fixture.OwnerHandleAddressFunction(value);", source);
            Assert.Contains("if (address == 0)", source);
            Assert.Contains("if (byteCount < 0 || capacity < 0 || byteCount > capacity || (byteCount != 0 && destination == null))", source);
            Assert.Contains("val source = Fixture.ReadText((void*)address, index);", source);
            Assert.Contains("if (source == null)", source);
            Assert.Contains("return Fixture.TryCopyBorrowedBytesFunction(source, byteCount, destination, capacity);", source);
            Assert.DoesNotContain("TryCopyReadIntViewBytes", source);
            Assert.DoesNotContain("value.Address", source);
            Assert.DoesNotContain(ordinary.Output!.Files, file => file.RelativePath == "typed-borrowed-bytes.cvl");
            foreach (var kind in new[] { "Native", "Types", "Api", "Constants" })
            {
                Assert.Equal(GetOutput(ordinary, kind), GetOutput(result, kind));
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ExplicitCStringInputsGenerateAdaptersWithoutContract()
    {
        var result = await GenerateAsync("Functions", "typed_handles.h", typedHandles: true, cStringInputs: "text_length:0;text_compare:0;text_compare:1");
        var ordinary = await GenerateAsync("Functions", "typed_handles.h", typedHandles: true);
        AssertSuccessful(result);
        AssertSuccessful(ordinary);

        var helper = result.Output!.Files.Single(file => file.RelativePath == "typed-handles.cvl").Content;
        Assert.Contains("public unsafe int TextLengthTypedString(string value)", helper);
        Assert.Contains("return Fixture.TextLengthTyped((char*)value);", helper);
        Assert.Contains("public unsafe int TextCompareTypedString(string left, string right)", helper);
        Assert.Contains("return Fixture.TextCompareTyped((char*)left, (char*)right);", helper);
        Assert.DoesNotContain("WriteTextTypedString", helper);
        Assert.DoesNotContain("ReadBytesTypedString", helper);
        Assert.DoesNotContain("TextLengthTypedString", ordinary.Output!.Files.Single(file => file.RelativePath == "typed-handles.cvl").Content);
        foreach (var kind in new[] { "Native", "Types", "Api", "Constants" })
        {
            Assert.Equal(GetOutput(ordinary, kind), GetOutput(result, kind));
        }
    }

    [Theory]
    [InlineData("missing:0", "expected an available native function")]
    [InlineData("text_length:-1", "expected an available native function")]
    [InlineData("text_length:1", "expected an available native function")]
    [InlineData("text_length:0;text_length:0", "Duplicate C string input")]
    [InlineData("write_text:0", "requires a direct const char*")]
    [InlineData("read_bytes:0", "requires a direct const char*")]
    [InlineData("text_with_buffer:0", "without additional raw pointer arguments")]
    [InlineData("variadic_text:0", "without additional raw pointer arguments")]
    public async Task RejectsUnsupportedCStringInputs(string input, string message)
    {
        var result = await GenerateAsync("Functions", "typed_handles.h", typedHandles: true, cStringInputs: input);
        Assert.False(result.Success);
        Assert.Null(result.Output);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.ToolFailure && diagnostic.Message.Contains(message));
    }

    [Fact]
    public async Task CStringAdaptersWithoutHandlesAreDeterministic()
    {
        const string symbols = "text_length;text_compare";
        var first = await GenerateAsync("Functions", "typed_handles.h", symbols: symbols, typedHandles: true, cStringInputs: "text_length:0;text_compare:0;text_compare:1");
        var second = await GenerateAsync("Functions", "typed_handles.h", symbols: symbols, typedHandles: true, cStringInputs: "text_compare:1;text_length:0;text_compare:0");
        AssertSuccessful(first);
        AssertSuccessful(second);

        var source = first.Output!.Files.Single(file => file.RelativePath == "typed-handles.cvl").Content;
        Assert.Equal(source, second.Output!.Files.Single(file => file.RelativePath == "typed-handles.cvl").Content);
        Assert.Contains("public unsafe int TextLengthTypedString(string value)", source);
        Assert.Contains("public unsafe int TextCompareTypedString(string left, string right)", source);
        Assert.DoesNotContain("public struct ", source);
        Assert.DoesNotContain(first.Output.Files, file => file.RelativePath is "ownership-slots.cvl" or "borrowed-bytes.cvl");
    }

    [Fact]
    public async Task CStringInputsRequireTypedHandles()
    {
        var result = await GenerateAsync("Functions", "typed_handles.h", cStringInputs: "text_length:0");
        Assert.False(result.Success);
        Assert.Null(result.Output);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.ToolFailure &&
            diagnostic.Message.Contains("--cstring-inputs requires --typed-handles"));
    }

    [Fact]
    public async Task HandleMethodsForwardToEmittedAdaptersWithoutChangingExistingFiles()
    {
        const string symbols = "read_statement;address;reset_statement;compare;prepare;create_database";
        var result = await GenerateAsync("Functions", "typed_handles.h", symbols: symbols, typedHandles: true, handleMethods: true);
        var ordinary = await GenerateAsync("Functions", "typed_handles.h", symbols: symbols, typedHandles: true);
        AssertSuccessful(result);
        AssertSuccessful(ordinary);

        var methods = result.Output!.Files.Single(file => file.RelativePath == "handle-methods.cvl").Content;
        Assert.Contains("public extension StatementHandle", methods);
        Assert.Contains("public unsafe int ReadStatement(ref this, int index)", methods);
        Assert.Contains("return Fixture.ReadStatementTyped(this, index);", methods);
        Assert.Contains("public unsafe int AddressMethod(ref this)", methods);
        Assert.Contains("return Fixture.AddressTyped(this);", methods);
        Assert.Contains("public unsafe void ResetStatement(ref this)", methods);
        Assert.Contains("Fixture.ResetStatementTyped(this);", methods);
        Assert.DoesNotContain("public unsafe int Compare(", methods);
        Assert.DoesNotContain("Prepare(", methods);
        Assert.DoesNotContain("CreateDatabase(", methods);
        Assert.DoesNotContain(".Address;", methods);
        Assert.DoesNotContain(ordinary.Output!.Files, file => file.RelativePath == "handle-methods.cvl");
        Assert.Equal(ordinary.Output.Files, result.Output.Files.Where(file => file.RelativePath != "handle-methods.cvl"));
    }

    [Fact]
    public async Task ReleaseMethodsPreserveAcquisitionIdentityWhenHandleTypeIsShared()
    {
        var directory = Directory.CreateTempSubdirectory("bindgen-release-methods-").FullName;
        try
        {
            var path = Path.Combine(directory, "fixture.json");
            await File.WriteAllTextAsync(path, """
                {
                    "version": 3,
                    "symbols": ["create_database", "close_database", "open_database", "close_database_status"],
                    "ownedReturns": { "create_database": "close_database" },
                    "ownedOutputs": {
                        "open_database": { "parameter": 1, "successCode": 0, "release": "close_database_status", "releaseSuccessCode": 0, "releaseConsumes": "onSuccess" }
                    }
                }
                """);

            var result = await GenerateAsync("Functions", "typed_handles.h", contractPath: path, typedHandles: true, handleMethods: true);
            var ordinary = await GenerateAsync("Functions", "typed_handles.h", contractPath: path, typedHandles: true);
            AssertSuccessful(result);
            AssertSuccessful(ordinary);

            var methods = result.Output!.Files.Single(file => file.RelativePath == "handle-methods.cvl").Content;
            Assert.Contains("public extension DatabaseHandle", methods);
            Assert.Contains("public unsafe void ReleaseCreateDatabase(refvar this)", methods);
            Assert.Contains("Fixture.ReleaseCreateDatabaseHandle(this);", methods);
            Assert.Contains("public unsafe int ReleaseOpenDatabase(refvar this)", methods);
            Assert.Contains("return Fixture.ReleaseOpenDatabaseHandle(this);", methods);
            Assert.DoesNotContain(" Release(refvar this)", methods);
            Assert.DoesNotContain("CloseDatabase(", methods);
            Assert.DoesNotContain("CloseDatabaseStatus(", methods);
            Assert.Equal(ordinary.Output!.Files, result.Output.Files.Where(file => file.RelativePath != "handle-methods.cvl"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ChildAcquisitionMethodsUseExplicitParentAndPreserveTypedSignature()
    {
        var directory = Directory.CreateTempSubdirectory("bindgen-child-methods-").FullName;
        try
        {
            var path = Path.Combine(directory, "fixture.json");
            await File.WriteAllTextAsync(path, """
                {
                    "version": 4,
                    "symbols": ["create_parent", "destroy_parent", "create_child", "destroy_child", "open_child", "close_child", "address", "unlinked_child", "open_child_typed"],
                    "ownedReturns": {
                        "create_parent": "destroy_parent",
                        "create_child": "destroy_child",
                        "address": "destroy_child",
                        "unlinked_child": "destroy_child"
                    },
                    "ownedOutputs": {
                        "open_child": { "parameter": 0, "successCode": 0, "release": "close_child", "releaseSuccessCode": 0, "releaseConsumes": "always" }
                    },
                    "resourceParents": {
                        "create_child": { "acquire": "create_parent", "parameter": 1 },
                        "open_child": { "acquire": "create_parent", "parameter": 2 },
                        "address": { "acquire": "create_parent", "parameter": 0 }
                    }
                }
                """);

            var result = await GenerateAsync("Functions", "child_methods.h", contractPath: path, typedHandles: true, handleMethods: true);
            var ordinary = await GenerateAsync("Functions", "child_methods.h", contractPath: path, typedHandles: true);
            AssertSuccessful(result);
            AssertSuccessful(ordinary);

            var methods = result.Output!.Files.Single(file => file.RelativePath == "handle-methods.cvl").Content;
            Assert.Contains("public extension ParentHandle", methods);
            Assert.Contains("public unsafe ChildHandle CreateChild(ref this, int flags)", methods);
            Assert.Contains("return Fixture.CreateChildTyped(flags, this);", methods);
            Assert.Contains("public unsafe OpenChildTypedFunctionResult OpenChild(ref this, int flags, char* text)", methods);
            Assert.Contains("return Fixture.OpenChildTypedFunction(flags, this, text);", methods);
            Assert.Contains("public unsafe ChildHandle AddressMethod(ref this)", methods);
            Assert.Contains("return Fixture.AddressTyped(this);", methods);
            Assert.DoesNotContain(" UnlinkedChild(", methods);
            Assert.DoesNotContain("nint* result", methods);
            Assert.Equal(ordinary.Output!.Files, result.Output.Files.Where(file => file.RelativePath != "handle-methods.cvl"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task HandleMethodsRequireTypedHandles()
    {
        var result = await GenerateAsync("Functions", "typed_handles.h", handleMethods: true);
        Assert.False(result.Success);
        Assert.Null(result.Output);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.ToolFailure &&
            diagnostic.Message.Contains("--handle-methods requires --typed-handles"));
    }

    [Fact]
    public async Task TypedHandlesRequirePublicWrappers()
    {
        var result = await GenerateAsync("Functions", "typed_handles.h", typedHandles: true, emitWrappers: false);
        Assert.False(result.Success);
        Assert.Null(result.Output);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.ToolFailure &&
            diagnostic.Message.Contains("--typed-handles requires wrappers"));
    }

    /// <summary>
    /// Runs the real Clang frontend and emitter against an independent header.
    /// No generated files are written to the source tree.
    /// </summary>
    private static async Task<BindingResult> GenerateAsync(string category, string fileName, string target = "x86_64-unknown-linux-gnu", bool allowPartial = false, bool previewLayout = false, string? clangArgs = null, string? symbols = null, string? contractPath = null, bool typedHandles = false, bool emitWrappers = true, string? cStringInputs = null, bool handleMethods = false, string? includeHeaders = null, string namespaceName = "Fixture", bool measureLayout = false)
    {
        var input = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Clang", category, fileName);
        var request = new BindingRequest { InputPath = input, OutputDirectory = "unused", Namespace = namespaceName, Target = target, AllowPartial = allowPartial, PreviewLayout = previewLayout, MeasureLayout = measureLayout, ClangArgs = clangArgs, Symbols = symbols, ContractPath = contractPath, TypedHandles = typedHandles, EmitWrappers = emitWrappers, CStringInputs = cStringInputs, HandleMethods = handleMethods, IncludeHeaders = includeHeaders };
        var pipeline = new BindingPipeline(new BindingSourceRegistry([new ClangBindingSource()]),
            new BindingProfileRegistry([new CHeaderProfileProvider()]), new CvoloPackageEmitter());
        return await pipeline.RunAsync(request, writeOutput: false);
    }

    private static void AssertSuccessful(BindingResult result)
    {
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        Assert.NotNull(result.Model);
        Assert.NotNull(result.Output);
    }

    private static string GetOutput(BindingResult result, string kind)
    {
        return result.Output!.Files.Single(file => file.RelativePath == $"Fixture{kind}.cvl").Content;
    }
}
