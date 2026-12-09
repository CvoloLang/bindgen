using System.Globalization;
using System.Text;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Naming;
using Cvolo.Bindgen.Core.Pipeline;

namespace Cvolo.Bindgen.Core.Output;

/// <summary>
/// Produces a standalone source probe against the actual emitted type and
/// field names. It must be compiled with a supporting Cvolo SDK for the same
/// target as the native measurements. Generating this file is not verification.
/// </summary>
internal static class NativeLayoutCheckEmitter
{
    public static string Emit(BindingModel model, BindingRequest request, INamingPolicy naming)
    {
        var visibility = new PublicTypeReachability(model);
        var source = new StringBuilder();
        source.AppendLine("// INC 11.9 layout verification source (not part of the library build).");
        source.AppendLine("// Copy as Main.cvl into a separate executable project with the generated .cvl sources.");
        source.AppendLine("// Compile and execute on the matching C target with a supporting SDK.");
        source.AppendLine("using System;");
        source.AppendLine();
        source.AppendLine("int Main()");
        source.AppendLine("{");

        var verifiedCount = 0;
        var omittedCount = 0;

        // Pointer width is only a necessary target check, not proof that two
        // targets have the same data layout or calling convention.
        var hasPointerWidth = model.Metadata.TryGetValue("sizeof.pointer", out var pointerWidth) &&
            long.TryParse(pointerWidth, NumberStyles.None, CultureInfo.InvariantCulture, out var width) &&
            width is 4 or 8;
        if (hasPointerWidth)
            WriteCheck("sizeof<nuint>()", long.Parse(pointerWidth!, CultureInfo.InvariantCulture), "target pointer width");

        foreach (var declaration in NativeTypeEmissionOrder.CollectDeclarations(model))
        {
            if (declaration is not (StructDeclaration or UnionDeclaration))
                continue;

            var layout = declaration switch
            {
                StructDeclaration { IsOpaque: false, PreviewLayout: not null } record => record.NativeLayout,
                UnionDeclaration { IsOpaque: false, PreviewLayout: not null } union => union.NativeLayout,
                _ => null
            };
            var fields = declaration switch
            {
                StructDeclaration record => record.Fields,
                UnionDeclaration union => union.Fields,
                _ => throw new InvalidOperationException("Expected a native record.")
            };

            if (layout is null || fields.Count != layout.Fields.Count ||
                !fields.Select(field => field.Name).SequenceEqual(layout.Fields.Select(field => field.Name), StringComparer.Ordinal))
            {
                source.AppendLine($"    // Omitted: {declaration.NativeName} (opaque or incomplete native layout).");
                omittedCount++;
                continue;
            }

            // Public and internal types can have identical short names.
            // Resolve using the very same naming policy as EmitTypes.
            var typeNamespace = visibility.Visibility(declaration) == "public" ? request.Namespace : request.Namespace + ".Native";
            var type = $"{typeNamespace}.{naming.Type(declaration)}";
            source.AppendLine($"    // Native record: {declaration.NativeName}");
            WriteCheck($"sizeof<{type}>()", layout.Size, $"{type}: size");
            WriteCheck($"alignof<{type}>()", layout.Alignment, $"{type}: alignment");

            for (var i = 0; i < fields.Count; i++)
            {
                var field = naming.Field(fields[i]);
                WriteCheck($"offsetof<{type}>({field})", layout.Fields[i].Offset, $"{type}.{field}: offset");
            }

            verifiedCount++;
        }

        if (!hasPointerWidth || verifiedCount == 0)
        {
            source.AppendLine("    Console.WriteLine(\"No complete target layout checks available.\");");
            source.AppendLine("    return 1;");
        }
        else
        {
            source.AppendLine($"    Console.WriteLine(\"Layout checks passed for {verifiedCount} records; {omittedCount} omitted.\");");
            source.AppendLine("    return 0;");
        }

        source.AppendLine("}");
        return source.ToString();

        // Each failing condition is named and terminates with a nonzero
        // status. Exit codes do not encode record indices (which can exceed
        // the portable process exit-code range for large headers).
        void WriteCheck(string expression, long expected, string description)
        {
            var value = expected.ToString(CultureInfo.InvariantCulture);
            var message = description.Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("\"", "\\\"", StringComparison.Ordinal);
            source.AppendLine($"    if ({expression} != {value})");
            source.AppendLine("    {");
            source.AppendLine($"        Console.WriteLine(\"Layout mismatch: {message}; expected {value}.\");");
            source.AppendLine("        return 1;");
            source.AppendLine("    }");
            source.AppendLine();
        }
    }
}
