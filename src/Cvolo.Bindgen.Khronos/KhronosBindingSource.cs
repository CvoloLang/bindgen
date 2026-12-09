using System.Globalization;
using System.Xml.Linq;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Metadata;
using Cvolo.Bindgen.Core.Models.Types;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Pipeline;
using Cvolo.Bindgen.Core.Sources;
using Cvolo.Bindgen.Khronos.OpenGL;
using Cvolo.Bindgen.Khronos.Registry;
using Cvolo.Bindgen.Khronos.Vulkan;

namespace Cvolo.Bindgen.Khronos;

public sealed class KhronosBindingSource : IBindingSource
{
    public string Id => "khronos";

    public bool CanHandle(BindingRequest request)
    {
        if (!Path.GetExtension(request.InputPath).Equals(".xml", StringComparison.OrdinalIgnoreCase))
            return false;
        try
        {
            using var stream = File.OpenRead(request.InputPath);
            var doc = XDocument.Load(stream, LoadOptions.None);
            return string.Equals(doc.Root?.Name.LocalName, "registry", StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    public Task<BindingModel> ReadAsync(BindingRequest request, DiagnosticBag diagnostics, CancellationToken cancellationToken = default)
    {
        if (request.PreviewLayout)
            throw new NotSupportedException("Khronos registry generation does not support --preview-layout; native C header measurements are required.");

        var path = Path.GetFullPath(request.InputPath);
        var (document, registry) = KhronosRegistryParser.Parse(path);
        var root = document.Root!;

        var explicitApi = request.Api?.ToLowerInvariant();
        var looksLikeOpenGl = root.Elements("feature").Any(x => string.Equals((string?)x.Attribute("api"), "gl", StringComparison.Ordinal));
        var looksLikeVulkan = root.Elements("feature").Any(x => ((string?)x.Attribute("api"))?.StartsWith("vulkan", StringComparison.Ordinal) == true)
                              || root.Elements("types").Elements("type").Any(x => x.Value.Contains("VkInstance", StringComparison.Ordinal));

        if ((explicitApi is null or "opengl" or "gl") && looksLikeOpenGl)
            return Task.FromResult(BuildOpenGl(document, registry, request));

        if ((explicitApi is null or "vulkan" or "vk") && looksLikeVulkan)
            return Task.FromResult(VulkanBootstrapSource.Build(root, request, cancellationToken));

        throw new InvalidDataException("Khronos registry API could not be detected. Use --api opengl or --api vulkan.");
    }

    private static BindingModel BuildOpenGl(XDocument document, KhronosRegistryModel registry, BindingRequest request)
    {
        var selection = OpenGLSelector.Select(document, registry, request);
        var model = new BindingModel(Path.GetFileName(request.InputPath), "khronos");
        model.Metadata["api"] = "opengl";
        model.Metadata["registry.api"] = "gl";
        model.Metadata["version.major"] = selection.Version.Major.ToString(CultureInfo.InvariantCulture);
        model.Metadata["version.minor"] = selection.Version.Minor.ToString(CultureInfo.InvariantCulture);
        model.Metadata["profile"] = selection.Profile;
        OpenGLTargetAbi.Apply(model, request);

        foreach (var command in selection.Commands)
        {
            model.Add(new FunctionDeclaration(
                command.Name,
                ToType(command.ReturnType),
                command.Parameters.Select(x => new Parameter(x.Name, ToType(x.Type))).ToArray(),
                CallingConvention.System));
        }

        foreach (var item in selection.Enums)
        {
            var (type, value) = TranslateEnum(item);
            model.Add(new ConstantDeclaration(item.Name, value, type));
        }

        var referencedTypes = selection.Commands
            .SelectMany(x => x.Parameters.Select(p => p.Type.NativeType).Append(x.ReturnType.NativeType))
            .ToHashSet(StringComparer.Ordinal);

        if (referencedTypes.Contains("GLDEBUGPROC"))
            model.Add(OpenGlDebugCallback("GLDEBUGPROC"));
        if (referencedTypes.Contains("GLDEBUGPROCARB"))
            model.Add(OpenGlDebugCallback("GLDEBUGPROCARB"));
        if (referencedTypes.Contains("GLDEBUGPROCKHR"))
            model.Add(OpenGlDebugCallback("GLDEBUGPROCKHR"));

        return model;
    }

    private static CallbackDeclaration OpenGlDebugCallback(string name)
        => new(
            name,
            new PrimitiveType(PrimitiveKind.Void),
            [
                new Parameter("source", new PrimitiveType(PrimitiveKind.UInt)),
                new Parameter("type", new PrimitiveType(PrimitiveKind.UInt)),
                new Parameter("id", new PrimitiveType(PrimitiveKind.UInt)),
                new Parameter("severity", new PrimitiveType(PrimitiveKind.UInt)),
                new Parameter("length", new PrimitiveType(PrimitiveKind.Int)),
                new Parameter("message", new PointerType(new PrimitiveType(PrimitiveKind.Char), true)),
                new Parameter("userParam", new PointerType(new PrimitiveType(PrimitiveKind.Void)))
            ],
            CallingConvention.System);

    private static BindingType ToType(RegistryType nativeType)
    {
        BindingType type = nativeType.NativeType == "void"
            ? new PrimitiveType(PrimitiveKind.Void)
            : new NamedType(nativeType.NativeType);
        foreach (var isConst in nativeType.PointerConstness)
        {
            type = new PointerType(type, isConst);
        }

        return type;
    }

    private static (BindingType Type, string Value) TranslateEnum(RegistryEnum item)
    {
        if (item.BitPos is not null && int.TryParse(item.BitPos, NumberStyles.Integer, CultureInfo.InvariantCulture, out var bit))
            return bit < 32
                ? (new PrimitiveType(PrimitiveKind.UInt), $"(1U << {bit})")
                : (new PrimitiveType(PrimitiveKind.ULongLong), $"(1UL << {bit})");

        if (string.IsNullOrWhiteSpace(item.Value))
            throw new InvalidDataException($"Enum '{item.Name}' has no resolved value.");

        var raw = item.Value!.Trim();
        raw = raw.Replace("ULL", "UL", StringComparison.OrdinalIgnoreCase)
            .Replace("LLU", "UL", StringComparison.OrdinalIgnoreCase)
            .Replace("LL", "L", StringComparison.OrdinalIgnoreCase);

        if (item.Name is "GL_FALSE" or "GL_TRUE")
            return (new PrimitiveType(PrimitiveKind.Byte), raw);
        if (string.Equals(item.Type, "ull", StringComparison.OrdinalIgnoreCase))
            return (new PrimitiveType(PrimitiveKind.ULongLong), EnsureSuffix(raw, "UL"));
        if (raw.StartsWith('-'))
            return (new PrimitiveType(PrimitiveKind.Int), raw);

        var clean = raw.TrimEnd('u', 'U', 'l', 'L');
        if (clean.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            && ulong.TryParse(clean[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var parsed)
            && parsed > uint.MaxValue)
            return (new PrimitiveType(PrimitiveKind.ULongLong), EnsureSuffix(raw, "UL"));

        return (new PrimitiveType(PrimitiveKind.UInt), EnsureSuffix(raw, "U"));
    }

    private static string EnsureSuffix(string value, string suffix)
    {
        var v = value.Trim();
        if (v.EndsWith("UL", StringComparison.OrdinalIgnoreCase))
            return v;
        if (v.EndsWith("U", StringComparison.OrdinalIgnoreCase))
            return suffix == "U" ? v : v[..^1] + suffix;
        if (v.EndsWith("L", StringComparison.OrdinalIgnoreCase))
            return suffix == "UL" ? v[..^1] + "UL" : v;
        if (v.StartsWith("(", StringComparison.Ordinal) || v.Contains(' '))
            return v;
        return v + suffix;
    }
}
