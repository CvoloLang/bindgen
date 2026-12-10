using System.Globalization;
using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Mapping;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Types;
using Cvolo.Bindgen.Core.Output;
using Cvolo.Bindgen.Core.Pipeline;
using Cvolo.Bindgen.Core.Profiles;
using static Cvolo.Bindgen.Core.Output.CvoloEmissionUtilities;

namespace Cvolo.Bindgen.Core.HighLevel;

internal static partial class HighLevelApiStage
{
    /// <summary>
    /// Resolves explicitly selected, call-scoped string arguments against the
    /// native model. Const qualification is necessary but is not proof of
    /// encoding, termination or lifetime; those are caller-declared semantics.
    /// </summary>
    private static Dictionary<string, HashSet<int>> ReadCStringInputs(BindingRequest request, BindingModel model, BindingProfile profile, DiagnosticBag diagnostics)
    {
        var inputs = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
        if (request.CStringInputs is null)
            return inputs;

        foreach (var entry in request.CStringInputs.Split(';', StringSplitOptions.TrimEntries))
        {
            var parts = entry.Split(':');
            if (parts.Length != 2 || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index < 0 ||
                model.Find<FunctionDeclaration>(parts[0]) is not { } function || index >= function.Parameters.Count)
                throw new InvalidDataException($"Invalid C string input '{entry}'; expected an available native function and zero-based parameter index.");

            var type = function.Parameters[index].Type;
            if (type is not PointerType { IsConst: true, ElementType: PrimitiveType { Kind: PrimitiveKind.Char } } ||
                profile.TypeMapper.Map(type, model, TypeUsage.Parameter, diagnostics).Text != "char*")
                throw new InvalidDataException($"C string input '{entry}' requires a direct const char* parameter.");

            if (!inputs.TryGetValue(function.NativeName, out var indices))
            {
                indices = [];
                inputs.Add(function.NativeName, indices);
            }

            if (!indices.Add(index))
                throw new InvalidDataException($"Duplicate C string input '{entry}'.");
        }

        return inputs;
    }

    /// <summary>
    /// Adds an unsafe string convenience adapter over the already emitted
    /// typed function. No raw ABI signature or ownership policy is changed.
    /// </summary>
    private static void EmitCStringAdapter(CvoloCodeWriter writer, BindingRequest request, BindingProfile profile, HashSet<string> names,
        FunctionDeclaration function, string typedName, string returnType, IReadOnlyList<string> typedDeclarations, int? outputIndex, HashSet<int> stringParameters)
    {
        var name = UniqueTypeName(typedName + "String", "Function", names);
        var declarations = new List<string>();
        var arguments = new List<string>();
        var declarationIndex = 0;
        for (var index = 0; index < function.Parameters.Count; index++)
        {
            if (index == outputIndex)
                continue;

            var parameterName = profile.Naming.Parameter(function.Parameters[index]);
            var declaration = typedDeclarations[declarationIndex++];
            if (stringParameters.Contains(index))
            {
                declarations.Add($"string {parameterName}");
                arguments.Add($"(char*){parameterName}");
            }
            else
            {
                declarations.Add(declaration);
                arguments.Add(parameterName);
            }
        }

        writer.Line("/// <summary>");
        writer.Line($"/// Calls {function.NativeName} with explicitly declared UTF-8 C string inputs.");
        writer.Line("/// </summary>");
        writer.Line("/// <remarks>");
        writer.Line("/// String storage must be non-null, NUL-terminated and valid throughout the call.");
        writer.Line("/// Native code must not write, retain or return aliases to this storage.");
        writer.Line("/// Embedded NUL terminates the native string. No allocation, validation or encoding conversion occurs.");
        writer.Line("/// Other arguments and resource lifetimes remain the caller's responsibility.");
        writer.Line("/// </remarks>");
        writer.Line($"public unsafe {returnType} {name}({string.Join(", ", declarations)})");
        writer.Line("{");
        var call = $"{request.Namespace}.{typedName}({string.Join(", ", arguments)})";
        writer.Line(returnType == "void" ? $"    {call};" : $"    return {call};");
        writer.Line("}");
        writer.Line();
    }
}
