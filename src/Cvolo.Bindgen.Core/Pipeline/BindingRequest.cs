namespace Cvolo.Bindgen.Core.Pipeline;

public sealed record BindingRequest
{
    public required string InputPath { get; init; }
    public required string OutputDirectory { get; init; }
    public string Source { get; init; } = "auto";
    public string? Api { get; init; }
    public string? Version { get; init; }
    public string? Profile { get; init; }
    public string? Extensions { get; init; }
    public string Namespace { get; init; } = "NativeBindings";
    public string? PackageId { get; init; }
    public string? LibraryName { get; init; }
    public string? LibraryWinPath { get; init; }
    public string? LibraryLinuxPath { get; init; }
    public string? LibraryMacPath { get; init; }
    public string? StripPrefix { get; init; }
    public string? RefPagesDirectory { get; init; }
    public string ClangPath { get; init; } = "clang";
    public string? ClangArgs { get; init; }
    public string? Target { get; init; }

    /// <summary>
    /// Explicit included C declaration headers separated by semicolons.
    /// Relative paths are resolved against the entry header's directory.
    /// The headers must participate in the same Clang translation unit.
    /// </summary>
    public string? IncludeHeaders { get; init; }

    /// <summary>
    /// Exact native declaration names separated by semicolons. Null selects
    /// the full header. Dependencies are retained by the C frontend pipeline.
    /// </summary>
    public string? Symbols { get; init; }

    /// <summary>
    /// Path to a versioned native API contract. Mutually exclusive with
    /// Symbols; the first schema describes explicit symbol selection only.
    /// </summary>
    public string? ContractPath { get; init; }
    public bool EmitWrappers { get; init; } = true;

    /// <summary>
    /// Emits optional nominal opaque handle adapters without changing the raw ABI.
    /// These are non-owning values, not lifetime-managed resources.
    /// </summary>
    public bool TypedHandles { get; init; }

    /// <summary>
    /// Adds optional instance methods forwarding to existing typed adapters.
    /// Does not add ownership or change native calling semantics.
    /// </summary>
    public bool HandleMethods { get; init; }

    /// <summary>
    /// Explicit native function:parameter-index entries for call-scoped C strings.
    /// The caller declares that the input is read-only UTF-8 and is not retained.
    /// </summary>
    public string? CStringInputs { get; init; }
    public bool AllowPartial { get; init; } = false;

    /// <summary>
    /// Generates experimental INC 11.9 layout declarations for source review.
    /// This is not evidence that the installed Cvolo SDK supports the layout.
    /// </summary>
    public bool PreviewLayout { get; init; }

    /// <summary>
    /// Emits SequentialLayout for concrete native structs on compilers that support it.
    /// Does not change native ABI admission or enable custom layout preview.
    /// </summary>
    public bool SequentialLayout { get; init; }

    /// <summary>
    /// Collects target C record storage facts without changing the emitted
    /// layout, opacity or verified native calling conventions.
    /// </summary>
    public bool MeasureLayout { get; init; }
    /// <summary>
    /// Emits the direct native link inputs as an optional machine-readable plan.
    /// Does not build, copy, resolve or verify native binary artifacts.
    /// </summary>
    public bool EmitNativeLinkPlan { get; init; }

    public bool EmitModelJson { get; init; } = false;
    public bool Verbose { get; init; }

    public IReadOnlyList<string> ExtensionList => SplitList(Extensions);
    public IReadOnlyList<string> ClangArgumentList => SplitList(ClangArgs);

    private static IReadOnlyList<string> SplitList(string? value)
        => string.IsNullOrWhiteSpace(value)
            ? []
            : value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
