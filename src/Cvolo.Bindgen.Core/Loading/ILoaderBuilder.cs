using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Mapping;
using Cvolo.Bindgen.Core.Naming;
using Cvolo.Bindgen.Core.Pipeline;

namespace Cvolo.Bindgen.Core.Loading;

public interface ILoaderBuilder
{
    bool HasLoader { get; }
    string? BuildNativeSupport(BindingModel model, BindingRequest request, INamingPolicy naming, ITypeMapper types, DiagnosticBag diagnostics);
    string? Build(BindingModel model, BindingRequest request, INamingPolicy naming, ITypeMapper types, DiagnosticBag diagnostics);
}

public sealed class NoLoaderBuilder : ILoaderBuilder
{
    public bool HasLoader => false;
    public string? BuildNativeSupport(BindingModel model, BindingRequest request, INamingPolicy naming, ITypeMapper types, DiagnosticBag diagnostics) => null;
    public string? Build(BindingModel model, BindingRequest request, INamingPolicy naming, ITypeMapper types, DiagnosticBag diagnostics) => null;
}
