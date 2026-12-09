using System.Text.Json;
using System.Text.RegularExpressions;

namespace Cvolo.Bindgen.Core.Pipeline;

/// <summary>
/// Reads the first version of the declarative native API contract.
/// Only exact native symbol selection is defined in version 1. Reject
/// unknown and duplicate properties rather than silently ignoring an
/// unsupported semantic or lifetime contract.
/// </summary>
internal static partial class NativeApiContract
{
    public static async Task<string> ReadSymbolsAsync(string path, CancellationToken cancellationToken)
    {
        using var stream = File.OpenRead(path);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Native API contract must be a JSON object.");

        var properties = new HashSet<string>(StringComparer.Ordinal);
        var version = 0;
        var symbols = new List<string>();
        foreach (var property in root.EnumerateObject())
        {
            if (!properties.Add(property.Name))
                throw new InvalidDataException($"Duplicate native API contract property '{property.Name}'.");

            switch (property.Name)
            {
                case "version":
                    if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt32(out version) || version != 1)
                        throw new InvalidDataException("Unsupported native API contract version; expected 1.");

                    break;

                case "symbols":
                    if (property.Value.ValueKind != JsonValueKind.Array)
                        throw new InvalidDataException("Native API contract symbols must be an array.");

                    foreach (var item in property.Value.EnumerateArray())
                    {
                        if (item.ValueKind != JsonValueKind.String || item.GetString() is not { } name || !NativeIdentifierRegex().IsMatch(name))
                            throw new InvalidDataException("Native API contract symbols must be exact C identifiers.");

                        symbols.Add(name);
                    }

                    break;

                default:
                    throw new InvalidDataException($"Unknown native API contract property '{property.Name}'.");
            }
        }

        if (version != 1)
            throw new InvalidDataException("Native API contract requires version 1.");

        if (symbols.Count == 0)
            throw new InvalidDataException("Native API contract requires at least one symbol.");

        return string.Join(";", symbols.Distinct(StringComparer.Ordinal));
    }

    [GeneratedRegex(@"\A[A-Za-z_][A-Za-z0-9_]*\z")]
    private static partial Regex NativeIdentifierRegex();
}
