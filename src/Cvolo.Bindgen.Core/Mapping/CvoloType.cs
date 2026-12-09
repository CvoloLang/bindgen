namespace Cvolo.Bindgen.Core.Mapping;

public sealed record CvoloType(string Text, bool RequiresUnsafe = false, bool IsPointerLike = false);
