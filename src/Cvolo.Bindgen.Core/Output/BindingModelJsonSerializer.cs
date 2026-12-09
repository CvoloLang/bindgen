using System.Text.Json;
using System.Text.Json.Nodes;
using Cvolo.Bindgen.Core.Models;

namespace Cvolo.Bindgen.Core.Output;

/// <summary>Diagnostic serialization only; does not change source locations in the model.</summary>
public static class BindingModelJsonSerializer
{
    public static string Serialize(BindingModel model, string inputPath)
    {
        var root = JsonSerializer.SerializeToNode(model) ?? throw new InvalidOperationException("Missing binding model.");
        var baseDir = Path.GetDirectoryName(Path.GetFullPath(inputPath)) ?? Environment.CurrentDirectory;
        RewriteLocations(root, baseDir);
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private static void RewriteLocations(JsonNode? node, string baseDir)
    {
        if (node is JsonObject obj)
        {
            if (obj.TryGetPropertyValue("FilePath", out var path) && path is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrEmpty(text))
            {
                var relative = Path.IsPathRooted(text) ? Path.GetRelativePath(baseDir, text) : text;
                obj["FilePath"] = Path.IsPathRooted(relative) ? Path.GetFileName(text) : relative.Replace('\\', '/');
            }
            foreach (var property in obj.ToArray())
                RewriteLocations(property.Value, baseDir);
        }
        else if (node is JsonArray array)
        {
            foreach (var item in array) RewriteLocations(item, baseDir);
        }
    }
}
