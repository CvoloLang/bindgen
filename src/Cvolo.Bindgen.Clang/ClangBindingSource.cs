using Cvolo.Bindgen.Clang.Parsing;
using Cvolo.Bindgen.Clang.Preprocessor;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Pipeline;
using Cvolo.Bindgen.Core.Sources;

namespace Cvolo.Bindgen.Clang;

public sealed class ClangBindingSource : IBindingSource
{
    public string Id => "clang";

    public bool CanHandle(BindingRequest request)
    {
        var extension = Path.GetExtension(request.InputPath);
        return extension.Equals(".h", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".hpp", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".hh", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".hxx", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<BindingModel> ReadAsync(BindingRequest request, DiagnosticBag diagnostics, CancellationToken cancellationToken = default)
    {
        var input = Path.GetFullPath(request.InputPath);
        if (!File.Exists(input))
            throw new FileNotFoundException("Header was not found.", input);

        var args = MacroCollector.BuildBaseArguments(request);
        var isCpp = Path.GetExtension(input) is ".hpp" or ".hh" or ".hxx";
        args.AddRange(["-x", isCpp ? "c++" : "c", isCpp ? "-std=c++20" : "-std=c11", "-fparse-all-comments", "-Xclang", "-ast-dump=json", "-fsyntax-only", input]);

        var result = await ClangProcess.RunAsync(request.ClangPath, args, cancellationToken);
        ClangProcess.ThrowIfFailed(result, "dumping the Clang AST");

        var selected = request.IncludeHeaders is null ? null : await SelectedHeaderMacros.ReadAsync(request, cancellationToken);
        var model = await new ClangAstParser(input, diagnostics, selected?.Headers).ParseAsync(result.StdOut, request, isCpp, cancellationToken);
        model.Metadata["api"] = "c";

        var compilerMacros = await MacroCollector.ReadCompilerMacrosAsync(request, cancellationToken);
        if (compilerMacros.TryGetValue("__SIZEOF_POINTER__", out var pointerSize))
            model.Metadata["sizeof.pointer"] = pointerSize;
        if (compilerMacros.TryGetValue("__SIZEOF_LONG__", out var longSize))
            model.Metadata["sizeof.long"] = longSize;
        if (compilerMacros.TryGetValue("__SIZEOF_WCHAR_T__", out var wcharSize))
            model.Metadata["sizeof.wchar"] = wcharSize;
        if (compilerMacros.TryGetValue("__WCHAR_TYPE__", out var wcharType))
            model.Metadata["wchar.type"] = wcharType;

        // INC 10 / INC 11.1: nchar has the identity of C plain char, with
        // target-dependent numeric signedness. Do not infer this from the
        // OS or pointer width: -fsigned-char/-funsigned-char override it.
        // These macro-derived facts are diagnostic metadata, not ABI proof.
        if (compilerMacros.TryGetValue("__CHAR_BIT__", out var charBits))
        {
            model.Metadata["char.bits"] = charBits;
            model.Metadata["char.signedness"] = compilerMacros.ContainsKey("__CHAR_UNSIGNED__") ? "unsigned" : "signed";
        }

        if (!string.IsNullOrWhiteSpace(request.Target))
            model.Metadata["target"] = request.Target!;
        else
        {
            var triple = await ClangProcess.RunAsync(request.ClangPath, ["-dumpmachine"], cancellationToken);
            if (triple.ExitCode == 0 && !string.IsNullOrWhiteSpace(triple.StdOut))
                model.Metadata["target"] = triple.StdOut.Trim();
        }

        model.AddRange(await MacroCollector.CollectAsync(request, model, isCpp, diagnostics, cancellationToken, selected));
        return model;
    }
}
