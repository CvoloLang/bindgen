using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Types;
using Cvolo.Bindgen.Core.Mapping;

namespace Cvolo.Bindgen.Core.Output;

/// <summary>
/// Finds native types that must be public because a public API signature (or a
/// transitively-public aggregate / alias / callback) exposes them, or because
/// the user explicitly selected a native type as an API root.
/// </summary>
internal sealed class PublicTypeReachability
{
    private readonly BindingModel _model;
    private readonly HashSet<string> _public = new(StringComparer.Ordinal);

    public PublicTypeReachability(BindingModel model)
    {
        _model = model;

        // Explicit type selections are API roots, even when no fixed function
        // signature mentions them (for example a callback passed via varargs).
        if (model.Metadata.TryGetValue("selection.symbols", out var selection))
        {
            foreach (var name in selection.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                if (model.Find<AliasDeclaration>(name) is not null ||
                    model.Find<StructDeclaration>(name) is not null ||
                    model.Find<UnionDeclaration>(name) is not null ||
                    model.Find<EnumDeclaration>(name) is not null ||
                    model.Find<CallbackDeclaration>(name) is not null)
                {
                    VisitNamed(name);
                }
            }
        }

        foreach (var function in model.Functions)
        {
            Visit(function.ReturnType);
            foreach (var parameter in function.Parameters)
                Visit(parameter.Type);
        }

        foreach (var global in model.Globals)
        {
            Visit(global.Type);
        }
    }

    public string Visibility(BindingDeclaration declaration)
        => _public.Contains(declaration.NativeName) ? "public" : "internal";

    private void Visit(BindingType type)
    {
        switch (type)
        {
            case NamedType n:
                VisitNamed(n.Name);
                break;
            case PointerType p:
                // Opaque pointers are mapped to void*. Non-opaque pointees
                // must be emitted as public named types if their pointer is public.
                if (p.ElementType is NamedType pn && IsOpaque(pn.Name))
                    return;
                Visit(p.ElementType);
                break;
            case ArrayType a:
                Visit(a.ElementType);
                break;
            case FunctionPointerType fp:
                Visit(fp.ReturnType);
                foreach (var parameter in fp.Parameters)
                    Visit(parameter.Type);
                break;
        }
    }

    private bool IsOpaque(string name)
        => OpaqueTypeResolver.ReferencesOpaqueByValue(new NamedType(name), _model);

    private void VisitNamed(string name)
    {
        if (!_public.Add(name))
            return;
        if (_model.Find<AliasDeclaration>(name) is { } alias)
            Visit(alias.TargetType);
        if (_model.Find<StructDeclaration>(name) is { IsOpaque: false } record)
            foreach (var field in record.Fields)
                Visit(field.Type);
        if (_model.Find<UnionDeclaration>(name) is { IsOpaque: false } union)
            foreach (var field in union.Fields)
                Visit(field.Type);
        if (_model.Find<CallbackDeclaration>(name) is { } callback)
        {
            Visit(callback.ReturnType);
            foreach (var p in callback.Parameters)
                Visit(p.Type);
        }
    }
}
