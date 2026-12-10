using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Metadata;
using Cvolo.Bindgen.Core.Models.Types;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Pipeline;
using Cvolo.Bindgen.Core.Mapping;
using Cvolo.Bindgen.Core.Naming;

namespace Cvolo.Bindgen.Clang.Parsing;

internal sealed class ClangAstParser(string mainFile, DiagnosticBag diagnostics)
{
    private readonly string _mainFile = NormalizePath(mainFile);
    private readonly HashSet<string> _selectedHeaders = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private string? _declarationFile;
    private readonly Dictionary<string, string> _anonymousNames = new(StringComparer.Ordinal);
    private readonly Dictionary<string, JsonElement> _recordNodes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, JsonElement> _enumNodes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _recordSpellings = new(StringComparer.Ordinal);
    private readonly HashSet<string> _layoutProbeRecords = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _recordDumpKeys = new(StringComparer.Ordinal);
    private byte[]? _sourceBytes;
    private readonly HashSet<string> _nonDefaultFunctions = new(StringComparer.Ordinal);
    private readonly HashSet<string> _aggregateGlobals = new(StringComparer.Ordinal);
    private readonly HashSet<string> _reservedNames = new(StringComparer.Ordinal);
    private readonly HashSet<string> _syntheticRecordNames = new(StringComparer.Ordinal);
    private bool _materializeAnonymousFields;
    private bool _previewLayout;
    private bool _isCpp;

    public async Task<BindingModel> ParseAsync(string json, BindingRequest request, bool isCpp, CancellationToken cancellationToken)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var model = new BindingModel(Path.GetFileName(mainFile), "clang");

        if (!root.TryGetProperty("inner", out var children) || children.ValueKind != JsonValueKind.Array)
            return model;

        _isCpp = isCpp;
        SelectHeaders(request.IncludeHeaders, children);
        var includedTypedefs = ReadNativeTypedefs(children, model);
        IndexTagNodes(children);
        BuildAnonymousNameMap(children);
        _materializeAnonymousFields = !isCpp;
        _previewLayout = request.PreviewLayout && !isCpp;
        if (_previewLayout)
        {
            model.Metadata["layout.preview"] = "INC 11.9 v0.6.0; unverified F1/F2 source preview";
            diagnostics.Warning(DiagnosticIds.UnverifiedLayoutPreview,
                "Experimental INC 11.9 layout source preview. Compiler support and native storage are not verified. Do not use these bindings at runtime until independently validated.");
        }
        else if (request.PreviewLayout)
        {
            diagnostics.Error(DiagnosticIds.UnsupportedLayout, "Layout preview currently supports C headers only.");
        }
        if (_materializeAnonymousFields)
        {
            _reservedNames.UnionWith(_anonymousNames.Values);
            foreach (var declaration in EnumerateDescendants(children))
            {
                if (GetString(declaration, "kind") is "RecordDecl" or "EnumDecl" or "TypedefDecl" or "FunctionDecl" &&
                    GetString(declaration, "name") is { Length: > 0 } reserved)
                {
                    _reservedNames.Add(reserved);
                }
            }
        }

        ProcessTopLevel(children, model, isCpp);
        if (!isCpp)
            IncludedPointerTypedefs.Materialize(model, includedTypedefs, children);

        var normalized = CoalesceRecordDeclarations(model);
        if (!isCpp)
            normalized = PreferPrototypedFunctions(normalized);

        normalized = OpaqueRecordsWithUnsupportedEmbeddedLayouts(normalized, diagnostics);
        var resolved = await EnumStorageResolver.ResolveAsync(normalized, request, isCpp, cancellationToken);
        if (_previewLayout)
        {
            resolved = await NativeRecordLayoutProbe.ReadAsync(resolved, request, _recordSpellings, _syntheticRecordNames, _layoutProbeRecords, diagnostics, cancellationToken);
            resolved = await AnonymousRecordLayoutProbe.ReadAsync(resolved, request, _recordSpellings, _syntheticRecordNames,
                _layoutProbeRecords, _recordDumpKeys, diagnostics, cancellationToken);
            resolved = NativeRecordLayoutPreview.Select(resolved, diagnostics);
            resolved = OpaqueRecordsWithUnsupportedEmbeddedLayouts(resolved, diagnostics);
        }

        if (!isCpp)
        {
            await AggregateAbiVerifier.VerifyAsync(resolved, request, _recordSpellings, _nonDefaultFunctions, _aggregateGlobals, diagnostics, cancellationToken);
            resolved = DropUnverifiedAggregateGlobals(resolved);
        }

