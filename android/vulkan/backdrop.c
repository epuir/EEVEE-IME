// Native layer for desktop glass and host-compiled pixel programs. All calls are serialized
// by VulkanBackdrop on its dedicated thread. No image readback or guest native code.
#define VK_USE_PLATFORM_ANDROID_KHR
#include <vulkan/vulkan.h>
#include <android/log.h>
#include <android/native_window_jni.h>
#include <jni.h>
#include <stdlib.h>
#include "shaders.h"

#define IMAGES 16
#define LOG(...) __android_log_print(ANDROID_LOG_WARN, "EeveeGlass", __VA_ARGS__)
#define FAIL(...) do { LOG(__VA_ARGS__); return 0; } while(0)
#define TRY(op) do { VkResult r_ = (op); if (r_ != VK_SUCCESS) { \
    __android_log_print(ANDROID_LOG_WARN, "EeveeGlass", "%s: %d", #op, (int) r_); \
    return 0; } } while (0)
#define TYPE(x) .sType = VK_STRUCTURE_TYPE_##x

typedef struct {
    float width, height, time, beat, centerX, centerY, tiltX, tiltY, quality, age, pressed, pad, data[4];
} State;
_Static_assert(sizeof(State)==64, "Desktop push constant ABI");

typedef struct {
    ANativeWindow *window;
    VkInstance instance;
    VkSurfaceKHR surface;
    VkDevice device;
    VkQueue queue;
    VkSwapchainKHR swap;
    VkExtent2D size;
    VkRenderPass pass;
    VkShaderModule vs, fs;
    VkPipelineLayout layout;
    VkPipeline pipeline;
    VkCommandPool pool;
    VkCommandBuffer cmds;
    VkFence fence;
    VkSemaphore acquired;
    VkImageView views[IMAGES];
    VkFramebuffer frames[IMAGES];
    VkSemaphore rendered[IMAGES];
} Glass;

static void dispose(Glass *g) {
    if (!g) return;
    VkDevice dev = g->device;
    if (dev) {
        vkDeviceWaitIdle(dev);
        vkDestroyCommandPool(dev, g->pool, NULL);
        vkDestroyFence(dev, g->fence, NULL);
        vkDestroySemaphore(dev, g->acquired, NULL);
        for (unsigned i = 0; i < IMAGES; i++) {
            vkDestroySemaphore(dev, g->rendered[i], NULL);
            vkDestroyFramebuffer(dev, g->frames[i], NULL);
            vkDestroyImageView(dev, g->views[i], NULL);
        }
        vkDestroyPipeline(dev, g->pipeline, NULL);
        vkDestroyPipelineLayout(dev, g->layout, NULL);
        vkDestroyShaderModule(dev, g->vs, NULL);
        vkDestroyShaderModule(dev, g->fs, NULL);
        vkDestroyRenderPass(dev, g->pass, NULL);
        vkDestroySwapchainKHR(dev, g->swap, NULL);
        vkDestroyDevice(dev, NULL);
    }
    if (g->surface) vkDestroySurfaceKHR(g->instance, g->surface, NULL);
    if (g->instance) vkDestroyInstance(g->instance, NULL);
    if (g->window) ANativeWindow_release(g->window);
    free(g);
}

