using System.Text.RegularExpressions;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Types;

namespace Cvolo.Bindgen.Core.Pipeline;

/// <summary>
/// Selects native declarations before ABI validation without changing any
/// retained type or signature. Unselected records and callbacks do not
/// enter the emitted package unless a selected declaration requires them.
/// </summary>
internal static class NativeSymbolSelection
{
    public static BindingModel Select(BindingModel source, string symbols, DiagnosticBag diagnostics)
    {
        var names = SplitNames(symbols);
        CheckRequestedSymbols(source, symbols, diagnostics);

        var declarations = source.Declarations.ToLookup(declaration => declaration.NativeName, StringComparer.Ordinal);
        var selected = new HashSet<BindingDeclaration>();
        var pending = new Queue<BindingDeclaration>();

        foreach (var name in names)
        {
            foreach (var declaration in declarations[name])
            {
                Enqueue(declaration);
            }
        }

        while (pending.TryDequeue(out var declaration))
        {
            switch (declaration)
            {
                case FunctionDeclaration function:
                    Visit(function.ReturnType);
                    foreach (var parameter in function.Parameters)
                    {
                        Visit(parameter.Type);
                    }

                    break;

                case CallbackDeclaration callback:
                    Visit(callback.ReturnType);
                    foreach (var parameter in callback.Parameters)
                    {
                        Visit(parameter.Type);
                    }

                    break;

                case AliasDeclaration alias:
                    Visit(alias.TargetType);
                    break;

                case StructDeclaration record:
                    foreach (var field in record.Fields)
                    {
                        Visit(field.Type);
                    }

                    break;

                case UnionDeclaration union:
                    foreach (var field in union.Fields)
                    {
                        Visit(field.Type);
                    }

                    break;

                case EnumDeclaration enumeration:
                    Visit(enumeration.StorageType);
                    break;

                case GlobalDeclaration global:
                    Visit(global.Type);
                    break;

                case ConstantDeclaration constant:
                    if (constant.Type is not null)
                        Visit(constant.Type);

                    // Evaluated macros already carry their literal value.
                    // Retain symbolic constant dependencies for other sources
                    // of constants, without treating quoted text as names.
                    if (constant.EvaluatedValue is null && !constant.Value.TrimStart().StartsWith('"'))
                    {
                        foreach (Match identifier in Regex.Matches(constant.Value, @"\b[A-Za-z_][A-Za-z0-9_]*\b"))
                        {
                            foreach (var dependency in declarations[identifier.Value].OfType<ConstantDeclaration>())
                            {
                                Enqueue(dependency);
                            }
                        }
                    }

                    break;
            }
        }

        var result = new BindingModel(source.SourceName, source.SourceKind);
        foreach (var (key, value) in source.Metadata)
        {
            result.Metadata[key] = value;
        }

        // Retain original order and same-name tag/typedef declarations.
        result.AddRange(source.Declarations.Where(selected.Contains));
        result.Metadata["selection.symbols"] = string.Join(";", names.Where(name => declarations.Contains(name)));
        return result;

        void Enqueue(BindingDeclaration declaration)
        {
            if (selected.Add(declaration))
                pending.Enqueue(declaration);
        }

        void Visit(BindingType type)
        {
            switch (type)
            {
                case NamedType named:
                    foreach (var dependency in declarations[named.Name])
                    {
                        if (dependency is AliasDeclaration or StructDeclaration or UnionDeclaration or EnumDeclaration or CallbackDeclaration)
                            Enqueue(dependency);
                    }

                    break;

                case PointerType pointer:
                    Visit(pointer.ElementType);
                    break;

                case ArrayType array:
                    Visit(array.ElementType);
                    break;

                case FunctionPointerType callback:
                    Visit(callback.ReturnType);
                    foreach (var parameter in callback.Parameters)
                    {
                        Visit(parameter.Type);
                    }

                    break;
            }
        }
    }

    /// <summary>
    /// Rejects misspelled or unavailable requested symbols, including
    /// explicitly selected declarations omitted by partial ABI validation.
    /// </summary>
    public static void CheckRequestedSymbols(BindingModel model, string symbols, DiagnosticBag diagnostics)
    {
        var names = SplitNames(symbols);
        if (names.Length == 0)
        {
            diagnostics.Error(DiagnosticIds.MissingSymbol, "--symbols requires at least one native declaration name.");
            return;
        }

        var available = model.Declarations.Select(declaration => declaration.NativeName).ToHashSet(StringComparer.Ordinal);
        foreach (var name in names)
        {
            if (!available.Contains(name))
                diagnostics.Error(DiagnosticIds.MissingSymbol, $"Requested native symbol '{name}' is not available in the selected binding.");
        }
    }

    private static string[] SplitNames(string symbols)
    {
        return symbols.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.Ordinal).ToArray();
    }
}
