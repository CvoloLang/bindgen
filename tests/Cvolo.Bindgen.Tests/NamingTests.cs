using Cvolo.Bindgen.Clang;
using Cvolo.Bindgen.Clang.Profiles;
using Cvolo.Bindgen.Core.Profiles;
using Cvolo.Bindgen.Core.Sources;
using Cvolo.Bindgen.Core.Pipeline;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Metadata;
using Cvolo.Bindgen.Core.Models.Types;
using Cvolo.Bindgen.Core.Naming;
using Cvolo.Bindgen.Core.Output;
using Cvolo.Bindgen.Core.Diagnostics;
using Xunit;

namespace Cvolo.Bindgen.Tests;

public sealed class NamingTests
{
    [Fact]
    public void NamespacePrefixIsRemoved()
    {
        var glfw = new DefaultNamingPolicy("GLFW");
        Assert.True(glfw.Constant(new ConstantDeclaration("GLFW_ACCUM_ALPHA_BITS", "42")) == "AccumAlphaBits", "namespace-prefixed constant");
        Assert.True(glfw.Function(new FunctionDeclaration("glfwInit", new PrimitiveType(PrimitiveKind.Int), [])) == "Init", "namespace-prefixed method");
    }

    [Theory]
    [InlineData("simple_add", "SimpleAdd")]
    [InlineData("SIMPLE_VERSION", "SimpleVersion")]
    [InlineData("SimplePoint", "SimplePoint")]
    [InlineData("GLFWerrorfun", "GlfwErrorfun")]
    public void PascalCasePreservesExpectedNames(string input, string expected)
    {
        Assert.Equal(expected, CvoloIdentifier.PascalCase(input));
    }

    [Fact]
    public void CamelCasePreservesExpectedName()
    {
        Assert.Equal("someValue", CvoloIdentifier.CamelCase("some_value"));
    }
}
