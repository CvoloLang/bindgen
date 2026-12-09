using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using Cvolo.Bindgen.Core.Models.Declarations;

namespace Cvolo.Bindgen.Core.Output;

/// <summary>
/// Expands C object-like macro aliases and folds integral expressions before
/// emitting Cvolo global initializers (which cannot reference other globals).
/// Keeps the original macro expression intact in BindingModel.
/// </summary>
internal static class NativeConstantResolver
{
    private static readonly Regex Identifiers = new(@"\b[A-Za-z_][A-Za-z0-9_]*\b", RegexOptions.Compiled);

    public static bool TryResolve(ConstantDeclaration declaration,
        IReadOnlyDictionary<string, ConstantDeclaration> constants,
        string mappedType,
        out string literal,
        out string error)
    {
        literal = string.Empty;
        error = string.Empty;
        if (declaration.EvaluatedValue is { } evaluated)
        {
            literal = mappedType switch
            {
                "float" => evaluated + "f",
                "double" or "string" => evaluated,
                _ => FormatEvaluatedInteger(declaration.Value, evaluated, mappedType)
            };
            return true;
        }

        try
        {
            var expanded = Expand(declaration.NativeName, constants, new HashSet<string>(StringComparer.Ordinal));
            var original = declaration.Value.Trim();
            // No macro dependencies: preserve simple literal spelling, but fold
            // arithmetic/bitwise expressions so Cvolo globals receive literal values.
            if (!Identifiers.IsMatch(original) ||
                !Identifiers.Matches(original).Any(m => constants.ContainsKey(m.Value)))
            {
                var complexExpression = original.IndexOfAny(['|', '&', '^', '~', '<', '>', '+', '*', '/', '%', '(', ')']) >= 0;
                if (complexExpression && IntegerExpression.TryEvaluate(original, out var folded))
                {
                    literal = folded >= 0 && original.Contains("0x", StringComparison.OrdinalIgnoreCase)
                        ? "0x" + folded.ToString("X", CultureInfo.InvariantCulture)
                        : folded.ToString(CultureInfo.InvariantCulture);
                }
                else
                {
                    literal = Normalize(original);
                }
                return true;
            }
            if (IntegerExpression.TryEvaluate(expanded, out var value))
            {
                // Retain hexadecimal notation when the underlying value was hexadecimal.
                literal = value >= 0 && expanded.Contains("0x", StringComparison.OrdinalIgnoreCase)
                    ? "0x" + value.ToString("X", CultureInfo.InvariantCulture)
                    : value.ToString(CultureInfo.InvariantCulture);
                return true;
            }

            // A parenthesized single floating/string literal also remains a valid initializer.
            var unwrapped = expanded.Trim();
            while (unwrapped.StartsWith('(') && unwrapped.EndsWith(')'))
                unwrapped = unwrapped[1..^1].Trim();
            if (double.TryParse(unwrapped.TrimEnd('f', 'F'), NumberStyles.Float,
                CultureInfo.InvariantCulture, out _) ||
                (unwrapped.StartsWith('"') && unwrapped.EndsWith('"')))
            {
                literal = Normalize(unwrapped);
                return true;
            }
            error = "expanded expression is not a supported compile-time literal: " + expanded;
            return false;
        }
        catch (InvalidOperationException ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>
    /// Emits the compiler-verified value with a suffix for its mapped type,
    /// not the original C suffix (C long may be 32-bit). Retain direct
    /// hexadecimal spelling when it is the verified nonnegative value.
    /// Avoid a positive out-of-range literal when spelling signed minima.
    /// </summary>
    private static string FormatEvaluatedInteger(string original, string value, string mappedType)
    {
        if (mappedType == "int" && value == "-2147483648")
            return "(-2147483647 - 1)";

        if (mappedType == "long" && value == "-9223372036854775808")
            return "(-9223372036854775807L - 1L)";

        var suffix = mappedType switch
        {
            "uint" => "U",
            "long" => "L",
            "ulong" => "UL",
            _ => string.Empty
        };

        var hex = Regex.Match(original.Trim(), @"^(?<number>0[xX][0-9a-fA-F]+)[uUlL]*$");
        if (hex.Success &&
            BigInteger.TryParse("0" + hex.Groups["number"].Value[2..], NumberStyles.AllowHexSpecifier,
                CultureInfo.InvariantCulture, out var magnitude) &&
            magnitude.ToString(CultureInfo.InvariantCulture) == value)
        {
            return hex.Groups["number"].Value + suffix;
        }

        return value + suffix;
    }

    private static string Expand(string name,
        IReadOnlyDictionary<string, ConstantDeclaration> constants,
        HashSet<string> active)
    {
        if (!active.Add(name))
            throw new InvalidOperationException("cyclic C macro alias involving '" + name + "'");
        try
        {
            var original = constants[name].Value.Trim();
            if (original.StartsWith('"') || original.StartsWith('\''))
                return original;
            return Identifiers.Replace(original, match =>
                constants.ContainsKey(match.Value)
                    ? "(" + Expand(match.Value, constants, active) + ")"
                    : match.Value);
        }
        finally { active.Remove(name); }
    }

    /// <summary>
    /// Translates integer literal suffixes without modifying identifiers or
    /// quoted text. Other expressions remain the resolver's responsibility.
    /// </summary>
    private static string Normalize(string literal)
    {
        var octal = Regex.Match(literal, @"^(?<number>[+-]?0[0-7]+)(?<suffix>[uUlL]*)$");
        if (octal.Success && IntegerExpression.TryEvaluate(octal.Groups["number"].Value, out var value))
            literal = value.ToString(CultureInfo.InvariantCulture) + octal.Groups["suffix"].Value;

        var match = Regex.Match(literal, @"^(?<number>[+-]?(?:0[xX][0-9a-fA-F]+|[0-9]+))(?<suffix>ULL|LLU|LL)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success)
            return literal;

        var suffix = match.Groups["suffix"].Value.Contains("U", StringComparison.OrdinalIgnoreCase) ? "UL" : "L";
        return match.Groups["number"].Value + suffix;
    }

    /// <summary>Minimal integer-only C preprocessor constant-expression evaluator.</summary>
    private sealed class IntegerExpression
    {
        private readonly string _text;
        private int _position;
        private IntegerExpression(string text) => _text = text;

        public static bool TryEvaluate(string text, out BigInteger result)
        {
            result = default;
            try
            {
                var parser = new IntegerExpression(text);
                result = parser.ParseOr();
                parser.SkipWhitespace();
                return parser._position == text.Length;
            }
            catch (Exception ex) when (ex is FormatException or DivideByZeroException or OverflowException)
            {
                return false;
            }
        }

        private BigInteger ParseOr()
        {
            var left = ParseXor();
            while (Eat("|")) left |= ParseXor();
            return left;
        }
        private BigInteger ParseXor()
        {
            var left = ParseAnd();
            while (Eat("^")) left ^= ParseAnd();
            return left;
        }
        private BigInteger ParseAnd()
        {
            var left = ParseShift();
            while (Eat("&")) left &= ParseShift();
            return left;
        }
        private BigInteger ParseShift()
        {
            var left = ParseAdd();
            while (true)
            {
                if (Eat("<<")) left <<= ReadShiftCount(ParseAdd());
                else if (Eat(">>")) left >>= ReadShiftCount(ParseAdd());
                else return left;
            }
        }
        private static int ReadShiftCount(BigInteger count)
        {
            if (count < 0 || count > 256) throw new FormatException("Invalid shift count");
            return (int)count;
        }
        private BigInteger ParseAdd()
        {
            var left = ParseMul();
            while (true)
            {
                if (Eat("+")) left += ParseMul();
                else if (Eat("-")) left -= ParseMul();
                else return left;
            }
        }
        private BigInteger ParseMul()
        {
            var left = ParseUnary();
            while (true)
            {
                if (Eat("*")) left *= ParseUnary();
                else if (Eat("/")) left /= ParseUnary();
                else if (Eat("%")) left %= ParseUnary();
                else return left;
            }
        }
        private BigInteger ParseUnary()
        {
            if (Eat("+")) return ParseUnary();
            if (Eat("-")) return -ParseUnary();
            if (Eat("~")) return ~ParseUnary();
            if (Eat("!")) return ParseUnary().IsZero ? BigInteger.One : BigInteger.Zero;
            if (Eat("("))
            {
                var value = ParseOr();
                if (!Eat(")")) throw new FormatException("Missing closing parenthesis");
                return value;
            }
            return ParseNumber();
        }
        private BigInteger ParseNumber()
        {
            SkipWhitespace();
            var start = _position;
            if (_text.AsSpan(_position).StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                _position += 2;
                var digits = _position;
                while (_position < _text.Length && Uri.IsHexDigit(_text[_position])) _position++;
                if (_position == digits) throw new FormatException("Empty hex constant");
                var text = _text[digits.._position];
                SkipIntegerSuffix();
                return BigInteger.Parse("0" + text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
            }
            while (_position < _text.Length && char.IsAsciiDigit(_text[_position])) _position++;
            if (_position == start) throw new FormatException("Expected numeric literal");
            var number = _text[start.._position];
            SkipIntegerSuffix();

            // A leading zero denotes an octal integer in C, not a decimal.
            if (number.Length > 1 && number[0] == '0')
            {
                var value = BigInteger.Zero;
                foreach (var digit in number)
                {
                    if (digit is < '0' or > '7')
                        throw new FormatException("Invalid octal constant");

                    value = value * 8 + (digit - '0');
                }

                return value;
            }

            return BigInteger.Parse(number, CultureInfo.InvariantCulture);
        }
        private void SkipIntegerSuffix()
        {
            while (_position < _text.Length && _text[_position] is 'u' or 'U' or 'l' or 'L') _position++;
        }
        private bool Eat(string op)
        {
            SkipWhitespace();
            if (!_text.AsSpan(_position).StartsWith(op, StringComparison.Ordinal)) return false;
            _position += op.Length;
            return true;
        }
        private void SkipWhitespace()
        {
            while (_position < _text.Length && char.IsWhiteSpace(_text[_position])) _position++;
        }
    }
}
