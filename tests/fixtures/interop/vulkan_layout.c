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
