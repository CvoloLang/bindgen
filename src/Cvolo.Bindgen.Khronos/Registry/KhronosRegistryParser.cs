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

                var (returnType, returnPointers, _) = ParseTypedNode(proto);
                var parameters = commandNode.Elements("param").Select(parameterNode =>
                {
                    var parameterName = parameterNode.Element("name")?.Value.Trim();
                    if (string.IsNullOrWhiteSpace(parameterName))
                        parameterName = "value";
                    var (type, pointers, isConst) = ParseTypedNode(parameterNode);
                    return new RegistryParameter(parameterName!, type, pointers, isConst);
                }).ToArray();

                commands[name!] = new RegistryCommand(name!, returnType, returnPointers, parameters);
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

    private static (string Type, int PointerDepth, bool IsConst) ParseTypedNode(XElement node)
    {
        var name = node.Element("name")?.Value ?? string.Empty;
        var ptype = node.Element("ptype")?.Value.Trim();
        var text = string.Concat(node.Nodes().Select(GetNodeText));
        if (!string.IsNullOrEmpty(name))
            text = text.Replace(name, string.Empty, StringComparison.Ordinal);

        var isConst = text.Contains("const", StringComparison.Ordinal);
        var pointerDepth = text.Count(c => c == '*');
        if (string.IsNullOrWhiteSpace(ptype))
        {
            var cleaned = text.Replace("const", string.Empty, StringComparison.Ordinal)
                .Replace("*", string.Empty, StringComparison.Ordinal)
                .Trim();
            ptype = string.IsNullOrWhiteSpace(cleaned) ? "void" : cleaned;
        }
        return (ptype!, pointerDepth, isConst);
    }

    private static string GetNodeText(XNode node) => node switch
    {
        XText text => text.Value,
        XElement element when element.Name.LocalName == "name" => element.Value,
        XElement element => string.Concat(element.Nodes().Select(GetNodeText)),
        _ => string.Empty
    };
}
