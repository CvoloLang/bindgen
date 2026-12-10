using System.Text.RegularExpressions;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Metadata;
using Cvolo.Bindgen.Core.Models.Types;

namespace Cvolo.Bindgen.Clang.Parsing;

internal static partial class CTypeSpellingParser
{
    public static BindingType Parse(string spelling, bool isCpp = false)
    {
        var text = Normalize(spelling);
        // Leave nested attributes in callback parameter spellings. They
        // describe a different callable type and are parsed recursively.
        text = StripTopLevelAttributes(text);

        if (TryParseNestedFunctionPointer(text, isCpp, ParseConvention(spelling), null) is { } nested)
            return nested;

        var functionPointer = FunctionPointerRegex().Match(text);
        if (functionPointer.Success)
        {
            var returnType = Parse(functionPointer.Groups["ret"].Value, isCpp);
            return BuildFunctionPointer(functionPointer, returnType, isCpp, ParseConvention(spelling));
        }

        text = StripAttributes(text);
        var arrayMatches = new List<long?>();
        while (true)
        {
            var match = ArrayRegex().Match(text);
            if (!match.Success)
                break;

            arrayMatches.Add(long.TryParse(match.Groups["length"].Value, out var length) ? length : null);
            text = match.Groups["base"].Value.Trim();
        }

        // In a parenthesized pointer-to-array declarator, the pointer wraps
        // the array rather than becoming its element type.
        var arrayPointer = ArrayPointerRegex().Match(text);
        if (arrayMatches.Count > 0 && arrayPointer.Success)
        {
            var element = arrayPointer.Groups["element"].Value;
            BindingType arrayType = Parse(element, isCpp);
            foreach (var length in arrayMatches)
            {
                arrayType = new ArrayType(arrayType, length);
            }

            var pointerParts = arrayPointer.Groups["pointers"].Value.Split('*');
            // The array is const-qualified when its element type is const,
            // not when a deeper pointee of an element happens to be const.
            pointerParts[0] = element.Split('*')[^1];
            var pointerType = ApplyPointerLayers(arrayType, pointerParts);

            // Dimensions inside the pointer group describe arrays of
            // pointers, not dimensions of the pointed-to array.
            return ApplyArrayDimensions(pointerType, arrayPointer.Groups["dimensions"].Value);
        }

        if (arrayMatches.Count > 0 && TryParseNestedArrayPointer(text, arrayMatches, isCpp) is { } nestedArray)
            return nestedArray;

        var parts = text.Split('*');
        text = parts[0];
        text = RemoveQualifier(text, "const");
        text = RemoveQualifier(text, "volatile");
        text = RemoveQualifier(text, "restrict");
        text = RemoveQualifier(text, "_Nonnull");
        text = RemoveQualifier(text, "_Nullable");
        text = Normalize(text);

        var type = ApplyPointerLayers(ParseBase(text), parts);

        // Array suffixes were removed from right to left. Apply them in
        // that same order so int[2][3] is two arrays of three integers.
        foreach (var length in arrayMatches)
        {
            type = new ArrayType(type, length);
        }

        return type;
    }

    /// <summary>
    /// Parses grouped data declarators such as int (*(*)[2])[3].
    /// Each outer suffix describes the target array; the group then adds
    /// pointer layers and may contain another grouped array declarator.
    /// </summary>
    private static BindingType? TryParseNestedArrayPointer(string text, IReadOnlyList<long?> dimensions, bool isCpp)
    {
        var start = text.IndexOf('(');
        if (start <= 0 || FindClosingParenthesis(text, start) != text.Length - 1)
            return null;

        var group = text[(start + 1)..^1];
        var prefix = PointerPrefixRegex().Match(group);
        if (!prefix.Success || !group[prefix.Length..].TrimStart().StartsWith('('))
            return null;

        var element = text[..start].Trim();
        BindingType target = Parse(element, isCpp);
        foreach (var length in dimensions)
        {
            target = new ArrayType(target, length);
        }

        return ApplyGroupedArrayPointer(target, group, ContainsWord(element.Split('*')[^1], "const"));
    }

