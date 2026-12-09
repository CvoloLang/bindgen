using Cvolo.Bindgen.Core.Models.Metadata;

namespace Cvolo.Bindgen.Core.Diagnostics;

public enum BindgenDiagnosticSeverity
{
    Info,
    Warning,
    Error
}

public sealed record BindgenDiagnostic(
    string Id,
    BindgenDiagnosticSeverity Severity,
    string Message,
    SourceLocation? Location = null);

public sealed class DiagnosticBag
{
    private readonly List<BindgenDiagnostic> _items = [];
    private readonly HashSet<BindgenDiagnostic> _seen = [];

    public IReadOnlyList<BindgenDiagnostic> Items => _items;
    public bool HasErrors => _items.Any(x => x.Severity == BindgenDiagnosticSeverity.Error);

    public void Info(string id, string message, SourceLocation? location = null)
        => Add(new BindgenDiagnostic(id, BindgenDiagnosticSeverity.Info, message, location));

    public void Warning(string id, string message, SourceLocation? location = null)
        => Add(new BindgenDiagnostic(id, BindgenDiagnosticSeverity.Warning, message, location));

    public void Error(string id, string message, SourceLocation? location = null)
        => Add(new BindgenDiagnostic(id, BindgenDiagnosticSeverity.Error, message, location));

    public void AddRange(IEnumerable<BindgenDiagnostic> diagnostics)
    {
        foreach (var diagnostic in diagnostics)
            Add(diagnostic);
    }

    private void Add(BindgenDiagnostic diagnostic)
    {
        if (_seen.Add(diagnostic))
            _items.Add(diagnostic);
    }
}