        return resolved;
    }

    /// <summary>
    /// Selects only explicitly named declaration files from the existing
    /// translation unit. Never adds includes or recursively imports a directory.
    /// Require each additional header to appear in Clang's declaration AST
    /// so a typo or an inactive conditional include cannot silently succeed.
    /// </summary>
    private void SelectHeaders(string? headers, JsonElement nodes)
    {
        _selectedHeaders.Add(_mainFile);
        if (headers is null)
            return;

        var entries = headers.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (entries.Length == 0)
            throw new InvalidOperationException("--include-headers requires at least one included header path.");

        var directory = Path.GetDirectoryName(_mainFile)!;
        var pending = new HashSet<string>(_selectedHeaders.Comparer);
        foreach (var entry in entries)
        {
            var path = Path.GetFullPath(entry, directory);
            if (!File.Exists(path))
                throw new FileNotFoundException($"Included declaration header '{path}' was not found.", path);

            if (_selectedHeaders.Add(path))
                pending.Add(path);
        }

        string? currentFile = null;
        foreach (var node in nodes.EnumerateArray())
        {
            currentFile = ResolveFile(node, currentFile);
            if (currentFile is not null && !GetBool(node, "isImplicit") &&
                GetString(node, "kind") is "FunctionDecl" or "VarDecl" or "RecordDecl" or "EnumDecl" or "TypedefDecl")
                pending.Remove(currentFile);
        }

        if (pending.Count > 0)
            throw new InvalidOperationException($"Included declaration headers not present in the Clang AST: {string.Join(", ", pending.OrderBy(path => path, StringComparer.Ordinal))}.");
    }

    /// <summary>
    /// Records compiler-resolved scalar typedefs without importing entire
    /// system headers. External aggregate declarations are marked opaque:
    /// their by-value layout is not established by a typedef spelling.
    /// </summary>
    private Dictionary<string, JsonElement> ReadNativeTypedefs(JsonElement nodes, BindingModel model)
    {
        var included = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        string? currentFile = null;
        foreach (var node in nodes.EnumerateArray())
        {
            currentFile = ResolveFile(node, currentFile);
            var kind = GetString(node, "kind");
            var name = GetString(node, "name");
            if (string.IsNullOrWhiteSpace(name))
                continue;

            if (kind == "RecordDecl" && !IsSelectedHeader(currentFile))
            {
                model.Metadata["typedef.opaque." + name] = "true";
                continue;
            }

            if (kind != "TypedefDecl" || !node.TryGetProperty("type", out var type))
                continue;

            if (!IsSelectedHeader(currentFile) && !GetBool(node, "isImplicit"))
                included.TryAdd(name, node);

            var spelling = GetString(type, "desugaredQualType") ?? GetString(type, "qualType");
            if (spelling is not null && CTypeSpellingParser.Parse(spelling, _isCpp) is PrimitiveType primitive)
            {
                model.Metadata["typedef." + name] = primitive.Kind.ToString();
                continue;
            }

            if (IsSelectedHeader(currentFile))
                continue;

            // Clang's desugared spelling of an anonymous record typedef can
            // be the typedef itself. Its actual RecordType node is decisive.
            if (node.TryGetProperty("inner", out var children) &&
                EnumerateDirectTagTypes(children).Any(child => GetString(child, "kind") == "RecordType"))
            {
                model.Metadata["typedef.opaque." + name] = "true";
            }
            else if (spelling is not null &&
                (spelling.StartsWith("struct ", StringComparison.Ordinal) || spelling.StartsWith("union ", StringComparison.Ordinal)) &&
                CTypeSpellingParser.Parse(spelling, _isCpp) is NamedType)
            {
                model.Metadata["typedef.opaque." + name] = "true";
            }
        }

        // Desugared aliases of anonymous records can retain the first typedef
        // name rather than a struct/union keyword.
        bool changed;
        do
        {
            changed = false;
            foreach (var node in nodes.EnumerateArray())
            {
                if (GetString(node, "kind") != "TypedefDecl" ||
                    !node.TryGetProperty("type", out var type))
                    continue;

                var name = GetString(node, "name");
                var spelling = GetString(type, "desugaredQualType") ?? GetString(type, "qualType");
                if (name is not null && spelling is not null &&
                    model.Metadata.ContainsKey("typedef.opaque." + spelling) &&
                    !model.Metadata.ContainsKey("typedef.opaque." + name))
                {
                    model.Metadata["typedef.opaque." + name] = "true";
                    changed = true;
                }
            }
        } while (changed);

        return included;
    }

    private void IndexTagNodes(JsonElement nodes)
    {
        foreach (var node in EnumerateDescendants(nodes))
        {
            var kind = GetString(node, "kind");
            if (kind is not ("RecordDecl" or "EnumDecl"))
                continue;
            var id = GetString(node, "id");
            if (string.IsNullOrWhiteSpace(id))
                continue;
            if (kind == "EnumDecl")
                _enumNodes[id!] = node;
            else
                _recordNodes[id!] = node;
        }
    }

    // Clang emits `typedef struct Foo Foo;` as a forward RecordDecl followed by
    // a complete RecordDecl, sometimes much later in the same header. Keeping
    // the first record made a perfectly valid by-value ABI look opaque.
    // Prefer the most complete definition while retaining its original order.
    private static BindingModel CoalesceRecordDeclarations(BindingModel source)
    {
        var selected = new Dictionary<(Type Kind, string Name), int>();
        var declarations = new List<BindingDeclaration>();
        foreach (var declaration in source.Declarations)
        {
            if (declaration is not (StructDeclaration or UnionDeclaration))
            {
                declarations.Add(declaration);
                continue;
            }
            var key = (declaration.GetType(), declaration.NativeName);
            if (!selected.TryGetValue(key, out var index))
            {
                selected.Add(key, declarations.Count);
                declarations.Add(declaration);
                continue;
            }
            if (ScoreRecord(declaration) > ScoreRecord(declarations[index]))
                declarations[index] = declaration;
        }
        var result = new BindingModel(source.SourceName, source.SourceKind);
        foreach (var declaration in declarations)
            result.Add(declaration);
        foreach (var (name, value) in source.Metadata)
            result.Metadata[name] = value;
        return result;
    }

    /// <summary>
    /// A later C prototype supplies the parameter types missing from an
    /// earlier non-prototype declaration. Keep the real prototype rather
    /// than letting first-name emission select the incomplete signature.
    /// Other redeclaration handling and C++ overloads are unchanged.
    /// </summary>
    private static BindingModel PreferPrototypedFunctions(BindingModel source)
    {
        var prototypes = source.Functions.Where(function => function.HasPrototype)
            .Select(function => function.NativeName).ToHashSet(StringComparer.Ordinal);
        var result = new BindingModel(source.SourceName, source.SourceKind);
        result.AddRange(source.Declarations.Where(declaration =>
            declaration is not FunctionDeclaration { HasPrototype: false } function ||
            !prototypes.Contains(function.NativeName)));
        foreach (var (key, value) in source.Metadata)
        {
            result.Metadata[key] = value;
        }

        return result;
    }

    // Unresolved anonymous aggregates and unsupported embedded layouts
    // cannot be emitted faithfully. Propagate opacity through by-value fields,
    // while retaining pointer-only uses.
    private static BindingModel OpaqueRecordsWithUnsupportedEmbeddedLayouts(BindingModel source, DiagnosticBag diagnostics)
    {
        var records = source.Declarations.ToList();
        var opaqueNames = records.OfType<StructDeclaration>().Where(r => r.IsOpaque).Select(r => r.NativeName)
            .Concat(records.OfType<UnionDeclaration>().Where(r => r.IsOpaque).Select(r => r.NativeName))
            .ToHashSet(StringComparer.Ordinal);
        bool added;
        do
        {
            added = false;
            for (var i = 0; i < records.Count; i++)
            {
                switch (records[i])
                {
                    case StructDeclaration { IsOpaque: false } record when
                        record.Fields.Any(f => ContainsEmbeddedOpaqueType(f.Type, source, opaqueNames, new HashSet<string>(StringComparer.Ordinal))):
                        diagnostics.Warning(DiagnosticIds.UnsupportedLayout,
                            $"Native struct '{record.NativeName}' embeds an opaque or unverified record; it will be treated as opaque.", record.Location);
                        records[i] = record with { IsOpaque = true };
                        added |= opaqueNames.Add(record.NativeName);
                        break;
                    case UnionDeclaration { IsOpaque: false } record when
                        record.Fields.Any(f => ContainsEmbeddedOpaqueType(f.Type, source, opaqueNames, new HashSet<string>(StringComparer.Ordinal))):
                        diagnostics.Warning(DiagnosticIds.UnsupportedLayout,
                            $"Native union '{record.NativeName}' embeds an opaque or unverified record; it will be treated as opaque.", record.Location);
                        records[i] = record with { IsOpaque = true };
                        added |= opaqueNames.Add(record.NativeName);
                        break;
                }
            }
        } while (added);

        var result = new BindingModel(source.SourceName, source.SourceKind);
        result.AddRange(records);
        foreach (var (key, value) in source.Metadata)
            result.Metadata[key] = value;
        return result;
    }

    private static bool ContainsEmbeddedOpaqueType(BindingType type, BindingModel model,
        HashSet<string> opaqueNames, HashSet<string> visited)
    {
        switch (type)
        {
            case PointerType:
            case FunctionPointerType:
                return false; // Only the address is embedded.
            case ArrayType { Length: null or <= 0 }:
                return true;
            case ArrayType array:
                return ContainsEmbeddedOpaqueType(array.ElementType, model, opaqueNames, visited);
            case NamedType named:
                if (IsClangAnonymousSpelling(named.Name) || opaqueNames.Contains(named.Name) ||
                    OpaqueTypeResolver.ReferencesOpaqueByValue(named, model))
                    return true;
                if (!visited.Add(named.Name))
                    return false;
                if (model.Find<AliasDeclaration>(named.Name) is { } alias)
                    return ContainsEmbeddedOpaqueType(alias.TargetType, model, opaqueNames, visited);
                return false;
            default:
                return false;
        }
    }

    private static bool IsClangAnonymousSpelling(string name)
        => name.StartsWith("(unnamed ", StringComparison.Ordinal) ||
           name.StartsWith("(anonymous ", StringComparison.Ordinal) ||
           name.Contains("::(unnamed ", StringComparison.Ordinal) ||
           name.Contains("::(anonymous ", StringComparison.Ordinal);

    private static int ScoreRecord(BindingDeclaration record) => record switch
    {
        StructDeclaration s => (s.Fields.Count > 0 ? 1000 : 0) + (!s.IsOpaque ? 100 : 0) + s.Fields.Count,
        UnionDeclaration u => (u.Fields.Count > 0 ? 1000 : 0) + (!u.IsOpaque ? 100 : 0) + u.Fields.Count,
        _ => 0
    };

    private void BuildAnonymousNameMap(JsonElement children)
    {
        string? currentFile = null;
        foreach (var node in children.EnumerateArray())
        {
            currentFile = ResolveFile(node, currentFile);
            if (!IsSelectedHeader(currentFile) || GetString(node, "kind") != "TypedefDecl")
                continue;

            var typedefName = GetString(node, "name");
            if (string.IsNullOrWhiteSpace(typedefName))
                continue;

            if (!node.TryGetProperty("inner", out var inner) || inner.ValueKind != JsonValueKind.Array)
                continue;

            foreach (var descendant in EnumerateDirectTagTypes(inner))
            {
                if (!TryGetTagReference(descendant, out var tag))
                    continue;
                var id = GetString(tag, "id");
                if (string.IsNullOrWhiteSpace(id))
                    continue;
                // A typedef for an anonymous enum/record supplies the public C
                // type name. Named tags must retain their original name so an
                // alias typedef (e.g. typedef enum foo bar) stays an alias.
                if (string.IsNullOrWhiteSpace(GetString(tag, "name")))
                    _anonymousNames.TryAdd(id!, typedefName!);
            }
        }
    }

    private void ProcessTopLevel(JsonElement children, BindingModel model, bool isCpp)
    {
        // A later extern redeclaration does not change existing internal
        // linkage. Include earlier declarations from included headers too.
        var internalNames = isCpp ? new HashSet<string>(StringComparer.Ordinal) :
            children.EnumerateArray().Where(node =>
                GetString(node, "kind") is "FunctionDecl" or "VarDecl" &&
                GetString(node, "storageClass") == "static")
                .Select(node => GetString(node, "name")).OfType<string>().ToHashSet(StringComparer.Ordinal);

        string? currentFile = null;
        foreach (var node in children.EnumerateArray())
        {
            currentFile = ResolveFile(node, currentFile);
            if (!IsSelectedHeader(currentFile))
                continue;
            if (GetBool(node, "isImplicit"))
                continue;

            _declarationFile = currentFile;
            var kind = GetString(node, "kind");
            switch (kind)
            {
                case "FunctionDecl":
                    if (!internalNames.Contains(GetString(node, "name") ?? string.Empty))
                        ParseFunction(node, model);
                    break;
                case "VarDecl" when !isCpp:
                    if (!internalNames.Contains(GetString(node, "name") ?? string.Empty))
                        ParseGlobal(node, model);
                    break;
                case "RecordDecl":
                    if (!isCpp)
                        ParseNestedTags(node, model);

                    ParseRecord(node, model);
                    break;
                case "EnumDecl":
                    ParseEnum(node, model);
                    break;
                case "TypedefDecl":
                    ParseTypedef(node, model);
                    break;
            }
        }
    }

    /// <summary>
    /// Imports named C tags declared inside a record. Clang nests these
    /// declarations in the AST even though C tag names belong to the enclosing
    /// scope. C++ nested types have different scope and are not flattened.
    /// Unnamed member declarations are resolved separately from their fields.
    /// </summary>
    private void ParseNestedTags(JsonElement record, BindingModel model)
    {
        if (!record.TryGetProperty("inner", out var children) || children.ValueKind != JsonValueKind.Array)
            return;

        foreach (var child in children.EnumerateArray())
        {
            if (GetBool(child, "isImplicit"))
                continue;

            var kind = GetString(child, "kind");
            var name = GetString(child, "name");
            if (kind == "RecordDecl")
            {
                ParseNestedTags(child, model);
                if (!string.IsNullOrWhiteSpace(name))
                    ParseRecord(child, model);
            }
            else if (kind == "EnumDecl" && !string.IsNullOrWhiteSpace(name) &&
                child.TryGetProperty("inner", out var members) && members.ValueKind == JsonValueKind.Array &&
                members.EnumerateArray().Any(member => GetString(member, "kind") == "EnumConstantDecl"))
            {
                ParseEnum(child, model);
            }
        }
    }

    /// <summary>
    /// Imports ordinary externally linked scalar, pointer and fixed scalar array storage. Do not
    /// interpret TLS, atomic/volatile objects, custom symbol labels or
    /// aggregates as ordinary Cvolo globals. Unsupported objects are
    /// individually diagnosed, retaining the existing function-only subset.
    /// </summary>
    private void ParseGlobal(JsonElement node, BindingModel model)
    {
        var name = GetString(node, "name");
        if (string.IsNullOrWhiteSpace(name) || model.Find<GlobalDeclaration>(name) is not null)
            return;

        if (!node.TryGetProperty("type", out var type))
            return;

        var spelling = GetString(type, "qualType");
        var canonical = GetString(type, "desugaredQualType") ?? spelling;
        if (string.IsNullOrWhiteSpace(canonical))
            return;

        var specialStorage = node.TryGetProperty("tls", out _) ||
            Regex.IsMatch(canonical, @"\bvolatile\b") ||
            canonical.Contains("_Atomic", StringComparison.Ordinal) ||
            canonical.Contains("__attribute__", StringComparison.Ordinal);

        // VisibilityAttr's JSON form does not identify the visibility
        // value reliably. Do not assume that such a symbol is exported.
        var specialLinkage = node.TryGetProperty("inner", out var children) &&
            children.EnumerateArray().Any(child =>
                GetString(child, "kind") is "AsmLabelAttr" or "VisibilityAttr" or "WeakAttr" or "WeakImportAttr");

        var storage = CTypeSpellingParser.Parse(canonical);
        var aggregateCandidate = storage is NamedType &&
            Regex.IsMatch(canonical, @"^(?:const\s+)?struct\s+[A-Za-z_][A-Za-z0-9_]*(?:\s+const)?$");
        if (specialStorage || specialLinkage || (!aggregateCandidate && !IsSupportedGlobalStorage(storage)))
        {
            diagnostics.Warning(DiagnosticIds.UnsupportedDeclaration,
                $"Native global '{name}' omitted: only ordinary externally linked scalar, pointer or fixed scalar array storage is supported.", GetLocation(node));
            return;
        }

        // Preserve an existing callback typedef's identity, so a global
        // can be assigned the same delegate accepted by native functions.
        // Canonical spelling still supplies the actual object qualifier.
        if (storage is FunctionPointerType && spelling is not null &&
            CTypeSpellingParser.Parse(spelling) is NamedType named)
        {
            storage = ResolveGlobalCallbackType(named, model) ?? storage;
        }

        if (aggregateCandidate)
            _aggregateGlobals.Add(name);

        model.Add(new GlobalDeclaration(name, storage, CTypeSpellingParser.HasTopLevelConst(canonical))
        {
            NativeTypeSpelling = spelling,
            Documentation = ExtractDocumentation(node),
            Location = GetLocation(node)
        });
    }

    /// <summary>
    /// Allows fixed one-dimensional arrays of resolved primitive elements.
    /// Keep the inline extent: an external array is not a pointer slot.
    /// Bound the maximum storage size conservatively to the SDK's signed
    /// 32-bit size range, using the largest supported scalar width.
    /// Other arrays and aggregates require additional storage verification.
    /// </summary>
    private static bool IsSupportedGlobalStorage(BindingType type)
    {
        const long MaxScalarArrayLength = int.MaxValue / 8;
        return type switch
        {
            PrimitiveType { Kind: not PrimitiveKind.Void } => true,
            FunctionPointerType => true,
            ArrayType { ElementType: PrimitiveType { Kind: not PrimitiveKind.Void }, Length: > 0 and <= MaxScalarArrayLength } => true,
            PointerType { ElementType: ArrayType } => false,
            PointerType { ElementType: PointerType nested } => IsSupportedGlobalStorage(nested),
            PointerType => true,
            _ => false
        };
    }

    /// <summary>
    /// A candidate structure is not foreign storage until Clang confirms
    /// its layout against the supported SDK profile. Unsupported objects
    /// retain the existing global-omission warning policy.
    /// </summary>
    private BindingModel DropUnverifiedAggregateGlobals(BindingModel model)
    {
        var result = new BindingModel(model.SourceName, model.SourceKind);
        foreach (var (key, value) in model.Metadata)
        {
            result.Metadata[key] = value;
        }

        foreach (var declaration in model.Declarations)
        {
            if (declaration is GlobalDeclaration global && _aggregateGlobals.Contains(global.NativeName) &&
                !model.Metadata.ContainsKey("abi.global.verified." + global.NativeName))
            {
                diagnostics.Warning(DiagnosticIds.UnsupportedLayout,
                    $"Native global '{global.NativeName}' omitted: native structure storage layout is not verified for this SDK and target.", global.Location);
                continue;
            }

            result.Add(declaration);
        }

        return result;
    }

    private static NamedType? ResolveGlobalCallbackType(NamedType type, BindingModel model)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        while (visited.Add(type.Name))
        {
            if (model.Find<CallbackDeclaration>(type.Name) is not null)
                return type;

            if (model.Find<AliasDeclaration>(type.Name)?.TargetType is not NamedType alias)
                return null;

            type = alias;
        }

        return null;
    }

    private void ParseFunction(JsonElement node, BindingModel model)
    {
        // Internal-linkage functions cannot be imported from a native library.
        if (GetString(node, "storageClass") == "static")
            return;

        var name = GetString(node, "name");
        var functionSpelling = GetTypeSpelling(node);
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(functionSpelling))
            return;

        // Explicit calling convention attributes are outside the verified
        // aggregate ABI subset, even if the ordinary type parser lowers them to C.
        if (functionSpelling!.Contains("__attribute__", StringComparison.Ordinal))
        {
            _nonDefaultFunctions.Add(name!);
        }

        var returnSpelling = GetFunctionReturnSpelling(functionSpelling, out var unspecifiedParameters);
        var convention = CTypeSpellingParser.ParseConvention(functionSpelling);
        // A trailing non-C attribute on a complex return declarator can
        // describe either the outer function or the returned callable.
        // qualType alone cannot disambiguate those two ABI positions.
        if (convention != CallingConvention.C && returnSpelling.Contains('('))
            convention = CallingConvention.Unsupported;
        var parameters = new List<Parameter>();
        if (node.TryGetProperty("inner", out var inner) && inner.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var child in inner.EnumerateArray())
            {
                if (GetString(child, "kind") != "ParmVarDecl")
                    continue;
                var parameterName = GetString(child, "name");
                if (string.IsNullOrWhiteSpace(parameterName))
                    parameterName = "arg" + index;
                var parameterType = GetTypeSpelling(child) ?? "void*";
                parameters.Add(new Parameter(parameterName!, CTypeSpellingParser.Parse(parameterType, _isCpp)));
                index++;
            }
        }

        var isVariadic = GetBool(node, "variadic");
        var declaration = new FunctionDeclaration(
            name!,
            CTypeSpellingParser.Parse(returnSpelling, _isCpp),
            parameters,
            convention,
            isVariadic)
        {
            HasPrototype = _isCpp || !unspecifiedParameters,
            Documentation = ExtractDocumentation(node),
            Location = GetLocation(node)
        };
        model.Add(declaration);
    }

    private void ParseRecord(JsonElement node, BindingModel model)
    {
        var tag = GetString(node, "tagUsed");
        if (tag is not ("struct" or "union"))
            return;

        var name = GetString(node, "name");
        var id = GetString(node, "id");
        if (string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(id))
            _anonymousNames.TryGetValue(id!, out name);
        if (string.IsNullOrWhiteSpace(name))
            return;

        var fields = new List<Field>();
        var anonymousIndex = 0;
        var usedFieldNames = new HashSet<string>(StringComparer.Ordinal);
        var hasUnsupportedLayout = false;
        var hasUnresolvedPacking = false;
        var isPacked = false;
        int? explicitAlignment = null;

        if (node.TryGetProperty("inner", out var inner) && inner.ValueKind == JsonValueKind.Array)
        {
            // Reserve emitted field names before allocating anonymous members.
            // IndirectFieldDecl entries are lookup aliases, not stored fields.
            foreach (var member in inner.EnumerateArray())
            {
                if (GetString(member, "kind") == "FieldDecl" &&
                    GetString(member, "name") is { Length: > 0 } existingName)
                {
                    usedFieldNames.Add(CvoloIdentifier.PascalCase(existingName));
                }
            }

            foreach (var child in inner.EnumerateArray())
            {
                var childKind = GetString(child, "kind");
                if (childKind == "PackedAttr")
                {
                    isPacked = true;
                    continue;
                }
                if (childKind == "MaxFieldAlignmentAttr")
                {
                    // Clang's JSON AST does not expose the effective packing value.
                    // Measure the actual placement before selecting a preview
                    // directive; the normal alpha path remains opaque.
                    hasUnresolvedPacking = true;
                    continue;
                }
                if (childKind == "AlignedAttr")
                {
                    var alignment = TryReadAlignment(child);
                    if (alignment is null)
                    {
                        hasUnsupportedLayout = true;
                    }
                    else
                    {
                        explicitAlignment = Math.Max(explicitAlignment ?? 0, alignment.Value);
                    }

                    continue;
                }
                if (childKind != "FieldDecl")
                    continue;

                var fieldName = GetString(child, "name");
                var typeSpelling = GetTypeSpelling(child);
                if (string.IsNullOrWhiteSpace(typeSpelling))
                {
                    hasUnsupportedLayout = true;
                    continue;
                }

                var isBitField = GetBool(child, "isBitfield");
                var isAnonymous = !isBitField && string.IsNullOrWhiteSpace(fieldName);
                var fieldType = CTypeSpellingParser.Parse(typeSpelling, _isCpp);
                if (isAnonymous)
                {
                    // C11 anonymous struct/union members are implicit FieldDecl
                    // nodes. Unnamed bitfields retain their empty native name.
                    if (!_materializeAnonymousFields || !GetBool(child, "isImplicit") ||
                        fieldType is not NamedType anonymous || !IsClangAnonymousSpelling(anonymous.Name))
                    {
                        hasUnsupportedLayout = true;
                        continue;
                    }

                    do
                    {
                        fieldName = "anonymous_" + ++anonymousIndex;
                    }
                    while (!usedFieldNames.Add(CvoloIdentifier.PascalCase(fieldName)));
                }

                int? bitWidth = null;
                if (isBitField)
                {
                    bitWidth = TryReadBitFieldWidth(child);
                    fieldName ??= string.Empty;
                    hasUnsupportedLayout = true;
                }

                if (_materializeAnonymousFields && ContainsAnonymousRecord(fieldType))
                    fieldType = ResolveAnonymousFieldType(fieldType, child, inner, name!, fieldName!, model);

                var hasFieldLayout = HasFieldLayoutAttributes(child);
                if (ContainsUnsupportedFieldLayout(fieldType) ||
                    (hasFieldLayout && (!_previewLayout || tag != "struct")))
                {
                    hasUnsupportedLayout = true;
                }
                if (fieldType is FunctionPointerType functionPointer)
                {
                    // A field such as `int (*read)(void*, char*, int)` is a C
                    // function pointer, not an inlined Cvolo function type.
                    // Materialize a named native delegate so the field has a
                    // pointer-sized ABI representation and a resolvable name.
                    var callbackName = $"{name}_{fieldName}_proc";
                    model.Add(new CallbackDeclaration(callbackName, functionPointer.ReturnType,
                        functionPointer.Parameters, functionPointer.CallingConvention)
                    {
                        IsVariadic = functionPointer.IsVariadic,
                        HasPrototype = functionPointer.HasPrototype,
                        Location = GetLocation(child)
                    });
                    fieldType = new NamedType(callbackName);
                }
                fields.Add(new Field(fieldName!, fieldType, bitWidth)
                {
                    IsAnonymous = isAnonymous,
                    IsBitField = isBitField,
                    HasLayoutAttributes = hasFieldLayout
                });
            }
        }

        var complete = GetBool(node, "completeDefinition") || fields.Count > 0;
        // Only complete records with a supported physical field list are
        // candidates. Anonymous members use a separate record-dump probe.
        if (_previewLayout && complete && !hasUnsupportedLayout && fields.Count > 0)
        {
            _layoutProbeRecords.Add(name!);
            if (GetRecordDumpKey(node, tag) is { } dumpKey)
                _recordDumpKeys[name!] = dumpKey;
        }

        // Field-specific attributes are only candidates for measured struct
        // placement. Do not expose unmeasurable synthetic or anonymous fields.
        if (fields.Any(field => field.HasLayoutAttributes) && !_layoutProbeRecords.Contains(name!))
            hasUnsupportedLayout = true;

        // A numeric pragma cap is not exposed by the AST. In preview mode
        // permit a candidate only if its measured layout can be reproduced.
        hasUnsupportedLayout |= hasUnresolvedPacking &&
            (!_previewLayout || !_layoutProbeRecords.Contains(name!));

        // The default path keeps the safe alpha fallback. Only the explicit
        // source preview permits record-wide attributes without SDK proof.
        // Other unsupported layout constructs remain opaque in either mode.
        if (!_previewLayout && (isPacked || explicitAlignment is not null))
            hasUnsupportedLayout = true;

        if (explicitAlignment is int alignmentValue &&
            (alignmentValue <= 0 || (alignmentValue & (alignmentValue - 1)) != 0))
        {
            hasUnsupportedLayout = true;
        }

        var opaque = !complete || hasUnsupportedLayout;
        if (hasUnsupportedLayout)
            diagnostics.Warning(DiagnosticIds.UnsupportedLayout,
                $"Native {tag} '{name}' contains layout constructs not representable by bindgen v0.1; it will be treated as opaque for pointer uses.", GetLocation(node));

        if (complete)
        {
            var tagName = GetString(node, "name");
            // Synthetic names are not native C type spellings and must
            // never be used in a native layout or by-value ABI probe.
            if (!string.IsNullOrWhiteSpace(tagName))
                _recordSpellings[name!] = $"{tag} {tagName}";
            else if (!_syntheticRecordNames.Contains(name!))
                _recordSpellings[name!] = name!;
        }

        if (tag == "struct")
        {
            model.Add(new StructDeclaration(name!, fields, opaque, isPacked, explicitAlignment)
            {
                HasPragmaPacking = hasUnresolvedPacking,
                Documentation = ExtractDocumentation(node),
                Location = GetLocation(node)
            });
        }
        else
        {
            model.Add(new UnionDeclaration(name!, fields, opaque, isPacked, explicitAlignment)
            {
                HasPragmaPacking = hasUnresolvedPacking,
                Documentation = ExtractDocumentation(node),
                Location = GetLocation(node)
            });
        }
    }

    /// <summary>
    /// Identifies anonymous layout dump entries by their actual source
    /// coordinates, not generated names or promoted member names. Clang
    /// omits repeated line numbers in JSON; recover them from byte offsets.
    /// Reject macro locations and inconsistent coordinates rather than guess.
    /// </summary>
    private string? GetRecordDumpKey(JsonElement node, string tag)
    {
        if (GetString(node, "name") is { Length: > 0 } tagName)
            return $"{tag} {tagName}";

        if (!node.TryGetProperty("loc", out var loc) ||
            GetInt(loc, "offset") is not int offset || offset < 0 ||
            GetInt(loc, "col") is not int column || column <= 0 ||
            loc.TryGetProperty("spellingLoc", out _) || loc.TryGetProperty("expansionLoc", out _) ||
            loc.TryGetProperty("presumedLine", out _) || loc.TryGetProperty("presumedFile", out _))
            return null;

        if (GetString(loc, "file") is { } file && !IsMainFile(NormalizePath(file)))
            return null;

        var bytes = _sourceBytes ??= File.ReadAllBytes(_mainFile);
        if (offset >= bytes.Length)
            return null;

        var line = 1;
        var lineStart = 0;
        for (var i = 0; i < offset; i++)
        {
            if (bytes[i] == (byte)'\n')
            {
                line++;
                lineStart = i + 1;
            }
        }

        if (offset - lineStart + 1 != column || (GetInt(loc, "line") is int actualLine && actualLine != line))
            return null;

        return AnonymousRecordLayoutProbe.LocationKey(tag, _mainFile, line, column);
    }

    /// <summary>
    /// Resolves an anonymous record field using Clang's shared source
    /// offset for the tag and the field's declarator. Multiple fields from the
    /// same declaration reuse the same synthetic type. If the AST does not
    /// establish this relationship, retain the original unresolved type.
    /// </summary>
    private BindingType ResolveAnonymousFieldType(BindingType type, JsonElement field, JsonElement siblings, string ownerName, string fieldName, BindingModel model)
    {
        if (!field.TryGetProperty("range", out var range) ||
            !range.TryGetProperty("begin", out var begin) ||
            GetInt(begin, "offset") is not int offset)
            return type;

        foreach (var candidate in siblings.EnumerateArray())
        {
            if (GetString(candidate, "kind") != "RecordDecl" ||
                !string.IsNullOrWhiteSpace(GetString(candidate, "name")) ||
                !GetBool(candidate, "completeDefinition") ||
                !candidate.TryGetProperty("loc", out var location) ||
                GetInt(location, "offset") != offset ||
                GetString(candidate, "id") is not { Length: > 0 } id)
                continue;

            if (!_anonymousNames.TryGetValue(id, out var name))
            {
                var baseName = ownerName + "_" + fieldName + "_record";
                name = baseName;
                for (var suffix = 2; !_reservedNames.Add(name); suffix++)
                {
                    name = baseName + "_" + suffix;
                }

                _anonymousNames.Add(id, name);
                _syntheticRecordNames.Add(name);
            }

            if (model.Find<StructDeclaration>(name) is null && model.Find<UnionDeclaration>(name) is null)
                ParseRecord(candidate, model);

            return ReplaceAnonymousRecord(type, name);
        }

        return type;
    }

    private static bool ContainsAnonymousRecord(BindingType type)
    {
        return type switch
        {
            NamedType named => IsClangAnonymousSpelling(named.Name),
            ArrayType array => ContainsAnonymousRecord(array.ElementType),
            PointerType pointer => ContainsAnonymousRecord(pointer.ElementType),
            _ => false
        };
    }

    private static BindingType ReplaceAnonymousRecord(BindingType type, string name)
    {
        return type switch
        {
            NamedType named when IsClangAnonymousSpelling(named.Name) => new NamedType(name),
            ArrayType array => array with { ElementType = ReplaceAnonymousRecord(array.ElementType, name) },
            PointerType pointer => pointer with { ElementType = ReplaceAnonymousRecord(pointer.ElementType, name) },
            _ => type
        };
    }

    /// <summary>
    /// Rejects inline layouts that cannot be represented faithfully as Cvolo
    /// fields. Flexible and zero-length arrays are not pointer fields.
    /// </summary>
    private static bool ContainsUnsupportedFieldLayout(BindingType type)
    {
        return type switch
        {
            NamedType named => IsClangAnonymousSpelling(named.Name),
            ArrayType { Length: null or <= 0 } => true,
            ArrayType array => ContainsUnsupportedFieldLayout(array.ElementType),
            _ => false
        };
    }

    /// <summary>
    /// Field-specific packing or alignment cannot be expressed by applying
    /// the corresponding attribute to the whole enclosing record.
    /// </summary>
    private static bool HasFieldLayoutAttributes(JsonElement field)
    {
        if (!field.TryGetProperty("inner", out var children) || children.ValueKind != JsonValueKind.Array)
            return false;

        return children.EnumerateArray().Any(child => GetString(child, "kind") is "AlignedAttr" or "PackedAttr" or "MaxFieldAlignmentAttr");
    }

    private void ParseEnum(JsonElement node, BindingModel model)
    {
        var tagName = GetString(node, "name");
        var name = tagName;
        var id = GetString(node, "id");
        if (string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(id))
            _anonymousNames.TryGetValue(id!, out name);

        var values = new List<EnumValue>();
        var autoValue = BigInteger.Zero;
        if (node.TryGetProperty("inner", out var inner) && inner.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in inner.EnumerateArray())
            {
                if (GetString(child, "kind") != "EnumConstantDecl")
                    continue;

                var valueName = GetString(child, "name");
                if (string.IsNullOrWhiteSpace(valueName))
                    continue;

                var explicitValue = FindConstantValue(child);
                if (explicitValue is not null)
                {
                    autoValue = BigInteger.Parse(explicitValue, CultureInfo.InvariantCulture);
                }

                var value = autoValue.ToString(CultureInfo.InvariantCulture);
                if (string.IsNullOrWhiteSpace(name))
                {
                    // An untagged enum without a typedef exposes individual
                    // enumerators, not a native type that can be named in Cvolo.
                    var spelling = GetTypeSpelling(child);
                    if (spelling is not null && CTypeSpellingParser.Parse(spelling, _isCpp) is PrimitiveType primitive)
                    {
                        model.Add(new ConstantDeclaration(valueName!, value, primitive)
                        {
                            Documentation = ExtractDocumentation(child),
                            Location = GetLocation(child)
                        });
                    }
                    else
                    {
                        diagnostics.Warning(DiagnosticIds.UnsupportedType,
                            $"Cannot resolve the integer type of anonymous enumerator '{valueName}'.", GetLocation(child));
                    }
                }
                else
                {
                    values.Add(new EnumValue(valueName!, value));
                }

                autoValue++;
            }
        }

        if (string.IsNullOrWhiteSpace(name))
            return;

        // Enumerator expression types do not describe a named enum's ABI.
        // Its compatible integer type is verified separately by Clang.
        var typeSpelling = string.IsNullOrWhiteSpace(tagName) ? name! : $"enum {tagName}";
        model.Add(new EnumDeclaration(name!, new NamedType(typeSpelling), values)
        {
            Documentation = ExtractDocumentation(node),
            Location = GetLocation(node)
        });
    }

    private void ParseTypedef(JsonElement node, BindingModel model)
    {
        var name = GetString(node, "name");
        var spelling = GetTypeSpelling(node);
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(spelling))
            return;

        // Clang's EnumDecl/RecordDecl can be anonymous and may have no own
        // explicit `loc.file`. In large headers the top-level file cursor may
        // then filter it out even though its typedef is in the input header.
        // Materialize the actual owned tag here, including typedef enum.
        // Also accept the older Clang `decl` reference under EnumType/RecordType.
        if (node.TryGetProperty("inner", out var typedefChildren) && typedefChildren.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in EnumerateDirectTagTypes(typedefChildren))
            {
                if (!TryGetTagReference(child, out var tag))
                    continue;
                var tagId = GetString(tag, "id");
                if (string.IsNullOrWhiteSpace(tagId))
                    continue;

                if (_enumNodes.TryGetValue(tagId!, out var enumNode))
                {
                    var nativeName = GetString(enumNode, "name");
                    if (string.IsNullOrWhiteSpace(nativeName) && !_anonymousNames.TryGetValue(tagId!, out nativeName))
                        continue;
                    if (!model.Enums.Any(e => e.NativeName == nativeName))
                        ParseEnum(enumNode, model);
                    break;
                }

                if (_recordNodes.TryGetValue(tagId!, out var recordNode))
                {
                    var nativeName = GetString(recordNode, "name");
                    if (string.IsNullOrWhiteSpace(nativeName) && !_anonymousNames.TryGetValue(tagId!, out nativeName))
                        continue;
                    if (!model.Structs.Any(s => s.NativeName == nativeName) &&
                        !model.Unions.Any(u => u.NativeName == nativeName))
                        ParseRecord(recordNode, model);
                    break;
                }
            }
        }

        var parsed = CTypeSpellingParser.Parse(spelling!, _isCpp);
        if (parsed is FunctionPointerType functionPointer)
        {
            model.Add(new CallbackDeclaration(name!, functionPointer.ReturnType, functionPointer.Parameters, functionPointer.CallingConvention)
            {
                IsVariadic = functionPointer.IsVariadic,
                HasPrototype = functionPointer.HasPrototype,
                Documentation = ExtractDocumentation(node),
                Location = GetLocation(node)
            });
            return;
        }

        model.Add(new AliasDeclaration(name!, parsed)
        {
            Documentation = ExtractDocumentation(node),
            Location = GetLocation(node)
        });
    }

    /// <summary>
    /// Visits only the type nodes of a direct tag typedef. Descending into
    /// pointer, function or existing typedef nodes would incorrectly treat
    /// referenced anonymous tags as declarations owned by the new alias.
    /// </summary>
    private static IEnumerable<JsonElement> EnumerateDirectTagTypes(JsonElement nodes)
    {
        foreach (var node in nodes.EnumerateArray())
        {
            var kind = GetString(node, "kind");
            if (kind is not ("ElaboratedType" or "EnumType" or "RecordType" or "AttributedType" or "ParenType" or "QualType"))
                continue;

            yield return node;

            if (node.TryGetProperty("inner", out var children) && children.ValueKind == JsonValueKind.Array)
            {
                foreach (var child in EnumerateDirectTagTypes(children))
                {
                    yield return child;
                }
            }
        }
    }

    private static bool TryGetTagReference(JsonElement node, out JsonElement tag)
    {
        if (node.TryGetProperty("ownedTagDecl", out tag) && tag.ValueKind == JsonValueKind.Object &&
            GetString(tag, "kind") is "EnumDecl" or "RecordDecl")
            return true;
        if (node.TryGetProperty("decl", out tag) && tag.ValueKind == JsonValueKind.Object &&
            GetString(tag, "kind") is "EnumDecl" or "RecordDecl")
            return true;
        tag = default;
        return false;
    }

    private static string GetFunctionReturnSpelling(string functionSpelling, out bool unspecifiedParameters)
    {
        unspecifiedParameters = false;
        var text = CTypeSpellingParser.StripTopLevelAttributes(functionSpelling);
        var start = CTypeSpellingParser.FindFunctionParameterStart(text);
        if (start <= 0)
            return text.Trim();

        var end = CTypeSpellingParser.FindClosingParenthesis(text, start);
        if (end < 0)
            return text.Trim();

        // Remove only the declared function's parameters. The remaining
        // spelling may itself describe multiple returned function pointers.
        unspecifiedParameters = string.IsNullOrWhiteSpace(text[(start + 1)..end]);
        return text.Remove(start, end - start + 1).Trim();
    }

    private static Documentation? ExtractDocumentation(JsonElement node)
    {
        if (!node.TryGetProperty("inner", out var inner) || inner.ValueKind != JsonValueKind.Array)
            return null;

        var full = inner.EnumerateArray().FirstOrDefault(x => GetString(x, "kind") == "FullComment");
        if (full.ValueKind == JsonValueKind.Undefined)
            return null;

        var paragraphs = new List<string>();
        if (full.TryGetProperty("inner", out var blocks) && blocks.ValueKind == JsonValueKind.Array)
        {
            foreach (var block in blocks.EnumerateArray())
            {
                var parts = new List<string>();
                CollectCommentText(block, parts);
                var paragraph = NormalizeWhitespace(string.Join(" ", parts));
                if (!string.IsNullOrWhiteSpace(paragraph))
                    paragraphs.Add(paragraph);
            }
        }

        if (paragraphs.Count == 0)
            return null;
        // Section separators in stb-style headers are not API documentation.
        paragraphs = paragraphs.Where(x => x.Any(char.IsLetterOrDigit)).ToList();
        if (paragraphs.Count == 0)
            return null;
        return new Documentation(paragraphs[0], paragraphs.Count > 1 ? string.Join("\n\n", paragraphs.Skip(1)) : null);
    }

    private static void CollectCommentText(JsonElement node, List<string> parts)
    {
        if (GetString(node, "kind") == "TextComment")
        {
            var text = GetString(node, "text");
            if (!string.IsNullOrWhiteSpace(text))
                parts.Add(text!);
        }

        if (node.TryGetProperty("inner", out var inner) && inner.ValueKind == JsonValueKind.Array)
            foreach (var child in inner.EnumerateArray())
                CollectCommentText(child, parts);
    }

    private static string NormalizeWhitespace(string value)
        => string.Join(" ", value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private SourceLocation? GetLocation(JsonElement node)
    {
        if (!node.TryGetProperty("loc", out var loc) || loc.ValueKind != JsonValueKind.Object)
            return null;
        var line = GetInt(loc, "line") ?? 0;
        var col = GetInt(loc, "col") ?? 0;
        var file = ResolveFile(node, _declarationFile) ?? _mainFile;
        return new SourceLocation(file, line, col);
    }

    private static int? TryReadAlignment(JsonElement node)
    {
        var value = FindConstantValue(node);
        return int.TryParse(value, out var alignment) ? alignment : null;
    }

    /// <summary>
    /// Reads the evaluated width, not constants belonging to field attributes.
    /// Zero is a real alignment barrier; unavailable width remains null.
    /// </summary>
    private static int? TryReadBitFieldWidth(JsonElement node)
    {
        if (!node.TryGetProperty("inner", out var children) || children.ValueKind != JsonValueKind.Array)
            return null;

        foreach (var child in children.EnumerateArray())
        {
            if (GetString(child, "kind") != "ConstantExpr")
                continue;

            var value = GetString(child, "value");
            return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var width) ? width : null;
        }

        return null;
    }

    private static string? FindConstantValue(JsonElement node)
    {
        if (node.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.String)
            return value.GetString();
        if (node.TryGetProperty("inner", out var inner) && inner.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in inner.EnumerateArray())
            {
                var nested = FindConstantValue(child);
                if (nested is not null)
                    return nested;
            }
        }
        return null;
    }

    private static IEnumerable<JsonElement> EnumerateDescendants(JsonElement array)
    {
        foreach (var node in array.EnumerateArray())
        {
            yield return node;
            if (node.TryGetProperty("inner", out var inner) && inner.ValueKind == JsonValueKind.Array)
                foreach (var nested in EnumerateDescendants(inner))
                    yield return nested;
        }
    }

    private string? ResolveFile(JsonElement node, string? currentFile)
    {
        var explicitFile = GetNestedString(node, "loc", "file")
            ?? GetNestedString(node, "range", "begin", "file")
            ?? GetNestedString(node, "range", "end", "file");
        return string.IsNullOrWhiteSpace(explicitFile) ? currentFile : NormalizePath(explicitFile!);
    }

    private bool IsSelectedHeader(string? file)
    {
        return file is not null && _selectedHeaders.Contains(file);
    }

    private bool IsMainFile(string? file)
        => !string.IsNullOrWhiteSpace(file) && string.Equals(NormalizePath(file!), _mainFile, PathComparison());

    private static StringComparison PathComparison()
        => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static string NormalizePath(string path)
    {
        try { return Path.GetFullPath(path); }
        catch { return path; }
    }

    private static string? GetTypeSpelling(JsonElement node)
    {
        if (!node.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.Object)
            return null;
        return GetString(type, "qualType");
    }

    private static string? GetString(JsonElement node, string name)
        => node.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool GetBool(JsonElement node, string name)
        => node.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static int? GetInt(JsonElement node, string name)
        => node.TryGetProperty(name, out var value) && value.TryGetInt32(out var result) ? result : null;

    private static string? GetNestedString(JsonElement node, params string[] path)
    {
        var current = node;
        foreach (var part in path)
        {
            if (!current.TryGetProperty(part, out current))
                return null;
        }
        return current.ValueKind == JsonValueKind.String ? current.GetString() : null;
    }
}
