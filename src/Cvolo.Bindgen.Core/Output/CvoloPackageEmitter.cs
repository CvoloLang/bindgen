using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Metadata;
using Cvolo.Bindgen.Core.Models.Types;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Mapping;
using Cvolo.Bindgen.Core.Naming;
using Cvolo.Bindgen.Core.Pipeline;
using Cvolo.Bindgen.Core.Profiles;

namespace Cvolo.Bindgen.Core.Output;

public sealed partial class CvoloPackageEmitter
{
    public OutputPackage Emit(BindingModel model, BindingRequest request, BindingProfile profile, DiagnosticBag diagnostics)
    {
        return Emit(model, request, profile, diagnostics, null);
    }

    internal OutputPackage Emit(BindingModel model, BindingRequest request, BindingProfile profile, DiagnosticBag diagnostics, NativeApiContract? contract)
    {
        var nativeModel = model;
        if (model.SourceKind == "clang")
            model = InlineCallbackLowering.Lower(model);

        profile = WithCollisionSafeNames(model, request, profile);

        var output = new OutputPackage();
        var layout = profile.OutputLayout;

        output.Add(layout.ProjectFile(request), EmitProject(request));
        output.Add(layout.MetadataFile(request), EmitMetadata(model, request));
        var types = EmitTypes(model, request, profile, diagnostics);
        output.Add(layout.TypesFile(request), types.Public);
        if (!string.IsNullOrWhiteSpace(types.Internal))
            output.Add(layout.NativeTypesFile(request), types.Internal);
        output.Add(layout.ConstantsFile(request), EmitConstants(model, request, profile, diagnostics));
        output.Add(layout.NativeFile(request), EmitNative(model, request, profile, diagnostics));

        if (request.EmitWrappers)
        {
            output.Add(layout.ApiFile(request), EmitApi(model, request, profile, diagnostics));
            var helperNames = CollectResourceHelperNames(model, profile);

            if (contract is not null && (contract.OwnedOutputs.Count != 0 || contract.OwnedReturns.Count != 0))
            {
                var ownership = EmitOwnershipSlots(model, request, profile, diagnostics, contract, helperNames);
                if (ownership is not null)
                    output.Add("ownership-slots.cvl", ownership);
            }

            if (contract is not null && contract.BorrowedReturns.Count != 0)
            {
                var borrowedBytes = EmitBorrowedBytes(model, request, profile, diagnostics, contract, helperNames);
                if (borrowedBytes is not null)
                    output.Add("borrowed-bytes.cvl", borrowedBytes);
            }

            if (request.TypedHandles && !diagnostics.HasErrors)
            {
                var handles = EmitTypedHandles(model, request, profile, diagnostics, helperNames, contract);
                if (handles is not null)
                    output.Add("typed-handles.cvl", handles);
            }
        }

        var loader = profile.Loader.Build(model, request, profile.Naming, profile.TypeMapper, diagnostics);
        if (!string.IsNullOrWhiteSpace(loader))
            output.Add(layout.LoaderFile(request), loader!);

        if (request.PreviewLayout && model.Metadata.ContainsKey("layout.preview"))
        {
            output.Add("layout-checks.cvl.txt", NativeLayoutCheckEmitter.Emit(model, request, profile.Naming));
        }

        if (request.EmitModelJson)
        {
            var json = BindingModelJsonSerializer.Serialize(nativeModel, request.InputPath);
            output.Add("binding-model.json", json);
        }

        return output;
    }

    private static string EmitProject(BindingRequest request)
    {
        var packageId = request.PackageId ?? "Cvolo." + request.Namespace;
        return $"""
<Project Sdk="Cvolo.Sdk">
  <PropertyGroup>
    <OutputType>Library</OutputType>
    <AssemblyName>{XmlEscape(packageId)}</AssemblyName>
    <PackageId>{XmlEscape(packageId)}</PackageId>
    <Version>0.1.0</Version>
  </PropertyGroup>
</Project>
""";
    }

