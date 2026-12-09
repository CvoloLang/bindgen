namespace Cvolo.Bindgen.Core.Naming;

public static class CvoloIdentifier
{
    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "val", "var", "ref", "refvar", "move", "unbound", "unsafe", "heap", "defer", "lock",
        "if", "else", "for", "foreach", "while", "switch", "case", "default", "break", "continue",
        "return", "try", "catch", "finally", "struct", "union", "enum", "interface", "protocol",
        "extension", "delegate", "extern", "expose", "module", "namespace", "using", "public",
        "internal", "private", "global", "alias", "void", "bool", "byte", "sbyte", "short",
        "ushort", "int", "uint", "long", "ulong", "nint", "nuint", "float", "double", "char",
        "string", "true", "false", "null", "this", "base", "operator", "where", "typeof",
        "sizeof", "alignof", "offsetof", "asm", "is", "in"
    };

    /// <summary>Converts snake_case/SCREAMING_SNAKE_CASE/camelCase to PascalCase.</summary>
    public static string PascalCase(string value) => ConvertCase(value, upperFirst: true);

    /// <summary>Converts snake_case/PascalCase to camelCase.</summary>
    public static string CamelCase(string value) => ConvertCase(value, upperFirst: false);

    private static string ConvertCase(string value, bool upperFirst)
    {
        if (string.IsNullOrWhiteSpace(value))
            return Sanitize("value");

        var words = value.Split(new[] { '_', '-', '.', ' ' }, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
            return Sanitize("value");

        var parts = new List<string>(words.Length);
        foreach (var word in words)
        {
            // Preserve meaningful inner capitalization: GLFWcreate -> GLFWcreate,
            // glfwCreateWindow -> GlfwCreateWindow; acronyms in ALL_CAPS become normal words.
            if (word.All(c => !char.IsLetter(c) || char.IsUpper(c)))
            {
                parts.Add(word.ToLowerInvariant());
            }
            else
            {
                // A native typedef/callback can start with an uppercase vendor acronym
                // directly followed by a lowercase word: GLFWerrorfun -> GlfwErrorfun.
                var acronymLength = 0;
                while (acronymLength < word.Length && char.IsUpper(word[acronymLength]))
                    acronymLength++;
                if (acronymLength > 1 && acronymLength < word.Length && char.IsLower(word[acronymLength]))
                    parts.Add(word[..acronymLength].ToLowerInvariant()
                        + char.ToUpperInvariant(word[acronymLength]) + word[(acronymLength + 1)..]);
                else
                    parts.Add(word);
            }
        }

        var result = string.Concat(parts.Select((word, index) =>
        {
            var first = upperFirst || index != 0
                ? char.ToUpperInvariant(word[0])
                : char.ToLowerInvariant(word[0]);
            return first + word[1..];
        }));
        return Sanitize(result);
    }

    public static string Sanitize(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "value";

        var chars = value.Select((c, i) =>
            (i == 0 ? char.IsLetter(c) || c == '_' : char.IsLetterOrDigit(c) || c == '_') ? c : '_').ToArray();
        var result = new string(chars);
        if (char.IsDigit(result[0]))
            result = "_" + result;
        if (Keywords.Contains(result))
            result = "_" + result;
        return result;
    }
}