static int pipeline(Glass *g, const uint32_t *code, size_t bytes) {
    VkDevice dev = g->device;
    TRY(vkCreateShaderModule(dev, &(VkShaderModuleCreateInfo){
        TYPE(SHADER_MODULE_CREATE_INFO), .codeSize = sizeof vert, .pCode = vert
    }, NULL, &g->vs));
    TRY(vkCreateShaderModule(dev, &(VkShaderModuleCreateInfo){
        TYPE(SHADER_MODULE_CREATE_INFO), .codeSize = bytes, .pCode = code
    }, NULL, &g->fs));
    VkPushConstantRange push = {VK_SHADER_STAGE_FRAGMENT_BIT, 0, sizeof(State)};
    TRY(vkCreatePipelineLayout(dev, &(VkPipelineLayoutCreateInfo){
        TYPE(PIPELINE_LAYOUT_CREATE_INFO), .pushConstantRangeCount=1, .pPushConstantRanges=&push
    }, NULL, &g->layout));
    VkPipelineShaderStageCreateInfo stages[] = {
        {TYPE(PIPELINE_SHADER_STAGE_CREATE_INFO), .stage=VK_SHADER_STAGE_VERTEX_BIT, .module=g->vs, .pName="main"},
        {TYPE(PIPELINE_SHADER_STAGE_CREATE_INFO), .stage=VK_SHADER_STAGE_FRAGMENT_BIT, .module=g->fs, .pName="main"}
    };
    VkViewport vp = {0, 0, g->size.width, g->size.height, 0, 1};
    VkRect2D scissor = {{0,0}, g->size};
    VkPipelineColorBlendAttachmentState blend = {.colorWriteMask = 15};
    VkGraphicsPipelineCreateInfo info = {
        TYPE(GRAPHICS_PIPELINE_CREATE_INFO), .stageCount=2, .pStages=stages,
        .pVertexInputState=&(VkPipelineVertexInputStateCreateInfo){TYPE(PIPELINE_VERTEX_INPUT_STATE_CREATE_INFO)},
        .pInputAssemblyState=&(VkPipelineInputAssemblyStateCreateInfo){
            TYPE(PIPELINE_INPUT_ASSEMBLY_STATE_CREATE_INFO), .topology=VK_PRIMITIVE_TOPOLOGY_TRIANGLE_LIST},
        .pViewportState=&(VkPipelineViewportStateCreateInfo){
            TYPE(PIPELINE_VIEWPORT_STATE_CREATE_INFO), .viewportCount=1,.pViewports=&vp,
            .scissorCount=1,.pScissors=&scissor},
        .pRasterizationState=&(VkPipelineRasterizationStateCreateInfo){
            TYPE(PIPELINE_RASTERIZATION_STATE_CREATE_INFO), .lineWidth=1.f},
        .pMultisampleState=&(VkPipelineMultisampleStateCreateInfo){
            TYPE(PIPELINE_MULTISAMPLE_STATE_CREATE_INFO), .rasterizationSamples=VK_SAMPLE_COUNT_1_BIT},
        .pColorBlendState=&(VkPipelineColorBlendStateCreateInfo){
            TYPE(PIPELINE_COLOR_BLEND_STATE_CREATE_INFO), .attachmentCount=1, .pAttachments=&blend},
        .layout=g->layout, .renderPass=g->pass, .basePipelineIndex=-1
    };
    TRY(vkCreateGraphicsPipelines(dev, VK_NULL_HANDLE, 1, &info, NULL, &g->pipeline));
    return 1;
}

