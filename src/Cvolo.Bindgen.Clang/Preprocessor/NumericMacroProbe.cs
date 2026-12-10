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
/// Evaluates C numeric macro expressions in the actual header context.
/// Clang performs token expansion, integer promotions and constant folding.
/// Floating results are measured as exact IEEE-754 bits, not AST display text.
/// Invalid expressions never fall back to the untyped source evaluator.
/// </summary>
internal static class NumericMacroProbe
{
    private const int BatchSize = 128;

    internal sealed record EvaluatedNumber(PrimitiveType Type, string Value);

    /// <summary>
    /// Uses token classification only to choose the first probe. A cast or
    /// size query can change the result category. Retry missing results in
    /// the other numeric probe without reporting a premature diagnostic.
    /// </summary>
    public static async Task<Dictionary<string, EvaluatedNumber>> EvaluateAsync(string[] integerNames, string[] floatingNames, BindingRequest request, DiagnosticBag diagnostics, CancellationToken cancellationToken)
    {
        var evaluated = await EvaluateKindAsync(integerNames, request, cancellationToken, floating: false);
        var floating = await EvaluateKindAsync(floatingNames, request, cancellationToken, floating: true);
        var integerFallback = await EvaluateKindAsync(floatingNames.Where(name => !floating.ContainsKey(name)).ToArray(),
            request, cancellationToken, floating: false, strictInteger: true);
        var floatingFallback = await EvaluateKindAsync(integerNames.Where(name => !evaluated.ContainsKey(name)).ToArray(),
            request, cancellationToken, floating: true);

        foreach (var (name, value) in floating.Concat(integerFallback).Concat(floatingFallback))
        {
            evaluated.Add(name, value);
        }

        foreach (var name in integerNames.Concat(floatingNames).Where(name => !evaluated.ContainsKey(name)))
        {
            diagnostics.Warning(DiagnosticIds.UnsupportedMacro,
                $"Macro '{name}' skipped (Clang could not verify a supported integer or finite float/double constant expression).");
        }

        return evaluated;
    }

