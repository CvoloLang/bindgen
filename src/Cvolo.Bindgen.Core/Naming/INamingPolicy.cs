using Cvolo.Bindgen.Core.Models.Declarations;

namespace Cvolo.Bindgen.Core.Naming;

public interface INamingPolicy
{
    string Function(FunctionDeclaration declaration);
    string NativeFunction(FunctionDeclaration declaration);
    string ProcedureType(FunctionDeclaration declaration);
    string Constant(ConstantDeclaration declaration);
    string Type(BindingDeclaration declaration);
    string Parameter(Parameter parameter);
    string Field(Field field);
    string Callback(CallbackDeclaration declaration);
}
