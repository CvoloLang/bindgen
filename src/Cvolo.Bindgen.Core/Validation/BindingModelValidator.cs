using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Mapping;
using Cvolo.Bindgen.Core.Diagnostics;

namespace Cvolo.Bindgen.Core.Validation;

public static class BindingModelValidator
{
    public static void Validate(BindingModel model, DiagnosticBag diagnostics)
    {
        CallbackAbiValidator.Validate(model, diagnostics);

        foreach (var declaration in model.Declarations)
        {
            var hasNestedPointer = declaration switch
            {
                FunctionDeclaration fn => NativePointerShape.ContainsNestedPointer(fn.ReturnType, model)
                    || fn.Parameters.Any(p => NativePointerShape.ContainsNestedPointer(p.Type, model)),
                CallbackDeclaration cb => NativePointerShape.ContainsNestedPointer(cb.ReturnType, model)
                    || cb.Parameters.Any(p => NativePointerShape.ContainsNestedPointer(p.Type, model)),
                StructDeclaration st => st.Fields.Any(f => NativePointerShape.ContainsNestedPointer(f.Type, model)),
                UnionDeclaration un => un.Fields.Any(f => NativePointerShape.ContainsNestedPointer(f.Type, model)),
                AliasDeclaration alias => NativePointerShape.ContainsNestedPointer(alias.TargetType, model),
                GlobalDeclaration global => NativePointerShape.ContainsNestedPointer(global.Type, model),
                _ => false
            };
            if (hasNestedPointer)
                diagnostics.Warning(DiagnosticIds.PointerIndirectionErased,
                    $"Native declaration '{declaration.NativeName}' contains a nested pointer type. "
                    + "Emitting nint* (pointer-sized slots) because Cvolo lacks verified T** syntax; verify pointer casts and ownership.",
                    declaration.Location);
        }
        foreach (var duplicate in model.Declarations
                     .GroupBy(x => (x.GetType(), x.NativeName))
                     .Where(g => g.Count() > 1))
        {
            diagnostics.Warning(DiagnosticIds.UnsupportedDeclaration,
                $"Duplicate declaration '{duplicate.Key.NativeName}' ({duplicate.Key.Item1.Name}). First compatible declaration will be emitted.");
        }

        foreach (var record in model.Structs.Where(x => x.Fields.Any(f => f.IsBitField || f.BitWidth is not null)))
        {
            diagnostics.Warning(DiagnosticIds.UnsupportedLayout,
                $"Struct '{record.NativeName}' contains C bitfields. Direct by-value layout generation is not supported yet.", record.Location);
        }

        foreach (var union in model.Unions.Where(x => x.Fields.Any(f => f.IsBitField || f.BitWidth is not null)))
        {
            diagnostics.Warning(DiagnosticIds.UnsupportedLayout,
                $"Union '{union.NativeName}' contains C bitfields. Direct by-value layout generation is not supported yet.", union.Location);
        }
    }
}
