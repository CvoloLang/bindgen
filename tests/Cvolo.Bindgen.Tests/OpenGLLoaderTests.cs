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

public sealed class OpenGLLoaderTests
{
    [Fact]
    public void ChecksAll657EntryPointsWithoutDeepLogicalAnd()
    {
        var input = Path.Combine(Path.GetTempPath(), "bindgen-smoke", "simple.h");
        var request = new BindingRequest { InputPath = input, OutputDirectory = "unused", Namespace = "Simple" };

        // Regression: OpenGL 4.6 loader used to emit two 657-part && chains.
        // Cvolo's recursive BuildExpression overflowed its stack on these chains.
        var glModel = new BindingModel("gl.xml", "khronos");
        for (var i = 0; i < 657; i++)
        {
            glModel.Add(new FunctionDeclaration($"glSmokeFunction{i}", new PrimitiveType(PrimitiveKind.Void), []));
        }
        var glProfile = new Cvolo.Bindgen.Khronos.OpenGL.OpenGLProfileProvider().Create();
        var loaderText = glProfile.Loader.Build(glModel,
            request with { Namespace = "OpenGL" },
            glProfile.Naming, glProfile.TypeMapper, new DiagnosticBag())!;
        Assert.DoesNotContain("using Native =", loaderText);
        Assert.Contains("OpenGL.Native.ProcAddressLoader loader = (OpenGL.Native.ProcAddressLoader)loaderAddress;", loaderText);
        Assert.True(!loaderText.Contains(" && "), "OpenGL loader contains no deep logical-and chain");
        Assert.True(loaderText.Split("if (OpenGL.Native.", StringSplitOptions.None).Length - 1 == 2 * 657,
            "OpenGL Load + IsLoaded each independently validate all 657 entry points");
        Assert.True(loaderText.Split("return true;", StringSplitOptions.None).Length - 1 == 2,
            "both loader methods succeed when all pointers are present");
        Assert.True(loaderText.Contains("OpenGL.Native.SmokeFunction656 == null"),
            "last OpenGL entry point is validated");
    }

    [Theory]
    [InlineData("GLchar", true)]
    [InlineData("GLsync", false)]
    public void MapsNestedPointersToAddressSlots(string nativeName, bool explicitNestedPointer)
    {
        var model = new BindingModel("gl.xml", "khronos");
        var profile = new Cvolo.Bindgen.Khronos.OpenGL.OpenGLProfileProvider().Create();
        BindingType element = new NamedType(nativeName);
        if (explicitNestedPointer)
        {
            element = new PointerType(element);
        }

        var diagnostics = new DiagnosticBag();
        var mapped = profile.TypeMapper.Map(new PointerType(element), model,
            Cvolo.Bindgen.Core.Mapping.TypeUsage.Parameter, diagnostics);

        Assert.Equal("nint*", mapped.Text);
        Assert.True(mapped.RequiresUnsafe);
        Assert.False(diagnostics.HasErrors);
    }
}