    private static string EmitMetadata(BindingModel model, BindingRequest request)
    {
        var writer = Header(request, "Binding target metadata.");
        writer.Line($"namespace {request.Namespace};");
        writer.Line();

        if (model.Metadata.TryGetValue("layout.preview", out var preview))
        {
            writer.Line($"// Layout: {preview}");
            writer.Line("// This package is an unverified source preview, not a native ABI guarantee.");
            writer.Line();
        }

        if (model.Metadata.TryGetValue("version.major", out var major))
            writer.Line($"public global int TargetVersionMajor = {major};");
        if (model.Metadata.TryGetValue("version.minor", out var minor))
            writer.Line($"public global int TargetVersionMinor = {minor};");
        if (model.Metadata.TryGetValue("sizeof.pointer", out var pointerSize))
            writer.Line($"public global int NativePointerSize = {pointerSize};");
        if (model.Metadata.TryGetValue("sizeof.long", out var longSize))
            writer.Line($"public global int NativeLongSize = {longSize};");

        if (!model.Metadata.ContainsKey("version.major") &&
            !model.Metadata.ContainsKey("sizeof.pointer") &&
            !model.Metadata.ContainsKey("sizeof.long"))
        {
            writer.Line("// No numeric target metadata was produced by this source frontend.");
        }

        if (model.Metadata.TryGetValue("selection.symbols", out var symbols))
        {
            writer.Line();
            writer.Line("// Explicit native symbol selection (not the complete library API):");
            writer.Line($"// {symbols}");
        }

        if (model.Metadata.TryGetValue("api", out var api) ||
            model.Metadata.TryGetValue("profile", out _) ||
            model.Metadata.TryGetValue("target", out _))
        {
            writer.Line();
            writer.Line($"// api: {api ?? "n/a"}");
            if (model.Metadata.TryGetValue("profile", out var profile))
                writer.Line($"// profile: {profile}");
            if (model.Metadata.TryGetValue("target", out var target))
                writer.Line($"// target: {target}");
        }

        return writer.ToString();
    }

