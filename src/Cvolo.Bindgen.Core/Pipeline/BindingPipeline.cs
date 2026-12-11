using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Mapping;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Types;
using Cvolo.Bindgen.Core.Output;
using Cvolo.Bindgen.Core.HighLevel;
using Cvolo.Bindgen.Core.Profiles;
using Cvolo.Bindgen.Core.Sources;
using Cvolo.Bindgen.Core.Validation;

namespace Cvolo.Bindgen.Core.Pipeline;

public sealed class BindingPipeline(
    BindingSourceRegistry sources,
    BindingProfileRegistry profiles,
    CvoloPackageEmitter emitter)
{
    private readonly BindingPipelineExtensions _extensions = new();

    /// <summary>
    /// Registers additional stages without replacing required ABI validation,
    /// native emission or package writing. Registrations are immutable.
    /// </summary>
    public BindingPipeline(BindingSourceRegistry sources, BindingProfileRegistry profiles, CvoloPackageEmitter emitter, BindingPipelineExtensions extensions)
        : this(sources, profiles, emitter)
    {
        ArgumentNullException.ThrowIfNull(extensions);
        _extensions = extensions;
    }

    public async Task<BindingResult> RunAsync(BindingRequest request, bool writeOutput = true, CancellationToken cancellationToken = default)
    {
        var diagnostics = new DiagnosticBag();
        try
        {
            if (request.SequentialLayout && request.PreviewLayout)
                throw new InvalidOperationException("--sequential-layout and --preview-layout cannot be combined.");

            if (request.HandleMethods && !request.TypedHandles)
                throw new InvalidOperationException("--handle-methods requires --typed-handles.");

            if (request.CStringInputs is not null && !request.TypedHandles)
                throw new InvalidOperationException("--cstring-inputs requires --typed-handles.");

            if (request.TypedHandles && !request.EmitWrappers)
                throw new InvalidOperationException("--typed-handles requires wrappers; it cannot be combined with --no-wrappers.");

            var symbols = request.Symbols;
            NativeApiContract? contract = null;
            if (request.ContractPath is not null)
            {
                if (symbols is not null)
                    throw new InvalidOperationException("--contract and --symbols cannot be combined.");

                contract = await NativeApiContract.ReadAsync(request.ContractPath, cancellationToken);
                symbols = contract.Symbols;
            }

            var source = sources.Resolve(request);
            if (request.MeasureLayout && (source.Id != "clang" || !Path.GetExtension(request.InputPath).Equals(".h", StringComparison.OrdinalIgnoreCase)))
                throw new NotSupportedException("--measure-layout currently supports C headers (.h) only.");
            if (request.IncludeHeaders is not null)
            {
                if (source.Id != "clang" || !Path.GetExtension(request.InputPath).Equals(".h", StringComparison.OrdinalIgnoreCase))
                    throw new NotSupportedException("--include-headers currently supports C headers (.h) only.");

                if (request.PreviewLayout)
                    throw new NotSupportedException("--include-headers cannot yet be combined with --preview-layout.");

                if (request.MeasureLayout)
                    throw new NotSupportedException("--include-headers cannot yet be combined with --measure-layout.");
            }

            var model = await source.ReadAsync(request, diagnostics, cancellationToken);
            if (request.TypedHandles && (model.SourceKind != "clang" || !Path.GetExtension(request.InputPath).Equals(".h", StringComparison.OrdinalIgnoreCase)))
                throw new NotSupportedException("--typed-handles currently supports C headers (.h) only.");

            if (symbols is not null)
            {
                if (model.SourceKind != "clang" || !Path.GetExtension(request.InputPath).Equals(".h", StringComparison.OrdinalIgnoreCase))
                    throw new NotSupportedException("--symbols and --contract currently support C headers (.h) only.");

                model = NativeSymbolSelection.Select(model, symbols, diagnostics);
            }

            var api = request.Api;
            if (string.IsNullOrWhiteSpace(api) && model.Metadata.TryGetValue("api", out var detectedApi))
                api = detectedApi;

            // By default, reuse the generated namespace as the public name prefix to remove.
            // The prefix is only stripped when it matches a native symbol boundary;
            // an explicit --strip-prefix overrides this convention.
            var namespacePrefix = request.Namespace.Split('.', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
            var effectivePrefix = request.StripPrefix ?? namespacePrefix;
            var profile = profiles.Resolve(api, model.SourceKind, effectivePrefix);
            foreach (var stage in _extensions.ModelStages)
            {
                if (diagnostics.HasErrors)
                    break;

                cancellationToken.ThrowIfCancellationRequested();
                model = stage.Transform(model, request, profile, diagnostics);
            }

            if (request.PreviewLayout && model.Metadata.ContainsKey("layout.preview"))
            {
                if (profile.TypeMapper is CAbiTypeMapper cMapper)
                    model = NativeRecordStoragePreview.Validate(model, cMapper, diagnostics);
                else
                    diagnostics.Error(DiagnosticIds.UnsupportedLayout, "Layout preview requires the C ABI type mapper.");
            }

            await profile.Documentation.EnrichAsync(model, request, diagnostics, cancellationToken);
            if (request.AllowPartial)
                model = CallbackAbiValidator.DropUnsupportedCallbacks(model, diagnostics);

            BindingModelValidator.Validate(model, diagnostics);

            // Never invent ABI layouts or calling classifications for aggregate
            // value parameters/results. In strict mode report the unsupported
            // functions; --allow-partial removes them with explicit warnings.
            // Pointers to opaque aggregates remain ABI-safe addresses.
            if (request.AllowPartial)
                model = DropUnsafeByValueFunctions(model, diagnostics);
            else
                ReportUnverifiedAggregateFunctions(model, diagnostics);

            if (symbols is not null && request.AllowPartial)
                NativeSymbolSelection.CheckRequestedSymbols(model, symbols, diagnostics);

            if (!diagnostics.HasErrors)
                contract?.Validate(model);

            var prepared = CvoloPackageEmitter.Prepare(model, request, profile);
            var output = emitter.EmitNativePackage(prepared, request, diagnostics);
            HighLevelApiStage.Append(prepared, request, diagnostics, output, contract);

            foreach (var stage in _extensions.OutputStages.Prepend(new NativeLinkPlanStage()))
            {
                if (diagnostics.HasErrors)
                    break;

                cancellationToken.ThrowIfCancellationRequested();
                stage.Append(prepared.Model, request, prepared.Profile, diagnostics, output);
            }

            if (writeOutput && !diagnostics.HasErrors)
                output.WriteTo(request.OutputDirectory);

            return new BindingResult(model, output, diagnostics.Items);
        }
        catch (Exception ex)
        {
            diagnostics.Error(DiagnosticIds.ToolFailure, ex.Message);
            return new BindingResult(null, null, diagnostics.Items);
        }
    }
    private static BindingModel DropUnsafeByValueFunctions(BindingModel model, DiagnosticBag diagnostics)
    {
        var clean = new BindingModel(model.SourceName, model.SourceKind);
        foreach (var (key, value) in model.Metadata)
            clean.Metadata[key] = value;
        foreach (var declaration in model.Declarations)
        {
            if (declaration is FunctionDeclaration function &&
                (RequiresOpaqueByValue(function.ReturnType, model, new HashSet<string>(StringComparer.Ordinal)) ||
                 function.Parameters.Any(p => RequiresOpaqueByValue(p.Type, model, new HashSet<string>(StringComparer.Ordinal))) ||
                 HasUnverifiedAggregateByValue(function, model)))
            {
                diagnostics.Warning(DiagnosticIds.PartialAbiSkipped,
                    $"Function '{function.NativeName}' omitted: native ABI layout/classification for a by-value type is not verified. Bindings are partial; no ABI layout was guessed.",
                    function.Location);
                continue;
            }
            clean.Add(declaration);
        }
        return clean;
    }

    private static void ReportUnverifiedAggregateFunctions(BindingModel model, DiagnosticBag diagnostics)
    {
        foreach (var function in model.Functions.Where(f => HasUnverifiedAggregateByValue(f, model) ||
                     RequiresOpaqueByValue(f.ReturnType, model, new HashSet<string>(StringComparer.Ordinal)) ||
                     f.Parameters.Any(p => RequiresOpaqueByValue(p.Type, model, new HashSet<string>(StringComparer.Ordinal)))))
            diagnostics.Error(DiagnosticIds.UnsupportedLayout,
                $"Function '{function.NativeName}' passes or returns a native struct/union by value. " +
                "Cvolo target ABI classification has not been verified; use --allow-partial to omit the function.",
                function.Location);
    }

    /// <summary>
    /// Admits aggregate signatures only when the frontend has verified the
    /// actual native layout against the supported Cvolo ABI subset.
    /// </summary>
    private static bool HasUnverifiedAggregateByValue(FunctionDeclaration function, BindingModel model)
    {
        var hasAggregate = IsUnverifiedAggregate(function.ReturnType, model, new HashSet<string>(StringComparer.Ordinal)) ||
            function.Parameters.Any(p => IsUnverifiedAggregate(p.Type, model, new HashSet<string>(StringComparer.Ordinal)));

        return hasAggregate && !model.Metadata.ContainsKey("abi.aggregate.verified." + function.NativeName);
    }

    private static bool IsUnverifiedAggregate(BindingType type, BindingModel model, HashSet<string> visited)
    {
        switch (type)
        {
            case PointerType:
            case FunctionPointerType:
                return false; // an address does not pass the pointee by value
            case ArrayType array:
                return IsUnverifiedAggregate(array.ElementType, model, visited);
            case NamedType named when visited.Add(named.Name):
                if (model.Find<StructDeclaration>(named.Name) is not null ||
                    model.Find<UnionDeclaration>(named.Name) is not null)
                    return true;
                if (model.Find<AliasDeclaration>(named.Name) is { } alias)
                    return IsUnverifiedAggregate(alias.TargetType, model, visited);
                return false;
            default:
                return false;
        }
    }

    private static bool RequiresOpaqueByValue(BindingType type, BindingModel model, HashSet<string> resolving)
    {
        switch (type)
        {
            case PointerType:
            case FunctionPointerType:
                // A pointer can safely carry an opaque native address. A callback
                // is an address as well; its own signature is validated on use.
                return false;
            case ArrayType array:
                return RequiresOpaqueByValue(array.ElementType, model, resolving);
            case NamedType named:
                if (named.Name is "va_list" or "__builtin_va_list" ||
                    (named.Name == "wchar_t" && !model.Metadata.ContainsKey("sizeof.wchar")))
                    return true;
                if (!resolving.Add(named.Name))
                    return false;
                if (OpaqueTypeResolver.ReferencesOpaqueByValue(named, model))
                    return true;
                if (model.Find<AliasDeclaration>(named.Name) is { } alias)
                    return RequiresOpaqueByValue(alias.TargetType, model, resolving);
                return false;
            default:
                return false;
        }
    }

}
