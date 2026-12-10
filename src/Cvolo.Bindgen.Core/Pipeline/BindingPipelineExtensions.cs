namespace Cvolo.Bindgen.Core.Pipeline;

/// <summary>
/// Immutable ordered registration of optional pipeline stages. Each With
/// method returns a new registration, leaving existing pipelines unchanged.
/// Stages execute in registration order within their respective phase.
/// </summary>
public sealed class BindingPipelineExtensions
{
    internal IReadOnlyList<IBindingModelStage> ModelStages { get; }
    internal IReadOnlyList<IBindingOutputStage> OutputStages { get; }

    public BindingPipelineExtensions() : this([], [])
    {
    }

    private BindingPipelineExtensions(IBindingModelStage[] modelStages, IBindingOutputStage[] outputStages)
    {
        ModelStages = Array.AsReadOnly(modelStages);
        OutputStages = Array.AsReadOnly(outputStages);
    }

    public BindingPipelineExtensions WithModelStage(IBindingModelStage stage)
    {
        ArgumentNullException.ThrowIfNull(stage);
        return new BindingPipelineExtensions([.. ModelStages, stage], [.. OutputStages]);
    }

    public BindingPipelineExtensions WithOutputStage(IBindingOutputStage stage)
    {
        ArgumentNullException.ThrowIfNull(stage);
        return new BindingPipelineExtensions([.. ModelStages], [.. OutputStages, stage]);
    }
}