    /// <summary>
    /// Applies a group to an already parsed array target, carrying the
    /// immediate const qualifier into the next pointer layer rather than
    /// confusing it with the const qualification of a deeper pointee.
    /// </summary>
    private static BindingType? ApplyGroupedArrayPointer(BindingType target, string group, bool targetConst)
    {
        var prefix = PointerPrefixRegex().Match(group);
        if (!prefix.Success)
            return null;

        var parts = prefix.Value.Split('*');
        parts[0] = targetConst ? "const" : string.Empty;
        var pointer = ApplyPointerLayers(target, parts);
        var rest = group[prefix.Length..].Trim();
        if (rest.Length == 0 || ArrayDimensionsRegex().IsMatch(rest))
            return ApplyArrayDimensions(pointer, rest);

        if (!rest.StartsWith('('))
            return null;

        var end = FindClosingParenthesis(rest, 0);
        if (end < 0 || !ArrayDimensionsRegex().IsMatch(rest[(end + 1)..].Trim()))
            return null;

        var array = ApplyArrayDimensions(pointer, rest[(end + 1)..]);
        return ApplyGroupedArrayPointer(array, rest[1..end], ContainsWord(parts[^1], "const"));
    }

    /// <summary>
    /// Splits a grouped abstract declarator such as void (*(*)(int))(void)
    /// at its matching parenthesis. The outer stars/suffix describe the
    /// returned callable; the inner declarator describes the caller.
    /// </summary>
    private static bool TrySplitNestedDeclarator(string text, out string returnDeclarator, out string innerDeclarator)
    {
        returnDeclarator = string.Empty;
        innerDeclarator = string.Empty;
        var start = text.IndexOf('(');
        if (start <= 0)
            return false;

        var end = FindClosingParenthesis(text, start);
        if (end < 0)
            return false;

        var group = text[(start + 1)..end];
        var prefix = PointerPrefixRegex().Match(group);
        if (!prefix.Success || prefix.Length == group.Length)
            return false;

        var inner = group[prefix.Length..].Trim();
        if (!inner.StartsWith('('))
            return false;

        // Do not reinterpret an anonymous tag name or an ordinary parameter
        // list as a pointer declarator.
        var outer = text[..start] + "(" + prefix.Value + ")" + text[(end + 1)..];
        if (!FunctionPointerRegex().IsMatch(outer))
            return false;

        returnDeclarator = outer;
        innerDeclarator = inner;
        return true;
    }

    /// <summary>
    /// Recurses through nested return declarators while carrying the
    /// already parsed return type, rather than flattening it into a name.
    /// A non-C convention on a nested spelling is ambiguous in qualType;
    /// reject it through the existing callable ABI validation.
    /// </summary>
    private static BindingType? TryParseNestedFunctionPointer(string text, bool isCpp, CallingConvention convention, BindingType? returnType)
    {
        if (TrySplitNestedDeclarator(text, out var outer, out var inner))
        {
            var outerMatch = FunctionPointerRegex().Match(outer);
            var baseType = returnType ?? Parse(outerMatch.Groups["ret"].Value, isCpp);
            var outerType = BuildFunctionPointer(outerMatch, baseType, isCpp, CallingConvention.C);
            var innerConvention = convention == CallingConvention.C ? convention : CallingConvention.Unsupported;
            return TryParseNestedFunctionPointer("void " + inner, isCpp, innerConvention, outerType);
        }

        if (returnType is null)
            return null;

        var match = FunctionPointerRegex().Match(text);
        return match.Success ? BuildFunctionPointer(match, returnType, isCpp, convention) : null;
    }

