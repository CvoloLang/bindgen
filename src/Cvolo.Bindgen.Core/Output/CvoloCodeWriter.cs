using System.Text;
using Cvolo.Bindgen.Core.Models.Metadata;

namespace Cvolo.Bindgen.Core.Output;

public sealed class CvoloCodeWriter
{
    private readonly StringBuilder _builder = new();
    private int _indent;

    public void Line(string? text = null)
    {
        if (!string.IsNullOrEmpty(text))
            _builder.Append(' ', _indent * 4).Append(text);
        _builder.AppendLine();
    }

    public IDisposable Block(string header)
    {
        Line(header);
        Line("{");
        _indent++;
        return new Scope(this);
    }

    public void Documentation(Documentation? documentation, string fallbackSummary)
    {
        var summary = documentation?.Summary;
        if (string.IsNullOrWhiteSpace(summary))
            summary = fallbackSummary;

        Line("/// <summary>");
        foreach (var line in Wrap(Escape(summary), 100))
            Line("/// " + line);
        Line("/// </summary>");

        if (!string.IsNullOrWhiteSpace(documentation?.Remarks))
        {
            Line("/// <remarks>");
            foreach (var line in Wrap(Escape(documentation.Remarks!), 100))
                Line("/// " + line);
            Line("/// </remarks>");
        }
    }

    public override string ToString() => _builder.ToString();

    private static string Escape(string text)
        => string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal);

    private static IEnumerable<string> Wrap(string text, int width)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            yield return string.Empty;
            yield break;
        }

        var line = new StringBuilder();
        foreach (var word in words)
        {
            if (line.Length > 0 && line.Length + 1 + word.Length > width)
            {
                yield return line.ToString();
                line.Clear();
            }
            if (line.Length > 0)
                line.Append(' ');
            line.Append(word);
        }
        if (line.Length > 0)
            yield return line.ToString();
    }

    private sealed class Scope(CvoloCodeWriter owner) : IDisposable
    {
        public void Dispose()
        {
            owner._indent--;
            owner.Line("}");
        }
    }
}
