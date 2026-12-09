using System.Xml.Linq;
using Cvolo.Bindgen.Core.Pipeline;
using Cvolo.Bindgen.Khronos.Registry;

namespace Cvolo.Bindgen.Khronos.OpenGL;

internal static class OpenGLSelector
{
    public static RegistrySelection Select(XDocument document, KhronosRegistryModel registry, BindingRequest request)
    {
        var root = document.Root ?? throw new InvalidDataException("Khronos registry has no root.");
        var api = "gl";
        var profile = string.IsNullOrWhiteSpace(request.Profile) ? "core" : request.Profile!;

        var available = root.Elements("feature")
            .Where(x => string.Equals((string?)x.Attribute("api"), api, StringComparison.Ordinal))
            .Select(x => (Node: x, Version: ParseVersion((string?)x.Attribute("number"))))
            .Where(x => x.Version is not null)
            .OrderBy(x => x.Version)
            .ToArray();

        if (available.Length == 0)
            throw new InvalidDataException("The registry contains no OpenGL features.");

        var targetVersion = string.IsNullOrWhiteSpace(request.Version)
            ? available[^1].Version!
            : Version.Parse(request.Version!);

        var commandNames = new HashSet<string>(StringComparer.Ordinal);
        var enumNames = new HashSet<string>(StringComparer.Ordinal);

        foreach (var feature in available.Where(x => x.Version! <= targetVersion))
        {
            ApplyBlocks(feature.Node.Elements("require"), add: true);
            ApplyBlocks(feature.Node.Elements("remove"), add: false);
        }

        if (request.ExtensionList.Count > 0)
        {
            var extensionsRoot = root.Element("extensions") ?? throw new InvalidDataException("Registry has no extensions section.");
            foreach (var extensionName in request.ExtensionList)
            {
                var extension = extensionsRoot.Elements("extension")
                    .FirstOrDefault(x => string.Equals((string?)x.Attribute("name"), extensionName, StringComparison.Ordinal))
                    ?? throw new InvalidOperationException($"Extension '{extensionName}' was not found.");

                var supported = ((string?)extension.Attribute("supported") ?? string.Empty)
                    .Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (!supported.Contains(api, StringComparer.Ordinal))
                    throw new InvalidOperationException($"Extension '{extensionName}' does not support OpenGL.");
                ApplyBlocks(extension.Elements("require"), add: true);
            }
        }

        var commands = commandNames.OrderBy(x => x, StringComparer.Ordinal)
            .Select(name => registry.Commands.TryGetValue(name, out var command)
                ? command
                : throw new InvalidDataException($"Command '{name}' is referenced but not defined."))
            .ToArray();

        var enums = enumNames.OrderBy(x => x, StringComparer.Ordinal)
            .Select(name => ResolveEnum(name, registry.Enums))
            .ToArray();

        return new RegistrySelection(commands, enums, targetVersion, profile);

        void ApplyBlocks(IEnumerable<XElement> blocks, bool add)
        {
            foreach (var block in blocks)
            {
                var blockProfile = (string?)block.Attribute("profile");
                if (!string.IsNullOrEmpty(blockProfile) && !string.Equals(blockProfile, profile, StringComparison.Ordinal))
                    continue;
                var blockApi = (string?)block.Attribute("api");
                if (!string.IsNullOrEmpty(blockApi) && !string.Equals(blockApi, api, StringComparison.Ordinal))
                    continue;

                foreach (var command in block.Elements("command"))
                {
                    var name = (string?)command.Attribute("name");
                    if (string.IsNullOrEmpty(name)) continue;
                    if (add) commandNames.Add(name); else commandNames.Remove(name);
                }
                foreach (var @enum in block.Elements("enum"))
                {
                    var name = (string?)@enum.Attribute("name");
                    if (string.IsNullOrEmpty(name)) continue;
                    if (add) enumNames.Add(name); else enumNames.Remove(name);
                }
            }
        }
    }

    private static Version? ParseVersion(string? value)
        => Version.TryParse(value, out var version) ? version : null;

    private static RegistryEnum ResolveEnum(string name, IReadOnlyDictionary<string, RegistryEnum> all)
    {
        if (!all.TryGetValue(name, out var item))
            throw new InvalidDataException($"Enum '{name}' is referenced but not defined.");
        if (item.Value is not null || item.BitPos is not null || item.Alias is null)
            return item;

        var seen = new HashSet<string>(StringComparer.Ordinal) { name };
        var current = item;
        while (current.Value is null && current.BitPos is null && current.Alias is not null)
        {
            if (!seen.Add(current.Alias))
                throw new InvalidDataException($"Enum alias cycle at '{name}'.");
            if (!all.TryGetValue(current.Alias, out current))
                throw new InvalidDataException($"Enum alias '{item.Alias}' for '{name}' cannot be resolved.");
        }
        return item with { Value = current.Value, BitPos = current.BitPos, Type = current.Type ?? item.Type };
    }
}
