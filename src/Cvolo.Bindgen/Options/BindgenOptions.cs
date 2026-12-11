using System.CommandLine;
using Cvolo.Bindgen.Core.Pipeline;

namespace Cvolo.Bindgen.Options;

internal sealed class BindgenOptions
{
    public Argument<string> Input { get; } = new("input") { Description = "Input .h/.hpp or Khronos registry .xml file." };
    public Option<string> Output { get; } = new("--out") { Description = "Output directory." };
    public Option<string> Source { get; } = new("--source") { Description = "Input frontend: auto, clang, khronos." };
    public Option<string> Api { get; } = new("--api") { Description = "API profile, e.g. opengl, c, vulkan." };
    public Option<string> Version { get; } = new("--version") { Description = "Requested API version, e.g. 4.6." };
    public Option<string> Profile { get; } = new("--profile") { Description = "API profile, e.g. OpenGL core or compatibility, or Vulkan bootstrap." };
    public Option<string> Extensions { get; } = new("--extensions") { Description = "Semicolon-separated extensions, e.g. GL_ARB_x;GL_EXT_y." };
    public Option<string> Namespace { get; } = new("--namespace") { Description = "Generated Cvolo namespace." };
    public Option<string> PackageId { get; } = new("--package-id") { Description = "Generated Cvolo package id." };
    public Option<string> Library { get; } = new("--library") { Description = "Native library logical name used in [LibraryImport] for C headers." };
    public Option<string> LibraryWin { get; } = new("--library-win") { Description = "Windows library name or explicit local .lib path for [LibraryImport] win:." };
    public Option<string> LibraryLinux { get; } = new("--library-linux") { Description = "Linux library name or explicit local .so/.a/.o path for [LibraryImport] linux:." };
    public Option<string> LibraryMac { get; } = new("--library-mac") { Description = "macOS library name or explicit local .dylib/.a/.o path for [LibraryImport] mac:." };
    public Option<string> StripPrefix { get; } = new("--strip-prefix") { Description = "Override the native prefix removed from public C-header names; defaults to the generated namespace." };
    public Option<string> RefPages { get; } = new("--refpages") { Description = "Optional Khronos OpenGL-Refpages checkout for documentation." };
    public Option<string> Clang { get; } = new("--clang") { Description = "clang executable. Default: clang." };
    public Option<string> ClangArgs { get; } = new("--clang-args") { Description = "Extra clang args separated by ';', e.g. -DWIN32;-IC:\\sdk\\include." };
    public Option<string> Target { get; } = new("--target") { Description = "Optional Clang target triple." };
    public Option<string> IncludeHeaders { get; } = new("--include-headers") { Description = "Import declarations from explicit included C headers, separated by ';'; paths relative to the input header directory." };
    public Option<string> Symbols { get; } = new("--symbols") { Description = "Select exact native declaration names in a C header, separated by ';', retaining type dependencies." };
    public Option<string> Contract { get; } = new("--contract") { Description = "Versioned JSON native API contract for C headers; cannot be combined with --symbols." };
    public Option<bool> AllowPartial { get; } = new("--allow-partial") { Description = "Generate supported functions, skipping unverified by-value native aggregates and opaque ABI signatures (default: fail)." };
    public Option<bool> MeasureLayout { get; } = new("--measure-layout") { Description = "Measure native C record storage with Clang without enabling layout source preview." };
    public Option<bool> SequentialLayout { get; } = new("--sequential-layout") { Description = "Emit SequentialLayout on native structs for the development Cvolo compiler; does not enable unverified ABI layouts." };
    public Option<bool> PreviewLayout { get; } = new("--preview-layout") { Description = "Preview INC 11.9 C record layout syntax; output is not verified for compilation or native storage." };
    public Option<bool> TypedHandles { get; } = new("--typed-handles") { Description = "Emit optional non-owning nominal handle adapters for C headers." };
    public Option<bool> HandleMethods { get; } = new("--handle-methods") { Description = "Emit optional instance methods for typed handles; requires --typed-handles." };
    public Option<string> CStringInputs { get; } = new("--cstring-inputs") { Description = "Explicit call-scoped const char* inputs (nativeFunction:index;...), requires --typed-handles." };
    public Option<bool> NoWrappers { get; } = new("--no-wrappers") { Description = "Do not emit public thin wrappers." };
    public Option<bool> EmitNativeLinkPlan { get; } = new("--emit-native-link-plan") { Description = "Include native-link-plan.json describing direct native linker inputs, without copying or building binaries." };
    public Option<bool> EmitModelJson { get; } = new("--emit-model-json") { Description = "Include a diagnostic binding-model.json with relative source paths." };
    public Option<bool> NoModel { get; } = new("--no-model") { Description = "Deprecated: JSON output is off by default." };
    public Option<bool> Verbose { get; } = new("--verbose") { Description = "Print generation details." };

