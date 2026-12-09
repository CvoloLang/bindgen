using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Types;
using Cvolo.Bindgen.Core.Diagnostics;

namespace Cvolo.Bindgen.Core.Mapping;

public enum TypeUsage
{
    Return,
    Parameter,
    Field,
    Alias,
    Constant
}

public interface ITypeMapper
{
    CvoloType Map(BindingType type, BindingModel model, TypeUsage usage, DiagnosticBag diagnostics);
}