    /// <summary>
    /// Evaluates one numeric category in bounded batches, isolating failed
    /// declarations. Diagnostics are deferred until both categories fail.
    /// </summary>
    private static async Task<Dictionary<string, EvaluatedNumber>> EvaluateKindAsync(string[] names, BindingRequest request, CancellationToken cancellationToken, bool floating, bool strictInteger = false)
    {
        var evaluated = new Dictionary<string, EvaluatedNumber>(StringComparer.Ordinal);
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
                await File.WriteAllTextAsync(path, BuildProbe(batch, prefix, floating), cancellationToken);
                var args = MacroCollector.BuildBaseArguments(request);
                args.AddRange(["-x", "c", "-std=c11", "-include", Path.GetFullPath(request.InputPath),
                    "-Werror=integer-overflow", "-Werror=implicitly-unsigned-literal",
                    "-Werror=multichar", "-Werror=four-char-constants", "-Werror=unknown-escape-sequence",
                    "-Werror=pointer-arith", "-Werror=shift-count-overflow", "-Werror=shift-count-negative",
                    "-Werror=shift-negative-value", "-Werror=shift-sign-overflow", "-Werror=division-by-zero", "-Werror=literal-range",
                    "-Xclang", "-ast-dump=json", "-Xclang", "-ast-dump-filter", "-Xclang", prefix,
                    "-fsyntax-only", path]);
                // A floating-origin expression may otherwise be folded to
                // an integer by Clang's GNU extension even when its cast is
                // undefined (for example (int)1e100). Require a real C ICE
                // for the integer retry rather than accepting that recovery.
                if (strictInteger)
                    args.Add("-Werror=gnu-folding-constant");

                var result = await ClangProcess.RunAsync(request.ClangPath, args, cancellationToken);
                if (result.ExitCode != 0)
                {
                    // An unsupported macro must not invalidate unrelated
                    // constants. Split only failed batches, not every macro.
                    if (batch.Length == 1)
                        return;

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
                    var member = $"{prefix}_{i}";
                    var value = floating
                        ? ReadFloating(constants, member)
                        : constants.TryGetValue(member, out var constant) ? ReadInteger(constant) : null;
                    if (value is not null)
                        evaluated.Add(batch[i], value);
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
    private static string BuildProbe(string[] names, string prefix, bool floating)
    {
        var source = new StringBuilder();
        if (floating)
        {
            // The bit-cast representation below requires binary32/binary64
            // and equally sized unsigned integer storage on this C target.
            source.AppendLine("_Static_assert(sizeof(float) == 4 && sizeof(double) == 8 && sizeof(unsigned int) == 4 && sizeof(unsigned long long) == 8 && __CHAR_BIT__ == 8 && __FLT_RADIX__ == 2 && __FLT_MANT_DIG__ == 24 && __DBL_MANT_DIG__ == 53 && __FLT_MAX_EXP__ == 128 && __DBL_MAX_EXP__ == 1024, \"Unsupported floating representation\");");
        }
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
            if (!floating)
            {
                source.AppendLine($"    {prefix}_{i} = ({names[i]}),");
                continue;
            }

            var expression = $"({names[i]})";
            var isFloat = $"__builtin_types_compatible_p(__typeof__({expression}), float)";
            var isDouble = $"__builtin_types_compatible_p(__typeof__({expression}), double)";
            source.AppendLine($"    {prefix}_{i}_type = {isFloat} ? 1 : {isDouble} ? 2 : 0,");
            var storage = $"__typeof__(__builtin_choose_expr({isFloat}, 0U, 0ULL))";
            var operand = $"__builtin_choose_expr({isFloat}, (float){expression}, (double){expression})";
            source.AppendLine($"    {prefix}_{i}_bits = __builtin_bit_cast({storage}, {operand}),");
        }

        source.AppendLine("};");
        return source.ToString();
    }

    /// <summary>
    /// The ConstantExpr's type is the expression type, not the enclosing
    /// enum's selected underlying type or an implicit cast to that type.
    /// Keep values exact up to the supported 64-bit integer domain.
    /// </summary>
    private static EvaluatedNumber? ReadInteger(JsonElement node)
    {
        if (node.GetProperty("kind").GetString() == "ConstantExpr")
        {
            if (!node.TryGetProperty("value", out var value) ||
                !BigInteger.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ||
                !node.TryGetProperty("type", out var type) ||
                !type.TryGetProperty("qualType", out var spelling))
                return null;

            // typeof-based bit-casts retain their sugared type spelling
            // in qualType. Prefer the actual canonical integer type.
            if (type.TryGetProperty("desugaredQualType", out var underlying))
                spelling = underlying;

            var kind = spelling.GetString() switch
            {
                "signed char" => PrimitiveKind.SByte,
                "unsigned char" => PrimitiveKind.Byte,
                "short" => PrimitiveKind.Short,
                "unsigned short" => PrimitiveKind.UShort,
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

            return new EvaluatedNumber(new PrimitiveType(kind), number.ToString(CultureInfo.InvariantCulture));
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

    /// <summary>
    /// Reads the exact binary result and formats a round-trippable decimal.
    /// Nonfinite values and types outside float/double are not emitted.
    /// </summary>
    private static EvaluatedNumber? ReadFloating(IReadOnlyDictionary<string, JsonElement> constants, string name)
    {
        if (!constants.TryGetValue(name + "_type", out var typeNode) ||
            !constants.TryGetValue(name + "_bits", out var bitsNode))
            return null;

        var type = ReadInteger(typeNode)?.Value;
        var bits = ReadInteger(bitsNode)?.Value;
        if (bits is null)
            return null;

        if (type == "1" && uint.TryParse(bits, NumberStyles.None, CultureInfo.InvariantCulture, out var singleBits))
        {
            var value = BitConverter.Int32BitsToSingle(unchecked((int)singleBits));
            if (!float.IsFinite(value))
                return null;

            var text = singleBits == 0x80000000U ? "-0" : value.ToString("R", CultureInfo.InvariantCulture);
            return new EvaluatedNumber(new PrimitiveType(PrimitiveKind.Float), FormatFloating(text));
        }

        if (type == "2" && ulong.TryParse(bits, NumberStyles.None, CultureInfo.InvariantCulture, out var doubleBits))
        {
            var value = BitConverter.Int64BitsToDouble(unchecked((long)doubleBits));
            if (!double.IsFinite(value))
                return null;

            var text = doubleBits == 0x8000000000000000UL ? "-0" : value.ToString("R", CultureInfo.InvariantCulture);
            return new EvaluatedNumber(new PrimitiveType(PrimitiveKind.Double), FormatFloating(text));
        }

        return null;
    }

    private static string FormatFloating(string text)
    {
        return text.IndexOfAny(['.', 'e', 'E']) >= 0 ? text : text + ".0";
    }
}
