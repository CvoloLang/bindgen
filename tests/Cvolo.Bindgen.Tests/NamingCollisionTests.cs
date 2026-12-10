using Cvolo.Bindgen.Clang.Profiles;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Types;
using Cvolo.Bindgen.Core.Output;
using Cvolo.Bindgen.Core.Pipeline;
using Cvolo.Bindgen.Khronos.OpenGL;
using Xunit;

namespace Cvolo.Bindgen.Tests;

public sealed class NamingCollisionTests
{
    [Fact]
    public void ResolvesPublicAndNativeNamesWithoutChangingImports()
    {
        var model = new BindingModel("api.h", "clang");
        var integer = new PrimitiveType(PrimitiveKind.Int);
        model.Add(new StructDeclaration("api_widget_type", [new Field("value", integer)]));
        model.Add(new AliasDeclaration("api_widget__type", integer));
        model.Add(new FunctionDeclaration("api_read_value", integer, []));
        model.Add(new FunctionDeclaration("api_read__value", integer, []));
        model.Add(new FunctionDeclaration("api_widget_type", integer, [new Parameter("data", new PointerType(new NamedType("api_widget_type")))]));
        model.Add(new FunctionDeclaration("api_read_alias", new NamedType("api_widget__type"), []));
        model.Add(new ConstantDeclaration("API_READ_VALUE", "1"));
        model.Add(new ConstantDeclaration("API_READ__VALUE", "2"));

        var request = new BindingRequest { InputPath = "api.h", OutputDirectory = "unused", Namespace = "Fixture" };
        var diagnostics = new DiagnosticBag();
        var output = new CvoloPackageEmitter().Emit(model, request, new CHeaderProfileProvider().Create("api_"), diagnostics);
        Assert.False(diagnostics.HasErrors);

        var types = output.Files.Single(file => file.RelativePath == "FixtureTypes.cvl").Content;
        var api = output.Files.Single(file => file.RelativePath == "FixtureApi.cvl").Content;
        var native = output.Files.Single(file => file.RelativePath == "FixtureNative.cvl").Content;
        var constants = output.Files.Single(file => file.RelativePath == "FixtureConstants.cvl").Content;

        Assert.Contains("struct WidgetType", types);
        Assert.Contains("alias WidgetTypeAlias = int;", types);
        Assert.Contains("int ReadValue()", api);
        Assert.Contains("int ReadValueFunction()", api);
        Assert.Contains("int WidgetTypeFunction(WidgetType* data)", api);
        Assert.Contains("WidgetTypeAlias ReadAlias()", api);
        Assert.Contains("Fixture.Native.ReadValueFunction()", api);
        Assert.Contains("Fixture.Native.WidgetType(data)", api);
        Assert.Contains("[ImportName(\"api_read_value\")]", native);
        Assert.Contains("[ImportName(\"api_read__value\")]", native);
        Assert.Contains("int ReadValueFunction()", native);
        Assert.Contains("int WidgetType(WidgetType* data)", native);
        Assert.Contains("WidgetTypeAlias ReadAlias()", native);
        Assert.Contains("int ReadValueConstant = 1;", constants);
        Assert.Contains("int ReadValueConstant2 = 2;", constants);
    }

    [Theory]
    [InlineData("Fixture")]
    [InlineData("Vendor.Fixture")]
    public void ReservesNamespaceNamesWithoutChangingNativeSymbols(string namespaceName)
    {
        var model = new BindingModel("api.h", "clang");
        var integer = new PrimitiveType(PrimitiveKind.Int);
        model.Add(new AliasDeclaration("FIXTURE", new PrimitiveType(PrimitiveKind.Void)));
        model.Add(new FunctionDeclaration("api_open", new PointerType(new NamedType("FIXTURE")), []));
        model.Add(new FunctionDeclaration("api_close", new PrimitiveType(PrimitiveKind.Void), [new Parameter("handle", new PointerType(new NamedType("FIXTURE")))]));
        model.Add(new FunctionDeclaration("api_native", integer, []));
        var request = new BindingRequest { InputPath = "api.h", OutputDirectory = "unused", Namespace = namespaceName };
        var diagnostics = new DiagnosticBag();
        var output = new CvoloPackageEmitter().Emit(model, request, new CHeaderProfileProvider().Create("api_"), diagnostics);
        Assert.False(diagnostics.HasErrors);

        var types = output.Files.Single(file => file.RelativePath.EndsWith("Types.cvl", StringComparison.Ordinal)).Content;
        var api = output.Files.Single(file => file.RelativePath.EndsWith("Api.cvl", StringComparison.Ordinal)).Content;
        var native = output.Files.Single(file => file.RelativePath.EndsWith("Native.cvl", StringComparison.Ordinal)).Content;

        Assert.Contains("alias FixtureAlias = void;", types);
        Assert.Contains("FixtureAlias* Open()", api);
        Assert.Contains("void Close(FixtureAlias* handle)", api);
        Assert.Contains($"return {namespaceName}.Native.Open();", api);
        Assert.Contains($"return {namespaceName}.Native.NativeFunction();", api);
        Assert.Contains("FixtureAlias* Open()", native);
        Assert.Contains("void Close(FixtureAlias* handle)", native);
        Assert.Contains("[ImportName(\"api_native\")]", native);
        Assert.Contains("int NativeFunction()", native);
    }

    [Fact]
    public void ReservesLoaderAndProcedureNames()
    {
        var model = new BindingModel("gl.xml", "khronos");
        var integer = new PrimitiveType(PrimitiveKind.Int);
        model.Add(new FunctionDeclaration("glLoad", integer, []));
        model.Add(new FunctionDeclaration("glLoadProc", integer, []));
        model.Add(new FunctionDeclaration("glProcAddressLoader", integer, []));
        var request = new BindingRequest { InputPath = "gl.xml", OutputDirectory = "unused", Namespace = "OpenGL" };
        var diagnostics = new DiagnosticBag();
        var output = new CvoloPackageEmitter().Emit(model, request, new OpenGLProfileProvider().Create(), diagnostics);
        Assert.False(diagnostics.HasErrors);

        var api = output.Files.Single(file => file.RelativePath == "OpenGLApi.cvl").Content;
        var native = output.Files.Single(file => file.RelativePath == "OpenGLNative.cvl").Content;
        var loader = output.Files.Single(file => file.RelativePath == "OpenGLLoader.cvl").Content;

        Assert.Contains("int LoadFunction()", api);
        Assert.Contains("global var LoadProcDelegate Load;", native);
        Assert.Contains("global var LoadProcProc LoadProc;", native);
        Assert.Contains("global var ProcAddressLoaderProc ProcAddressLoaderFunction;", native);
        Assert.Contains("OpenGL.Native.Load = (OpenGL.Native.LoadProcDelegate)loader((char*)\"glLoad\")", loader);
        Assert.Contains("OpenGL.Native.ProcAddressLoaderFunction()", api);
    }
}
