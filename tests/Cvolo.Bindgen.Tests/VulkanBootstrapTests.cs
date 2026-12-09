using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Types;
using Cvolo.Bindgen.Core.Output;
using Cvolo.Bindgen.Core.Pipeline;
using Cvolo.Bindgen.Core.Profiles;
using Cvolo.Bindgen.Core.Sources;
using Cvolo.Bindgen.Khronos;
using Cvolo.Bindgen.Khronos.Vulkan;
using Xunit;

namespace Cvolo.Bindgen.Tests;

public sealed class VulkanBootstrapTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("bindgen-vulkan-").FullName;

    [Fact]
    public async Task GeneratesOnlyExportedBootstrapCommandsAndReachableTypes()
    {
        var request = await CreateRequestAsync();
        var result = await CreatePipeline().RunAsync(request, writeOutput: false);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Select(d => d.Message)));

        var model = result.Model!;
        Assert.Equal("vulkan", model.Metadata["api"]);
        Assert.Equal("bootstrap", model.Metadata["profile"]);
        Assert.Equal("8", model.Metadata["sizeof.pointer"]);
        Assert.Equal(6, model.Functions.Count());
        Assert.Null(model.Find<FunctionDeclaration>("vkCreateDevice"));

        var resultType = model.Find<EnumDeclaration>("VkResult")!;
        Assert.Equal(new PrimitiveType(PrimitiveKind.Int), resultType.StorageType);
        Assert.Contains(resultType.Values, value => value.Name == "VK_ERROR_INITIALIZATION_FAILED" && value.Value == "-3");

        var structure = model.Find<StructDeclaration>("VkInstanceCreateInfo")!;
        Assert.False(structure.IsOpaque);
        Assert.Equal(new PrimitiveType(PrimitiveKind.UInt), structure.Fields.Single(field => field.Name == "flags").Type);
        Assert.IsType<PointerType>(Assert.IsType<PointerType>(structure.Fields.Single(field => field.Name == "ppEnabledExtensionNames").Type).ElementType);
        Assert.True(model.Find<StructDeclaration>("VkAllocationCallbacks")!.IsOpaque);

        var extension = model.Find<StructDeclaration>("VkExtensionProperties")!;
        Assert.Equal(new ArrayType(new PrimitiveType(PrimitiveKind.Char), 256), extension.Fields[0].Type);

        var create = model.Find<FunctionDeclaration>("vkCreateInstance")!;
        Assert.Equal(new PointerType(new NamedType("VkInstance")), Assert.IsType<PointerType>(create.Parameters[2].Type).ElementType);
        Assert.Equal(new NamedType("PFN_vkVoidFunction"), model.Find<FunctionDeclaration>("vkGetInstanceProcAddr")!.ReturnType);
        Assert.Empty(model.Find<CallbackDeclaration>("PFN_vkVoidFunction")!.Parameters);

        var native = result.Output!.Files.Single(file => file.RelativePath == "VulkanNative.cvl").Content;
        var types = result.Output.Files.Single(file => file.RelativePath == "VulkanTypes.cvl").Content;
        Assert.Contains("[LibraryImport(\"vulkan\")]", native);
        Assert.Contains("[ImportName(\"vkCreateInstance\")]", native);
        Assert.Contains("int CreateInstance(VkInstanceCreateInfo* pCreateInfo, void* pAllocator, nint* pInstance)", native);
        Assert.Contains("public enum VkResult : int", types);
        Assert.Contains("public enum VkStructureType : uint", types);
        Assert.DoesNotContain("enum Result :", types);
        Assert.Contains("char[256] ExtensionName;", types);
        Assert.Contains("nint* PpEnabledExtensionNames;", types);
        Assert.DoesNotContain("vkCreateDevice", native);
    }

    [Fact]
    public async Task DeviceProfileExtendsBootstrapWithoutChangingHandleAbi()
    {
        var request = await CreateRequestAsync();
        var result = await CreatePipeline().RunAsync(request with { Profile = "device" }, writeOutput: false);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Select(d => d.Message)));

        var model = result.Model!;
        Assert.Equal("device", model.Metadata["profile"]);
        Assert.Equal(12, model.Functions.Count());
        var queue = model.Find<StructDeclaration>("VkDeviceQueueCreateInfo")!;
        Assert.Equal(new PointerType(new PrimitiveType(PrimitiveKind.Float), true), queue.Fields.Single(field => field.Name == "pQueuePriorities").Type);
        var properties = model.Find<StructDeclaration>("VkQueueFamilyProperties")!;
        Assert.Equal(new NamedType("VkExtent3D"), properties.Fields.Single(field => field.Name == "minImageTransferGranularity").Type);
        Assert.True(model.Find<StructDeclaration>("VkDevice")!.IsOpaque);
        Assert.True(model.Find<StructDeclaration>("VkQueue")!.IsOpaque);
        var native = result.Output!.Files.Single(file => file.RelativePath == "VulkanNative.cvl").Content;
        Assert.Contains("int CreateDevice(void* physicalDevice, VkDeviceCreateInfo* pCreateInfo, void* pAllocator, nint* pDevice)", native);
        Assert.Contains("void GetDeviceQueue(void* device, uint queueFamilyIndex, uint queueIndex, nint* pQueue)", native);
        Assert.Contains("[ImportName(\"vkGetDeviceProcAddr\")]", native);
    }

    [Fact]
    public async Task BufferProfilePreservesHandleIndirectionAndMemoryWidths()
    {
        var request = await CreateRequestAsync();
        var result = await CreatePipeline().RunAsync(request with { Profile = "buffer" }, writeOutput: false);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Select(d => d.Message)));

        var model = result.Model!;
        Assert.Equal(21, model.Functions.Count());
        Assert.Null(model.Find<FunctionDeclaration>("vkQueueSubmit"));
        Assert.True(model.Find<StructDeclaration>("VkBuffer")!.IsOpaque);
        Assert.True(model.Find<StructDeclaration>("VkDeviceMemory")!.IsOpaque);
        var bind = model.Find<FunctionDeclaration>("vkBindBufferMemory")!;
        Assert.Equal(new PointerType(new NamedType("VkBuffer")), bind.Parameters[1].Type);
        Assert.Equal(new PointerType(new NamedType("VkDeviceMemory")), bind.Parameters[2].Type);
        Assert.Equal(new PrimitiveType(PrimitiveKind.ULongLong), bind.Parameters[3].Type);

        var properties = model.Find<StructDeclaration>("VkPhysicalDeviceMemoryProperties")!;
        Assert.Equal(new ArrayType(new NamedType("VkMemoryType"), 32), properties.Fields.Single(field => field.Name == "memoryTypes").Type);
        Assert.Contains(model.Constants, constant => constant.NativeName == "VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT" &&
            constant.Value == "2" && constant.Type == new PrimitiveType(PrimitiveKind.UInt));

        var native = result.Output!.Files.Single(file => file.RelativePath == "VulkanNative.cvl").Content;
        Assert.Contains("int BindBufferMemory(void* device, void* buffer, void* memory, ulong memoryOffset)", native);
        Assert.Contains("int MapMemory(void* device, void* memory, ulong offset, ulong size, uint flags, nint* ppData)", native);
    }

    [Fact]
    public async Task CommandsProfilePreservesSubmissionAndBarrierAbi()
    {
        var request = await CreateRequestAsync();
        var result = await CreatePipeline().RunAsync(request with { Profile = "commands" }, writeOutput: false);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Select(d => d.Message)));

        var model = result.Model!;
        Assert.Equal(31, model.Functions.Count());
        Assert.Null(model.Find<FunctionDeclaration>("vkCreateImage"));
        Assert.True(model.Find<StructDeclaration>("VkCommandPool")!.IsOpaque);
        Assert.True(model.Find<StructDeclaration>("VkCommandBuffer")!.IsOpaque);
        Assert.True(model.Find<StructDeclaration>("VkFence")!.IsOpaque);

        var submit = model.Find<StructDeclaration>("VkSubmitInfo")!;
        Assert.Equal(new PointerType(new PointerType(new NamedType("VkCommandBuffer")), true), submit.Fields.Single(field => field.Name == "pCommandBuffers").Type);
        var barrier = model.Find<StructDeclaration>("VkMemoryBarrier")!;
        Assert.Equal(new PrimitiveType(PrimitiveKind.UInt), barrier.Fields.Single(field => field.Name == "srcAccessMask").Type);
        Assert.Equal(new NamedType("VkImageSubresourceRange"), model.Find<StructDeclaration>("VkImageMemoryBarrier")!.Fields.Single(field => field.Name == "subresourceRange").Type);
        Assert.Contains(model.Constants, constant => constant.NativeName == "VK_ACCESS_HOST_READ_BIT" &&
            constant.Value == "8192" && constant.Type == new PrimitiveType(PrimitiveKind.UInt));

        var native = result.Output!.Files.Single(file => file.RelativePath == "VulkanNative.cvl").Content;
        Assert.Contains("void CmdFillBuffer(void* commandBuffer, void* dstBuffer, ulong dstOffset, ulong size, uint data)", native);
        Assert.Contains("int QueueSubmit(void* queue, uint submitCount, VkSubmitInfo* pSubmits, void* fence)", native);
        Assert.Contains("VkMemoryBarrier* pMemoryBarriers", native);
        Assert.Contains("VkBufferMemoryBarrier* pBufferMemoryBarriers", native);
        Assert.Contains("VkImageMemoryBarrier* pImageMemoryBarriers", native);
    }

    [Theory]
    [InlineData("VK_ACCESS_HOST_READ_BIT", "VK_UNKNOWN_BIT")]
    [InlineData("<command name=\"vkCmdPipelineBarrier\"/>", "")]
    public async Task CommandsProfileRejectsMissingSynchronizationDeclarations(string original, string replacement)
    {
        var request = await CreateRequestAsync();
        var xml = await File.ReadAllTextAsync(request.InputPath);
        await File.WriteAllTextAsync(request.InputPath, xml.Replace(original, replacement, StringComparison.Ordinal));

        var result = await CreatePipeline().RunAsync(request with { Profile = "commands" }, writeOutput: false);

        Assert.False(result.Success);
    }

    [Fact]
    public async Task ImageProfilePreservesRawUnionAndSampleCountBits()
    {
        var request = await CreateRequestAsync();
        var result = await CreatePipeline().RunAsync(request with { Profile = "images" }, writeOutput: false);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Select(d => d.Message)));

        var model = result.Model!;
        Assert.Equal(39, model.Functions.Count());
        Assert.Null(model.Find<FunctionDeclaration>("vkCreateShaderModule"));
        var color = model.Find<UnionDeclaration>("VkClearColorValue")!;
        Assert.False(color.IsOpaque);
        Assert.Equal(3, color.Fields.Count);
        Assert.Equal(new ArrayType(new PrimitiveType(PrimitiveKind.Float), 4), color.Fields[0].Type);
        Assert.Equal(new ArrayType(new PrimitiveType(PrimitiveKind.Int), 4), color.Fields[1].Type);
        Assert.Equal(new ArrayType(new PrimitiveType(PrimitiveKind.UInt), 4), color.Fields[2].Type);

        var samples = model.Find<EnumDeclaration>("VkSampleCountFlagBits")!;
        Assert.Equal(new PrimitiveType(PrimitiveKind.UInt), samples.StorageType);
        Assert.Contains(samples.Values, value => value.Name == "VK_SAMPLE_COUNT_4_BIT" && value.Value == "4");
        Assert.True(model.Find<StructDeclaration>("VkImageView")!.IsOpaque);

        var native = result.Output!.Files.Single(file => file.RelativePath == "VulkanNative.cvl").Content;
        var types = result.Output.Files.Single(file => file.RelativePath == "VulkanTypes.cvl").Content;
        Assert.Contains("unsafe union VkClearColorValue", types);
        Assert.Contains("float[4] Float32;", types);
        Assert.Contains("int CreateImage(void* device, VkImageCreateInfo* pCreateInfo, void* pAllocator, nint* pImage)", native);
        Assert.Contains("VkClearColorValue* pColor", native);
        Assert.Contains("VkBufferImageCopy* pRegions", native);
    }

    [Theory]
    [InlineData("bitpos=\"2\" name=\"VK_SAMPLE_COUNT_4_BIT\"", "bitpos=\"31\" name=\"VK_SAMPLE_COUNT_4_BIT\"")]
    [InlineData("VK_IMAGE_ASPECT_COLOR_BIT", "VK_UNKNOWN_BIT")]
    public async Task ImageProfileRejectsInvalidOrMissingFlagBits(string original, string replacement)
    {
        var request = await CreateRequestAsync();
        var xml = await File.ReadAllTextAsync(request.InputPath);
        Assert.Contains(original, xml);
        await File.WriteAllTextAsync(request.InputPath, xml.Replace(original, replacement, StringComparison.Ordinal));

        var result = await CreatePipeline().RunAsync(request with { Profile = "images" }, writeOutput: false);
        Assert.False(result.Success);
    }

    [Fact]
    public async Task RenderPassProfilePreservesShaderSizeAndNestedClearUnion()
    {
        var request = await CreateRequestAsync();
        var result = await CreatePipeline().RunAsync(request with { Profile = "renderpass" }, writeOutput: false);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Select(d => d.Message)));

        var model = result.Model!;
        Assert.Equal(47, model.Functions.Count());
        var shader = model.Find<StructDeclaration>("VkShaderModuleCreateInfo")!;
        Assert.Equal(new NamedType("size_t"), shader.Fields.Single(field => field.Name == "codeSize").Type);
        Assert.Equal(new PointerType(new PrimitiveType(PrimitiveKind.UInt), true), shader.Fields.Single(field => field.Name == "pCode").Type);

        var clear = model.Find<UnionDeclaration>("VkClearValue")!;
        Assert.Equal(new NamedType("VkClearColorValue"), clear.Fields[0].Type);
        Assert.Equal(new NamedType("VkClearDepthStencilValue"), clear.Fields[1].Type);
        Assert.True(model.Find<StructDeclaration>("VkShaderModule")!.IsOpaque);

        var types = result.Output!.Files.Single(file => file.RelativePath == "VulkanTypes.cvl").Content;
        var native = result.Output.Files.Single(file => file.RelativePath == "VulkanNative.cvl").Content;
        Assert.Contains("nuint CodeSize;", types);
        Assert.Contains("uint* PCode;", types);
        Assert.Contains("unsafe union VkClearValue", types);
        Assert.Contains("VkClearColorValue Color;", types);
        Assert.Contains("nint* PAttachments;", types);
        Assert.Contains("int CreateShaderModule(void* device, VkShaderModuleCreateInfo* pCreateInfo, void* pAllocator, nint* pShaderModule)", native);
        Assert.Contains("void CmdBeginRenderPass(void* commandBuffer, VkRenderPassBeginInfo* pRenderPassBegin, uint contents)", native);
    }

    [Theory]
    [InlineData("VK_ACCESS_COLOR_ATTACHMENT_WRITE_BIT", "VK_UNKNOWN_BIT")]
    [InlineData("<command name=\"vkCreateShaderModule\"/>", "")]
    public async Task RenderPassProfileRejectsMissingDeclarations(string original, string replacement)
    {
        var request = await CreateRequestAsync();
        var xml = await File.ReadAllTextAsync(request.InputPath);
        Assert.Contains(original, xml);
        await File.WriteAllTextAsync(request.InputPath, xml.Replace(original, replacement, StringComparison.Ordinal));

        var result = await CreatePipeline().RunAsync(request with { Profile = "renderpass" }, writeOutput: false);

        Assert.False(result.Success);
    }

    [Fact]
    public async Task RejectsMissingBufferFlag()
    {
        var request = await CreateRequestAsync();
        var xml = await File.ReadAllTextAsync(request.InputPath);
        await File.WriteAllTextAsync(request.InputPath, xml.Replace("VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT", "VK_UNKNOWN_BIT", StringComparison.Ordinal));

        var result = await CreatePipeline().RunAsync(request with { Profile = "buffer" }, writeOutput: false);

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Message.Contains("VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT"));
    }

    [Theory]
    [InlineData(null, "1.0", "x86_64-unknown-linux-gnu", null)]
    [InlineData("core", "1.0", "x86_64-unknown-linux-gnu", null)]
    [InlineData("bootstrap", "1.1", "x86_64-unknown-linux-gnu", null)]
    [InlineData("bootstrap", "1.0", "i686-unknown-linux-gnu", null)]
    [InlineData("bootstrap", "1.0", "x86_64-pc-windows-msvc", null)]
    [InlineData("bootstrap", "1.0", null, null)]
    [InlineData("bootstrap", "1.0", "x86_64-unknown-linux-gnu", "VK_KHR_surface")]
    public async Task RejectsUnsupportedRequests(string? profile, string version, string? target, string? extensions)
    {
        var request = await CreateRequestAsync();
        var result = await CreatePipeline().RunAsync(request with
        {
            Profile = profile,
            Version = version,
            Target = target,
            Extensions = extensions
        }, writeOutput: false);

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.ToolFailure &&
            diagnostic.Message.Contains("Vulkan"));
    }

    [Fact]
    public async Task RejectsNonDispatchableHandleInBootstrapSignature()
    {
        var request = await CreateRequestAsync();
        var xml = await File.ReadAllTextAsync(request.InputPath);
        await File.WriteAllTextAsync(request.InputPath, xml.Replace("VK_DEFINE_HANDLE", "VK_DEFINE_NON_DISPATCHABLE_HANDLE", StringComparison.Ordinal));

        var result = await CreatePipeline().RunAsync(request, writeOutput: false);

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Message.Contains("Non-dispatchable Vulkan handle"));
    }

    [Fact]
    public async Task RejectsMissingCoreCommand()
    {
        var request = await CreateRequestAsync();
        var xml = await File.ReadAllTextAsync(request.InputPath);
        await File.WriteAllTextAsync(request.InputPath, xml.Replace("<command name=\"vkCreateInstance\"/>", "", StringComparison.Ordinal));

        var result = await CreatePipeline().RunAsync(request, writeOutput: false);

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Message.Contains("does not require bootstrap command 'vkCreateInstance'"));
    }

    private async Task<BindingRequest> CreateRequestAsync()
    {
        var input = Path.Combine(_directory, "vk.xml");
        await File.WriteAllTextAsync(input, """
            <registry>
              <types>
                <type category="basetype">typedef <type>uint32_t</type> <name>VkFlags</name>;</type>
                <type category="bitmask">typedef <type>VkFlags</type> <name>VkInstanceCreateFlags</name>;</type>
                <type category="handle"><type>VK_DEFINE_HANDLE</type>(<name>VkInstance</name>)</type>
                <type category="handle"><type>VK_DEFINE_HANDLE</type>(<name>VkPhysicalDevice</name>)</type>
                <type category="handle"><type>VK_DEFINE_HANDLE</type>(<name>VkDevice</name>)</type>
                <type category="handle"><type>VK_DEFINE_HANDLE</type>(<name>VkQueue</name>)</type>
                <type category="basetype">typedef <type>uint32_t</type> <name>VkBool32</name>;</type>
                <type category="bitmask">typedef <type>VkFlags</type> <name>VkDeviceQueueCreateFlags</name>;</type>
                <type category="struct" name="VkDeviceQueueCreateInfo">
                  <member><type>VkDeviceQueueCreateFlags</type> <name>flags</name></member>
                  <member>const <type>float</type>* <name>pQueuePriorities</name></member>
                </type>
                <type category="struct" name="VkPhysicalDeviceFeatures">
                  <member><type>VkBool32</type> <name>robustBufferAccess</name></member>
                </type>
                <type category="struct" name="VkDeviceCreateInfo">
                  <member>const <type>VkDeviceQueueCreateInfo</type>* <name>pQueueCreateInfos</name></member>
                  <member>const <type>VkPhysicalDeviceFeatures</type>* <name>pEnabledFeatures</name></member>
                </type>
                <type category="struct" name="VkExtent3D">
                  <member><type>uint32_t</type> <name>width</name></member>
                  <member><type>uint32_t</type> <name>height</name></member>
                  <member><type>uint32_t</type> <name>depth</name></member>
                </type>
                <type category="struct" name="VkQueueFamilyProperties">
                  <member><type>VkExtent3D</type> <name>minImageTransferGranularity</name></member>
                </type>
                <type category="handle"><type>VK_DEFINE_NON_DISPATCHABLE_HANDLE</type>(<name>VkBuffer</name>)</type>
                <type category="handle"><type>VK_DEFINE_NON_DISPATCHABLE_HANDLE</type>(<name>VkDeviceMemory</name>)</type>
                <type category="basetype">typedef <type>uint64_t</type> <name>VkDeviceSize</name>;</type>
                <type category="bitmask">typedef <type>VkFlags</type> <name>VkMemoryMapFlags</name>;</type>
                <type category="struct" name="VkBufferCreateInfo">
                  <member><type>VkDeviceSize</type> <name>size</name></member>
                  <member><type>VkSharingMode</type> <name>sharingMode</name></member>
                </type>
                <type category="struct" name="VkMemoryAllocateInfo">
                  <member><type>VkDeviceSize</type> <name>allocationSize</name></member>
                </type>
                <type category="struct" name="VkMemoryRequirements">
                  <member><type>VkDeviceSize</type> <name>size</name></member>
                </type>
                <type category="struct" name="VkMemoryType">
                  <member><type>VkFlags</type> <name>propertyFlags</name></member>
                  <member><type>uint32_t</type> <name>heapIndex</name></member>
                </type>
                <type category="struct" name="VkPhysicalDeviceMemoryProperties">
                  <member><type>VkMemoryType</type> <name>memoryTypes</name>[<enum>VK_MAX_MEMORY_TYPES</enum>]</member>
                </type>
                <type category="enum" name="VkSharingMode"/>
                <type category="handle"><type>VK_DEFINE_NON_DISPATCHABLE_HANDLE</type>(<name>VkCommandPool</name>)</type>
                <type category="handle"><type>VK_DEFINE_HANDLE</type>(<name>VkCommandBuffer</name>)</type>
                <type category="handle"><type>VK_DEFINE_NON_DISPATCHABLE_HANDLE</type>(<name>VkRenderPass</name>)</type>
                <type category="handle"><type>VK_DEFINE_NON_DISPATCHABLE_HANDLE</type>(<name>VkFramebuffer</name>)</type>
                <type category="handle"><type>VK_DEFINE_NON_DISPATCHABLE_HANDLE</type>(<name>VkSemaphore</name>)</type>
                <type category="handle"><type>VK_DEFINE_NON_DISPATCHABLE_HANDLE</type>(<name>VkFence</name>)</type>
                <type category="handle"><type>VK_DEFINE_NON_DISPATCHABLE_HANDLE</type>(<name>VkImage</name>)</type>
                <type category="struct" name="VkCommandPoolCreateInfo">
                  <member><type>VkStructureType</type> <name>sType</name></member>
                  <member>const <type>void</type>* <name>pNext</name></member>
                  <member><type>VkFlags</type> <name>flags</name></member>
                  <member><type>uint32_t</type> <name>queueFamilyIndex</name></member>
                </type>
                <type category="struct" name="VkCommandBufferAllocateInfo">
                  <member><type>VkStructureType</type> <name>sType</name></member>
                  <member>const <type>void</type>* <name>pNext</name></member>
                  <member><type>VkCommandPool</type> <name>commandPool</name></member>
                  <member><type>VkCommandBufferLevel</type> <name>level</name></member>
                  <member><type>uint32_t</type> <name>commandBufferCount</name></member>
                </type>
                <type category="struct" name="VkCommandBufferInheritanceInfo">
                  <member><type>VkStructureType</type> <name>sType</name></member>
                  <member>const <type>void</type>* <name>pNext</name></member>
                  <member><type>VkRenderPass</type> <name>renderPass</name></member>
                  <member><type>uint32_t</type> <name>subpass</name></member>
                  <member><type>VkFramebuffer</type> <name>framebuffer</name></member>
                  <member><type>VkBool32</type> <name>occlusionQueryEnable</name></member>
                  <member><type>VkFlags</type> <name>queryFlags</name></member>
                  <member><type>VkFlags</type> <name>pipelineStatistics</name></member>
                </type>
                <type category="struct" name="VkCommandBufferBeginInfo">
                  <member><type>VkStructureType</type> <name>sType</name></member>
                  <member>const <type>void</type>* <name>pNext</name></member>
                  <member><type>VkFlags</type> <name>flags</name></member>
                  <member>const <type>VkCommandBufferInheritanceInfo</type>* <name>pInheritanceInfo</name></member>
                </type>
                <type category="struct" name="VkSubmitInfo">
                  <member><type>VkStructureType</type> <name>sType</name></member>
                  <member>const <type>void</type>* <name>pNext</name></member>
                  <member><type>uint32_t</type> <name>waitSemaphoreCount</name></member>
                  <member>const <type>VkSemaphore</type>* <name>pWaitSemaphores</name></member>
                  <member>const <type>VkFlags</type>* <name>pWaitDstStageMask</name></member>
                  <member><type>uint32_t</type> <name>commandBufferCount</name></member>
                  <member>const <type>VkCommandBuffer</type>* <name>pCommandBuffers</name></member>
                  <member><type>uint32_t</type> <name>signalSemaphoreCount</name></member>
                  <member>const <type>VkSemaphore</type>* <name>pSignalSemaphores</name></member>
                </type>
                <type category="struct" name="VkMemoryBarrier">
                  <member><type>VkStructureType</type> <name>sType</name></member>
                  <member>const <type>void</type>* <name>pNext</name></member>
                  <member><type>VkFlags</type> <name>srcAccessMask</name></member>
                  <member><type>VkFlags</type> <name>dstAccessMask</name></member>
                </type>
                <type category="struct" name="VkBufferMemoryBarrier">
                  <member><type>VkStructureType</type> <name>sType</name></member>
                  <member>const <type>void</type>* <name>pNext</name></member>
                  <member><type>VkFlags</type> <name>srcAccessMask</name></member>
                  <member><type>VkFlags</type> <name>dstAccessMask</name></member>
                  <member><type>uint32_t</type> <name>srcQueueFamilyIndex</name></member>
                  <member><type>uint32_t</type> <name>dstQueueFamilyIndex</name></member>
                  <member><type>VkBuffer</type> <name>buffer</name></member>
                  <member><type>VkDeviceSize</type> <name>offset</name></member>
                  <member><type>VkDeviceSize</type> <name>size</name></member>
                </type>
                <type category="struct" name="VkImageSubresourceRange">
                  <member><type>VkFlags</type> <name>aspectMask</name></member>
                  <member><type>uint32_t</type> <name>baseMipLevel</name></member>
                  <member><type>uint32_t</type> <name>levelCount</name></member>
                  <member><type>uint32_t</type> <name>baseArrayLayer</name></member>
                  <member><type>uint32_t</type> <name>layerCount</name></member>
                </type>
                <type category="struct" name="VkImageMemoryBarrier">
                  <member><type>VkStructureType</type> <name>sType</name></member>
                  <member>const <type>void</type>* <name>pNext</name></member>
                  <member><type>VkFlags</type> <name>srcAccessMask</name></member>
                  <member><type>VkFlags</type> <name>dstAccessMask</name></member>
                  <member><type>VkImageLayout</type> <name>oldLayout</name></member>
                  <member><type>VkImageLayout</type> <name>newLayout</name></member>
                  <member><type>uint32_t</type> <name>srcQueueFamilyIndex</name></member>
                  <member><type>uint32_t</type> <name>dstQueueFamilyIndex</name></member>
                  <member><type>VkImage</type> <name>image</name></member>
                  <member><type>VkImageSubresourceRange</type> <name>subresourceRange</name></member>
                </type>
                <type category="enum" name="VkCommandBufferLevel"/>
                <type category="enum" name="VkImageLayout"/>
                <type category="handle"><type>VK_DEFINE_NON_DISPATCHABLE_HANDLE</type>(<name>VkImageView</name>)</type>
                <type category="struct" name="VkImageCreateInfo">
                  <member><type>VkStructureType</type> <name>sType</name></member>
                  <member>const <type>void</type>* <name>pNext</name></member>
                  <member><type>VkFlags</type> <name>flags</name></member>
                  <member><type>VkImageType</type> <name>imageType</name></member>
                  <member><type>VkFormat</type> <name>format</name></member>
                  <member><type>VkExtent3D</type> <name>extent</name></member>
                  <member><type>uint32_t</type> <name>mipLevels</name></member>
                  <member><type>uint32_t</type> <name>arrayLayers</name></member>
                  <member><type>VkSampleCountFlagBits</type> <name>samples</name></member>
                  <member><type>VkImageTiling</type> <name>tiling</name></member>
                  <member><type>VkFlags</type> <name>usage</name></member>
                  <member><type>VkSharingMode</type> <name>sharingMode</name></member>
                  <member><type>uint32_t</type> <name>queueFamilyIndexCount</name></member>
                  <member>const <type>uint32_t</type>* <name>pQueueFamilyIndices</name></member>
                  <member><type>VkImageLayout</type> <name>initialLayout</name></member>
                </type>
                <type category="struct" name="VkImageSubresourceLayers">
                  <member><type>VkFlags</type> <name>aspectMask</name></member>
                  <member><type>uint32_t</type> <name>mipLevel</name></member>
                  <member><type>uint32_t</type> <name>baseArrayLayer</name></member>
                  <member><type>uint32_t</type> <name>layerCount</name></member>
                </type>
                <type category="struct" name="VkOffset3D">
                  <member><type>int32_t</type> <name>x</name></member>
                  <member><type>int32_t</type> <name>y</name></member>
                  <member><type>int32_t</type> <name>z</name></member>
                </type>
                <type category="struct" name="VkBufferImageCopy">
                  <member><type>VkDeviceSize</type> <name>bufferOffset</name></member>
                  <member><type>uint32_t</type> <name>bufferRowLength</name></member>
                  <member><type>uint32_t</type> <name>bufferImageHeight</name></member>
                  <member><type>VkImageSubresourceLayers</type> <name>imageSubresource</name></member>
                  <member><type>VkOffset3D</type> <name>imageOffset</name></member>
                  <member><type>VkExtent3D</type> <name>imageExtent</name></member>
                </type>
                <type category="struct" name="VkComponentMapping">
                  <member><type>VkComponentSwizzle</type> <name>r</name></member>
                  <member><type>VkComponentSwizzle</type> <name>g</name></member>
                  <member><type>VkComponentSwizzle</type> <name>b</name></member>
                  <member><type>VkComponentSwizzle</type> <name>a</name></member>
                </type>
                <type category="struct" name="VkImageViewCreateInfo">
                  <member><type>VkStructureType</type> <name>sType</name></member>
                  <member>const <type>void</type>* <name>pNext</name></member>
                  <member><type>VkFlags</type> <name>flags</name></member>
                  <member><type>VkImage</type> <name>image</name></member>
                  <member><type>VkImageViewType</type> <name>viewType</name></member>
                  <member><type>VkFormat</type> <name>format</name></member>
                  <member><type>VkComponentMapping</type> <name>components</name></member>
                  <member><type>VkImageSubresourceRange</type> <name>subresourceRange</name></member>
                </type>
                <type category="union" name="VkClearColorValue">
                  <member><type>float</type> <name>float32</name>[4]</member>
                  <member><type>int32_t</type> <name>int32</name>[4]</member>
                  <member><type>uint32_t</type> <name>uint32</name>[4]</member>
                </type>
                <type category="enum" name="VkImageType"/>
                <type category="enum" name="VkFormat"/>
                <type category="enum" name="VkImageTiling"/>
                <type category="enum" name="VkImageViewType"/>
                <type category="enum" name="VkComponentSwizzle"/>
                <type category="enum" name="VkSampleCountFlagBits"/>
                <type category="handle"><type>VK_DEFINE_NON_DISPATCHABLE_HANDLE</type>(<name>VkShaderModule</name>)</type>
                <type category="struct" name="VkShaderModuleCreateInfo">
                  <member><type>VkStructureType</type> <name>sType</name></member>
                  <member>const <type>void</type>* <name>pNext</name></member>
                  <member><type>VkFlags</type> <name>flags</name></member>
                  <member><type>size_t</type> <name>codeSize</name></member>
                  <member>const <type>uint32_t</type>* <name>pCode</name></member>
                </type>
                <type category="struct" name="VkAttachmentDescription">
                  <member><type>VkFlags</type> <name>flags</name></member>
                  <member><type>VkFormat</type> <name>format</name></member>
                  <member><type>VkSampleCountFlagBits</type> <name>samples</name></member>
                  <member><type>VkAttachmentLoadOp</type> <name>loadOp</name></member>
                  <member><type>VkAttachmentStoreOp</type> <name>storeOp</name></member>
                  <member><type>VkAttachmentLoadOp</type> <name>stencilLoadOp</name></member>
                  <member><type>VkAttachmentStoreOp</type> <name>stencilStoreOp</name></member>
                  <member><type>VkImageLayout</type> <name>initialLayout</name></member>
                  <member><type>VkImageLayout</type> <name>finalLayout</name></member>
                </type>
                <type category="struct" name="VkAttachmentReference">
                  <member><type>uint32_t</type> <name>attachment</name></member>
                  <member><type>VkImageLayout</type> <name>layout</name></member>
                </type>
                <type category="struct" name="VkSubpassDescription">
                  <member><type>VkFlags</type> <name>flags</name></member>
                  <member><type>VkPipelineBindPoint</type> <name>pipelineBindPoint</name></member>
                  <member><type>uint32_t</type> <name>inputAttachmentCount</name></member>
                  <member>const <type>VkAttachmentReference</type>* <name>pInputAttachments</name></member>
                  <member><type>uint32_t</type> <name>colorAttachmentCount</name></member>
                  <member>const <type>VkAttachmentReference</type>* <name>pColorAttachments</name></member>
                  <member>const <type>VkAttachmentReference</type>* <name>pResolveAttachments</name></member>
                  <member>const <type>VkAttachmentReference</type>* <name>pDepthStencilAttachment</name></member>
                  <member><type>uint32_t</type> <name>preserveAttachmentCount</name></member>
                  <member>const <type>uint32_t</type>* <name>pPreserveAttachments</name></member>
                </type>
                <type category="struct" name="VkSubpassDependency">
                  <member><type>uint32_t</type> <name>srcSubpass</name></member>
                  <member><type>uint32_t</type> <name>dstSubpass</name></member>
                  <member><type>VkFlags</type> <name>srcStageMask</name></member>
                  <member><type>VkFlags</type> <name>dstStageMask</name></member>
                  <member><type>VkFlags</type> <name>srcAccessMask</name></member>
                  <member><type>VkFlags</type> <name>dstAccessMask</name></member>
                  <member><type>VkFlags</type> <name>dependencyFlags</name></member>
                </type>
                <type category="struct" name="VkRenderPassCreateInfo">
                  <member><type>VkStructureType</type> <name>sType</name></member>
                  <member>const <type>void</type>* <name>pNext</name></member>
                  <member><type>VkFlags</type> <name>flags</name></member>
                  <member><type>uint32_t</type> <name>attachmentCount</name></member>
                  <member>const <type>VkAttachmentDescription</type>* <name>pAttachments</name></member>
                  <member><type>uint32_t</type> <name>subpassCount</name></member>
                  <member>const <type>VkSubpassDescription</type>* <name>pSubpasses</name></member>
                  <member><type>uint32_t</type> <name>dependencyCount</name></member>
                  <member>const <type>VkSubpassDependency</type>* <name>pDependencies</name></member>
                </type>
                <type category="struct" name="VkFramebufferCreateInfo">
                  <member><type>VkStructureType</type> <name>sType</name></member>
                  <member>const <type>void</type>* <name>pNext</name></member>
                  <member><type>VkFlags</type> <name>flags</name></member>
                  <member><type>VkRenderPass</type> <name>renderPass</name></member>
                  <member><type>uint32_t</type> <name>attachmentCount</name></member>
                  <member>const <type>VkImageView</type>* <name>pAttachments</name></member>
                  <member><type>uint32_t</type> <name>width</name></member>
                  <member><type>uint32_t</type> <name>height</name></member>
                  <member><type>uint32_t</type> <name>layers</name></member>
                </type>
                <type category="struct" name="VkOffset2D">
                  <member><type>int32_t</type> <name>x</name></member>
                  <member><type>int32_t</type> <name>y</name></member>
                </type>
                <type category="struct" name="VkExtent2D">
                  <member><type>uint32_t</type> <name>width</name></member>
                  <member><type>uint32_t</type> <name>height</name></member>
                </type>
                <type category="struct" name="VkRect2D">
                  <member><type>VkOffset2D</type> <name>offset</name></member>
                  <member><type>VkExtent2D</type> <name>extent</name></member>
                </type>
                <type category="struct" name="VkClearDepthStencilValue">
                  <member><type>float</type> <name>depth</name></member>
                  <member><type>uint32_t</type> <name>stencil</name></member>
                </type>
                <type category="struct" name="VkRenderPassBeginInfo">
                  <member><type>VkStructureType</type> <name>sType</name></member>
                  <member>const <type>void</type>* <name>pNext</name></member>
                  <member><type>VkRenderPass</type> <name>renderPass</name></member>
                  <member><type>VkFramebuffer</type> <name>framebuffer</name></member>
                  <member><type>VkRect2D</type> <name>renderArea</name></member>
                  <member><type>uint32_t</type> <name>clearValueCount</name></member>
                  <member>const <type>VkClearValue</type>* <name>pClearValues</name></member>
                </type>
                <type category="union" name="VkClearValue">
                  <member><type>VkClearColorValue</type> <name>color</name></member>
                  <member><type>VkClearDepthStencilValue</type> <name>depthStencil</name></member>
                </type>
                <type category="enum" name="VkAttachmentLoadOp"/>
                <type category="enum" name="VkAttachmentStoreOp"/>
                <type category="enum" name="VkPipelineBindPoint"/>
                <type category="enum" name="VkSubpassContents"/>
                <type category="enum" name="VkResult"/>
                <type category="enum" name="VkStructureType"/>
                <type category="funcpointer">typedef void (VKAPI_PTR *<name>PFN_vkVoidFunction</name>)(void);</type>
                <type category="struct" name="VkAllocationCallbacks"/>
                <type category="struct" name="VkApplicationInfo">
                  <member><type>VkStructureType</type> <name>sType</name></member>
                  <member>const <type>void</type>* <name>pNext</name></member>
                  <member><type>uint32_t</type> <name>apiVersion</name></member>
                </type>
                <type category="struct" name="VkInstanceCreateInfo">
                  <member><type>VkStructureType</type> <name>sType</name></member>
                  <member><type>VkInstanceCreateFlags</type> <name>flags</name></member>
                  <member>const <type>VkApplicationInfo</type>* <name>pApplicationInfo</name></member>
                  <member>const <type>char</type>* const* <name>ppEnabledExtensionNames</name></member>
                </type>
                <type category="struct" name="VkExtensionProperties">
                  <member><type>char</type> <name>extensionName</name>[<enum>VK_MAX_EXTENSION_NAME_SIZE</enum>]<comment>Ignored text *</comment></member>
                  <member><type>uint32_t</type> <name>specVersion</name></member>
                </type>
                <type category="struct" name="VkLayerProperties">
                  <member><type>char</type> <name>layerName</name>[<enum>VK_MAX_EXTENSION_NAME_SIZE</enum>]</member>
                </type>
              </types>
              <enums name="API Constants">
                <enum name="VK_MAX_EXTENSION_NAME_SIZE" value="256"/>
                <enum name="VK_MAX_MEMORY_TYPES" value="32"/>
              </enums>
              <enums name="VkSharingMode" type="enum">
                <enum name="VK_SHARING_MODE_EXCLUSIVE" value="0"/>
                <enum name="VK_SHARING_MODE_CONCURRENT" value="1"/>
              </enums>
              <enums name="VkBufferUsageFlagBits" type="bitmask">
                <enum name="VK_BUFFER_USAGE_TRANSFER_SRC_BIT" bitpos="0"/>
                <enum name="VK_BUFFER_USAGE_TRANSFER_DST_BIT" bitpos="1"/>
              </enums>
              <enums name="VkMemoryPropertyFlagBits" type="bitmask">
                <enum name="VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT" bitpos="1"/>
                <enum name="VK_MEMORY_PROPERTY_HOST_COHERENT_BIT" bitpos="2"/>
              </enums>
              <enums name="VkQueueFlagBits" type="bitmask">
                <enum name="VK_QUEUE_GRAPHICS_BIT" bitpos="0"/>
              </enums>
              <enums name="VkCommandBufferUsageFlagBits" type="bitmask">
                <enum name="VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT" bitpos="0"/>
              </enums>
              <enums name="VkAccessFlagBits" type="bitmask">
                <enum name="VK_ACCESS_COLOR_ATTACHMENT_WRITE_BIT" bitpos="8"/>
                <enum name="VK_ACCESS_TRANSFER_READ_BIT" bitpos="11"/>
                <enum name="VK_ACCESS_TRANSFER_WRITE_BIT" bitpos="12"/>
                <enum name="VK_ACCESS_HOST_READ_BIT" bitpos="13"/>
              </enums>
              <enums name="VkPipelineStageFlagBits" type="bitmask">
                <enum name="VK_PIPELINE_STAGE_TOP_OF_PIPE_BIT" bitpos="0"/>
                <enum name="VK_PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT" bitpos="10"/>
                <enum name="VK_PIPELINE_STAGE_TRANSFER_BIT" bitpos="12"/>
                <enum name="VK_PIPELINE_STAGE_HOST_BIT" bitpos="14"/>
              </enums>
              <enums name="VkCommandBufferLevel" type="enum">
                <enum name="VK_COMMAND_BUFFER_LEVEL_PRIMARY" value="0"/>
                <enum name="VK_COMMAND_BUFFER_LEVEL_SECONDARY" value="1"/>
              </enums>
              <enums name="VkImageLayout" type="enum">
                <enum name="VK_IMAGE_LAYOUT_UNDEFINED" value="0"/>
                <enum name="VK_IMAGE_LAYOUT_GENERAL" value="1"/>
              </enums>
              <enums name="VkImageType" type="enum">
                <enum name="VK_IMAGE_TYPE_2D" value="1"/>
              </enums>
              <enums name="VkFormat" type="enum">
                <enum name="VK_FORMAT_R8G8B8A8_UNORM" value="37"/>
              </enums>
              <enums name="VkImageTiling" type="enum">
                <enum name="VK_IMAGE_TILING_OPTIMAL" value="0"/>
              </enums>
              <enums name="VkImageViewType" type="enum">
                <enum name="VK_IMAGE_VIEW_TYPE_2D" value="1"/>
              </enums>
              <enums name="VkComponentSwizzle" type="enum">
                <enum name="VK_COMPONENT_SWIZZLE_IDENTITY" value="0"/>
              </enums>
              <enums name="VkSampleCountFlagBits" type="bitmask">
                <enum bitpos="0" name="VK_SAMPLE_COUNT_1_BIT"/>
                <enum bitpos="2" name="VK_SAMPLE_COUNT_4_BIT"/>
              </enums>
              <enums name="VkImageUsageFlagBits" type="bitmask">
                <enum name="VK_IMAGE_USAGE_TRANSFER_SRC_BIT" bitpos="0"/>
                <enum name="VK_IMAGE_USAGE_TRANSFER_DST_BIT" bitpos="1"/>
                <enum name="VK_IMAGE_USAGE_COLOR_ATTACHMENT_BIT" bitpos="4"/>
              </enums>
              <enums name="VkImageAspectFlagBits" type="bitmask">
                <enum name="VK_IMAGE_ASPECT_COLOR_BIT" bitpos="0"/>
              </enums>
              <enums name="VkAttachmentLoadOp" type="enum">
                <enum name="VK_ATTACHMENT_LOAD_OP_CLEAR" value="1"/>
              </enums>
              <enums name="VkAttachmentStoreOp" type="enum">
                <enum name="VK_ATTACHMENT_STORE_OP_STORE" value="0"/>
              </enums>
              <enums name="VkPipelineBindPoint" type="enum">
                <enum name="VK_PIPELINE_BIND_POINT_GRAPHICS" value="0"/>
              </enums>
              <enums name="VkSubpassContents" type="enum">
                <enum name="VK_SUBPASS_CONTENTS_INLINE" value="0"/>
              </enums>
              <enums name="VkResult" type="enum">
                <enum name="VK_SUCCESS" value="0"/>
                <enum name="VK_ERROR_INITIALIZATION_FAILED" value="-3"/>
              </enums>
              <enums name="VkStructureType" type="enum">
                <enum name="VK_STRUCTURE_TYPE_APPLICATION_INFO" value="0"/>
                <enum name="VK_STRUCTURE_TYPE_INSTANCE_CREATE_INFO" value="1"/>
              </enums>
              <commands>
                <command export="vulkan,vulkansc">
                  <proto><type>VkResult</type> <name>vkCreateInstance</name></proto>
                  <param>const <type>VkInstanceCreateInfo</type>* <name>pCreateInfo</name></param>
                  <param>const <type>VkAllocationCallbacks</type>* <name>pAllocator</name></param>
                  <param><type>VkInstance</type>* <name>pInstance</name></param>
                </command>
                <command api="vulkansc" export="vulkansc">
                  <proto><type>void</type> <name>vkCreateInstance</name></proto>
                </command>
                <command export="vulkan">
                  <proto><type>void</type> <name>vkDestroyInstance</name></proto>
                  <param><type>VkInstance</type> <name>instance</name></param>
                  <param>const <type>VkAllocationCallbacks</type>* <name>pAllocator</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>VkResult</type> <name>vkEnumeratePhysicalDevices</name></proto>
                  <param><type>VkInstance</type> <name>instance</name></param>
                  <param><type>uint32_t</type>* <name>pPhysicalDeviceCount</name></param>
                  <param><type>VkPhysicalDevice</type>* <name>pPhysicalDevices</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>PFN_vkVoidFunction</type> <name>vkGetInstanceProcAddr</name></proto>
                  <param><type>VkInstance</type> <name>instance</name></param>
                  <param>const <type>char</type>* <name>pName</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>VkResult</type> <name>vkEnumerateInstanceExtensionProperties</name></proto>
                  <param>const <type>char</type>* <name>pLayerName</name></param>
                  <param><type>uint32_t</type>* <name>pPropertyCount</name></param>
                  <param><type>VkExtensionProperties</type>* <name>pProperties</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>VkResult</type> <name>vkEnumerateInstanceLayerProperties</name></proto>
                  <param><type>uint32_t</type>* <name>pPropertyCount</name></param>
                  <param><type>VkLayerProperties</type>* <name>pProperties</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>VkResult</type> <name>vkCreateDevice</name></proto>
                  <param><type>VkPhysicalDevice</type> <name>physicalDevice</name></param>
                  <param>const <type>VkDeviceCreateInfo</type>* <name>pCreateInfo</name></param>
                  <param>const <type>VkAllocationCallbacks</type>* <name>pAllocator</name></param>
                  <param><type>VkDevice</type>* <name>pDevice</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>void</type> <name>vkGetPhysicalDeviceQueueFamilyProperties</name></proto>
                  <param><type>VkPhysicalDevice</type> <name>physicalDevice</name></param>
                  <param><type>uint32_t</type>* <name>pQueueFamilyPropertyCount</name></param>
                  <param><type>VkQueueFamilyProperties</type>* <name>pQueueFamilyProperties</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>void</type> <name>vkDestroyDevice</name></proto>
                  <param><type>VkDevice</type> <name>device</name></param>
                  <param>const <type>VkAllocationCallbacks</type>* <name>pAllocator</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>void</type> <name>vkGetDeviceQueue</name></proto>
                  <param><type>VkDevice</type> <name>device</name></param>
                  <param><type>uint32_t</type> <name>queueFamilyIndex</name></param>
                  <param><type>uint32_t</type> <name>queueIndex</name></param>
                  <param><type>VkQueue</type>* <name>pQueue</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>PFN_vkVoidFunction</type> <name>vkGetDeviceProcAddr</name></proto>
                  <param><type>VkDevice</type> <name>device</name></param>
                  <param>const <type>char</type>* <name>pName</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>VkResult</type> <name>vkDeviceWaitIdle</name></proto>
                  <param><type>VkDevice</type> <name>device</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>void</type> <name>vkGetPhysicalDeviceMemoryProperties</name></proto>
                  <param><type>VkPhysicalDevice</type> <name>physicalDevice</name></param>
                  <param><type>VkPhysicalDeviceMemoryProperties</type>* <name>pMemoryProperties</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>VkResult</type> <name>vkCreateBuffer</name></proto>
                  <param><type>VkDevice</type> <name>device</name></param>
                  <param><type>VkBufferCreateInfo</type>* <name>pCreateInfo</name></param>
                  <param><type>VkAllocationCallbacks</type>* <name>pAllocator</name></param>
                  <param><type>VkBuffer</type>* <name>pBuffer</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>void</type> <name>vkDestroyBuffer</name></proto>
                  <param><type>VkDevice</type> <name>device</name></param>
                  <param><type>VkBuffer</type> <name>buffer</name></param>
                  <param><type>VkAllocationCallbacks</type>* <name>pAllocator</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>void</type> <name>vkGetBufferMemoryRequirements</name></proto>
                  <param><type>VkDevice</type> <name>device</name></param>
                  <param><type>VkBuffer</type> <name>buffer</name></param>
                  <param><type>VkMemoryRequirements</type>* <name>pMemoryRequirements</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>VkResult</type> <name>vkAllocateMemory</name></proto>
                  <param><type>VkDevice</type> <name>device</name></param>
                  <param><type>VkMemoryAllocateInfo</type>* <name>pAllocateInfo</name></param>
                  <param><type>VkAllocationCallbacks</type>* <name>pAllocator</name></param>
                  <param><type>VkDeviceMemory</type>* <name>pMemory</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>void</type> <name>vkFreeMemory</name></proto>
                  <param><type>VkDevice</type> <name>device</name></param>
                  <param><type>VkDeviceMemory</type> <name>memory</name></param>
                  <param><type>VkAllocationCallbacks</type>* <name>pAllocator</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>VkResult</type> <name>vkBindBufferMemory</name></proto>
                  <param><type>VkDevice</type> <name>device</name></param>
                  <param><type>VkBuffer</type> <name>buffer</name></param>
                  <param><type>VkDeviceMemory</type> <name>memory</name></param>
                  <param><type>VkDeviceSize</type> <name>memoryOffset</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>VkResult</type> <name>vkMapMemory</name></proto>
                  <param><type>VkDevice</type> <name>device</name></param>
                  <param><type>VkDeviceMemory</type> <name>memory</name></param>
                  <param><type>VkDeviceSize</type> <name>offset</name></param>
                  <param><type>VkDeviceSize</type> <name>size</name></param>
                  <param><type>VkMemoryMapFlags</type> <name>flags</name></param>
                  <param><type>void</type>** <name>ppData</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>void</type> <name>vkUnmapMemory</name></proto>
                  <param><type>VkDevice</type> <name>device</name></param>
                  <param><type>VkDeviceMemory</type> <name>memory</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>VkResult</type> <name>vkCreateCommandPool</name></proto>
                  <param><type>VkDevice</type> <name>device</name></param>
                  <param>const <type>VkCommandPoolCreateInfo</type>* <name>pCreateInfo</name></param>
                  <param>const <type>VkAllocationCallbacks</type>* <name>pAllocator</name></param>
                  <param><type>VkCommandPool</type>* <name>pCommandPool</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>void</type> <name>vkDestroyCommandPool</name></proto>
                  <param><type>VkDevice</type> <name>device</name></param>
                  <param><type>VkCommandPool</type> <name>commandPool</name></param>
                  <param>const <type>VkAllocationCallbacks</type>* <name>pAllocator</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>VkResult</type> <name>vkAllocateCommandBuffers</name></proto>
                  <param><type>VkDevice</type> <name>device</name></param>
                  <param>const <type>VkCommandBufferAllocateInfo</type>* <name>pAllocateInfo</name></param>
                  <param><type>VkCommandBuffer</type>* <name>pCommandBuffers</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>void</type> <name>vkFreeCommandBuffers</name></proto>
                  <param><type>VkDevice</type> <name>device</name></param>
                  <param><type>VkCommandPool</type> <name>commandPool</name></param>
                  <param><type>uint32_t</type> <name>commandBufferCount</name></param>
                  <param>const <type>VkCommandBuffer</type>* <name>pCommandBuffers</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>VkResult</type> <name>vkBeginCommandBuffer</name></proto>
                  <param><type>VkCommandBuffer</type> <name>commandBuffer</name></param>
                  <param>const <type>VkCommandBufferBeginInfo</type>* <name>pBeginInfo</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>VkResult</type> <name>vkEndCommandBuffer</name></proto>
                  <param><type>VkCommandBuffer</type> <name>commandBuffer</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>void</type> <name>vkCmdFillBuffer</name></proto>
                  <param><type>VkCommandBuffer</type> <name>commandBuffer</name></param>
                  <param><type>VkBuffer</type> <name>dstBuffer</name></param>
                  <param><type>VkDeviceSize</type> <name>dstOffset</name></param>
                  <param><type>VkDeviceSize</type> <name>size</name></param>
                  <param><type>uint32_t</type> <name>data</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>void</type> <name>vkCmdPipelineBarrier</name></proto>
                  <param><type>VkCommandBuffer</type> <name>commandBuffer</name></param>
                  <param><type>VkFlags</type> <name>srcStageMask</name></param>
                  <param><type>VkFlags</type> <name>dstStageMask</name></param>
                  <param><type>VkFlags</type> <name>dependencyFlags</name></param>
                  <param><type>uint32_t</type> <name>memoryBarrierCount</name></param>
                  <param>const <type>VkMemoryBarrier</type>* <name>pMemoryBarriers</name></param>
                  <param><type>uint32_t</type> <name>bufferMemoryBarrierCount</name></param>
                  <param>const <type>VkBufferMemoryBarrier</type>* <name>pBufferMemoryBarriers</name></param>
                  <param><type>uint32_t</type> <name>imageMemoryBarrierCount</name></param>
                  <param>const <type>VkImageMemoryBarrier</type>* <name>pImageMemoryBarriers</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>VkResult</type> <name>vkQueueSubmit</name></proto>
                  <param><type>VkQueue</type> <name>queue</name></param>
                  <param><type>uint32_t</type> <name>submitCount</name></param>
                  <param>const <type>VkSubmitInfo</type>* <name>pSubmits</name></param>
                  <param><type>VkFence</type> <name>fence</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>VkResult</type> <name>vkQueueWaitIdle</name></proto>
                  <param><type>VkQueue</type> <name>queue</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>VkResult</type> <name>vkCreateImage</name></proto>
                  <param><type>VkDevice</type> <name>device</name></param>
                  <param>const <type>VkImageCreateInfo</type>* <name>pCreateInfo</name></param>
                  <param>const <type>VkAllocationCallbacks</type>* <name>pAllocator</name></param>
                  <param><type>VkImage</type>* <name>pImage</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>void</type> <name>vkDestroyImage</name></proto>
                  <param><type>VkDevice</type> <name>device</name></param>
                  <param><type>VkImage</type> <name>image</name></param>
                  <param>const <type>VkAllocationCallbacks</type>* <name>pAllocator</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>void</type> <name>vkGetImageMemoryRequirements</name></proto>
                  <param><type>VkDevice</type> <name>device</name></param>
                  <param><type>VkImage</type> <name>image</name></param>
                  <param><type>VkMemoryRequirements</type>* <name>pMemoryRequirements</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>VkResult</type> <name>vkBindImageMemory</name></proto>
                  <param><type>VkDevice</type> <name>device</name></param>
                  <param><type>VkImage</type> <name>image</name></param>
                  <param><type>VkDeviceMemory</type> <name>memory</name></param>
                  <param><type>VkDeviceSize</type> <name>memoryOffset</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>void</type> <name>vkCmdClearColorImage</name></proto>
                  <param><type>VkCommandBuffer</type> <name>commandBuffer</name></param>
                  <param><type>VkImage</type> <name>image</name></param>
                  <param><type>VkImageLayout</type> <name>imageLayout</name></param>
                  <param>const <type>VkClearColorValue</type>* <name>pColor</name></param>
                  <param><type>uint32_t</type> <name>rangeCount</name></param>
                  <param>const <type>VkImageSubresourceRange</type>* <name>pRanges</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>void</type> <name>vkCmdCopyImageToBuffer</name></proto>
                  <param><type>VkCommandBuffer</type> <name>commandBuffer</name></param>
                  <param><type>VkImage</type> <name>srcImage</name></param>
                  <param><type>VkImageLayout</type> <name>srcImageLayout</name></param>
                  <param><type>VkBuffer</type> <name>dstBuffer</name></param>
                  <param><type>uint32_t</type> <name>regionCount</name></param>
                  <param>const <type>VkBufferImageCopy</type>* <name>pRegions</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>VkResult</type> <name>vkCreateImageView</name></proto>
                  <param><type>VkDevice</type> <name>device</name></param>
                  <param>const <type>VkImageViewCreateInfo</type>* <name>pCreateInfo</name></param>
                  <param>const <type>VkAllocationCallbacks</type>* <name>pAllocator</name></param>
                  <param><type>VkImageView</type>* <name>pView</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>void</type> <name>vkDestroyImageView</name></proto>
                  <param><type>VkDevice</type> <name>device</name></param>
                  <param><type>VkImageView</type> <name>imageView</name></param>
                  <param>const <type>VkAllocationCallbacks</type>* <name>pAllocator</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>VkResult</type> <name>vkCreateShaderModule</name></proto>
                  <param><type>VkDevice</type> <name>device</name></param>
                  <param>const <type>VkShaderModuleCreateInfo</type>* <name>pCreateInfo</name></param>
                  <param>const <type>VkAllocationCallbacks</type>* <name>pAllocator</name></param>
                  <param><type>VkShaderModule</type>* <name>pShaderModule</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>void</type> <name>vkDestroyShaderModule</name></proto>
                  <param><type>VkDevice</type> <name>device</name></param>
                  <param><type>VkShaderModule</type> <name>shaderModule</name></param>
                  <param>const <type>VkAllocationCallbacks</type>* <name>pAllocator</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>VkResult</type> <name>vkCreateRenderPass</name></proto>
                  <param><type>VkDevice</type> <name>device</name></param>
                  <param>const <type>VkRenderPassCreateInfo</type>* <name>pCreateInfo</name></param>
                  <param>const <type>VkAllocationCallbacks</type>* <name>pAllocator</name></param>
                  <param><type>VkRenderPass</type>* <name>pRenderPass</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>void</type> <name>vkDestroyRenderPass</name></proto>
                  <param><type>VkDevice</type> <name>device</name></param>
                  <param><type>VkRenderPass</type> <name>renderPass</name></param>
                  <param>const <type>VkAllocationCallbacks</type>* <name>pAllocator</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>VkResult</type> <name>vkCreateFramebuffer</name></proto>
                  <param><type>VkDevice</type> <name>device</name></param>
                  <param>const <type>VkFramebufferCreateInfo</type>* <name>pCreateInfo</name></param>
                  <param>const <type>VkAllocationCallbacks</type>* <name>pAllocator</name></param>
                  <param><type>VkFramebuffer</type>* <name>pFramebuffer</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>void</type> <name>vkDestroyFramebuffer</name></proto>
                  <param><type>VkDevice</type> <name>device</name></param>
                  <param><type>VkFramebuffer</type> <name>framebuffer</name></param>
                  <param>const <type>VkAllocationCallbacks</type>* <name>pAllocator</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>void</type> <name>vkCmdBeginRenderPass</name></proto>
                  <param><type>VkCommandBuffer</type> <name>commandBuffer</name></param>
                  <param>const <type>VkRenderPassBeginInfo</type>* <name>pRenderPassBegin</name></param>
                  <param><type>VkSubpassContents</type> <name>contents</name></param>
                </command>
                <command export="vulkan">
                  <proto><type>void</type> <name>vkCmdEndRenderPass</name></proto>
                  <param><type>VkCommandBuffer</type> <name>commandBuffer</name></param>
                </command>
              </commands>
              <feature api="vulkan,vulkansc" number="1.0">
                <require>
                  <command name="vkCreateInstance"/>
                  <command name="vkDestroyInstance"/>
                  <command name="vkEnumeratePhysicalDevices"/>
                  <command name="vkGetInstanceProcAddr"/>
                  <command name="vkEnumerateInstanceExtensionProperties"/>
                  <command name="vkEnumerateInstanceLayerProperties"/>
                  <command name="vkCreateDevice"/>
                  <command name="vkGetPhysicalDeviceQueueFamilyProperties"/>
                  <command name="vkDestroyDevice"/>
                  <command name="vkGetDeviceQueue"/>
                  <command name="vkGetDeviceProcAddr"/>
                  <command name="vkDeviceWaitIdle"/>
                  <command name="vkGetPhysicalDeviceMemoryProperties"/>
                  <command name="vkCreateBuffer"/>
                  <command name="vkDestroyBuffer"/>
                  <command name="vkGetBufferMemoryRequirements"/>
                  <command name="vkAllocateMemory"/>
                  <command name="vkFreeMemory"/>
                  <command name="vkBindBufferMemory"/>
                  <command name="vkMapMemory"/>
                  <command name="vkUnmapMemory"/>
                  <command name="vkCreateCommandPool"/>
                  <command name="vkDestroyCommandPool"/>
                  <command name="vkAllocateCommandBuffers"/>
                  <command name="vkFreeCommandBuffers"/>
                  <command name="vkBeginCommandBuffer"/>
                  <command name="vkEndCommandBuffer"/>
                  <command name="vkCmdFillBuffer"/>
                  <command name="vkCmdPipelineBarrier"/>
                  <command name="vkQueueSubmit"/>
                  <command name="vkQueueWaitIdle"/>
                  <command name="vkCreateImage"/>
                  <command name="vkDestroyImage"/>
                  <command name="vkGetImageMemoryRequirements"/>
                  <command name="vkBindImageMemory"/>
                  <command name="vkCmdClearColorImage"/>
                  <command name="vkCmdCopyImageToBuffer"/>
                  <command name="vkCreateImageView"/>
                  <command name="vkDestroyImageView"/>
                  <command name="vkCreateShaderModule"/>
                  <command name="vkDestroyShaderModule"/>
                  <command name="vkCreateRenderPass"/>
                  <command name="vkDestroyRenderPass"/>
                  <command name="vkCreateFramebuffer"/>
                  <command name="vkDestroyFramebuffer"/>
                  <command name="vkCmdBeginRenderPass"/>
                  <command name="vkCmdEndRenderPass"/>
                </require>
              </feature>
            </registry>
            """);

        return new BindingRequest
        {
            InputPath = input,
            OutputDirectory = _directory,
            Namespace = "Vulkan",
            Profile = "bootstrap",
            Version = "1.0",
            Target = "x86_64-unknown-linux-gnu"
        };
    }

    private static BindingPipeline CreatePipeline()
    {
        return new BindingPipeline(new BindingSourceRegistry([new KhronosBindingSource()]),
            new BindingProfileRegistry([new VulkanProfileProvider()]), new CvoloPackageEmitter());
    }

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
    }
}
