using System.Globalization;
using System.Text;
using System.Text.Json;
using Cvolo.Bindgen.Clang.Preprocessor;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Types;
using Cvolo.Bindgen.Core.Pipeline;

namespace Cvolo.Bindgen.Clang.Parsing;

/// <summary>
/// Resolves native enum storage using the same Clang target and compilation
/// arguments as the declaration AST. C enumerator expressions can have type
/// int even when the enum itself has a different compatible integer type.
/// </summary>
internal static class EnumStorageResolver
{
    private static readonly (string Spelling, PrimitiveKind Kind)[] StorageTypes =
    [
        ("signed char", PrimitiveKind.SByte),
        ("unsigned char", PrimitiveKind.Byte),
        ("short", PrimitiveKind.Short),
        ("unsigned short", PrimitiveKind.UShort),
        ("int", PrimitiveKind.Int),
        ("unsigned int", PrimitiveKind.UInt),
        ("long", PrimitiveKind.Long),
        ("unsigned long", PrimitiveKind.ULong),
        ("long long", PrimitiveKind.LongLong),
        ("unsigned long long", PrimitiveKind.ULongLong)
    ];

    /// <summary>
    /// Returns the native integer spelling used by the storage probe.
    /// Aggregate layout checks reuse the same compatible-type vocabulary.
    /// </summary>
    internal static string? GetStorageSpelling(PrimitiveKind kind)
    {
        foreach (var (spelling, candidate) in StorageTypes)
        {
            if (candidate == kind)
                return spelling;
        }

        return null;
    }

    /// <summary>
    /// Replaces unresolved native enum spellings from the declaration parser
    /// with verified integer types. An unresolved storage type is fatal:
    /// returning a guessed layout could corrupt an aggregate or native call.
    /// </summary>
    public static async Task<BindingModel> ResolveAsync(BindingModel model, BindingRequest request, bool isCpp, CancellationToken cancellationToken)
    {
        var spellings = model.Enums.Select(GetTypeSpelling).Distinct(StringComparer.Ordinal).ToArray();
        if (spellings.Length == 0)
            return model;

        var storage = await ProbeAsync(spellings, request, isCpp, cancellationToken);
        var resolved = new BindingModel(model.SourceName, model.SourceKind);

        foreach (var (key, value) in model.Metadata)
        {
            resolved.Metadata[key] = value;
        }

        foreach (var declaration in model.Declarations)
        {
            if (declaration is EnumDeclaration enumeration)
            {
                resolved.Add(enumeration with { StorageType = storage[GetTypeSpelling(enumeration)] });
            }
            else
            {
                resolved.Add(declaration);
            }
        }

        return resolved;
    }

    /// <summary>
    /// Reads the actual native spelling recorded for a named tag or anonymous
    /// typedef before it is lowered to a verified integer storage type.
    /// </summary>
    private static string GetTypeSpelling(EnumDeclaration declaration)
    {
        if (declaration.StorageType is NamedType named)
            return named.Name;

        throw new InvalidOperationException($"Missing native type spelling for enum '{declaration.NativeName}'.");
    }

    /// <summary>
    /// Uses one syntax-only translation unit for all enums. The generated enum
    /// contains the compiler-evaluated index of each compatible integer type;
    /// no target executable is built or run, including during cross-compilation.
    /// </summary>
    private static async Task<Dictionary<string, PrimitiveType>> ProbeAsync(string[] spellings, BindingRequest request, bool isCpp, CancellationToken cancellationToken)
    {
        var directory = Directory.CreateTempSubdirectory("cvolo-bindgen-enums-").FullName;
        try
        {
            var suffix = Guid.NewGuid().ToString("N");
            var probeName = "__cvolo_bindgen_enum_storage_" + suffix;
            var memberPrefix = "__cvolo_bindgen_enum_value_" + suffix + "_";
            var probePath = Path.Combine(directory, isCpp ? "enum-storage.cpp" : "enum-storage.c");
            await File.WriteAllTextAsync(probePath, BuildProbe(spellings, probeName, memberPrefix, isCpp), cancellationToken);

            var args = MacroCollector.BuildBaseArguments(request);
            args.AddRange(["-x", isCpp ? "c++" : "c", isCpp ? "-std=c++20" : "-std=c11", "-include", Path.GetFullPath(request.InputPath),
                "-Xclang", "-ast-dump=json", "-Xclang", "-ast-dump-filter", "-Xclang", probeName, "-fsyntax-only", probePath]);

            var result = await ClangProcess.RunAsync(request.ClangPath, args, cancellationToken);
            ClangProcess.ThrowIfFailed(result, "resolving native enum storage");

            return ReadStorage(result.StdOut, spellings, memberPrefix);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>
    /// Asks Clang for exact type compatibility rather than inferring storage
    /// from numeric ranges. The C++ type trait checks the underlying type
    /// because C++ enums are distinct types, unlike C compatible types.
    /// </summary>
    private static string BuildProbe(string[] spellings, string probeName, string memberPrefix, bool isCpp)
    {
        var builder = new StringBuilder();
        builder.AppendLine($"enum {probeName}");
        builder.AppendLine("{");

        for (var i = 0; i < spellings.Length; i++)
        {
            builder.Append($"    {memberPrefix}{i} = ");
            for (var j = 0; j < StorageTypes.Length; j++)
            {
                var candidate = StorageTypes[j].Spelling;
                var condition = isCpp
                    ? $"__is_same(__underlying_type({spellings[i]}), {candidate})"
                    : $"__builtin_types_compatible_p({spellings[i]}, {candidate})";
                builder.Append($"{condition} ? {j + 1} : ");
            }

            builder.AppendLine("0,");
        }

        builder.AppendLine("};");
        return builder.ToString();
    }

    /// <summary>
    /// Reads Clang's evaluated constants and rejects missing or unsupported
    /// integer types instead of selecting a default size or signedness.
    /// </summary>
    private static Dictionary<string, PrimitiveType> ReadStorage(string json, string[] spellings, string memberPrefix)
    {
        using var document = JsonDocument.Parse(json);
        var values = document.RootElement.GetProperty("inner").EnumerateArray()
            .Where(node => node.GetProperty("kind").GetString() == "EnumConstantDecl")
            .ToDictionary(node => node.GetProperty("name").GetString()!, ReadConstant, StringComparer.Ordinal);
        var storage = new Dictionary<string, PrimitiveType>(StringComparer.Ordinal);

        for (var i = 0; i < spellings.Length; i++)
        {
            if (!values.TryGetValue(memberPrefix + i, out var index) || index < 1 || index > StorageTypes.Length)
                throw new InvalidDataException($"Cannot verify a supported integer storage type for native enum '{spellings[i]}'.");

            storage.Add(spellings[i], new PrimitiveType(StorageTypes[index - 1].Kind));
        }

        return storage;
    }

    /// <summary>
    /// Finds the evaluated ConstantExpr, which can be wrapped by an implicit
    /// cast in Clang's JSON AST. Zero denotes an unsupported storage type.
    /// </summary>
    private static int ReadConstant(JsonElement node)
    {
        if (node.GetProperty("kind").GetString() == "ConstantExpr" &&
            node.TryGetProperty("value", out var value) &&
            int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
        {
            return number;
        }

        if (node.TryGetProperty("inner", out var children))
        {
            foreach (var child in children.EnumerateArray())
            {
                var result = ReadConstant(child);
                if (result != 0)
                    return result;
            }
        }

        return 0;
    }
}
