using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;

namespace Cvolo.Bindgen.Clang.Parsing;

/// <summary>
/// Selects a sequential or explicit source-preview directive from measured C
/// field placement and natural field alignment. This matches the proposed INC 11.9
/// placement rules against native facts; it is not a Cvolo layout oracle.
/// </summary>
internal static class NativeRecordLayoutPreview
{
    public static BindingModel Select(BindingModel model, IReadOnlySet<string> eligible, DiagnosticBag diagnostics)
    {
        var selected = new BindingModel(model.SourceName, model.SourceKind);
        foreach (var (key, value) in model.Metadata)
        {
            selected.Metadata[key] = value;
        }

        foreach (var declaration in model.Declarations)
        {
            switch (declaration)
            {
                case StructDeclaration { IsOpaque: false } record:
                {
                    var custom = record.IsPacked || record.HasPragmaPacking || record.ExplicitAlignment is not null ||
                        record.Fields.Any(field => field.HasLayoutAttributes);
                    var directive = Choose(record.NativeLayout, record.IsPacked, custom, isUnion: false);
                    var opaque = directive is null && (custom || eligible.Contains(record.NativeName));
                    if (opaque)
                        ReportUnavailable(record, diagnostics);

                    selected.Add(record with { PreviewLayout = directive, IsOpaque = opaque });
                    break;
                }
                case UnionDeclaration { IsOpaque: false } union:
                {
                    var custom = union.IsPacked || union.HasPragmaPacking || union.ExplicitAlignment is not null;
                    var directive = Choose(union.NativeLayout, union.IsPacked, custom, isUnion: true);
                    var opaque = directive is null && (custom || eligible.Contains(union.NativeName));
                    if (opaque)
                        ReportUnavailable(union, diagnostics);

                    selected.Add(union with { PreviewLayout = directive, IsOpaque = opaque });
                    break;
                }
                default:
                    selected.Add(declaration);
                    break;
            }
        }

        return selected;
    }

    /// <summary>
    /// Prefers the source packed directive when it reproduces the observed
    /// placement. Otherwise prefer the least restrictive matching cap.
    /// A pragma's original numeric value is not inferred when multiple caps
    /// are equivalent for the current fields and target.
    /// </summary>
    private static NativeLayoutDirective? Choose(NativeRecordLayout? layout, bool packed, bool custom, bool isUnion)
    {
        if (layout is null || layout.Fields.Count == 0 ||
            layout.Fields.Any(field => field.NaturalAlignment is null or <= 0))
            return null;

        if (packed && TryMatch(layout, 1, custom, isUnion) is { } packedDirective)
            return packedDirective;

        if (TryMatch(layout, null, custom, isUnion) is { } naturalDirective)
            return naturalDirective;

        var maximum = layout.Fields.Max(field => field.NaturalAlignment!.Value);
        for (var cap = maximum / 2; cap >= 1; cap /= 2)
        {
            if (TryMatch(layout, cap, custom, isUnion) is { } directive)
                return directive;
        }

        // Raw union variants already overlap at zero and cannot use Explicit.
        // For structs, prefer sequential placement but retain arbitrary
        // measured nonoverlapping offsets when no sequential cap matches.
        if (!isUnion)
        {
            if (TryMatch(layout, null, custom: true, isUnion: false, isExplicit: true) is { } explicitDirective)
                return explicitDirective;

            for (var cap = maximum / 2; cap >= 1; cap /= 2)
            {
                if (TryMatch(layout, cap, custom: true, isUnion: false, isExplicit: true) is { } directive)
                    return directive;
            }
        }

        return null;
    }

    /// <summary>
    /// Matches every immediate field offset and the aggregate's alignment.
    /// The measured complete allocation size is retained for custom records,
    /// including otherwise redundant tail padding, without inserting fields.
    /// </summary>
    private static NativeLayoutDirective? TryMatch(NativeRecordLayout layout, long? pack, bool custom, bool isUnion, bool isExplicit = false)
    {
        long end = 0;
        long alignment = 1;
        var fields = isExplicit ? layout.Fields.OrderBy(field => field.Offset) : layout.Fields.AsEnumerable();
        foreach (var field in fields)
        {
            var placement = Math.Min(field.NaturalAlignment!.Value, pack ?? long.MaxValue);
            var offset = 0L;
            if (isExplicit)
            {
                offset = field.Offset;
                // Ordinary structs cannot overlap. A field's explicit offset
                // must satisfy the effective placement alignment.
                if (offset < end || offset % placement != 0)
                    return null;
            }
            else if (!isUnion && !TryAlignUp(end, placement, layout.Size, out offset))
            {
                return null;
            }

            if (offset != field.Offset || offset < 0 || offset > layout.Size ||
                field.Size <= 0 || field.Size > layout.Size - offset)
                return null;

            end = Math.Max(end, offset + field.Size);
            alignment = Math.Max(alignment, placement);
        }

        if (alignment > layout.Alignment ||
            !TryAlignUp(end, layout.Alignment, layout.Size, out var minimumSize))
            return null;

        long? align = alignment < layout.Alignment ? layout.Alignment : null;
        long? size = custom || pack is not null || align is not null || minimumSize != layout.Size ? layout.Size : null;
        return new NativeLayoutDirective(pack, align, size)
        {
            IsExplicit = isExplicit
        };
    }

    private static bool TryAlignUp(long value, long alignment, long limit, out long result)
    {
        var remainder = value % alignment;
        var padding = remainder == 0 ? 0 : alignment - remainder;
        if (value > limit || padding > limit - value)
        {
            result = 0;
            return false;
        }

        result = value + padding;
        return true;
    }

    private static void ReportUnavailable(BindingDeclaration declaration, DiagnosticBag diagnostics)
    {
        diagnostics.Warning(DiagnosticIds.UnsupportedLayout,
            $"Native record '{declaration.NativeName}' has no matching measured layout preview; it will remain opaque.", declaration.Location);
    }
}
