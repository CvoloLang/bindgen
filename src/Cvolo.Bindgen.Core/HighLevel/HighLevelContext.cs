using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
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
    public HashSet<string> Names { get; } = HighLevelNames.Collect(prepared.Model, prepared.Profile, request.Namespace);
    public Dictionary<string, string> ReleaseSlots { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Collision-resolved cancellation slots actually emitted for registrations.
    /// </summary>
    public Dictionary<string, string> PersistentCallbackSlots { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// The actual collision-resolved name of the emitted byte copy helper.
    /// Null means no compatible helper was emitted.
    /// </summary>
    public string? BorrowedByteCopyName { get; set; }

    /// <summary>
    /// Handle types and public address accessors published by typed emission.
    /// Consumers in other files must use the accessor, not the private field.
    /// </summary>
    public Dictionary<BindingDeclaration, NominalHandleNames> Handles { get; } = [];

    /// <summary>
    /// Typed adapters actually emitted in this run, with resolved names and
    /// signatures. Later presentation steps must not recreate the ABI plan.
    /// </summary>
    public List<EmittedTypedAdapter> TypedAdapters { get; } = [];

    /// <summary>
    /// The emitted release helpers and their acquisition identity. Method
    /// generation consumes these names rather than recomputing release policy.
    /// </summary>
    public List<EmittedTypedRelease> TypedReleases { get; } = [];
}

/// <summary>
/// Names allocated for a nominal handle and its public address accessor.
/// </summary>
internal sealed record NominalHandleNames(string Type, string AddressAccessor);

/// <summary>
/// The emitted signature and its source plan. Declarations exclude the
/// acquisition output slot, if present, and follow native parameter order.
/// </summary>
internal sealed record EmittedTypedAdapter(TypedAdapterPlan Plan, string Name, string ReturnType, IReadOnlyList<string> Declarations);

/// <summary>
/// A typed mutable-reference release helper actually emitted for an acquisition.
/// </summary>
internal sealed record EmittedTypedRelease(BindingDeclaration Handle, FunctionDeclaration Acquisition, string Name, string ReturnType, bool IsCallback = false);
