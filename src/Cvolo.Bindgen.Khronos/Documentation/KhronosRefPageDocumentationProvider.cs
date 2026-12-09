using System.Text.RegularExpressions;
using System.Xml.Linq;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Metadata;
using BindingDocumentation = Cvolo.Bindgen.Core.Models.Metadata.Documentation;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Docs;
using Cvolo.Bindgen.Core.Pipeline;

namespace Cvolo.Bindgen.Khronos.Documentation;

internal sealed class KhronosRefPageDocumentationProvider : IDocumentationProvider
{
    public Task EnrichAsync(BindingModel model, BindingRequest request, DiagnosticBag diagnostics, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.RefPagesDirectory) || !Directory.Exists(request.RefPagesDirectory))
            return Task.CompletedTask;

        var docs = Load(request.RefPagesDirectory!);
        if (docs.Count == 0)
            return Task.CompletedTask;

        // Records are immutable; replace function declarations in model by rebuilding only when docs exist.
        // BindingModel deliberately exposes only Add, so enrich through reflection-free copy into a temporary list
        // is avoided here: Khronos source itself already owns function creation. We attach docs via a side map in metadata.
        // The emitter understands doc.<nativeName>.summary / remarks below.
        foreach (var function in model.Functions)
        {
            if (!docs.TryGetValue(function.NativeName, out var doc))
                continue;
            function.Documentation = doc;
        }

        return Task.CompletedTask;
    }

    private static Dictionary<string, BindingDocumentation> Load(string directory)
    {
        var result = new Dictionary<string, BindingDocumentation>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(directory, "*.xml", SearchOption.AllDirectories))
        {
            try
            {
                var doc = XDocument.Load(file, LoadOptions.PreserveWhitespace);
                var root = doc.Root;
                if (root is null) continue;
                var name = root.Descendants().FirstOrDefault(x => x.Name.LocalName == "refname")?.Value.Trim();
                var purpose = root.Descendants().FirstOrDefault(x => x.Name.LocalName == "refpurpose")?.Value.Trim();
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(purpose) || !name.StartsWith("gl", StringComparison.Ordinal))
                    continue;

                var descriptionSection = root.Descendants().FirstOrDefault(x =>
                    x.Name.LocalName == "refsect1" &&
                    string.Equals(x.Elements().FirstOrDefault(y => y.Name.LocalName == "title")?.Value.Trim(), "Description", StringComparison.OrdinalIgnoreCase));
                var description = descriptionSection?.Descendants().FirstOrDefault(x => x.Name.LocalName == "para")?.Value.Trim();
                result[name] = new BindingDocumentation(Normalize(purpose), string.IsNullOrWhiteSpace(description) ? null : Normalize(description));
            }
            catch
            {
                // Some DocBook files depend on external entities. Ignore those rather than making docs fatal.
            }
        }
        return result;
    }

    private static string Normalize(string value) => Regex.Replace(value, @"\s+", " ").Trim();
}
