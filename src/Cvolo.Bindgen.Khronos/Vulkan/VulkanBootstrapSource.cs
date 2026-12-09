using System.Globalization;
using System.Xml.Linq;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Types;
using Cvolo.Bindgen.Core.Pipeline;

namespace Cvolo.Bindgen.Khronos.Vulkan;

/// <summary>
/// Lowers a deliberately bounded Vulkan 1.0 instance, device, buffer, command, image and render pass profiles.
/// Only exported loader commands and their reachable types are included;
/// requesting the complete API or extensions is not supported yet.
/// </summary>
internal sealed class VulkanBootstrapSource(XElement registry, BindingModel model)
{
    private static readonly string[] Commands =
    [
        "vkCreateInstance",
        "vkDestroyInstance",
        "vkEnumeratePhysicalDevices",
        "vkGetInstanceProcAddr",
        "vkEnumerateInstanceExtensionProperties",
        "vkEnumerateInstanceLayerProperties"
    ];

    private static readonly string[] DeviceCommands =
    [
        "vkGetPhysicalDeviceQueueFamilyProperties",
        "vkCreateDevice",
        "vkDestroyDevice",
        "vkGetDeviceQueue",
        "vkGetDeviceProcAddr",
        "vkDeviceWaitIdle"
    ];

    private static readonly string[] BufferCommands =
    [
        "vkGetPhysicalDeviceMemoryProperties",
        "vkCreateBuffer",
        "vkDestroyBuffer",
        "vkGetBufferMemoryRequirements",
        "vkAllocateMemory",
        "vkFreeMemory",
        "vkBindBufferMemory",
        "vkMapMemory",
        "vkUnmapMemory"
    ];

    private static readonly string[] CommandBufferCommands =
    [
        "vkCreateCommandPool",
        "vkDestroyCommandPool",
        "vkAllocateCommandBuffers",
        "vkFreeCommandBuffers",
        "vkBeginCommandBuffer",
        "vkEndCommandBuffer",
        "vkCmdFillBuffer",
        "vkCmdPipelineBarrier",
        "vkQueueSubmit",
        "vkQueueWaitIdle"
    ];

    private static readonly string[] ImageCommands =
    [
        "vkCreateImage",
        "vkDestroyImage",
        "vkGetImageMemoryRequirements",
        "vkBindImageMemory",
        "vkCmdClearColorImage",
        "vkCmdCopyImageToBuffer",
        "vkCreateImageView",
        "vkDestroyImageView"
    ];

    private static readonly string[] RenderPassCommands =
    [
        "vkCreateShaderModule",
        "vkDestroyShaderModule",
        "vkCreateRenderPass",
        "vkDestroyRenderPass",
        "vkCreateFramebuffer",
        "vkDestroyFramebuffer",
        "vkCmdBeginRenderPass",
        "vkCmdEndRenderPass"
    ];

    private readonly HashSet<string> _visiting = new(StringComparer.Ordinal);

