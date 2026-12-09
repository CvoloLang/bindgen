namespace Cvolo.Bindgen.Core.Models.Metadata;

public enum CallingConvention
{
    C,
    System,
    Unsupported
}

public sealed record SourceLocation(string FilePath, int Line = 0, int Column = 0);

public sealed record Documentation(
    string Summary,
    string? Remarks = null);

public sealed record Availability(
    string? Api = null,
    Version? Since = null,
    string? Profile = null,
    string? Extension = null);