    private static BindingType BuildFunctionPointer(Match functionPointer, BindingType returnType, bool isCpp, CallingConvention convention)
    {
        var parametersText = functionPointer.Groups["args"].Value.Trim();
        var parameters = ParseFunctionPointerParameters(parametersText, isCpp);
        var callbackParts = functionPointer.Groups["pointers"].Value.Split('*');
        BindingType callbackType = new FunctionPointerType(returnType, parameters, convention)
        {
            IsVariadic = SplitTopLevel(parametersText).LastOrDefault() == "...",
            HasPrototype = isCpp || parametersText.Length != 0
        };

        // The first star is represented by FunctionPointerType itself.
        // Subsequent stars point to a stored function-pointer value.
        for (var i = 2; i < callbackParts.Length; i++)
        {
            callbackType = new PointerType(callbackType, ContainsWord(callbackParts[i - 1], "const"));
        }

        return ApplyArrayDimensions(callbackType, functionPointer.Groups["dimensions"].Value);
    }

    /// <summary>
    /// Wraps an abstract declarator in its array dimensions from innermost
    /// to outermost. Used for grouped data and function pointer declarators.
    /// </summary>
    private static BindingType ApplyArrayDimensions(BindingType type, string spelling)
    {
        var dimensions = Regex.Matches(spelling, @"\[\s*(?<length>\d*)\s*\]");
        foreach (var dimension in dimensions.Cast<Match>().Reverse())
        {
            var length = long.TryParse(dimension.Groups["length"].Value, out var size) ? (long?)size : null;
            type = new ArrayType(type, length);
        }

        return type;
    }

    /// <summary>
    /// Finds the matching closing parenthesis without consuming a nested
    /// callback parameter list.
    /// </summary>
    internal static int FindClosingParenthesis(string text, int start)
    {
        var depth = 0;
        for (var i = start; i < text.Length; i++)
        {
            if (text[i] == '(')
                depth++;
            else if (text[i] == ')' && --depth == 0)
                return i;
        }

        return -1;
    }

    /// <summary>
    /// Finds the parameter list of the declared function, descending only
    /// through pointer declarator prefixes, not ordinary parameter types.
    /// </summary>
    internal static int FindFunctionParameterStart(string text)
    {
        var start = text.IndexOf('(');
        while (start >= 0)
        {
            var end = FindClosingParenthesis(text, start);
            if (end < 0)
                return -1;

            var group = text[(start + 1)..end];
            var prefix = PointerPrefixRegex().Match(group);
            if (!prefix.Success || prefix.Length >= group.Length || group[prefix.Length] != '(')
                return start;

            start += prefix.Length + 1;
        }

        return -1;
    }

    /// <summary>
    /// Builds pointer layers from the base type outward. Qualifiers before
    /// each star describe its pointee; top-level qualifiers are not modeled.
    /// </summary>
    private static BindingType ApplyPointerLayers(BindingType type, string[] parts)
    {
        for (var i = 1; i < parts.Length; i++)
        {
            type = new PointerType(type, ContainsWord(parts[i - 1], "const"));
        }

        return type;
    }

    /// <summary>
    /// Classifies only attributes belonging to the current callable type.
    /// Clang emits the expanded calling convention as a type attribute.
    /// </summary>
    public static CallingConvention ParseConvention(string spelling)
    {
        CallingConvention? convention = null;
        foreach (var attribute in TopLevelAttributes(spelling))
        {
            var body = attribute.Groups["body"].Value.Trim().Trim('_');
            CallingConvention? current = body switch
            {
                "cdecl" => CallingConvention.C,
                "stdcall" => CallingConvention.System,
                "fastcall" or "thiscall" or "vectorcall" or "regcall" or
                "ms_abi" or "sysv_abi" or "aapcs" or "aapcs-vfp" or "swiftcall" or
                "swiftasynccall" or "preserve_most" or "preserve_all" or
                "preserve_none" or "pcs" or "regparm" => CallingConvention.Unsupported,
                _ => null
            };

            // Some convention attributes have arguments, e.g. pcs("aapcs").
            if (current is null && Regex.IsMatch(body, @"^(?:pcs|regparm)\s*\("))
                current = CallingConvention.Unsupported;

            if (current is null)
                continue;

            if (current == CallingConvention.Unsupported || convention is not null && convention != current)
                return CallingConvention.Unsupported;

            convention = current;
        }

        return convention ?? CallingConvention.C;
    }