    private static (string Public, string Internal) EmitTypes(BindingModel model, BindingRequest request, BindingProfile profile, DiagnosticBag diagnostics)
    {
        var publicWriter = Header(request, "Public native ABI types.");
        publicWriter.Line($"namespace {request.Namespace};");
        publicWriter.Line();
        var internalWriter = Header(request, "Internal native ABI types.");
        internalWriter.Line($"using {request.Namespace};");
        internalWriter.Line();
        internalWriter.Line($"namespace {request.Namespace}.Native;");
        internalWriter.Line();
        var typeVisibility = new PublicTypeReachability(model);
        var writer = publicWriter;
        var internalCount = 0;
        var previewLayout = request.PreviewLayout && model.Metadata.ContainsKey("layout.preview");
        if (previewLayout)
        {
            publicWriter.Line("// INC 11.9 source preview: native storage and SDK support are not verified.");
            publicWriter.Line();
            internalWriter.Line("// INC 11.9 source preview: native storage and SDK support are not verified.");
            internalWriter.Line();
        }

        // A default Layout directive selects sequential order under INC 11.9,
        // rather than the compiler's automatic layout optimization.
        void EmitRecordLayout(bool packed, int? alignment, bool pragmaPacking, NativeLayoutDirective? directive)
        {
            if (!previewLayout)
            {
                if (packed || alignment is not null || pragmaPacking || directive is { IsExplicit: true })
                    diagnostics.Error(DiagnosticIds.UnsupportedLayout, "Custom native record layout requires explicit preview mode.");

                return;
            }

            var arguments = new List<string>();
            if (directive is { IsExplicit: true })
                arguments.Add("LayoutKind.Explicit");
            if (directive?.Pack is long pack)
                arguments.Add($"Pack = {pack.ToString(CultureInfo.InvariantCulture)}");
            if (directive?.Align is long align)
                arguments.Add($"Align = {align.ToString(CultureInfo.InvariantCulture)}");
            if (directive?.Size is long size)
                arguments.Add($"Size = {size.ToString(CultureInfo.InvariantCulture)}");

            writer.Line(arguments.Count == 0 ? "[Layout]" : $"[Layout({string.Join(", ", arguments)})]");
        }

        void SelectWriter(BindingDeclaration declaration)
        {
            var isPublic = typeVisibility.Visibility(declaration) == "public";
            writer = isPublic ? publicWriter : internalWriter;
            if (!isPublic) internalCount++;
        }

        void EmitCallback(CallbackDeclaration callback)
        {
            SelectWriter(callback);
            writer.Documentation(callback.Documentation, $"Native callback type {callback.NativeName}.");
            var returnType = NativeAbiTypeLowering.Map(callback.ReturnType, model, profile.TypeMapper, TypeUsage.Return, diagnostics);
            var parameters = callback.Parameters.Select(p =>
                $"{NativeAbiTypeLowering.Map(p.Type, model, profile.TypeMapper, TypeUsage.Parameter, diagnostics).Text} {profile.Naming.Parameter(p)}");
            writer.Line($"{typeVisibility.Visibility(callback)} unsafe \"{Convention(callback.CallingConvention)}\" delegate {returnType.Text} {profile.Naming.Callback(callback)}({string.Join(", ", parameters)});");
            writer.Line();
        }

        void EmitStruct(StructDeclaration record)
        {
            SelectWriter(record);
            if (record.IsOpaque)
            {
                writer.Line($"// Opaque native type {record.NativeName}; pointer uses lower to void* in this binding version.");
                return;
            }

            writer.Documentation(record.Documentation, $"Native struct {record.NativeName}.");
            EmitRecordLayout(record.IsPacked, record.ExplicitAlignment, record.HasPragmaPacking, record.PreviewLayout);
            var mappedFields = record.Fields
                .Select(field => (Field: field, Type: profile.TypeMapper.Map(field.Type, model, TypeUsage.Field, diagnostics)))
                .ToArray();
            // Cvolo permits pointer fields in a struct without an unsafe modifier.
            // `public unsafe struct` is not part of the language grammar.
            writer.Line($"{typeVisibility.Visibility(record)} struct {profile.Naming.Type(record)}");
            writer.Line("{");
            foreach (var field in mappedFields)
            {
                if (previewLayout && record.PreviewLayout is { IsExplicit: true })
                {
                    // Native names identify the measured field even after
                    // emitted naming and callback signature lowering.
                    var offset = record.NativeLayout!.Fields.Single(member => member.Name == field.Field.Name).Offset;
                    writer.Line($"    [FieldOffset({offset.ToString(CultureInfo.InvariantCulture)})]");
                }

                writer.Line($"    {typeVisibility.Visibility(record)} {field.Type.Text} {profile.Naming.Field(field.Field)};");
            }
            writer.Line("}");
            writer.Line();
        }

        void EmitUnion(UnionDeclaration union)
        {
            SelectWriter(union);
            if (union.IsOpaque)
            {
                writer.Line($"// Opaque native union {union.NativeName}; pointer uses lower to void* in this binding version.");
                return;
            }

            writer.Documentation(union.Documentation, $"Native union {union.NativeName}.");
            EmitRecordLayout(union.IsPacked, union.ExplicitAlignment, union.HasPragmaPacking, union.PreviewLayout);
            writer.Line($"{typeVisibility.Visibility(union)} unsafe union {profile.Naming.Type(union)}");
            writer.Line("{");
            foreach (var field in union.Fields)
            {
                var mapped = profile.TypeMapper.Map(field.Type, model, TypeUsage.Field, diagnostics);
                writer.Line($"    {mapped.Text} {profile.Naming.Field(field)};");
            }
            writer.Line("}");
            writer.Line();
        }

        void EmitEnum(EnumDeclaration @enum)
        {
            SelectWriter(@enum);
            writer.Documentation(@enum.Documentation, $"Native enum {@enum.NativeName}.");
            var storage = profile.TypeMapper.Map(@enum.StorageType, model, TypeUsage.Field, diagnostics).Text;
            writer.Line($"{typeVisibility.Visibility(@enum)} enum {profile.Naming.Type(@enum)} : {storage}");
            writer.Line("{");
            for (var i = 0; i < @enum.Values.Count; i++)
            {
                var item = @enum.Values[i];
                var comma = i + 1 == @enum.Values.Count ? string.Empty : ",";
                var value = string.IsNullOrWhiteSpace(item.Value) ? string.Empty : " = " + NormalizeLiteral(item.Value!);
                writer.Line($"    {CvoloIdentifier.PascalCase(item.Name)}{value}{comma}");
            }
            writer.Line("}");
            writer.Line();
        }

        void EmitAlias(AliasDeclaration alias)
        {
            SelectWriter(alias);
            var mapped = profile.TypeMapper.Map(alias.TargetType, model, TypeUsage.Alias, diagnostics);
            writer.Documentation(alias.Documentation, $"Native type alias {alias.NativeName}.");
            // Cvolo type aliases currently have no visibility modifier in the grammar.
            writer.Line($"alias {profile.Naming.Type(alias)} = {mapped.Text};");
            writer.Line();
        }

        foreach (var declaration in NativeTypeEmissionOrder.Sort(model, diagnostics))
        {
            switch (declaration)
            {
                case CallbackDeclaration callback:
                    EmitCallback(callback);
                    break;
                case StructDeclaration record:
                    EmitStruct(record);
                    break;
                case UnionDeclaration union:
                    EmitUnion(union);
                    break;
                case EnumDeclaration enumeration:
                    EmitEnum(enumeration);
                    break;
                case AliasDeclaration alias:
                    EmitAlias(alias);
                    break;
            }
        }

        return (publicWriter.ToString(), internalCount > 0 ? internalWriter.ToString() : string.Empty);
    }

