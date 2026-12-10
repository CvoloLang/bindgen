using Cvolo.Bindgen.Clang.Preprocessor;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Pipeline;

namespace Cvolo.Bindgen.Clang.Parsing;

/// <summary>
/// Retains physical bitfield positions without enabling Cvolo bitfield
/// storage or inferring allocation units, masks or native call transport.
/// </summary>
internal static class NativeBitRecordLayoutProbe
{
    public static async Task<BindingModel> ReadAsync(BindingModel model, BindingRequest request, IReadOnlyDictionary<string, string> keys, DiagnosticBag diagnostics, CancellationToken cancellationToken)
    {
        if (keys.Count == 0)
            return model;

        var args = MacroCollector.BuildBaseArguments(request);
        args.AddRange(["-x", "c", "-std=c11", "-Xclang", "-fdump-record-layouts-simple", "-Xclang", "-fdump-record-layouts-complete",
            "-fsyntax-only", Path.GetFullPath(request.InputPath)]);
        var dump = await ClangProcess.RunAsync(request.ClangPath, args, cancellationToken);
        if (dump.ExitCode != 0)
        {
            diagnostics.Warning(DiagnosticIds.UnsupportedLayout, "Could not measure native bitfield positions with Clang; no bitfield layout evidence was recorded.");
            return model;
        }

        var layouts = NativeRecordLayoutDump.Read(dump.StdOut);
        var result = new BindingModel(model.SourceName, model.SourceKind);
        foreach (var (key, value) in model.Metadata)
        {
            result.Metadata[key] = value;
        }

        foreach (var declaration in model.Declarations)
        {
            if (!keys.TryGetValue(declaration.NativeName, out var key) ||
                declaration is not (StructDeclaration or UnionDeclaration))
            {
                result.Add(declaration);
                continue;
            }

            var fields = declaration is StructDeclaration record ? record.Fields : ((UnionDeclaration)declaration).Fields;
            if (!layouts.TryGetValue(key, out var native) || TryMeasure(fields, native) is not { } measured)
            {
                diagnostics.Warning(DiagnosticIds.UnsupportedLayout,
                    $"Incomplete native bitfield layout for '{declaration.NativeName}'; no bitfield layout evidence was recorded.", declaration.Location);
                result.Add(declaration);
                continue;
            }

            result.Add(declaration switch
            {
                StructDeclaration structure => structure with { NativeBitLayout = measured },
                UnionDeclaration union => union with { NativeBitLayout = measured },
                _ => declaration
            });
        }

        return result;
    }

    /// <summary>
    /// Matches physical members by declaration order, not name. Zero-width
    /// barriers and unnamed fields are retained. All positions must fit the
    /// reported record extent, including legal zero-width end positions.
    /// </summary>
    private static NativeBitRecordLayout? TryMeasure(IReadOnlyList<Field> fields, NativeRecordLayoutDump.Layout native)
    {
        if (fields.Count != native.BitOffsets.Length || native.Size > long.MaxValue / 8 ||
            !fields.Any(field => field.IsBitField))
            return null;

        var extent = native.Size * 8;
        var measured = new List<NativeBitFieldLayout>(fields.Count);
        for (var index = 0; index < fields.Count; index++)
        {
            var field = fields[index];
            var offset = native.BitOffsets[index];
            if (offset < 0 || offset > extent || field.IsAnonymous ||
                field.IsBitField && (field.BitWidth is not int width || width < 0 || width > extent - offset) ||
                !field.IsBitField && offset % 8 != 0)
                return null;

            measured.Add(new NativeBitFieldLayout(field.Name, offset, field.BitWidth));
        }

        return new NativeBitRecordLayout(native.Size, native.Alignment, measured);
    }
}
