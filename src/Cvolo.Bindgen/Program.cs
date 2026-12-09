using System.CommandLine;
using Cvolo.Bindgen.Clang;
using Cvolo.Bindgen.Clang.Profiles;
using Cvolo.Bindgen.Commands;
using Cvolo.Bindgen.Core.Output;
using Cvolo.Bindgen.Core.Pipeline;
using Cvolo.Bindgen.Core.Profiles;
using Cvolo.Bindgen.Core.Sources;
using Cvolo.Bindgen.Khronos;
using Cvolo.Bindgen.Khronos.OpenGL;
using Cvolo.Bindgen.Khronos.Vulkan;

var sources = new BindingSourceRegistry([
    new ClangBindingSource(),
    new KhronosBindingSource()
]);

var profiles = new BindingProfileRegistry([
    new CHeaderProfileProvider(),
    new OpenGLProfileProvider(),
    new VulkanProfileProvider()
]);

var pipeline = new BindingPipeline(sources, profiles, new CvoloPackageEmitter());

var root = new RootCommand("Cvolo Bindgen - native API -> Cvolo binding generator.");
root.Add(new GenerateCommand(pipeline));
root.Add(new InspectCommand(pipeline));

return root.Parse(args).Invoke();
