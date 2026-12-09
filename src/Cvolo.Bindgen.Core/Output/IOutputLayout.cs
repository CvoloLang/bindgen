using Cvolo.Bindgen.Core.Pipeline;

namespace Cvolo.Bindgen.Core.Output;

public interface IOutputLayout
{
    string ProjectFile(BindingRequest request);
    string MetadataFile(BindingRequest request);
    string TypesFile(BindingRequest request);
    string NativeTypesFile(BindingRequest request);
    string ConstantsFile(BindingRequest request);
    string NativeFile(BindingRequest request);
    string ApiFile(BindingRequest request);
    string LoaderFile(BindingRequest request);
}

public sealed class DefaultOutputLayout : IOutputLayout
{
    public string ProjectFile(BindingRequest request) => $"{request.PackageId ?? "Cvolo." + request.Namespace}.cvlproj";
    private static string FilePrefix(BindingRequest request)
        => string.Concat(request.Namespace.Split('.', StringSplitOptions.RemoveEmptyEntries)
            .Select(Cvolo.Bindgen.Core.Naming.CvoloIdentifier.PascalCase));

    public string MetadataFile(BindingRequest request) => $"{FilePrefix(request)}Metadata.cvl";
    public string TypesFile(BindingRequest request) => $"{FilePrefix(request)}Types.cvl";
    public string NativeTypesFile(BindingRequest request) => $"{FilePrefix(request)}NativeTypes.cvl";
    public string ConstantsFile(BindingRequest request) => $"{FilePrefix(request)}Constants.cvl";
    public string NativeFile(BindingRequest request) => $"{FilePrefix(request)}Native.cvl";
    public string ApiFile(BindingRequest request) => $"{FilePrefix(request)}Api.cvl";
    public string LoaderFile(BindingRequest request) => $"{FilePrefix(request)}Loader.cvl";
}
