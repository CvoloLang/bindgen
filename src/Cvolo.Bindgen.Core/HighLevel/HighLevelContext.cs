using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Output;
using Cvolo.Bindgen.Core.Pipeline;
using Cvolo.Bindgen.Core.Profiles;

namespace Cvolo.Bindgen.Core.HighLevel;

/// <summary>
/// Per-generation state shared by high-level steps. Names are reserved once
/// and release-slot names are published by the ownership step for consumers.
/// No state is retained by the reusable step instances.
/// </summary>
internal sealed class HighLevelContext(PreparedBinding prepared, BindingRequest request, DiagnosticBag diagnostics, OutputPackage output, NativeApiContract? contract)
{
    public BindingModel Model => prepared.Model;
    public BindingProfile Profile => prepared.Profile;
    public BindingRequest Request { get; } = request;
    public DiagnosticBag Diagnostics { get; } = diagnostics;
    public OutputPackage Output { get; } = output;
    public NativeApiContract? Contract { get; } = contract;
    public HashSet<string> Names { get; } = HighLevelNames.Collect(prepared.Model, prepared.Profile);
    public Dictionary<string, string> ReleaseSlots { get; } = new(StringComparer.Ordinal);
}