    /// <summary>
    /// Requires an explicit subset and target rather than silently returning
    /// incomplete Vulkan bindings or using the generator host's ABI.
    /// </summary>
    public static BindingModel Build(XElement registry, BindingRequest request, CancellationToken cancellationToken)
    {
        if (request.Profile is not ("bootstrap" or "device" or "buffer" or "commands" or "images" or "renderpass") || request.Version is not (null or "1.0") ||
            request.ExtensionList.Count != 0)
            throw new NotSupportedException("Vulkan currently supports only --profile bootstrap, device, buffer, commands, images or renderpass, version 1.0, without extensions.");

        if (request.Target != "x86_64-unknown-linux-gnu")
            throw new NotSupportedException("Vulkan bootstrap requires --target x86_64-unknown-linux-gnu.");

        if (request.ClangArgumentList.Count != 0)
            throw new NotSupportedException("Vulkan registry generation does not accept Clang arguments.");

        var model = new BindingModel(Path.GetFileName(request.InputPath), "khronos");
        model.Metadata["api"] = "vulkan";
        model.Metadata["registry.api"] = "vulkan";
        model.Metadata["profile"] = request.Profile;
        model.Metadata["version.major"] = "1";
        model.Metadata["version.minor"] = "0";
        model.Metadata["target"] = request.Target;
        model.Metadata["sizeof.pointer"] = "8";
        model.Metadata["sizeof.long"] = "8";

        var requiredCommands = registry.Elements("feature")
            .Where(feature => SupportsVulkan(feature) && (string?)feature.Attribute("number") == "1.0")
            .SelectMany(feature => feature.Elements("require").Where(SupportsVulkan))
            .SelectMany(require => require.Elements("command"))
            .Select(command => (string?)command.Attribute("name"))
            .ToHashSet(StringComparer.Ordinal);
        var source = new VulkanBootstrapSource(registry, model);

        var commands = request.Profile switch
        {
            "device" => Commands.Concat(DeviceCommands),
            "buffer" => Commands.Concat(DeviceCommands).Concat(BufferCommands),
            "commands" => Commands.Concat(DeviceCommands).Concat(BufferCommands).Concat(CommandBufferCommands),
            "images" => Commands.Concat(DeviceCommands).Concat(BufferCommands).Concat(CommandBufferCommands).Concat(ImageCommands),
            "renderpass" => Commands.Concat(DeviceCommands).Concat(BufferCommands).Concat(CommandBufferCommands).Concat(ImageCommands).Concat(RenderPassCommands),
            _ => Commands
        };
        foreach (var name in commands)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!requiredCommands.Contains(name))
                throw new InvalidDataException($"Vulkan 1.0 does not require bootstrap command '{name}'.");

