using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Mapping;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;

namespace Cvolo.Bindgen.Core.Validation;

/// <summary>
/// Rejects preview records whose measured native field widths do not agree
/// with the source types selected by the C ABI mapper. Recursively checks
/// embedded aggregates, without following pointer targets. This is only a
/// necessary storage check, never compiler layout or native transport proof.
/// </summary>
internal static class NativeRecordStoragePreview
{
    public static BindingModel Validate(BindingModel model, CAbiTypeMapper mapper, DiagnosticBag diagnostics)
    {
        var records = model.Declarations.Where(declaration => declaration is StructDeclaration or UnionDeclaration)
            .ToDictionary(declaration => declaration.NativeName, StringComparer.Ordinal);
        var sizes = new Dictionary<string, long?>(StringComparer.Ordinal);
        var active = new HashSet<string>(StringComparer.Ordinal);

        foreach (var name in records.Keys)
        {
            GetRecordSize(name);
        }

        var result = new BindingModel(model.SourceName, model.SourceKind);
        foreach (var (key, value) in model.Metadata)
        {
            result.Metadata[key] = value;
        }

        foreach (var declaration in model.Declarations)
        {
            result.Add(declaration switch
            {
                StructDeclaration { IsOpaque: false } record when sizes[record.NativeName] is null =>
                    record with { IsOpaque = true, PreviewLayout = null },
                UnionDeclaration { IsOpaque: false } union when sizes[union.NativeName] is null =>
                    union with { IsOpaque = true, PreviewLayout = null },
                _ => declaration
            });
        }

        return result;

        long? GetRecordSize(string name)
        {
            if (sizes.TryGetValue(name, out var size))
                return size;

            if (!records.TryGetValue(name, out var declaration) || !active.Add(name))
                return null;

            try
            {
                size = declaration switch
                {
                    StructDeclaration { IsOpaque: false, PreviewLayout: not null } record =>
                        CheckFields(record, record.Fields, record.NativeLayout),
                    UnionDeclaration { IsOpaque: false, PreviewLayout: not null } union =>
                        CheckFields(union, union.Fields, union.NativeLayout),
                    _ => null
                };

                sizes.Add(name, size);
                return size;
            }
            finally
            {
                active.Remove(name);
            }
        }

        long? CheckFields(BindingDeclaration declaration, IReadOnlyList<Field> fields, NativeRecordLayout? layout)
        {
            if (layout is null || layout.Fields.Count != fields.Count)
            {
                diagnostics.Warning(DiagnosticIds.UnsupportedLayout,
                    $"Native record '{declaration.NativeName}' has incomplete field storage measurements; it will remain opaque.", declaration.Location);
                return null;
            }

            var matches = true;
            for (var i = 0; i < fields.Count; i++)
            {
                var field = fields[i];
                var measured = layout.Fields[i];
                var expected = mapper.GetPreviewStorageSize(field.Type, model, GetRecordSize);
                if (field.Name == measured.Name && expected == measured.Size)
                    continue;

                var mappedSize = expected is long width ? $"{width} bytes" : "unknown";
                diagnostics.Warning(DiagnosticIds.UnsupportedLayout,
                    $"Native field '{declaration.NativeName}.{field.Name}' has measured size {measured.Size} bytes but mapped storage size is {mappedSize}; the record will remain opaque.", declaration.Location);
                matches = false;
            }

            return matches ? layout.Size : null;
        }
    }
}