    /// <summary>
    /// Removes only attributes outside the parameter and declarator groups.
    /// A nested callback must retain its own convention until recursively parsed.
    /// </summary>
    public static string StripTopLevelAttributes(string spelling)
    {
        foreach (var attribute in TopLevelAttributes(spelling).Reverse())
        {
            spelling = spelling.Remove(attribute.Index, attribute.Length);
        }

        return Normalize(spelling);
    }

    private static IEnumerable<Match> TopLevelAttributes(string spelling)
    {
        var depth = 0;
        var offset = 0;
        foreach (Match attribute in AttributeRegex().Matches(spelling))
        {
            for (; offset < attribute.Index; offset++)
            {
                if (spelling[offset] == '(')
                    depth++;
                else if (spelling[offset] == ')')
                    depth--;
            }

            if (depth == 0)
                yield return attribute;

            offset = attribute.Index + attribute.Length;
        }
    }

    private static IReadOnlyList<Parameter> ParseFunctionPointerParameters(string text, bool isCpp)
    {
        if (string.IsNullOrWhiteSpace(text) || text == "void")
            return [];

        var parts = SplitTopLevel(text);
        if (parts[^1] == "...")
            parts.RemoveAt(parts.Count - 1);

        var result = new List<Parameter>(parts.Count);
        for (var i = 0; i < parts.Count; i++)
            result.Add(new Parameter($"arg{i}", Parse(parts[i], isCpp)));
        return result;
    }

