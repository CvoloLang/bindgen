using Cvolo.Bindgen.Core.Output;
using Xunit;

namespace Cvolo.Bindgen.Tests;

public sealed class OutputPackageTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("bindgen-output-").FullName;

    [Fact]
    public void RegenerationRemovesOnlyUnchangedOwnedFiles()
    {
        var first = new OutputPackage();
        first.Add("Api.cvl", "old API");
        first.Add("Loader.cvl", "old loader");
        first.Add("binding-model.json", "{}");
        first.WriteTo(_directory);
        File.WriteAllText(Path.Combine(_directory, "User.cvl"), "user code");

        var next = new OutputPackage();
        next.Add("Api.cvl", "new API");
        next.WriteTo(_directory);

        Assert.Equal("new API", File.ReadAllText(Path.Combine(_directory, "Api.cvl")));
        Assert.Equal("user code", File.ReadAllText(Path.Combine(_directory, "User.cvl")));
        Assert.False(File.Exists(Path.Combine(_directory, "Loader.cvl")));
        Assert.False(File.Exists(Path.Combine(_directory, "binding-model.json")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ModifiedOwnedFilePreventsChanges(bool retain)
    {
        var first = new OutputPackage();
        first.Add("Api.cvl", "old API");
        first.Add("Loader.cvl", "old loader");
        first.WriteTo(_directory);
        File.WriteAllText(Path.Combine(_directory, "Loader.cvl"), "local change");

        var next = new OutputPackage();
        next.Add("Api.cvl", "new API");
        if (retain)
        {
            next.Add("Loader.cvl", "new loader");
        }

        Assert.Throws<IOException>(() => next.WriteTo(_directory));
        Assert.Equal("old API", File.ReadAllText(Path.Combine(_directory, "Api.cvl")));
        Assert.Equal("local change", File.ReadAllText(Path.Combine(_directory, "Loader.cvl")));
    }

    [Fact]
    public void RefusesUnownedConflictingFilesBeforeWriting()
    {
        File.WriteAllText(Path.Combine(_directory, "User.cvl"), "user code");
        var package = new OutputPackage();
        package.Add("Api.cvl", "generated");
        package.Add("User.cvl", "generated");

        Assert.Throws<IOException>(() => package.WriteTo(_directory));
        Assert.False(File.Exists(Path.Combine(_directory, "Api.cvl")));
        Assert.Equal("user code", File.ReadAllText(Path.Combine(_directory, "User.cvl")));
    }

    [Fact]
    public void AdoptsIdenticalLegacyFile()
    {
        File.WriteAllText(Path.Combine(_directory, "Api.cvl"), "old API");
        var first = new OutputPackage();
        first.Add("Api.cvl", "old API");
        first.WriteTo(_directory);

        var next = new OutputPackage();
        next.Add("Api.cvl", "new API");
        next.WriteTo(_directory);

        Assert.Equal("new API", File.ReadAllText(Path.Combine(_directory, "Api.cvl")));
    }

    [Theory]
    [InlineData("../outside.cvl")]
    [InlineData("nested/../../outside.cvl")]
    [InlineData("/outside.cvl")]
    [InlineData("C:/outside.cvl")]
    [InlineData(".cvolo-bindgen-manifest.json")]
    [InlineData(".cvolo-bindgen-manifest.json/child.cvl")]
    public void RejectsInvalidOutputPaths(string path)
    {
        var package = new OutputPackage();
        package.Add("Api.cvl", "generated");
        package.Add(path, "invalid");

        Assert.Throws<IOException>(() => package.WriteTo(_directory));
        Assert.Empty(Directory.GetFileSystemEntries(_directory));
    }

    [Fact]
    public void RejectsCaseInsensitiveDuplicatePaths()
    {
        var package = new OutputPackage();
        package.Add("Api.cvl", "first");
        package.Add("api.cvl", "second");

        Assert.Throws<IOException>(() => package.WriteTo(_directory));
        Assert.Empty(Directory.GetFileSystemEntries(_directory));
    }

    [Fact]
    public void RejectsSymbolicLinkToAnotherFile()
    {
        if (OperatingSystem.IsWindows())
            return;

        var target = Path.Combine(_directory, "User.cvl");
        File.WriteAllText(target, "user code");
        File.CreateSymbolicLink(Path.Combine(_directory, "Api.cvl"), target);
        var package = new OutputPackage();
        package.Add("Api.cvl", "generated");

        Assert.Throws<IOException>(() => package.WriteTo(_directory));
        Assert.Equal("user code", File.ReadAllText(target));
    }

    [Fact]
    public void RejectsFileAndDirectoryConflictBeforeWriting()
    {
        var package = new OutputPackage();
        package.Add("Api.cvl", "first");
        package.Add("nested", "file");
        package.Add("nested/child.cvl", "child");

        Assert.Throws<IOException>(() => package.WriteTo(_directory));
        Assert.Empty(Directory.GetFileSystemEntries(_directory));
    }

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
    }
}
