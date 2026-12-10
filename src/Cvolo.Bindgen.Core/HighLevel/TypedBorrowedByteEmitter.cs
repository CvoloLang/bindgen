using Cvolo.Bindgen.Core.Mapping;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Types;
using static Cvolo.Bindgen.Core.Output.CvoloEmissionUtilities;

namespace Cvolo.Bindgen.Core.HighLevel;

/// <summary>
/// Generates typed copies of explicitly declared borrowed byte returns.
/// The native accessor and copy are adjacent, so no borrowed pointer is
/// returned to the caller. Extent and resource validity are still supplied
/// by the caller; this is not lifetime enforcement.
/// </summary>
internal sealed class TypedBorrowedByteEmitter : IHighLevelStep
{
    public void Append(HighLevelContext context)
    {
        if (!context.Request.TypedHandles || context.Contract is not { } contract || context.BorrowedByteCopyName is not { } copyName)
            return;

        var writer = Header(context.Request, "Optional typed borrowed byte accessors.");
        writer.Line($"namespace {context.Request.Namespace};");
        writer.Line();

        var emitted = false;
        foreach (var (nativeName, definition) in contract.BorrowedReturns.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var function = context.Model.Find<FunctionDeclaration>(nativeName)!;
            var owner = function.Parameters[definition.Parameter];
            var declaration = OpaqueHandleResolver.Resolve(owner.Type, context.Model);
            if (declaration is null || !context.Handles.TryGetValue(declaration, out var handle))
                continue;

            var profile = context.Profile;
            var model = context.Model;
            var diagnostics = context.Diagnostics;
            var result = profile.TypeMapper.Map(function.ReturnType, model, TypeUsage.Return, diagnostics).Text;
            if (result is not ("byte*" or "sbyte*" or "char*") ||
                profile.TypeMapper.Map(owner.Type, model, TypeUsage.Parameter, diagnostics).Text != "void*")
                continue;

            if (function.Parameters.Where((parameter, index) => index != definition.Parameter)
                .Any(parameter => parameter.Type is not PrimitiveType { Kind: not PrimitiveKind.Void }))
                continue;

            var name = UniqueTypeName("TryCopy" + profile.Naming.Function(function) + "Bytes", "Function", context.Names);
            var ns = context.Request.Namespace;
            var localNames = function.Parameters.Select(profile.Naming.Parameter).ToHashSet(StringComparer.Ordinal);
            var count = UniqueTypeName("byteCount", "Value", localNames);
            var destination = UniqueTypeName("destination", "Value", localNames);
            var capacity = UniqueTypeName("capacity", "Value", localNames);
            var source = UniqueTypeName("source", "Value", localNames);
            var address = UniqueTypeName("address", "Value", localNames);

            var parameters = new List<string>();
            var arguments = new List<string>();
            for (var index = 0; index < function.Parameters.Count; index++)
            {
                var parameter = function.Parameters[index];
                var parameterName = profile.Naming.Parameter(parameter);
                if (index == definition.Parameter)
                {
                    parameters.Add($"{handle.Type} {parameterName}");
                    arguments.Add($"(void*){address}");
                }
                else
                {
                    var type = profile.TypeMapper.Map(parameter.Type, model, TypeUsage.Parameter, diagnostics).Text;
                    parameters.Add($"{type} {parameterName}");
                    arguments.Add(parameterName);
                }
            }

            parameters.Add($"int {count}");
            parameters.Add($"byte* {destination}");
            parameters.Add($"int {capacity}");
            writer.Line("/// <summary>");
            writer.Line($"/// Copies exactly the caller-supplied byte count from {nativeName}.");
            writer.Line("/// Returns false for an empty owner, null native result or invalid copy arguments.");
            writer.Line("/// A non-null zero-length result is a successful empty copy.");
            writer.Line("/// </summary>");
            writer.Line("/// <remarks>");
            writer.Line("/// The caller must know the byte extent of this invocation and keep the owner valid.");
            writer.Line("/// The accessor may invalidate earlier borrows as declared in the native contract.");
            writer.Line("/// No concurrent invalidation, overlapping storage, decoding or ownership transfer is permitted.");
            writer.Line("/// Only the copy is returned to caller storage; native pointers do not escape.");
            writer.Line("/// </remarks>");
            writer.Line($"public unsafe bool {name}({string.Join(", ", parameters)})");
            writer.Line("{");
            writer.Line($"    if ({count} < 0 || {capacity} < 0 || {count} > {capacity} || ({count} != 0 && {destination} == null))");
            writer.Line("    {");
            writer.Line("        return false;");
            writer.Line("    }");
            writer.Line();
            writer.Line($"    val {address} = {ns}.{handle.AddressAccessor}({profile.Naming.Parameter(owner)});");
            writer.Line($"    if ({address} == 0)");
            writer.Line("    {");
            writer.Line("        return false;");
            writer.Line("    }");
            writer.Line();
            writer.Line($"    val {source} = {ns}.{profile.Naming.Function(function)}({string.Join(", ", arguments)});");
            writer.Line($"    if ({source} == null)");
            writer.Line("    {");
            writer.Line("        return false;");
            writer.Line("    }");
            writer.Line();
            var copySource = result == "byte*" ? source : $"(byte*){source}";
            writer.Line($"    return {ns}.{copyName}({copySource}, {count}, {destination}, {capacity});");
            writer.Line("}");
            writer.Line();
            emitted = true;
        }

        if (emitted)
            context.Output.Add("typed-borrowed-bytes.cvl", writer.ToString());
    }
}
