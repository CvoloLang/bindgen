using Cvolo.Bindgen.Core.Diagnostics;

namespace Cvolo.Bindgen.Commands;

internal static class ConsoleDiagnostics
{
    public static void Print(IEnumerable<BindgenDiagnostic> diagnostics)
    {
        foreach (var diagnostic in diagnostics)
        {
            var severity = diagnostic.Severity.ToString().ToLowerInvariant();
            var location = diagnostic.Location is null
                ? string.Empty
                : $"{diagnostic.Location.FilePath}:{diagnostic.Location.Line}:{diagnostic.Location.Column}: ";
            Console.Error.WriteLine($"{location}{severity} {diagnostic.Id}: {diagnostic.Message}");
        }
    }
}
