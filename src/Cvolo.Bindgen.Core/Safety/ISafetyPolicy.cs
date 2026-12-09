using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Mapping;

namespace Cvolo.Bindgen.Core.Safety;

public interface ISafetyPolicy
{
    bool RequiresUnsafe(FunctionDeclaration function, CvoloType returnType, IReadOnlyList<CvoloType> parameterTypes);
}
