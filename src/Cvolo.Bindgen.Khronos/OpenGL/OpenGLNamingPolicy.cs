using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Naming;

namespace Cvolo.Bindgen.Khronos.OpenGL;

internal sealed class OpenGLNamingPolicy : INamingPolicy
{
    public string Function(FunctionDeclaration declaration)
        => CvoloIdentifier.Sanitize(RemovePrefix(declaration.NativeName, "gl"));

    public string NativeFunction(FunctionDeclaration declaration) => Function(declaration);
    public string ProcedureType(FunctionDeclaration declaration) => Function(declaration) + "Proc";

    public string Constant(ConstantDeclaration declaration)
        => CvoloIdentifier.PascalCase(RemovePrefix(declaration.NativeName, "GL_"));

    public string Type(BindingDeclaration declaration) => CvoloIdentifier.Sanitize(declaration.NativeName);
    public string Parameter(Parameter parameter) => CvoloIdentifier.Sanitize(parameter.Name);
    public string Field(Field field) => CvoloIdentifier.Sanitize(field.Name);

    public string Callback(CallbackDeclaration declaration) => declaration.NativeName switch
    {
        "GLDEBUGPROC" => "DebugProc",
        "GLDEBUGPROCARB" => "DebugProcARB",
        "GLDEBUGPROCKHR" => "DebugProcKHR",
        _ => CvoloIdentifier.Sanitize(declaration.NativeName)
    };

    private static string RemovePrefix(string value, string prefix)
        => value.StartsWith(prefix, StringComparison.Ordinal) ? value[prefix.Length..] : value;
}
