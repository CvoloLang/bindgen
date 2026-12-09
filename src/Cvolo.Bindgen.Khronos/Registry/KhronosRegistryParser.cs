using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Cvolo.Bindgen.Khronos.Registry;

internal static class KhronosRegistryParser
{
    public static (XDocument Document, KhronosRegistryModel Model) Parse(string path)
    {
        var doc = XDocument.Load(path, LoadOptions.PreserveWhitespace | LoadOptions.SetLineInfo);
        var root = doc.Root ?? throw new InvalidDataException("XML has no root element.");
        if (root.Name.LocalName != "registry")
            throw new InvalidDataException("Expected Khronos <registry> root.");

        var commands = new Dictionary<string, RegistryCommand>(StringComparer.Ordinal);
        var commandRoot = root.Element("commands");
        if (commandRoot is not null)
        {
            foreach (var commandNode in commandRoot.Elements("command"))
            {
                var proto = commandNode.Element("proto");
                if (proto is null)
                    continue;
                var name = proto.Element("name")?.Value.Trim();
                if (string.IsNullOrWhiteSpace(name))
                    continue;

                var returnType = ParseTypedNode(proto);
                var parameters = commandNode.Elements("param").Select(parameterNode =>
                {
                    var parameterName = parameterNode.Element("name")?.Value.Trim();
                    if (string.IsNullOrWhiteSpace(parameterName))
                        parameterName = "value";
                    return new RegistryParameter(parameterName!, ParseTypedNode(parameterNode));
                }).ToArray();

                commands[name!] = new RegistryCommand(name!, returnType, parameters);
            }
        }

        var enums = new Dictionary<string, RegistryEnum>(StringComparer.Ordinal);
        foreach (var enumContainer in root.Elements("enums"))
        {
            foreach (var enumNode in enumContainer.Elements("enum"))
            {
                var name = enumNode.Attribute("name")?.Value;
                if (string.IsNullOrWhiteSpace(name))
                    continue;
                enums.TryAdd(name, new RegistryEnum(
                    name,
                    enumNode.Attribute("value")?.Value,
                    enumNode.Attribute("alias")?.Value,
                    enumNode.Attribute("bitpos")?.Value,
                    enumNode.Attribute("type")?.Value));
            }
        }

        return (doc, new KhronosRegistryModel(commands, enums));
    }

    /// <summary>
    /// Reads the declarator without the XML name node. Const before each
    /// star qualifies that star's pointee; trailing top-level const is
    /// intentionally not part of the BindingType pointer model.
    /// </summary>
    private static RegistryType ParseTypedNode(XElement node)
    {
        var ptype = node.Element("ptype")?.Value.Trim();
        var text = string.Concat(node.Nodes().Select(GetNodeText));
        var parts = text.Split('*');
        var pointerConstness = new bool[parts.Length - 1];
        for (var i = 0; i < pointerConstness.Length; i++)
        {
            pointerConstness[i] = Regex.IsMatch(parts[i], @"\bconst\b");
        }

        if (string.IsNullOrWhiteSpace(ptype))
        {
            var cleaned = Regex.Replace(parts[0], @"\bconst\b", "").Trim();
            ptype = string.IsNullOrWhiteSpace(cleaned) ? "void" : cleaned;
        }

        return new RegistryType(ptype!, pointerConstness);
    }

    private static string GetNodeText(XNode node)
    {
        return node switch
        {
            XText text => text.Value,
            XElement element when element.Name.LocalName == "name" => string.Empty,
            XElement element => string.Concat(element.Nodes().Select(GetNodeText)),
            _ => string.Empty
        };
    }
}
