using Cvolo.Bindgen.Core.Models.Declarations;

namespace Cvolo.Bindgen.Core.Naming;

/// <summary>Idiomatic public names; the native symbol is retained using [ImportName].</summary>
public sealed class DefaultNamingPolicy(string? stripPrefix = null) : INamingPolicy
{
    public string Function(FunctionDeclaration declaration) => CvoloIdentifier.PascalCase(RemovePrefix(declaration.NativeName));
    public string NativeFunction(FunctionDeclaration declaration) => Function(declaration);
    public string ProcedureType(FunctionDeclaration declaration) => Function(declaration) + "Proc";
    public string Constant(ConstantDeclaration declaration) => CvoloIdentifier.PascalCase(RemovePrefix(declaration.NativeName));
    public string Type(BindingDeclaration declaration) => CvoloIdentifier.PascalCase(RemovePrefix(declaration.NativeName));
    public string Parameter(Parameter parameter) => CvoloIdentifier.CamelCase(parameter.Name);
    public string Field(Field field) => CvoloIdentifier.PascalCase(field.Name);
    public string Callback(CallbackDeclaration declaration) => CvoloIdentifier.PascalCase(RemovePrefix(declaration.NativeName));

    private string RemovePrefix(string value)
    {
        if (string.IsNullOrWhiteSpace(stripPrefix) ||
            !value.StartsWith(stripPrefix, StringComparison.OrdinalIgnoreCase) ||
            value.Length == stripPrefix.Length)
            return value;
        var rest = value[stripPrefix.Length..];
        // C functions: glfwInit; C constants: GLFW_INIT; C typedefs: GLFWwindow.
        // For snake_case identifiers, require the delimiter; for mixed case
        // C identifiers, the vendor acronym may be followed by lowercase.
        // Namespace-prefix inference is useful for public APIs without extra flags.
        if (rest[0] == '_')
            rest = rest.TrimStart('_');
        return rest.Length == 0 ? value : rest;
    }
}