static int make_swapchain(Glass *g, VkPhysicalDevice gpu, const uint32_t *code, size_t bytes) {
    VkDevice dev = g->device;
    VkSurfaceCapabilitiesKHR caps;
    TRY(vkGetPhysicalDeviceSurfaceCapabilitiesKHR(gpu, g->surface, &caps));
    if (!(caps.supportedUsageFlags & VK_IMAGE_USAGE_COLOR_ATTACHMENT_BIT)) FAIL("No color attachment support");
    uint32_t count = 0;
    TRY(vkGetPhysicalDeviceSurfaceFormatsKHR(gpu, g->surface, &count, NULL));
    if (!count || count > 4096) FAIL("Invalid format count %u", count);
    VkSurfaceFormatKHR *formats = calloc(count,sizeof *formats);
    if (!formats) FAIL("Could not allocate %u surface formats", count);
    VkResult query = vkGetPhysicalDeviceSurfaceFormatsKHR(gpu, g->surface, &count, formats);
    if (query != VK_SUCCESS || !count) {
        free(formats);
        FAIL("Surface formats unavailable: %d",query);
    }
    VkSurfaceFormatKHR fmt = formats[0];
    for (unsigned i=0; i<count; i++) {
        if ((formats[i].format == VK_FORMAT_R8G8B8A8_UNORM || formats[i].format == VK_FORMAT_B8G8R8A8_UNORM)
                && formats[i].colorSpace == VK_COLOR_SPACE_SRGB_NONLINEAR_KHR) {
            fmt = formats[i];
            break;
        }
    }
    free(formats);
    if (fmt.format == VK_FORMAT_UNDEFINED) fmt.format = VK_FORMAT_R8G8B8A8_UNORM;
    g->size = caps.currentExtent;
    if (g->size.width == UINT32_MAX) {
        g->size.width = ANativeWindow_getWidth(g->window);
        g->size.height = ANativeWindow_getHeight(g->window);
    }
    if (!g->size.width || !g->size.height) FAIL("Surface has zero area");
    uint32_t n = caps.minImageCount + 1;
    if (caps.maxImageCount && n > caps.maxImageCount) n = caps.maxImageCount;
    if (n > IMAGES || caps.supportedCompositeAlpha == 0)
        FAIL("Incompatible image count %u or alpha %u", n,caps.supportedCompositeAlpha);
    uint32_t alpha = caps.supportedCompositeAlpha & -caps.supportedCompositeAlpha;
    TRY(vkCreateSwapchainKHR(dev, &(VkSwapchainCreateInfoKHR){
        TYPE(SWAPCHAIN_CREATE_INFO_KHR), .surface=g->surface, .minImageCount=n,
        .imageFormat=fmt.format, .imageColorSpace=fmt.colorSpace, .imageExtent=g->size,
        .imageArrayLayers=1, .imageUsage=VK_IMAGE_USAGE_COLOR_ATTACHMENT_BIT,
        .preTransform=caps.currentTransform, .compositeAlpha=alpha, .clipped=VK_TRUE,
        .presentMode=VK_PRESENT_MODE_FIFO_KHR
    }, NULL, &g->swap));
    VkAttachmentDescription color = {
        .format=fmt.format, .samples=VK_SAMPLE_COUNT_1_BIT,
        .loadOp=VK_ATTACHMENT_LOAD_OP_DONT_CARE, .storeOp=VK_ATTACHMENT_STORE_OP_STORE,
        .stencilLoadOp=VK_ATTACHMENT_LOAD_OP_DONT_CARE, .stencilStoreOp=VK_ATTACHMENT_STORE_OP_DONT_CARE,
        .initialLayout=VK_IMAGE_LAYOUT_UNDEFINED, .finalLayout=VK_IMAGE_LAYOUT_PRESENT_SRC_KHR
    };
    VkAttachmentReference ref = {0, VK_IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL};
    VkSubpassDescription sub = {.pipelineBindPoint=VK_PIPELINE_BIND_POINT_GRAPHICS,
                                .colorAttachmentCount=1, .pColorAttachments=&ref};
    VkSubpassDependency dependency = {
        .srcSubpass=VK_SUBPASS_EXTERNAL, .dstSubpass=0,
        .srcStageMask=VK_PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT,
        .dstStageMask=VK_PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT,
        .dstAccessMask=VK_ACCESS_COLOR_ATTACHMENT_WRITE_BIT
    };
    TRY(vkCreateRenderPass(dev, &(VkRenderPassCreateInfo){
        TYPE(RENDER_PASS_CREATE_INFO), .attachmentCount=1, .pAttachments=&color,
        .subpassCount=1, .pSubpasses=&sub, .dependencyCount=1, .pDependencies=&dependency
    }, NULL, &g->pass));
    VkSemaphoreCreateInfo sem = {TYPE(SEMAPHORE_CREATE_INFO)};
    TRY(vkCreateSemaphore(dev, &sem, NULL, &g->acquired));
    VkImage images[IMAGES];
    count=IMAGES;
    TRY(vkGetSwapchainImagesKHR(dev, g->swap, &count, images));
    for (unsigned i=0; i<count; i++) {
        TRY(vkCreateImageView(dev, &(VkImageViewCreateInfo){
            TYPE(IMAGE_VIEW_CREATE_INFO), .image=images[i], .viewType=VK_IMAGE_VIEW_TYPE_2D,
            .format=fmt.format, .subresourceRange={VK_IMAGE_ASPECT_COLOR_BIT,0,1,0,1}
        }, NULL, &g->views[i]));
        TRY(vkCreateFramebuffer(dev, &(VkFramebufferCreateInfo){
            TYPE(FRAMEBUFFER_CREATE_INFO), .renderPass=g->pass, .attachmentCount=1,
            .pAttachments=&g->views[i], .width=g->size.width, .height=g->size.height, .layers=1
        }, NULL, &g->frames[i]));
        // Presentation may still be waiting after the submission fence signals.
        // Only reuse this semaphore when this particular image is acquired again.
        TRY(vkCreateSemaphore(dev, &sem, NULL, &g->rendered[i]));
    }
    return pipeline(g,code,bytes);
}
static int init(Glass *g, jboolean softwareTest, const uint32_t *code, size_t bytes) {
    const char *extensions[] = {VK_KHR_SURFACE_EXTENSION_NAME, VK_KHR_ANDROID_SURFACE_EXTENSION_NAME};
    // Always declare the API version. Some Android loaders return no physical
    // devices if the application info is missing. Keep 1.0 support on Android 8.
    uint32_t version=VK_API_VERSION_1_0;
    PFN_vkEnumerateInstanceVersion query=(PFN_vkEnumerateInstanceVersion)
        vkGetInstanceProcAddr(VK_NULL_HANDLE,"vkEnumerateInstanceVersion");
    if (query && query(&version)!=VK_SUCCESS) version=VK_API_VERSION_1_0;
    VkApplicationInfo app={TYPE(APPLICATION_INFO), .pApplicationName="EEVEE",
        .pEngineName="EEVEE Glass",
        .apiVersion=version>=VK_API_VERSION_1_1 ? VK_API_VERSION_1_1 : VK_API_VERSION_1_0};
    TRY(vkCreateInstance(&(VkInstanceCreateInfo){
        TYPE(INSTANCE_CREATE_INFO), .pApplicationInfo=&app,
        .enabledExtensionCount=2, .ppEnabledExtensionNames=extensions
    }, NULL, &g->instance));
    uint32_t count=0;
    VkPhysicalDevice gpus[8];
    TRY(vkEnumeratePhysicalDevices(g->instance, &count, NULL));
    if (!count || count > 8) FAIL("Found %u Vulkan devices (api %u)",count,app.apiVersion);
    TRY(vkCreateAndroidSurfaceKHR(g->instance, &(VkAndroidSurfaceCreateInfoKHR){
        TYPE(ANDROID_SURFACE_CREATE_INFO_KHR), .window=g->window
    }, NULL, &g->surface));
    TRY(vkEnumeratePhysicalDevices(g->instance, &count, gpus));
    for (unsigned i=0; i<count; i++) {
        VkPhysicalDevice gpu=gpus[i];
        VkPhysicalDeviceProperties props;
        vkGetPhysicalDeviceProperties(gpu, &props);
        if (!softwareTest && props.deviceType == VK_PHYSICAL_DEVICE_TYPE_CPU) continue;
        if (softwareTest) __android_log_print(ANDROID_LOG_INFO,"EeveeGlass","Testing %s (api %u)",props.deviceName,app.apiVersion);
        uint32_t num=0;
        VkQueueFamilyProperties families[32];
        vkGetPhysicalDeviceQueueFamilyProperties(gpu, &num, NULL);
        if (!num || num > 32) continue;
        vkGetPhysicalDeviceQueueFamilyProperties(gpu, &num, families);
        for (unsigned j=0; j<num; j++) {
            if (!(families[j].queueFlags & VK_QUEUE_GRAPHICS_BIT)) continue;
            VkBool32 ok=VK_FALSE;
            TRY(vkGetPhysicalDeviceSurfaceSupportKHR(gpu, j, g->surface, &ok));
            if (!ok) continue;
            const float priority=1.f;
            VkDeviceQueueCreateInfo queue={
                TYPE(DEVICE_QUEUE_CREATE_INFO), .queueFamilyIndex=j, .queueCount=1, .pQueuePriorities=&priority
            };
            const char *name=VK_KHR_SWAPCHAIN_EXTENSION_NAME;
            TRY(vkCreateDevice(gpu, &(VkDeviceCreateInfo){
                TYPE(DEVICE_CREATE_INFO), .queueCreateInfoCount=1, .pQueueCreateInfos=&queue,
                .enabledExtensionCount=1, .ppEnabledExtensionNames=&name
            }, NULL, &g->device));
            vkGetDeviceQueue(g->device, j, 0, &g->queue);
            TRY(vkCreateCommandPool(g->device, &(VkCommandPoolCreateInfo){
                TYPE(COMMAND_POOL_CREATE_INFO), .queueFamilyIndex=j
            }, NULL, &g->pool));
            TRY(vkAllocateCommandBuffers(g->device, &(VkCommandBufferAllocateInfo){
                TYPE(COMMAND_BUFFER_ALLOCATE_INFO), .commandPool=g->pool, .commandBufferCount=1,
                .level=VK_COMMAND_BUFFER_LEVEL_PRIMARY
            }, &g->cmds));
            TRY(vkCreateFence(g->device, &(VkFenceCreateInfo){
                TYPE(FENCE_CREATE_INFO), .flags=VK_FENCE_CREATE_SIGNALED_BIT
            }, NULL, &g->fence));
            return make_swapchain(g, gpu, code, bytes);
        }
    }
    FAIL("No present queue (software test=%d)",softwareTest);
}

