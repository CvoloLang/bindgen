using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Naming;

namespace Cvolo.Bindgen.Khronos.Vulkan;

/// <summary>
/// Preserves Vulkan's conventional Vk-prefixed type identifiers, including
/// VkResult, which would otherwise conflict with the SDK's Result type.
/// Functions keep the short vk-prefix-free API names.
/// </summary>
internal sealed class VulkanNamingPolicy : INamingPolicy
{
    private readonly DefaultNamingPolicy _commands = new("vk");

    public string Function(FunctionDeclaration declaration)
    {
        return _commands.Function(declaration);
    }

    public string NativeFunction(FunctionDeclaration declaration)
    {
        return _commands.NativeFunction(declaration);
    }

    public string ProcedureType(FunctionDeclaration declaration)
    {
        return _commands.ProcedureType(declaration);
    }

    public string Constant(ConstantDeclaration declaration)
    {
        return _commands.Constant(declaration);
    }

    public string Type(BindingDeclaration declaration)
    {
        return CvoloIdentifier.PascalCase(declaration.NativeName);
    }

    public string Parameter(Parameter parameter)
    {
        return _commands.Parameter(parameter);
    }

    public string Field(Field field)
    {
        return _commands.Field(field);
    }

    public string Callback(CallbackDeclaration declaration)
    {
        return Type(declaration);
    }
}
