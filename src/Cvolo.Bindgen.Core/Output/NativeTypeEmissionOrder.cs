using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Mapping;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Types;

namespace Cvolo.Bindgen.Core.Output;

/// <summary>
/// Orders emitted types before declarations that refer to them. Cvolo
/// 0.0.21-alpha resolves fields and delegate signatures during registration,
/// rather than reserving every concrete type name in a separate pass.
/// </summary>
internal static class NativeTypeEmissionOrder
{
    /// <summary>
    /// Preserves the original declaration order whenever dependencies permit.
    /// A cycle is reported without changing field types or inventing an ABI.
    /// </summary>
    public static IReadOnlyList<BindingDeclaration> Sort(BindingModel model, DiagnosticBag diagnostics)
    {
        var declarations = CollectDeclarations(model);
        var byName = declarations.GroupBy(declaration => declaration.NativeName, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var active = new HashSet<BindingDeclaration>();
        var path = new List<BindingDeclaration>();
        var emitted = new HashSet<BindingDeclaration>();
        var result = new List<BindingDeclaration>(declarations.Count);

        foreach (var declaration in declarations)
        {
            Visit(declaration);
        }

        return result;

        void Visit(BindingDeclaration declaration)
        {
            if (emitted.Contains(declaration))
                return;

            if (!active.Add(declaration))
            {
                // Report the actual back-edge path, excluding the acyclic
                // prefix that led to this dependency. Do not alter any type.
                var start = path.IndexOf(declaration);
                var cycle = string.Join(" -> ", path.Skip(start).Append(declaration).Select(type => type.NativeName));
                diagnostics.Warning(DiagnosticIds.UnsupportedDeclaration,
                    $"Native type '{declaration.NativeName}' participates in a declaration cycle: {cycle}. Cvolo may require forward type resolution to compile this binding.", declaration.Location);
                return;
            }

            path.Add(declaration);
            foreach (var type in GetDependencies(declaration))
            {
                foreach (var name in GetNames(type, model))
                {
                    // A struct can refer to its own placeholder through a pointer.
                    if (name == declaration.NativeName && declaration is StructDeclaration)
                        continue;

                    if (byName.TryGetValue(name, out var dependency))
                    {
                        Visit(dependency);
                    }
                }
            }

            path.RemoveAt(path.Count - 1);
            active.Remove(declaration);
            emitted.Add(declaration);
            result.Add(declaration);
        }
    }

    /// <summary>
    /// Selects the same declarations as the emitter, including opaque record
    /// comments but excluding aliases to omitted or identical concrete types.
    /// </summary>
    internal static List<BindingDeclaration> CollectDeclarations(BindingModel model)
    {
        var declarations = model.Callbacks.Cast<BindingDeclaration>()
            .Concat(model.Structs).Concat(model.Unions).Concat(model.Enums)
            .GroupBy(declaration => (declaration.GetType(), declaration.NativeName))
            .Select(group => group.First()).ToList();
        var names = declarations.Select(declaration => declaration.NativeName).ToHashSet(StringComparer.Ordinal);

        foreach (var alias in model.Aliases)
        {
            if (names.Contains(alias.NativeName) ||
                alias.TargetType is NamedType named && named.Name == alias.NativeName ||
                OpaqueTypeResolver.ReferencesOpaqueByValue(alias.TargetType, model))
                continue;

            names.Add(alias.NativeName);
            declarations.Add(alias);
        }

        return declarations;
    }

    private static IEnumerable<BindingType> GetDependencies(BindingDeclaration declaration)
    {
        return declaration switch
        {
            CallbackDeclaration callback => callback.Parameters.Select(parameter => parameter.Type).Prepend(callback.ReturnType),
            StructDeclaration { IsOpaque: false } record => record.Fields.Select(field => field.Type),
            UnionDeclaration { IsOpaque: false } union => union.Fields.Select(field => field.Type),
            EnumDeclaration enumeration => [enumeration.StorageType],
            AliasDeclaration alias => [alias.TargetType],
            _ => []
        };
    }

    /// <summary>
    /// Ignores opaque pointers and erased nested pointers because the emitted
    /// spelling does not refer to the original pointee declaration.
    /// </summary>
    private static IEnumerable<string> GetNames(BindingType type, BindingModel model)
    {
        switch (type)
        {
            case NamedType named:
                yield return named.Name;
                break;
            case PointerType nested when model.SourceKind == "clang" && NativePointerShape.IsNestedPointer(nested, model):
                break;
            case PointerType pointer:
                if (!OpaqueTypeResolver.ReferencesOpaqueByValue(pointer.ElementType, model))
                {
                    foreach (var name in GetNames(pointer.ElementType, model))
                    {
                        yield return name;
                    }
                }

                break;
            case ArrayType array:
                foreach (var name in GetNames(array.ElementType, model))
                {
                    yield return name;
                }

                break;
            case FunctionPointerType callback:
                foreach (var parameterType in callback.Parameters.Select(parameter => parameter.Type).Prepend(callback.ReturnType))
                {
                    foreach (var name in GetNames(parameterType, model))
                    {
                        yield return name;
                    }
                }

                break;
        }
    }
}
