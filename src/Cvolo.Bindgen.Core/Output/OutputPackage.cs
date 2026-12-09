namespace Cvolo.Bindgen.Core.Output;

public sealed record OutputFile(string RelativePath, string Content);

public sealed class OutputPackage
{
    private readonly List<OutputFile> _files = [];
    public IReadOnlyList<OutputFile> Files => _files;
    public void Add(string relativePath, string content) => _files.Add(new OutputFile(relativePath, content));

    public void WriteTo(string directory)
    {
        Directory.CreateDirectory(directory);
        foreach (var file in _files)
        {
            var path = Path.Combine(directory, file.RelativePath);
            var parent = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(parent))
                Directory.CreateDirectory(parent);
            File.WriteAllText(path, file.Content);
        }
    }
}
