using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Types;
using static Cvolo.Bindgen.Core.Output.CvoloEmissionUtilities;

namespace Cvolo.Bindgen.Core.HighLevel;

/// <summary>
/// Forwards non-buffer arguments for checked buffer adapters. Only direct
/// primitive values and recognized opaque pointers are supported. Reuses
/// existing nominal handle accessors without accessing private fields.
/// </summary>
internal static class BufferAdapterArguments
{
    /// <summary>
    /// Fills unassigned native argument slots and appends their public
    /// declarations in native order. Reserved local names cannot be reused.
    /// </summary>
    public static bool TryAppend(HighLevelContext context, FunctionDeclaration function, string[] types, string[] arguments, List<string> declarations, HashSet<string> localNames)
    {
        localNames.UnionWith(context.Request.Namespace.Split('.'));
        for (var index = 0; index < arguments.Length; index++)
        {
            if (arguments[index] is not null)
                continue;

            var parameter = function.Parameters[index];
            var parameterName = UniqueTypeName(context.Profile.Naming.Parameter(parameter), "Value", localNames);
            if (parameter.Type is PrimitiveType { Kind: not PrimitiveKind.Void })
            {
                declarations.Add($"{types[index]} {parameterName}");
                arguments[index] = parameterName;
            }
            else if (types[index] == "void*" && OpaqueHandleResolver.Resolve(parameter.Type, context.Model) is { } handle)
            {
                if (context.Handles.TryGetValue(handle, out var nominal))
                {
                    declarations.Add($"{nominal.Type} {parameterName}");
                    arguments[index] = $"(void*){context.Request.Namespace}.{nominal.AddressAccessor}({parameterName})";
                }
                else
                {
                    declarations.Add($"void* {parameterName}");
                    arguments[index] = parameterName;
                }
            }
            else
            {
                return false;
            }
        }

        return true;
    }
}
