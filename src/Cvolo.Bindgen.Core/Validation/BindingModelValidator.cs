using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Types;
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
                FunctionDeclaration fn => ContainsNestedPointer(fn.ReturnType)
                    || fn.Parameters.Any(p => ContainsNestedPointer(p.Type)),
                CallbackDeclaration cb => ContainsNestedPointer(cb.ReturnType)
                    || cb.Parameters.Any(p => ContainsNestedPointer(p.Type)),
                StructDeclaration st => st.Fields.Any(f => ContainsNestedPointer(f.Type)),
                UnionDeclaration un => un.Fields.Any(f => ContainsNestedPointer(f.Type)),
                AliasDeclaration alias => ContainsNestedPointer(alias.TargetType),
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

        foreach (var record in model.Structs.Where(x => x.Fields.Any(f => f.BitWidth is not null)))
        {
            diagnostics.Warning(DiagnosticIds.UnsupportedLayout,
                $"Struct '{record.NativeName}' contains C bitfields. Direct by-value layout generation is not supported yet.", record.Location);
        }

        foreach (var union in model.Unions.Where(x => x.Fields.Any(f => f.BitWidth is not null)))
        {
            diagnostics.Warning(DiagnosticIds.UnsupportedLayout,
                $"Union '{union.NativeName}' contains C bitfields. Direct by-value layout generation is not supported yet.", union.Location);
        }
    }
    private static bool ContainsNestedPointer(BindingType type) => type switch
    {
        PointerType { ElementType: PointerType or FunctionPointerType } => true,
        PointerType pointer => ContainsNestedPointer(pointer.ElementType),
        ArrayType array => ContainsNestedPointer(array.ElementType),
        FunctionPointerType callback => ContainsNestedPointer(callback.ReturnType)
            || callback.Parameters.Any(p => ContainsNestedPointer(p.Type)),
        _ => false
    };
}
