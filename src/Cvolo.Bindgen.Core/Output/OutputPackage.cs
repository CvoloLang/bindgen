using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Cvolo.Bindgen.Core.Output;

public sealed record OutputFile(string RelativePath, string Content);

public sealed class OutputPackage
{
    private const string ManifestName = ".cvolo-bindgen-manifest.json";
    private readonly List<OutputFile> _files = [];

    public IReadOnlyList<OutputFile> Files => _files;

    public void Add(string relativePath, string content)
    {
        _files.Add(new OutputFile(relativePath, content));
    }

    /// <summary>
    /// Updates generated files and removes stale files owned by the previous
    /// generation. Validates all paths and existing contents before writing;
    /// never overwrites unrelated or locally modified files.
    /// </summary>
    public void WriteTo(string directory)
    {
        var root = Path.GetFullPath(directory);
        RejectLink(root);
        var manifestPath = Path.Combine(root, ManifestName);
        RejectLink(manifestPath);

        var previous = ReadManifest(manifestPath);
        var next = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var contents = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in _files)
        {
            var relativePath = NormalizeRelativePath(file.RelativePath);
            var bytes = Encoding.UTF8.GetBytes(file.Content);
            if (!next.TryAdd(relativePath, Hash(bytes)))
                throw new IOException($"Duplicate output path '{relativePath}'.");

            contents.Add(relativePath, bytes);
            ResolvePath(root, relativePath);
        }

        // Reject file/directory conflicts within the requested set before
        // creating any files, even when both paths are currently missing.
        ValidatePathSet(next.Keys);
        ValidatePathSet(previous.Keys);

        // Verify even stale files before removing them. A missing owned file
        // is harmless; a changed file must be preserved.
        foreach (var (relativePath, hash) in previous)
        {
            var path = ResolvePath(root, relativePath);
            if (Directory.Exists(path) || File.Exists(path) && Hash(File.ReadAllBytes(path)) != hash)
                throw new IOException($"Generated file '{relativePath}' was modified. Use a fresh output directory or restore the original file.");
        }

        foreach (var (relativePath, hash) in next)
        {
            var path = ResolvePath(root, relativePath);
            if (Directory.Exists(path))
                throw new IOException($"Output path '{relativePath}' is a directory.");

            if (previous.TryGetValue(relativePath, out _) &&
                !previous.Keys.Contains(relativePath, StringComparer.Ordinal))
                throw new IOException($"Output path '{relativePath}' changes the casing of a previously generated file.");

            if (!previous.ContainsKey(relativePath) && File.Exists(path) && Hash(File.ReadAllBytes(path)) != hash)
                throw new IOException($"Output file '{relativePath}' is not owned by Bindgen. Use a fresh output directory.");
        }

        Directory.CreateDirectory(root);
        foreach (var (relativePath, bytes) in contents)
        {
            var path = ResolvePath(root, relativePath);
            if (File.Exists(path) && Hash(File.ReadAllBytes(path)) == next[relativePath])
                continue;

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            WriteAtomically(path, bytes);
        }

        foreach (var relativePath in previous.Keys.Where(path => !next.ContainsKey(path)))
        {
            File.Delete(ResolvePath(root, relativePath));
        }

        WriteAtomically(manifestPath, JsonSerializer.SerializeToUtf8Bytes(next, new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>
    /// Loads ownership information from a prior successful generation.
    /// Invalid or ambiguous entries are rejected before touching any output.
    /// </summary>
    private static Dictionary<string, string> ReadManifest(string path)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(path))
            throw new IOException("The generated file manifest path is a directory.");

        if (!File.Exists(path))
            return result;

        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        foreach (var entry in document.RootElement.EnumerateObject())
        {
            var relativePath = NormalizeRelativePath(entry.Name);
            var hash = entry.Value.GetString();
            if (hash is null || hash.Length != 64 || !hash.All(Uri.IsHexDigit) ||
                !result.TryAdd(relativePath, hash))
                throw new IOException($"Invalid generated file manifest entry '{entry.Name}'.");
        }

        return result;
    }

    /// <summary>
    /// Accepts only portable relative paths inside the output directory.
    /// Rejects traversal, rooted paths and the reserved manifest filename.
    /// </summary>
    private static string NormalizeRelativePath(string path)
    {
        var normalized = path.Replace('\\', '/');
        var segments = normalized.Split('/');
        if (segments.Any(segment => string.IsNullOrWhiteSpace(segment) || segment is "." or ".." ||
            segment.EndsWith('.') || segment.EndsWith(' ') ||
            segment.IndexOfAny([':', '<', '>', '"', '|', '?', '*', '\0']) >= 0) ||
            segments[0].Equals(ManifestName, StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException($"Invalid output path '{path}'.");
        }

        return normalized;
    }

    /// <summary>
    /// Rejects links and non-directory ancestors within the output tree,
    /// including links to files outside the requested output directory.
    /// </summary>
    private static string ResolvePath(string root, string relativePath)
    {
        var path = root;
        var segments = relativePath.Split('/');
        for (var i = 0; i < segments.Length; i++)
        {
            path = Path.Combine(path, segments[i]);
            RejectLink(path);

            if (i < segments.Length - 1 && File.Exists(path))
                throw new IOException($"Output path '{relativePath}' has a non-directory parent.");
        }

        return path;
    }

    /// <summary>
    /// Rejects a file that would also have to be a parent directory.
    /// </summary>
    private static void ValidatePathSet(IEnumerable<string> paths)
    {
        var set = paths.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var path in set)
        {
            for (var index = path.IndexOf('/'); index >= 0; index = path.IndexOf('/', index + 1))
            {
                if (set.Contains(path[..index]))
                    throw new IOException($"Output path '{path}' conflicts with a file in its parent path.");
            }
        }
    }

    private static void RejectLink(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException($"Output path '{path}' is a symbolic link or reparse point.");
        }
        catch (FileNotFoundException)
        {
        }
        catch (DirectoryNotFoundException)
        {
        }
    }

    private static string Hash(byte[] bytes)
    {
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    /// <summary>
    /// Replaces a single file only after its complete new content is written.
    /// The complete multi-file generation is not a filesystem transaction.
    /// </summary>
    private static void WriteAtomically(string path, byte[] bytes)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
            }

            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
