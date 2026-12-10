using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Output;
using Cvolo.Bindgen.Core.Profiles;

namespace Cvolo.Bindgen.Core.HighLevel;

internal static class HighLevelNames
{
    /// <summary>
    /// Reserves existing declaration and target metadata names before
    /// allocating optional resource helper identifiers. Namespace segments
    /// must remain available for qualified calls emitted by adapters.
    /// </summary>
    public static HashSet<string> Collect(BindingModel model, BindingProfile profile, string namespaceName)
    {
        var names = new HashSet<string>(StringComparer.Ordinal)
        {
            "TargetVersionMajor", "TargetVersionMinor", "NativePointerSize", "NativeLongSize", "Native"
        };

        names.UnionWith(namespaceName.Split('.'));

        foreach (var function in model.Functions)
        {
            names.Add(profile.Naming.Function(function));
        }

        foreach (var constant in model.Constants)
        {
            names.Add(profile.Naming.Constant(constant));
        }

        foreach (var declaration in NativeTypeEmissionOrder.CollectDeclarations(model))
        {
            names.Add(declaration is CallbackDeclaration callback ? profile.Naming.Callback(callback) : profile.Naming.Type(declaration));
        }

        return names;
    }
}
