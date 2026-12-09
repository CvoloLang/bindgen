using Cvolo.Bindgen.Clang;
using Cvolo.Bindgen.Clang.Profiles;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Output;
using Cvolo.Bindgen.Core.Pipeline;
using Xunit;

namespace Cvolo.Bindgen.Tests;

public sealed class TypeEmissionOrderTests
{
    [Fact]
    public async Task EmitsDependenciesBeforeFieldsAndDelegateSignatures()
    {
        var directory = Directory.CreateTempSubdirectory("cvolo-bindgen-order-").FullName;
        try
        {
            var input = Path.Combine(directory, "api.h");
            await File.WriteAllTextAsync(input, """
                typedef enum { FORMAT_ZERO = 0, FORMAT_ONE = 1 } format;
                typedef union { int integer; float real; } number;
                typedef struct { format mode; number value; } data;
                typedef void (*callback)(data* value, format* mode);
                struct holder { callback cb; };
                void use_holder(struct holder* value);
                """);

            var request = new BindingRequest { InputPath = input, OutputDirectory = directory, Namespace = "Fixture", Target = "x86_64-unknown-linux-gnu" };
            var diagnostics = new DiagnosticBag();
            var model = await new ClangBindingSource().ReadAsync(request, diagnostics);
            var output = new CvoloPackageEmitter().Emit(model, request, new CHeaderProfileProvider().Create(), diagnostics);
            Assert.False(diagnostics.HasErrors);

            var types = output.Files.Single(file => file.RelativePath == "FixtureTypes.cvl").Content;
            AssertBefore(types, "enum Format", "struct Data");
            AssertBefore(types, "union Number", "struct Data");
            AssertBefore(types, "struct Data", "delegate void Callback");
            AssertBefore(types, "delegate void Callback", "struct Holder");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static void AssertBefore(string text, string dependency, string dependent)
    {
        var first = text.IndexOf(dependency, StringComparison.Ordinal);
        var second = text.IndexOf(dependent, StringComparison.Ordinal);

        Assert.True(first >= 0 && second > first, $"Expected '{dependency}' before '{dependent}'.");
    }
}