JNIEXPORT jlong JNICALL Java_ime_eevee_VulkanBackdrop_openGlass(JNIEnv *env, jclass type, jobject surface, jboolean softwareTest, jintArray program) {
    (void) type;
    Glass *g=calloc(1,sizeof *g);
    if (!g) return 0;
    // Only VulkanProgram can supply words. Never pin a Java array during driver work.
    uint32_t *custom=NULL;
    size_t bytes=sizeof frag;
    if (program) {
        jsize n=(*env)->GetArrayLength(env,program);
        if (n<5 || n>8192) { free(g); return 0; }
        bytes=(size_t)n*sizeof *custom;
        custom=malloc(bytes);
        if (!custom) { free(g); return 0; }
        (*env)->GetIntArrayRegion(env,program,0,n,(jint*)custom);
        if ((*env)->ExceptionCheck(env) || custom[0]!=0x07230203u) {
            free(custom); free(g); return 0;
        }
    }
    g->window = ANativeWindow_fromSurface(env,surface);
    int ok=g->window && init(g,softwareTest,custom ? custom : frag,bytes);
    free(custom);
    if (!ok) {
        dispose(g);
        return 0;
    }
    return (jlong)(intptr_t)g;
}

// 1: presented, 2: GPU / surface busy, 0: abandon the backend.
JNIEXPORT jint JNICALL Java_ime_eevee_VulkanBackdrop_presentGlass(JNIEnv *env, jclass type,
        jlong handle, jfloatArray state) {
    (void) type;
    Glass *g=(Glass*)(intptr_t)handle;
    State data;
    (*env)->GetFloatArrayRegion(env,state,0,16,(jfloat*)&data);
    if ((*env)->ExceptionCheck(env)) return 0;
    data.width=g->size.width;
    data.height=g->size.height;

    VkDevice dev=g->device;
    VkResult result=vkWaitForFences(dev,1,&g->fence,VK_TRUE,4000000);
    if (result == VK_TIMEOUT) return 2;
    if (result != VK_SUCCESS) FAIL("vkWaitForFences: %d",result);
    uint32_t i;
    result=vkAcquireNextImageKHR(dev,g->swap,4000000,g->acquired,VK_NULL_HANDLE,&i);
    if (result == VK_TIMEOUT || result == VK_NOT_READY) return 2;
    if (result != VK_SUCCESS && result != VK_SUBOPTIMAL_KHR) FAIL("vkAcquireNextImageKHR: %d",result);
    TRY(vkResetCommandPool(dev,g->pool,0));
    VkCommandBuffer cmd=g->cmds;
    TRY(vkBeginCommandBuffer(cmd, &(VkCommandBufferBeginInfo){
        TYPE(COMMAND_BUFFER_BEGIN_INFO), .flags=VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT
    }));
    vkCmdBeginRenderPass(cmd, &(VkRenderPassBeginInfo){
        TYPE(RENDER_PASS_BEGIN_INFO), .renderPass=g->pass, .framebuffer=g->frames[i],
        .renderArea={{0,0},g->size}
    },VK_SUBPASS_CONTENTS_INLINE);
    vkCmdBindPipeline(cmd, VK_PIPELINE_BIND_POINT_GRAPHICS,g->pipeline);
    vkCmdPushConstants(cmd,g->layout,VK_SHADER_STAGE_FRAGMENT_BIT,0,sizeof data,&data);
    vkCmdDraw(cmd,3,1,0,0);
    vkCmdEndRenderPass(cmd);
    TRY(vkEndCommandBuffer(cmd));
    TRY(vkResetFences(dev,1,&g->fence));
    VkPipelineStageFlags wait=VK_PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT;
    TRY(vkQueueSubmit(g->queue,1,&(VkSubmitInfo){
        TYPE(SUBMIT_INFO), .waitSemaphoreCount=1, .pWaitSemaphores=&g->acquired,
        .pWaitDstStageMask=&wait, .commandBufferCount=1, .pCommandBuffers=&cmd,
        .signalSemaphoreCount=1,.pSignalSemaphores=&g->rendered[i]
    },g->fence));
    result=vkQueuePresentKHR(g->queue,&(VkPresentInfoKHR){
        TYPE(PRESENT_INFO_KHR), .waitSemaphoreCount=1, .pWaitSemaphores=&g->rendered[i],
        .swapchainCount=1, .pSwapchains=&g->swap, .pImageIndices=&i
    });
    if (result != VK_SUCCESS && result != VK_SUBOPTIMAL_KHR) FAIL("vkQueuePresentKHR: %d",result);
    return 1;
}

JNIEXPORT void JNICALL Java_ime_eevee_VulkanBackdrop_closeGlass(JNIEnv *env, jclass type, jlong handle) {
    (void) env;
    (void) type;
    dispose((Glass*)(intptr_t)handle);
}
