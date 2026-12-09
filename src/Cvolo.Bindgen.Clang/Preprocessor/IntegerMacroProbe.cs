using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Cvolo.Bindgen.Clang.Parsing;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Models.Types;
using Cvolo.Bindgen.Core.Pipeline;

namespace Cvolo.Bindgen.Clang.Preprocessor;

/// <summary>
/// Evaluates C integer macro expressions in the actual header context.
/// Clang performs token expansion, integer promotions and constant folding.
/// Invalid expressions never fall back to the untyped source evaluator.
/// </summary>
internal static class IntegerMacroProbe
{
    private const int BatchSize = 128;

    internal sealed record EvaluatedInteger(PrimitiveType Type, string Value);

    public static async Task<Dictionary<string, EvaluatedInteger>> EvaluateAsync(string[] names, BindingRequest request, DiagnosticBag diagnostics, CancellationToken cancellationToken)
    {
        var evaluated = new Dictionary<string, EvaluatedInteger>(StringComparer.Ordinal);
        if (names.Length == 0)
            return evaluated;

        var directory = Directory.CreateTempSubdirectory("cvolo-bindgen-macros-").FullName;
        try
        {
            var prefix = "__cvolo_bindgen_macro_" + Guid.NewGuid().ToString("N");
            var path = Path.Combine(directory, "macro-values.c");
            foreach (var batch in names.Chunk(BatchSize))
            {
                await EvaluateBatchAsync(batch);
            }

            return evaluated;

            async Task EvaluateBatchAsync(string[] batch)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await File.WriteAllTextAsync(path, BuildProbe(batch, prefix), cancellationToken);
                var args = MacroCollector.BuildBaseArguments(request);
                args.AddRange(["-x", "c", "-std=c11", "-include", Path.GetFullPath(request.InputPath),
                    "-Werror=integer-overflow", "-Werror=implicitly-unsigned-literal",
                    "-Werror=shift-count-overflow", "-Werror=shift-count-negative",
                    "-Werror=shift-negative-value", "-Werror=shift-sign-overflow", "-Werror=division-by-zero",
                    "-Xclang", "-ast-dump=json", "-Xclang", "-ast-dump-filter", "-Xclang", prefix,
                    "-fsyntax-only", path]);
                var result = await ClangProcess.RunAsync(request.ClangPath, args, cancellationToken);
                if (result.ExitCode != 0)
                {
                    // An unsupported macro must not invalidate unrelated
                    // constants. Split only failed batches, not every macro.
                    if (batch.Length == 1)
                    {
                        ReportSkipped(batch[0], diagnostics);
                        return;
                    }

                    var middle = batch.Length / 2;
                    await EvaluateBatchAsync(batch[..middle]);
                    await EvaluateBatchAsync(batch[middle..]);
                    return;
                }

                using var document = JsonDocument.Parse(result.StdOut);
                var constants = document.RootElement.GetProperty("inner").EnumerateArray()
                    .Where(node => node.GetProperty("kind").GetString() == "EnumConstantDecl")
                    .ToDictionary(node => node.GetProperty("name").GetString()!, StringComparer.Ordinal);

                for (var i = 0; i < batch.Length; i++)
                {
                    if (constants.TryGetValue($"{prefix}_{i}", out var constant) && ReadInteger(constant) is { } value)
                        evaluated.Add(batch[i], value);
                    else
                        ReportSkipped(batch[i], diagnostics);
                }
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>
    /// The enum provides an evaluated ConstantExpr in Clang JSON. A static
    /// initializer also enables shift/overflow diagnostics that Clang can
    /// suppress in an enumerator context. Neither object is built or run.
    /// </summary>
    private static string BuildProbe(string[] names, string prefix)
    {
        var source = new StringBuilder();
        var guardPrefix = "__cvolo_bindgen_guard_" + prefix["__cvolo_bindgen_macro_".Length..];
        for (var i = 0; i < names.Length; i++)
        {
            source.AppendLine($"static const __typeof__(({names[i]})) {guardPrefix}_{i} = ({names[i]});");
        }

        // Use a filterable enum name distinct from the guard names.
        source.AppendLine($"enum {prefix}");
        source.AppendLine("{");
        for (var i = 0; i < names.Length; i++)
        {
            source.AppendLine($"    {prefix}_{i} = ({names[i]}),");
        }

        source.AppendLine("};");
        return source.ToString();
    }

    /// <summary>
    /// The ConstantExpr's type is the expression type, not the enclosing
    /// enum's selected underlying type or an implicit cast to that type.
    /// Keep values exact up to the supported 64-bit integer domain.
    /// </summary>
    private static EvaluatedInteger? ReadInteger(JsonElement node)
    {
        if (node.GetProperty("kind").GetString() == "ConstantExpr")
        {
            if (!node.TryGetProperty("value", out var value) ||
                !BigInteger.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ||
                !node.TryGetProperty("type", out var type) ||
                !type.TryGetProperty("qualType", out var spelling))
                return null;

            var kind = spelling.GetString() switch
            {
                "int" => PrimitiveKind.Int,
                "unsigned int" => PrimitiveKind.UInt,
                "long" => PrimitiveKind.Long,
                "unsigned long" => PrimitiveKind.ULong,
                "long long" => PrimitiveKind.LongLong,
                "unsigned long long" => PrimitiveKind.ULongLong,
                _ => PrimitiveKind.Void
            };
            if (kind == PrimitiveKind.Void || number < long.MinValue || number > ulong.MaxValue)
                return null;

            return new EvaluatedInteger(new PrimitiveType(kind), number.ToString(CultureInfo.InvariantCulture));
        }

        if (node.TryGetProperty("inner", out var children))
        {
            foreach (var child in children.EnumerateArray())
            {
                if (ReadInteger(child) is { } integer)
                    return integer;
            }
        }

        return null;
    }

    private static void ReportSkipped(string name, DiagnosticBag diagnostics)
    {
        diagnostics.Warning(DiagnosticIds.UnsupportedMacro,
            $"Macro '{name}' skipped (Clang could not verify a supported integer constant expression).");
    }
}
