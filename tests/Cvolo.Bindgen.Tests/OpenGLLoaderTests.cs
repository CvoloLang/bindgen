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
    public async Task PreservesDebugCallbackRegistrationSignature()
    {
        var directory = Directory.CreateTempSubdirectory("cvolo-bindgen-debug-callback-").FullName;
        try
        {
            var input = Path.Combine(directory, "gl.xml");
            await File.WriteAllTextAsync(input, """
                <registry>
                  <commands>
                    <command>
                      <proto>void <name>glDebugMessageCallback</name></proto>
                      <param><ptype>GLDEBUGPROC</ptype> <name>callback</name></param>
                      <param>const void *<name>userParam</name></param>
                    </command>
                  </commands>
                  <feature api="gl" name="GL_VERSION_4_3" number="4.3">
                    <require><command name="glDebugMessageCallback"/></require>
                  </feature>
                </registry>
                """);

            var request = new BindingRequest { InputPath = input, OutputDirectory = directory, Namespace = "OpenGL", Api = "opengl", Version = "4.3", Profile = "core" };
            var diagnostics = new DiagnosticBag();
            var model = await new Cvolo.Bindgen.Khronos.KhronosBindingSource().ReadAsync(request, diagnostics);
            var function = Assert.Single(model.Functions);
            Assert.Equal(CallingConvention.System, function.CallingConvention);
            Assert.Equal(new NamedType("GLDEBUGPROC"), function.Parameters[0].Type);
            Assert.Equal(new PointerType(new PrimitiveType(PrimitiveKind.Void)), function.Parameters[1].Type);
            var callback = Assert.Single(model.Callbacks);
            Assert.Equal(7, callback.Parameters.Count);
            Assert.Equal(CallingConvention.System, callback.CallingConvention);

            var profile = new Cvolo.Bindgen.Khronos.OpenGL.OpenGLProfileProvider().Create();
            var output = new CvoloPackageEmitter().Emit(model, request, profile, diagnostics);
            Assert.False(diagnostics.HasErrors);
            var types = output.Files.Single(file => file.RelativePath == "OpenGLTypes.cvl").Content;
            var native = output.Files.Single(file => file.RelativePath == "OpenGLNative.cvl").Content;
            var api = output.Files.Single(file => file.RelativePath == "OpenGLApi.cvl").Content;
            Assert.Contains("delegate void DebugProc(uint source, uint type, uint id, uint severity, int length, char* message, void* userParam)", types);
            Assert.Contains("delegate void DebugMessageCallbackProc(DebugProc callback, void* userParam);", native);
            Assert.Contains("DebugMessageCallbackProc DebugMessageCallback;", native);
            Assert.Contains("DebugMessageCallback(DebugProc callback, void* userParam)", api);
            Assert.Contains("OpenGL.Native.DebugMessageCallback(callback, userParam);", api);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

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