    private static string EmitConstants(BindingModel model, BindingRequest request, BindingProfile profile, DiagnosticBag diagnostics)
    {
        var writer = Header(request, "Native constants.");
        writer.Line($"namespace {request.Namespace};");
        writer.Line();

        var constants = DistinctByName(model.Constants).ToArray();
        var byName = constants.ToDictionary(x => x.NativeName, StringComparer.Ordinal);

        foreach (var constant in constants)
        {
            if (constant.Documentation is { Summary: { Length: > 0 } })
                writer.Documentation(constant.Documentation, $"Native constant {constant.NativeName}.");
            var type = constant.Type is PrimitiveType
                ? profile.TypeMapper.Map(constant.Type, model, TypeUsage.Constant, diagnostics).Text
                : constant.EvaluatedValue is { } evaluated && evaluated.StartsWith('"')
                    ? "string"
                    : InferConstantType(constant, byName, new HashSet<string>(StringComparer.Ordinal));
            // Global initializers cannot reference another global in Cvolo.
            // Fold C macro aliases through to literal values, including bitwise combinations.
            if (!NativeConstantResolver.TryResolve(constant, byName, type, out var value, out var error))
            {
                diagnostics.Warning(DiagnosticIds.UnsupportedMacro,
                    $"Constant '{constant.NativeName}' skipped: {error}", constant.Location);
                continue;
            }
            var name = profile.Naming.Constant(constant);
            if (type == "string")
            {
                // The alpha SDK cannot initialize string globals with a
                // literal (CVL2405). Return the text through a function
                // rather than inventing native storage or a mutable global.
                writer.Line($"public string {name}()");
                writer.Line("{");
                writer.Line($"    return {value};");
                writer.Line("}");
            }
            else
            {
                writer.Line($"public global {type} {name} = {value};");
            }
            writer.Line();
        }

        return writer.ToString();
    }

