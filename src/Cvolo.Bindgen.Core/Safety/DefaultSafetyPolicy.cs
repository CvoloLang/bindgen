using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Mapping;

namespace Cvolo.Bindgen.Core.Safety;

public sealed class DefaultSafetyPolicy : ISafetyPolicy
{
    public bool RequiresUnsafe(FunctionDeclaration function, CvoloType returnType, IReadOnlyList<CvoloType> parameterTypes)
        => returnType.RequiresUnsafe || parameterTypes.Any(x => x.RequiresUnsafe);
}