    public void AddTo(Command command)
    {
        command.Add(Input);
        command.Add(Output);
        command.Add(Source);
        command.Add(Api);
        command.Add(Version);
        command.Add(Profile);
        command.Add(Extensions);
        command.Add(Namespace);
        command.Add(PackageId);
        command.Add(Library);
        command.Add(LibraryWin);
        command.Add(LibraryLinux);
        command.Add(LibraryMac);
        command.Add(StripPrefix);
        command.Add(RefPages);
        command.Add(Clang);
        command.Add(ClangArgs);
        command.Add(Target);
        command.Add(IncludeHeaders);
        command.Add(Symbols);
        command.Add(Contract);
        command.Add(NoWrappers);
        command.Add(TypedHandles);
        command.Add(HandleMethods);
        command.Add(CStringInputs);
        command.Add(AllowPartial);
        command.Add(PreviewLayout);
        command.Add(SequentialLayout);
        command.Add(MeasureLayout);
        command.Add(EmitNativeLinkPlan);
        command.Add(EmitModelJson);
        command.Add(NoModel);
        command.Add(Verbose);
    }

    public BindingRequest Read(ParseResult parseResult, bool outputRequired)
    {
        var input = Path.GetFullPath(parseResult.GetValue(Input)!);
        var ns = parseResult.GetValue(Namespace) ?? GuessNamespace(input, parseResult.GetValue(Api));
        var output = parseResult.GetValue(Output)
                     ?? (outputRequired ? Path.Combine(Environment.CurrentDirectory, "Generated", ns) : Path.Combine(Path.GetTempPath(), "cvolo-bindgen-inspect"));

        return new BindingRequest
        {
            InputPath = input,
            OutputDirectory = Path.GetFullPath(output),
            Source = parseResult.GetValue(Source) ?? "auto",
            Api = parseResult.GetValue(Api),
            Version = parseResult.GetValue(Version),
            Profile = parseResult.GetValue(Profile),
            Extensions = parseResult.GetValue(Extensions),
            Namespace = ns,
            PackageId = parseResult.GetValue(PackageId),
            LibraryName = parseResult.GetValue(Library),
            LibraryWinPath = parseResult.GetValue(LibraryWin),
            LibraryLinuxPath = parseResult.GetValue(LibraryLinux),
            LibraryMacPath = parseResult.GetValue(LibraryMac),
            StripPrefix = parseResult.GetValue(StripPrefix),
            RefPagesDirectory = parseResult.GetValue(RefPages),
            ClangPath = parseResult.GetValue(Clang) ?? "clang",
            ClangArgs = parseResult.GetValue(ClangArgs),
            Target = parseResult.GetValue(Target),
            IncludeHeaders = parseResult.GetValue(IncludeHeaders),
            Symbols = parseResult.GetValue(Symbols),
            ContractPath = parseResult.GetValue(Contract),
            EmitWrappers = !parseResult.GetValue(NoWrappers),
            TypedHandles = parseResult.GetValue(TypedHandles),
            HandleMethods = parseResult.GetValue(HandleMethods),
            CStringInputs = parseResult.GetValue(CStringInputs),
            AllowPartial = parseResult.GetValue(AllowPartial),
            PreviewLayout = parseResult.GetValue(PreviewLayout),
            SequentialLayout = parseResult.GetValue(SequentialLayout),
            MeasureLayout = parseResult.GetValue(MeasureLayout),
            EmitNativeLinkPlan = parseResult.GetValue(EmitNativeLinkPlan),
            EmitModelJson = parseResult.GetValue(EmitModelJson) && !parseResult.GetValue(NoModel),
            Verbose = parseResult.GetValue(Verbose)
        };
    }

    private static string GuessNamespace(string input, string? api)
    {
        if (string.Equals(api, "opengl", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(api, "gl", StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(input).Equals("gl.xml", StringComparison.OrdinalIgnoreCase))
            return "OpenGL";

        if (string.Equals(api, "vulkan", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(api, "vk", StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(input).Equals("vk.xml", StringComparison.OrdinalIgnoreCase))
            return "Vulkan";

        var name = Path.GetFileNameWithoutExtension(input);
        name = name.Replace("-", "_", StringComparison.Ordinal).Replace(".", "_", StringComparison.Ordinal);
        if (name.EndsWith("3", StringComparison.Ordinal) && name.StartsWith("glfw", StringComparison.OrdinalIgnoreCase))
            return "GLFW";
        return string.IsNullOrWhiteSpace(name) ? "NativeBindings" : Cvolo.Bindgen.Core.Naming.CvoloIdentifier.PascalCase(name);
    }
}