    private static List<string> SplitTopLevel(string text)
    {
        var result = new List<string>();
        var depth = 0;
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            switch (text[i])
            {
                case '(':
                case '[':
                    depth++;
                    break;
                case ')':
                case ']':
                    depth--;
                    break;
                case ',' when depth == 0:
                    result.Add(text[start..i].Trim());
                    start = i + 1;
                    break;
            }
        }
        result.Add(text[start..].Trim());
        return result;
    }

    private static BindingType ParseBase(string value)
    {
        var text = value.Trim();
        if (text.StartsWith("struct ", StringComparison.Ordinal))
            return new NamedType(text[7..].Trim());
        if (text.StartsWith("union ", StringComparison.Ordinal))
            return new NamedType(text[6..].Trim());
        if (text.StartsWith("enum ", StringComparison.Ordinal))
            return new NamedType(text[5..].Trim());

        var key = NormalizeBuiltin(text);
        return key switch
        {
            "void" => new PrimitiveType(PrimitiveKind.Void),
            "_Bool" or "bool" => new PrimitiveType(PrimitiveKind.Bool),
            // INC 10: plain C char will map to nchar. Explicitly signed and
            // unsigned char remain sbyte and byte, independent of the target.
            "char" => new PrimitiveType(PrimitiveKind.Char),
            "signed char" => new PrimitiveType(PrimitiveKind.SByte),
            "unsigned char" => new PrimitiveType(PrimitiveKind.Byte),
            "short" or "short int" or "signed short" or "signed short int" => new PrimitiveType(PrimitiveKind.Short),
            "unsigned short" or "unsigned short int" => new PrimitiveType(PrimitiveKind.UShort),
            "int" or "signed" or "signed int" => new PrimitiveType(PrimitiveKind.Int),
            "unsigned" or "unsigned int" => new PrimitiveType(PrimitiveKind.UInt),
            "long" or "long int" or "signed long" or "signed long int" => new PrimitiveType(PrimitiveKind.Long),
            "unsigned long" or "unsigned long int" => new PrimitiveType(PrimitiveKind.ULong),
            "long long" or "long long int" or "signed long long" or "signed long long int" => new PrimitiveType(PrimitiveKind.LongLong),
            "unsigned long long" or "unsigned long long int" => new PrimitiveType(PrimitiveKind.ULongLong),
            "float" => new PrimitiveType(PrimitiveKind.Float),
            "double" => new PrimitiveType(PrimitiveKind.Double),
            _ => new NamedType(text)
        };
    }

    /// <summary>
    /// Reads the object's own const qualifier, rather than qualifiers of
    /// pointer targets or callback parameters. Input must be a supported
    /// scalar, ordinary pointer or function-pointer spelling.
    /// </summary>
    public static bool HasTopLevelConst(string spelling)
    {
        var text = StripTopLevelAttributes(Normalize(spelling));
        while (TrySplitNestedDeclarator(text, out _, out var inner))
        {
            text = "void " + inner;
        }

        var callback = FunctionPointerRegex().Match(text);
        if (callback.Success)
            text = callback.Groups["pointers"].Value;

        var star = text.LastIndexOf('*');
        return ContainsWord(star < 0 ? text : text[(star + 1)..], "const");
    }

    private static string NormalizeBuiltin(string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (words.Count <= 1)
            return text;

        // Clang may spell equivalent integer types in different word orders.
        var unsigned = words.Remove("unsigned");
        var signed = words.Remove("signed");
        var intWord = words.Remove("int");
        var longCount = words.RemoveAll(x => x == "long");
        var shortWord = words.Remove("short");

        if (words.Count != 0)
            return text;

        if (shortWord)
            return unsigned ? "unsigned short" : signed ? "signed short" : "short";
        if (longCount == 2)
            return unsigned ? "unsigned long long" : signed ? "signed long long" : "long long";
        if (longCount == 1)
            return unsigned ? "unsigned long" : signed ? "signed long" : "long";
        if (intWord || unsigned || signed)
            return unsigned ? "unsigned int" : signed ? "signed int" : "int";
        return text;
    }

    private static string StripAttributes(string value)
    {
        var result = AttributeRegex().Replace(value, "");
        result = DeclspecRegex().Replace(result, "");
        result = result.Replace("__cdecl", "", StringComparison.Ordinal)
            .Replace("__stdcall", "", StringComparison.Ordinal)
            .Replace("__fastcall", "", StringComparison.Ordinal);
        return Normalize(result);
    }

    private static string RemoveQualifier(string text, string qualifier)
        => Regex.Replace(text, $@"\b{Regex.Escape(qualifier)}\b", " ");

    private static bool ContainsWord(string text, string word)
        => Regex.IsMatch(text, $@"\b{Regex.Escape(word)}\b");

    private static string Normalize(string text)
        => Regex.Replace(text.Trim(), @"\s+", " ");

    [GeneratedRegex(@"^\s*(?:\*\s*(?:(?:const|volatile|restrict|_Nonnull|_Nullable)\b\s*)*)+")]
    private static partial Regex PointerPrefixRegex();

    [GeneratedRegex(@"^(?<ret>.+?)\s*\(\s*(?<pointers>(?:\*\s*(?:(?:const|volatile|restrict|_Nonnull|_Nullable)\b\s*)*)+)(?<dimensions>(?:\[\s*\d*\s*\]\s*)*)\)\s*\((?<args>.*)\)\s*(?:__attribute__\(\(.*\)\))?$")]
    private static partial Regex FunctionPointerRegex();

    [GeneratedRegex(@"^(?<base>.+?)\s*\[\s*(?<length>\d*)\s*\]$")]
    private static partial Regex ArrayRegex();

    [GeneratedRegex(@"^(?<element>.+?)\s*\(\s*(?<pointers>(?:\*\s*(?:(?:const|volatile|restrict|_Nonnull|_Nullable)\b\s*)*)+)(?<dimensions>(?:\[\s*\d*\s*\]\s*)*)\)$")]
    private static partial Regex ArrayPointerRegex();

    [GeneratedRegex(@"^(?:\[\s*\d*\s*\]\s*)+$")]
    private static partial Regex ArrayDimensionsRegex();

    [GeneratedRegex(@"__attribute__\s*\(\((?<body>.*?)\)\)")]
    private static partial Regex AttributeRegex();

    [GeneratedRegex(@"__declspec\s*\(.*?\)")]
    private static partial Regex DeclspecRegex();
}