    private static string EmitNative(BindingModel model, BindingRequest request, BindingProfile profile, DiagnosticBag diagnostics)
    {
        var writer = Header(request, "Raw native ABI surface. Do not use directly unless you need exact native signatures.");
        writer.Line($"using {request.Namespace};");
        writer.Line();
        writer.Line($"namespace {request.Namespace}.Native;");
        writer.Line();

        var functions = DistinctByName(model.Functions).ToArray();
        var globals = DistinctByName(model.Globals).ToArray();
        var support = profile.Loader.BuildNativeSupport(model, request, profile.Naming, profile.TypeMapper, diagnostics);
        if (!string.IsNullOrWhiteSpace(support))
        {
            foreach (var line in support!.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
                writer.Line(line);
            writer.Line();
        }

        if (profile.Loader.HasLoader)
        {
            foreach (var group in functions.GroupBy(x => x.CallingConvention))
            {
                writer.Line($"unsafe \"{Convention(group.Key)}\"");
                writer.Line("{");
                foreach (var function in group)
                {
                    var signature = NativeDelegateSignature(function, model, profile, diagnostics);
                    writer.Line($"    {(request.EmitWrappers ? "internal" : "public")} delegate {signature};");
                }
                writer.Line("}");
                writer.Line();
            }

            foreach (var function in functions)
            {
                writer.Line($"{(request.EmitWrappers ? "internal" : "public")} global var {profile.Naming.ProcedureType(function)} {profile.Naming.NativeFunction(function)};");
            }
        }
        else
        {
            var library = request.LibraryName;
            if (string.IsNullOrWhiteSpace(library))
                library = profile.Id == "vulkan" ? "vulkan" : Path.GetFileNameWithoutExtension(request.InputPath);

            foreach (var group in functions.GroupBy(x => x.CallingConvention))
            {
                writer.Line(LibraryImportAttribute(library!, request));
                writer.Line($"extern \"{Convention(group.Key)}\"");
                writer.Line("{");
                foreach (var function in group)
                {
                    var rawName = profile.Naming.NativeFunction(function);
                    if (!string.Equals(rawName, function.NativeName, StringComparison.Ordinal))
                        writer.Line($"    [ImportName(\"{EscapeString(function.NativeName)}\")]");

                    var ret = NativeAbiTypeLowering.Map(function.ReturnType, model, profile.TypeMapper, TypeUsage.Return, diagnostics).Text;
                    var parameters = function.Parameters.Select(p =>
                        $"{NativeAbiTypeLowering.Map(p.Type, model, profile.TypeMapper, TypeUsage.Parameter, diagnostics).Text} {profile.Naming.Parameter(p)}").ToList();
                    if (function.IsVariadic)
                        parameters.Add("...");

                    // Variadic functions have no forwarding wrapper, so the raw import is their public API.
                    var visibility = request.EmitWrappers && !function.IsVariadic ? "internal" : "public";
                    writer.Line($"    {visibility} {ret} {rawName}({string.Join(", ", parameters)});");
                }
                writer.Line("}");
                writer.Line();
            }

            if (globals.Length != 0)
            {
                writer.Line(LibraryImportAttribute(library!, request));
                writer.Line("extern \"C\"");
                writer.Line("{");
                foreach (var global in globals)
                {
                    var rawName = profile.Naming.Type(global);
                    if (!string.Equals(rawName, global.NativeName, StringComparison.Ordinal))
                        writer.Line($"    [ImportName(\"{EscapeString(global.NativeName)}\")]");

                    var type = profile.TypeMapper.Map(global.Type, model, TypeUsage.Field, diagnostics).Text;
                    var mutable = global.IsReadOnly ? string.Empty : "var ";
                    writer.Line($"    public global {mutable}{type} {rawName};");
                }

                writer.Line("}");
                writer.Line();
            }
        }

        return writer.ToString();
    }

    private static string EmitApi(BindingModel model, BindingRequest request, BindingProfile profile, DiagnosticBag diagnostics)
    {
        var writer = Header(request, "Thin public wrappers over the raw native ABI.");
        writer.Line($"namespace {request.Namespace};");
        writer.Line();

        foreach (var function in DistinctByName(model.Functions))
        {
            if (function.IsVariadic)
            {
                diagnostics.Warning(DiagnosticIds.VariadicWrapperSkipped,
                    $"Public wrapper for variadic function '{function.NativeName}' was skipped; the raw Native declaration is still generated.", function.Location);
                continue;
            }

            writer.Documentation(function.Documentation, $"Calls {function.NativeName}.");
            if (NativePointerShape.ContainsNestedPointer(function.ReturnType, model) || function.Parameters.Any(p => NativePointerShape.ContainsNestedPointer(p.Type, model)))
                writer.Line("/// <remarks>Nested native pointers are represented as nint* (pointer-sized address slots). Cast individual addresses explicitly.</remarks>");

            var ret = profile.TypeMapper.Map(function.ReturnType, model, TypeUsage.Return, diagnostics);
            var mappedParameters = function.Parameters
                .Select(p => (Parameter: p, Type: profile.TypeMapper.Map(p.Type, model, TypeUsage.Parameter, diagnostics)))
                .ToArray();
            // Integer <-> enum casts are explicit in Cvolo. The direct integer-to-enum
            // cast must be emitted in an unsafe context (safe casts return Option<Enum>).
            var hasEnumReturn = NativeAbiTypeLowering.IsByValueEnum(function.ReturnType, model);
            var hasEnumArguments = function.Parameters.Any(p => NativeAbiTypeLowering.IsByValueEnum(p.Type, model));
            var requiresUnsafe = hasEnumReturn || hasEnumArguments ||
                profile.Safety.RequiresUnsafe(function, ret, mappedParameters.Select(x => x.Type).ToArray());

            // Native calls require the existing unsafe-body contract even
            // for scalar signatures. The alpha's syntax-only scanner can
            // report CVL1001 because it does not recognize native calls.
            if (!requiresUnsafe)
                writer.Line("[UnsafeBody]");

            var declarationParameters = mappedParameters.Select(x => $"{x.Type.Text} {profile.Naming.Parameter(x.Parameter)}");
            writer.Line($"public {(requiresUnsafe ? "unsafe " : string.Empty)}{ret.Text} {profile.Naming.Function(function)}({string.Join(", ", declarationParameters)})");
            writer.Line("{");
            var callParameters = string.Join(", ", function.Parameters.Select(p =>
            {
                var name = profile.Naming.Parameter(p);
                if (!NativeAbiTypeLowering.IsByValueEnum(p.Type, model))
                    return name;
                var nativeType = NativeAbiTypeLowering.Map(p.Type, model, profile.TypeMapper, TypeUsage.Parameter, diagnostics).Text;
                return $"({nativeType}){name}";
            }));
            var call = $"{request.Namespace}.Native.{profile.Naming.NativeFunction(function)}({callParameters})";
            if (ret.Text == "void")
                writer.Line($"    {call};");
            else if (hasEnumReturn)
                writer.Line($"    return ({ret.Text}){call};");
            else
                writer.Line($"    return {call};");
            writer.Line("}");
            writer.Line();
        }

        return writer.ToString();
    }

    private static string NativeDelegateSignature(FunctionDeclaration function, BindingModel model, BindingProfile profile, DiagnosticBag diagnostics)
    {
        var ret = NativeAbiTypeLowering.Map(function.ReturnType, model, profile.TypeMapper, TypeUsage.Return, diagnostics).Text;
        var parameters = function.Parameters.Select(p =>
            $"{NativeAbiTypeLowering.Map(p.Type, model, profile.TypeMapper, TypeUsage.Parameter, diagnostics).Text} {profile.Naming.Parameter(p)}");
        return $"{ret} {profile.Naming.ProcedureType(function)}({string.Join(", ", parameters)})";
    }

    private static CvoloCodeWriter Header(BindingRequest request, string description)
    {
        var writer = new CvoloCodeWriter();
        writer.Line("// <auto-generated />");
        writer.Line($"// {description}");
        writer.Line($"// Source: {Path.GetFileName(request.InputPath)}");
        writer.Line();
        return writer;
    }

    private static IEnumerable<T> DistinctByName<T>(IEnumerable<T> declarations) where T : BindingDeclaration
        => declarations.GroupBy(x => x.NativeName, StringComparer.Ordinal).Select(x => x.First());

    private static BindingProfile WithCollisionSafeNames(BindingModel model, BindingRequest request, BindingProfile profile)
    {
        var naming = BuildCollisionSafeNaming(model, request, profile);
        var mapper = profile.TypeMapper is CAbiTypeMapper
            ? new CAbiTypeMapper(naming)
            : profile.TypeMapper;
        return profile with { Naming = naming, TypeMapper = mapper };
    }

    /// <summary>
    /// Allocates emitted identifiers independently in the public and native
    /// namespaces. Existing type names take precedence over functions and
    /// constants; native import symbols are never changed.
    /// </summary>
    private static CollisionSafeNamingPolicy BuildCollisionSafeNaming(BindingModel model, BindingRequest request, BindingProfile profile)
    {
        var naming = profile.Naming;
        var visibility = new PublicTypeReachability(model);
        var publicNames = new HashSet<string>(StringComparer.Ordinal);
        var nativeNames = new HashSet<string>(StringComparer.Ordinal);
        var declarationNames = new Dictionary<BindingDeclaration, string>();
        var nativeFunctions = new Dictionary<FunctionDeclaration, string>();
        var procedures = new Dictionary<FunctionDeclaration, string>();

        foreach (var (key, name) in new[]
        {
            ("version.major", "TargetVersionMajor"),
            ("version.minor", "TargetVersionMinor"),
            ("sizeof.pointer", "NativePointerSize"),
            ("sizeof.long", "NativeLongSize")
        })
        {
            if (model.Metadata.ContainsKey(key))
            {
                publicNames.Add(name);
            }
        }

        if (profile.Id == "opengl")
        {
            publicNames.Add("Load");
            publicNames.Add("IsLoaded");
            nativeNames.Add("ProcAddressLoader");
        }

        foreach (var declaration in NativeTypeEmissionOrder.CollectDeclarations(model))
        {
            if (declaration is StructDeclaration { IsOpaque: true } or UnionDeclaration { IsOpaque: true })
                continue;

            var used = visibility.Visibility(declaration) == "public" ? publicNames : nativeNames;
            var baseName = declaration is CallbackDeclaration callback ? naming.Callback(callback) : naming.Type(declaration);
            declarationNames[declaration] = UniqueTypeName(baseName, TypeCollisionSuffix(declaration), used);
        }

        var functions = DistinctByName(model.Functions).ToArray();
        foreach (var function in functions)
        {
            if (request.EmitWrappers && !function.IsVariadic)
            {
                declarationNames[function] = UniqueTypeName(naming.Function(function), "Function", publicNames);
            }

            nativeFunctions[function] = UniqueTypeName(naming.NativeFunction(function), "Function", nativeNames);
        }

        if (profile.Loader.HasLoader)
        {
            foreach (var function in functions)
            {
                procedures[function] = UniqueTypeName(naming.ProcedureType(function), "Delegate", nativeNames);
            }
        }

        foreach (var global in DistinctByName(model.Globals))
        {
            declarationNames[global] = UniqueTypeName(naming.Type(global), "Global", nativeNames);
        }

        foreach (var constant in DistinctByName(model.Constants))
        {
            declarationNames[constant] = UniqueTypeName(naming.Constant(constant), "Constant", publicNames);
        }

        return new CollisionSafeNamingPolicy(naming, declarationNames, nativeFunctions, procedures);
    }

    private static string UniqueTypeName(string baseName, string suffix, HashSet<string> used)
    {
        if (used.Add(baseName))
            return baseName;

        var candidate = baseName + suffix;
        if (used.Add(candidate))
            return candidate;

        for (var i = 2; ; i++)
        {
            candidate = baseName + suffix + i.ToString(CultureInfo.InvariantCulture);
            if (used.Add(candidate))
                return candidate;
        }
    }

    private static string TypeCollisionSuffix(BindingDeclaration declaration) => declaration switch
    {
        CallbackDeclaration => "Callback",
        StructDeclaration => "Struct",
        UnionDeclaration => "Union",
        EnumDeclaration => "Enum",
        AliasDeclaration => "Alias",
        _ => "Type"
    };

    private sealed class CollisionSafeNamingPolicy(INamingPolicy inner, IReadOnlyDictionary<BindingDeclaration, string> names,
        IReadOnlyDictionary<FunctionDeclaration, string> nativeFunctions, IReadOnlyDictionary<FunctionDeclaration, string> procedures) : INamingPolicy
    {
        public string Function(FunctionDeclaration declaration)
        {
            return names.TryGetValue(declaration, out var name) ? name : inner.Function(declaration);
        }

        public string NativeFunction(FunctionDeclaration declaration)
        {
            return nativeFunctions.TryGetValue(declaration, out var name) ? name : inner.NativeFunction(declaration);
        }

        public string ProcedureType(FunctionDeclaration declaration)
        {
            return procedures.TryGetValue(declaration, out var name) ? name : inner.ProcedureType(declaration);
        }

        public string Constant(ConstantDeclaration declaration)
        {
            return names.TryGetValue(declaration, out var name) ? name : inner.Constant(declaration);
        }

        public string Type(BindingDeclaration declaration)
        {
            return names.TryGetValue(declaration, out var name) ? name : inner.Type(declaration);
        }

        public string Parameter(Parameter parameter)
        {
            return inner.Parameter(parameter);
        }

        public string Field(Field field)
        {
            return inner.Field(field);
        }

        public string Callback(CallbackDeclaration declaration)
        {
            return names.TryGetValue(declaration, out var name) ? name : inner.Callback(declaration);
        }
    }

    private static string Convention(CallingConvention convention) => convention == CallingConvention.System ? "system" : "C";

    private static string InferConstantType(ConstantDeclaration constant, IReadOnlyDictionary<string, ConstantDeclaration> byName, HashSet<string> active)
    {
        if (!active.Add(constant.NativeName)) return "int";
        var value = constant.Value.Trim();
        if (value.StartsWith('"'))
            return "string";

        if (value.StartsWith('\''))
            return "char";

        var symbolic = IdentifierRegex().Matches(constant.Value)
            .Select(m => m.Value)
            .Where(name => byName.ContainsKey(name) && name != constant.NativeName)
            .ToArray();
        // Symbol aliases (and bitwise combinations of aliases) carry the base constant type.
        if (symbolic.Length > 0 && symbolic.Length == IdentifierRegex().Matches(constant.Value).Count)
            return InferConstantType(byName[symbolic[0]], byName, active);
        if (constant.Type is PrimitiveType primitive)
        {
            return primitive.Kind switch
            {
                PrimitiveKind.Bool => "bool",
                PrimitiveKind.SByte => "sbyte",
                PrimitiveKind.Byte => "byte",
                PrimitiveKind.Short => "short",
                PrimitiveKind.UShort => "ushort",
                PrimitiveKind.Int => "int",
                PrimitiveKind.UInt => "uint",
                PrimitiveKind.Long => "long",
                PrimitiveKind.ULong => "ulong",
                PrimitiveKind.LongLong => "long",
                PrimitiveKind.ULongLong => "ulong",
                PrimitiveKind.Float => "float",
                PrimitiveKind.Double => "double",
                PrimitiveKind.Char => "char",
                _ => "uint"
            };
        }

        // Detect hexadecimal integer literals BEFORE checking F/f floating suffixes.
        // In 0x0002000F the final 'F' is a hexadecimal digit, not a float suffix.
        // We also preserve explicitly wide/unsigned integer suffixes.
        if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            var clean = value[2..].TrimEnd('u', 'U', 'l', 'L');
            if (ulong.TryParse(clean, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var parsed))
            {
                if (value.EndsWith("UL", StringComparison.OrdinalIgnoreCase) ||
                    value.EndsWith("ULL", StringComparison.OrdinalIgnoreCase) ||
                    value.EndsWith("LLU", StringComparison.OrdinalIgnoreCase) ||
                    parsed > uint.MaxValue)
                    return "ulong";
                if (value.EndsWith('L') || value.EndsWith('l'))
                    return "long";
                return "uint";
            }
        }
        if (value.EndsWith("UL", StringComparison.OrdinalIgnoreCase) || value.EndsWith("ULL", StringComparison.OrdinalIgnoreCase) ||
            value.EndsWith("LLU", StringComparison.OrdinalIgnoreCase))
            return "ulong";
        if (value.EndsWith('L') || value.EndsWith('l')) return "long";
        if (value.EndsWith('F') || value.EndsWith('f')) return "float";
        if (Regex.IsMatch(value, @"^[+-]?(?:[0-9]+\.[0-9]*|[0-9]+[eE][+-]?[0-9]+)")) return "double";
        if (value.StartsWith('-')) return "int";
        return "int";
    }