            source.ReadCommand(name);
        }

        if (request.Profile is "buffer" or "commands" or "images" or "renderpass")
        {
            source.ReadFlag("VkBufferUsageFlagBits", "VK_BUFFER_USAGE_TRANSFER_SRC_BIT");
            source.ReadFlag("VkMemoryPropertyFlagBits", "VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT");
            source.ReadFlag("VkMemoryPropertyFlagBits", "VK_MEMORY_PROPERTY_HOST_COHERENT_BIT");
        }

        if (request.Profile is "commands" or "images" or "renderpass")
        {
            source.ReadFlag("VkBufferUsageFlagBits", "VK_BUFFER_USAGE_TRANSFER_DST_BIT");
            source.ReadFlag("VkQueueFlagBits", "VK_QUEUE_GRAPHICS_BIT");
            source.ReadFlag("VkCommandBufferUsageFlagBits", "VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT");
            source.ReadFlag("VkAccessFlagBits", "VK_ACCESS_TRANSFER_WRITE_BIT");
            source.ReadFlag("VkAccessFlagBits", "VK_ACCESS_HOST_READ_BIT");
            source.ReadFlag("VkPipelineStageFlagBits", "VK_PIPELINE_STAGE_TRANSFER_BIT");
            source.ReadFlag("VkPipelineStageFlagBits", "VK_PIPELINE_STAGE_HOST_BIT");
        }

        if (request.Profile is "images" or "renderpass")
        {
            source.ReadFlag("VkImageUsageFlagBits", "VK_IMAGE_USAGE_TRANSFER_SRC_BIT");
            source.ReadFlag("VkImageUsageFlagBits", "VK_IMAGE_USAGE_TRANSFER_DST_BIT");
            source.ReadFlag("VkImageUsageFlagBits", "VK_IMAGE_USAGE_COLOR_ATTACHMENT_BIT");
            source.ReadFlag("VkImageAspectFlagBits", "VK_IMAGE_ASPECT_COLOR_BIT");
            source.ReadFlag("VkAccessFlagBits", "VK_ACCESS_TRANSFER_READ_BIT");
            source.ReadFlag("VkPipelineStageFlagBits", "VK_PIPELINE_STAGE_TOP_OF_PIPE_BIT");
        }

        if (request.Profile == "renderpass")
        {
            source.ReadFlag("VkPipelineStageFlagBits", "VK_PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT");
            source.ReadFlag("VkAccessFlagBits", "VK_ACCESS_COLOR_ATTACHMENT_WRITE_BIT");
        }

        return model;
    }

    /// <summary>
    /// Exposes the core flag bits required by the buffer profile using the
    /// registry bit position, rather than a hard-coded numeric value.
    /// </summary>
    private void ReadFlag(string groupName, string name)
    {
        var node = registry.Elements("enums").Where(group => (string?)group.Attribute("name") == groupName)
            .Elements("enum").SingleOrDefault(item => SupportsVulkan(item) && (string?)item.Attribute("name") == name);
        if (!int.TryParse((string?)node?.Attribute("bitpos"), NumberStyles.None, CultureInfo.InvariantCulture, out var bit) ||
            bit is < 0 or >= 32)
            throw new InvalidDataException($"Missing or invalid Vulkan flag '{name}'.");

        model.Add(new ConstantDeclaration(name, (1U << bit).ToString(CultureInfo.InvariantCulture), new PrimitiveType(PrimitiveKind.UInt)));
    }

    /// <summary>
    /// Reads the Vulkan variant of an exported command, ignoring Vulkan SC
    /// variants with the same spelling.
    /// </summary>
    private void ReadCommand(string name)
    {
        var command = registry.Element("commands")?.Elements("command").SingleOrDefault(node =>
            SupportsVulkan(node) && ContainsApi((string?)node.Attribute("export")) &&
            node.Element("proto")?.Element("name")?.Value == name)
            ?? throw new InvalidDataException($"Missing exported Vulkan command '{name}'.");

        var returnType = ReadTypedNode(command.Element("proto")!);
        var parameters = command.Elements("param").Where(SupportsVulkan)
            .Select(node => new Parameter(ReadName(node), ReadTypedNode(node))).ToArray();
        model.Add(new FunctionDeclaration(name, returnType, parameters));
    }

    /// <summary>
    /// Reads the registry's mixed XML declarator, including const pointer
    /// chains and fixed-size arrays. Rejects other declarator syntax.
    /// </summary>
    private BindingType ReadTypedNode(XElement node)
    {
        var typeNode = node.Element("type") ?? throw new InvalidDataException("Missing Vulkan declarator type.");
        var nameNode = node.Element("name") ?? throw new InvalidDataException("Missing Vulkan declarator name.");
        var prefix = string.Concat(node.Nodes().TakeWhile(child => child != nameNode)
            .Where(child => child != typeNode).Select(NodeText));
        var compact = string.Concat(prefix.Replace("const", "", StringComparison.Ordinal).Where(c => !char.IsWhiteSpace(c)));
        if (compact.Any(c => c != '*'))
            throw new NotSupportedException($"Unsupported Vulkan declarator '{node.Value}'.");

        BindingType type = ReadType(typeNode.Value.Trim());

        foreach (var character in compact)
        {
            type = new PointerType(type, prefix.Contains("const", StringComparison.Ordinal));
        }

        var suffix = string.Concat(node.Nodes().SkipWhile(child => child != nameNode).Skip(1)
            .Where(child => child is not XElement { Name.LocalName: "comment" }).Select(NodeText)).Trim();
        if (suffix.Length == 0)
            return type;

        if (suffix.StartsWith('[') && suffix.EndsWith(']'))
        {
            var length = suffix[1..^1].Trim();
            if (!long.TryParse(length, NumberStyles.None, CultureInfo.InvariantCulture, out var size))
            {
                var value = registry.Elements("enums").Elements("enum").SingleOrDefault(item =>
                    SupportsVulkan(item) && (string?)item.Attribute("name") == length)?.Attribute("value")?.Value;
                if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out size))
                    throw new InvalidDataException($"Unresolved Vulkan array length '{length}'.");
            }

            if (size > 0)
                return new ArrayType(type, size);
        }

        throw new NotSupportedException($"Unsupported Vulkan array declarator '{node.Value}'.");
    }

    /// <summary>
    /// Resolves reachable registry types. Dispatchable handles are pointers
    /// to opaque objects; a pointer to a handle remains a nested pointer in
    /// the binding model. Allocator records are opaque in this profile.
    /// </summary>
    private BindingType ReadType(string name)
    {
        switch (name)
        {
            case "void":
                return new PrimitiveType(PrimitiveKind.Void);
            case "char":
                return new PrimitiveType(PrimitiveKind.Char);
            case "uint32_t":
                return new PrimitiveType(PrimitiveKind.UInt);
            case "int32_t":
                return new PrimitiveType(PrimitiveKind.Int);
            case "size_t":
                return new NamedType(name);
            case "uint64_t":
                return new PrimitiveType(PrimitiveKind.ULongLong);
            case "float":
                return new PrimitiveType(PrimitiveKind.Float);
        }

        var node = registry.Element("types")?.Elements("type").SingleOrDefault(type =>
            SupportsVulkan(type) && ((string?)type.Attribute("name") ?? type.Element("name")?.Value) == name)
            ?? throw new InvalidDataException($"Missing Vulkan type '{name}'.");
        var category = (string?)node.Attribute("category");

        if (category is "basetype" or "bitmask")
        {
            var underlying = node.Element("type")?.Value ?? throw new InvalidDataException($"Missing base type of '{name}'.");
            if (!_visiting.Add(name))
                throw new InvalidDataException($"Cyclic Vulkan typedef '{name}'.");

            try
            {
                return ReadType(underlying);
            }
            finally
            {
                _visiting.Remove(name);
            }
        }

        if (category == "handle")
        {
            var handleKind = node.Element("type")?.Value;
            // The supported Linux x64 header ABI defines
            // VK_USE_64_BIT_PTR_DEFINES=1, including non-dispatchable handles.
            // Admit only the non-dispatchable types used by the selected subsets.
            var supportedNonDispatchable = name is "VkBuffer" or "VkDeviceMemory" or
                "VkCommandPool" or "VkRenderPass" or "VkFramebuffer" or "VkSemaphore" or "VkFence" or "VkImage" or "VkImageView" or "VkShaderModule";
            if (handleKind != "VK_DEFINE_HANDLE" &&
                !(handleKind == "VK_DEFINE_NON_DISPATCHABLE_HANDLE" && supportedNonDispatchable))
                throw new NotSupportedException($"Non-dispatchable Vulkan handle '{name}' is not in the supported profiles.");

            if (model.Find<StructDeclaration>(name) is null)
            {
                model.Add(new StructDeclaration(name, [], IsOpaque: true));
            }

            return new PointerType(new NamedType(name));
        }

        if (model.Declarations.Any(declaration => declaration.NativeName == name))
            return new NamedType(name);

        if (!_visiting.Add(name))
            throw new InvalidDataException($"Cyclic Vulkan type '{name}'.");

        try
        {
            switch (category)
            {
                case "enum" when name is "VkResult" or "VkStructureType" or "VkSharingMode" or "VkCommandBufferLevel" or "VkImageLayout" or
                    "VkImageType" or "VkFormat" or "VkImageTiling" or "VkSampleCountFlagBits" or "VkImageViewType" or "VkComponentSwizzle" or
                    "VkAttachmentLoadOp" or "VkAttachmentStoreOp" or "VkPipelineBindPoint" or "VkSubpassContents":
                    ReadEnum(name);
                    break;
                case "struct" when name == "VkAllocationCallbacks":
                    model.Add(new StructDeclaration(name, [], IsOpaque: true));
                    break;
                case "struct" when name is "VkApplicationInfo" or "VkInstanceCreateInfo" or "VkExtensionProperties" or "VkLayerProperties" or
                    "VkDeviceQueueCreateInfo" or "VkDeviceCreateInfo" or "VkPhysicalDeviceFeatures" or "VkQueueFamilyProperties" or "VkExtent3D" or
                    "VkBufferCreateInfo" or "VkMemoryAllocateInfo" or "VkMemoryRequirements" or "VkPhysicalDeviceMemoryProperties" or "VkMemoryType" or "VkMemoryHeap" or
                    "VkCommandPoolCreateInfo" or "VkCommandBufferAllocateInfo" or "VkCommandBufferBeginInfo" or "VkCommandBufferInheritanceInfo" or "VkSubmitInfo" or
                    "VkMemoryBarrier" or "VkBufferMemoryBarrier" or "VkImageMemoryBarrier" or "VkImageSubresourceRange" or
                    "VkImageCreateInfo" or "VkBufferImageCopy" or "VkImageSubresourceLayers" or "VkOffset3D" or "VkImageViewCreateInfo" or "VkComponentMapping" or
                    "VkShaderModuleCreateInfo" or "VkRenderPassCreateInfo" or "VkAttachmentDescription" or "VkAttachmentReference" or "VkSubpassDescription" or
                    "VkSubpassDependency" or "VkFramebufferCreateInfo" or "VkRenderPassBeginInfo" or "VkRect2D" or "VkOffset2D" or "VkExtent2D" or "VkClearDepthStencilValue":
                    var fields = node.Elements("member").Where(SupportsVulkan)
                        .Select(member => new Field(ReadName(member), ReadTypedNode(member))).ToArray();
                    model.Add(new StructDeclaration(name, fields));
                    break;
                case "union" when name is "VkClearColorValue" or "VkClearValue":
                    var colorFields = node.Elements("member").Where(SupportsVulkan)
                        .Select(member => new Field(ReadName(member), ReadTypedNode(member))).ToArray();
                    model.Add(new UnionDeclaration(name, colorFields));
                    break;
                case "funcpointer" when name == "PFN_vkVoidFunction":
                    if (string.Concat(node.Value.Where(c => !char.IsWhiteSpace(c))) != "typedefvoid(VKAPI_PTR*PFN_vkVoidFunction)(void);")
                        throw new NotSupportedException("Unsupported PFN_vkVoidFunction declaration.");

                    model.Add(new CallbackDeclaration(name, new PrimitiveType(PrimitiveKind.Void), []));
                    break;
                default:
                    throw new NotSupportedException($"Vulkan type '{name}' ({category}) is outside the bootstrap profile.");
            }

            return new NamedType(name);
        }
        finally
        {
            _visiting.Remove(name);
        }
    }

    /// <summary>
    /// Uses the core integer enum definitions. Vulkan's C enums occupy a
    /// 32-bit slot on the supported Linux x64 ABI; VkResult is signed.
    /// Extended enum values and aliases are not selected in this profile.
    /// </summary>
    private void ReadEnum(string name)
    {
        var group = registry.Elements("enums").SingleOrDefault(node => (string?)node.Attribute("name") == name)
            ?? throw new InvalidDataException($"Missing enum group '{name}'.");
        var values = new List<EnumValue>();
        var signed = name == "VkResult";

        foreach (var node in group.Elements("enum").Where(SupportsVulkan))
        {
            var value = (string?)node.Attribute("value");
            if (name == "VkSampleCountFlagBits")
            {
                if (!int.TryParse((string?)node.Attribute("bitpos"), NumberStyles.None, CultureInfo.InvariantCulture, out var bit) ||
                    bit is < 0 or >= 31)
                    throw new NotSupportedException($"Unsupported Vulkan sample count bit position in '{name}'.");

                value = (1U << bit).ToString(CultureInfo.InvariantCulture);
            }

            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var integer) ||
                (!signed && integer < 0))
                throw new NotSupportedException($"Unsupported Vulkan enum value '{value}' in '{name}'.");

            values.Add(new EnumValue((string?)node.Attribute("name") ?? throw new InvalidDataException("Missing enum name."), value));
        }

        if (values.Count == 0)
            throw new InvalidDataException($"Empty enum group '{name}'.");

        model.Add(new EnumDeclaration(name, new PrimitiveType(signed ? PrimitiveKind.Int : PrimitiveKind.UInt), values));
    }

    private static bool SupportsVulkan(XElement node)
    {
        var api = (string?)node.Attribute("api");
        return api is null || ContainsApi(api);
    }

    private static bool ContainsApi(string? apis)
    {
        return apis?.Split(',', StringSplitOptions.TrimEntries).Contains("vulkan", StringComparer.Ordinal) == true;
    }

    private static string ReadName(XElement node)
    {
        return node.Element("name")?.Value ?? throw new InvalidDataException("Missing Vulkan declaration name.");
    }

    private static string NodeText(XNode node)
    {
        return node switch
        {
            XText text => text.Value,
            XElement element => element.Value,
            _ => string.Empty
        };
    }
}
