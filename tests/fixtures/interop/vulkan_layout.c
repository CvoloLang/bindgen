#include <stdio.h>
#include <vulkan/vulkan.h>

_Static_assert(sizeof(void*) == 8, "Linux x64 pointer width");
_Static_assert(sizeof(VkResult) == 4, "VkResult storage");
_Static_assert(sizeof(VkStructureType) == 4, "VkStructureType storage");
_Static_assert(sizeof(VkApplicationInfo) == 48, "VkApplicationInfo layout");
_Static_assert(sizeof(VkInstanceCreateInfo) == 64, "VkInstanceCreateInfo layout");
_Static_assert(sizeof(VkExtensionProperties) == 260, "VkExtensionProperties layout");
_Static_assert(sizeof(VkLayerProperties) == 520, "VkLayerProperties layout");
_Static_assert(sizeof(VkInstance) == sizeof(void*), "Dispatchable instance handle");
_Static_assert(sizeof(VkPhysicalDevice) == sizeof(void*), "Dispatchable device handle");

_Static_assert(sizeof(VkDeviceQueueCreateInfo) == 40, "VkDeviceQueueCreateInfo layout");
_Static_assert(sizeof(VkDeviceCreateInfo) == 72, "VkDeviceCreateInfo layout");
_Static_assert(sizeof(VkQueueFamilyProperties) == 24, "VkQueueFamilyProperties layout");
_Static_assert(sizeof(VkPhysicalDeviceFeatures) == 220, "VkPhysicalDeviceFeatures layout");

_Static_assert(VK_USE_64_BIT_PTR_DEFINES == 1, "Non-dispatchable handle ABI");
_Static_assert(sizeof(VkBuffer) == sizeof(void*), "VkBuffer handle");
_Static_assert(sizeof(VkDeviceMemory) == sizeof(void*), "VkDeviceMemory handle");
_Static_assert(sizeof(VkBufferCreateInfo) == 56, "VkBufferCreateInfo layout");
_Static_assert(sizeof(VkMemoryAllocateInfo) == 32, "VkMemoryAllocateInfo layout");
_Static_assert(sizeof(VkMemoryRequirements) == 24, "VkMemoryRequirements layout");
_Static_assert(sizeof(VkPhysicalDeviceMemoryProperties) == 520, "VkPhysicalDeviceMemoryProperties layout");

_Static_assert(sizeof(VkCommandPool) == sizeof(void*), "Command pool handle");
_Static_assert(sizeof(VkCommandBuffer) == sizeof(void*), "Command buffer handle");
_Static_assert(sizeof(VkCommandPoolCreateInfo) == 24, "VkCommandPoolCreateInfo layout");
_Static_assert(sizeof(VkCommandBufferAllocateInfo) == 32, "VkCommandBufferAllocateInfo layout");
_Static_assert(sizeof(VkCommandBufferBeginInfo) == 32, "VkCommandBufferBeginInfo layout");
_Static_assert(sizeof(VkSubmitInfo) == 72, "VkSubmitInfo layout");
_Static_assert(sizeof(VkMemoryBarrier) == 24, "VkMemoryBarrier layout");
_Static_assert(sizeof(VkBufferMemoryBarrier) == 56, "VkBufferMemoryBarrier layout");
_Static_assert(sizeof(VkImageMemoryBarrier) == 72, "VkImageMemoryBarrier layout");

_Static_assert(sizeof(VkImageCreateInfo) == 88, "VkImageCreateInfo layout");
_Static_assert(sizeof(VkImageViewCreateInfo) == 80, "VkImageViewCreateInfo layout");
_Static_assert(sizeof(VkBufferImageCopy) == 56, "VkBufferImageCopy layout");
_Static_assert(sizeof(VkClearColorValue) == 16, "VkClearColorValue layout");
_Static_assert(_Alignof(VkClearColorValue) == 4, "VkClearColorValue alignment");
_Static_assert(sizeof(VkSampleCountFlagBits) == 4, "VkSampleCountFlagBits storage");

_Static_assert(sizeof(VkShaderModuleCreateInfo) == 40, "Shader module layout");
_Static_assert(sizeof(VkRenderPassCreateInfo) == 64, "Render pass layout");
_Static_assert(sizeof(VkFramebufferCreateInfo) == 64, "Framebuffer layout");
_Static_assert(sizeof(VkRenderPassBeginInfo) == 64, "Render pass begin layout");
_Static_assert(sizeof(VkSubpassDescription) == 72, "Subpass layout");
_Static_assert(sizeof(VkClearValue) == 16, "Clear value union layout");

int main(void)
{
    uint32_t extensions = 0;
    VkResult result = vkEnumerateInstanceExtensionProperties(NULL, &extensions, NULL);
    if (result != VK_SUCCESS || extensions == 0)
    {
        fprintf(stderr, "Native extension enumeration failed: %d, count %u\n", result, extensions);
        return 1;
    }

    uint32_t layers = 0;
    result = vkEnumerateInstanceLayerProperties(&layers, NULL);
    if (result != VK_SUCCESS)
    {
        fprintf(stderr, "Native layer enumeration failed: %d\n", result);
        return 2;
    }

    VkInstanceCreateInfo create_info = { .sType = VK_STRUCTURE_TYPE_INSTANCE_CREATE_INFO };
    VkInstance instance = VK_NULL_HANDLE;
    result = vkCreateInstance(&create_info, NULL, &instance);
    if (result != VK_SUCCESS || instance == VK_NULL_HANDLE)
    {
        fprintf(stderr, "Native instance creation failed: %d\n", result);
        return 3;
    }

    PFN_vkVoidFunction procedure = vkGetInstanceProcAddr(instance, "vkDestroyInstance");
    uint32_t devices = 0;
    result = vkEnumeratePhysicalDevices(instance, &devices, NULL);
    vkDestroyInstance(instance, NULL);

    if (procedure == NULL || result != VK_SUCCESS || devices == 0)
    {
        fprintf(stderr, "Native device enumeration failed: %d, count %u\n", result, devices);
        return 4;
    }

    printf("Extensions: %u; layers: %u; devices: %u\n", extensions, layers, devices);
    return 0;
}