    private static string NormalizeLiteral(string value)
    {
        var result = value.Trim();
        result = result.Replace("ULL", "UL", StringComparison.OrdinalIgnoreCase)
            .Replace("LLU", "UL", StringComparison.OrdinalIgnoreCase)
            .Replace("LL", "L", StringComparison.OrdinalIgnoreCase);
        return result;
    }

    /// <summary>
    /// Cvolo's linker resolves win:/linux:/mac: paths relative to the consuming
    /// executable project directory, not relative to the generated package.
    /// A bare library name alone would become -l&lt;name&gt; (glfw3.lib on Windows).
    /// </summary>
    private static string LibraryImportAttribute(string library, BindingRequest request)
    {
        var arguments = new List<string> { $"\"{EscapeString(library)}\"" };
        if (!string.IsNullOrWhiteSpace(request.LibraryWinPath))
            arguments.Add($"win: \"{EscapeString(request.LibraryWinPath)}\"");
        if (!string.IsNullOrWhiteSpace(request.LibraryLinuxPath))
            arguments.Add($"linux: \"{EscapeString(request.LibraryLinuxPath)}\"");
        if (!string.IsNullOrWhiteSpace(request.LibraryMacPath))
            arguments.Add($"mac: \"{EscapeString(request.LibraryMacPath)}\"");
        return $"[LibraryImport({string.Join(", ", arguments)})]";
    }

    private static string EscapeString(string value) => value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
    private static string XmlEscape(string value) => System.Security.SecurityElement.Escape(value) ?? value;

    [GeneratedRegex(@"\b[A-Za-z_][A-Za-z0-9_]*\b")]
    private static partial Regex IdentifierRegex();
}
