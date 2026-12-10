namespace Cvolo.Bindgen.Core.HighLevel;

/// <summary>
/// Appends one optional semantic feature to the current package. Each step
/// owns its applicability checks and must not retain generation state.
/// </summary>
internal interface IHighLevelStep
{
    void Append(HighLevelContext context);
}
