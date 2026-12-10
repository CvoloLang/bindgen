using Cvolo.Bindgen.Core.Diagnostics;
using Cvolo.Bindgen.Core.Mapping;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Types;
using Cvolo.Bindgen.Core.Pipeline;
using Cvolo.Bindgen.Core.Profiles;
using Cvolo.Bindgen.Core.Output;
using static Cvolo.Bindgen.Core.Output.CvoloEmissionUtilities;

namespace Cvolo.Bindgen.Core.HighLevel;

internal sealed class BorrowedByteEmitter : IHighLevelStep
{
    public void Append(HighLevelContext context)
    {
        var contract = context.Contract;
        if (contract is null || contract.BorrowedReturns.Count == 0)
            return;

        var source = Emit(context.Model, context.Request, context.Profile, context.Diagnostics, contract, context.Names, out var copyName);
        if (source is not null)
        {
            context.Output.Add("borrowed-bytes.cvl", source);
            context.BorrowedByteCopyName = copyName;
        }
    }


    /// <summary>
    /// Emits one explicit-length byte copy helper when the validated contract
    /// exposes a borrowed byte-sized pointer. Neither C pointer qualifiers
    /// nor ownership metadata establish encoding, extent or null termination.
    /// </summary>
    private static string? Emit(BindingModel model, BindingRequest request, BindingProfile profile, DiagnosticBag diagnostics, NativeApiContract contract, HashSet<string> names, out string? copyName)
    {
        copyName = null;
        var hasByteReturn = false;
        foreach (var function in model.Functions)
        {
            if (!contract.BorrowedReturns.ContainsKey(function.NativeName))
                continue;

            var result = profile.TypeMapper.Map(function.ReturnType, model, TypeUsage.Return, diagnostics);
            if (result.Text is "byte*" or "sbyte*" or "char*")
            {
                hasByteReturn = true;
                break;
            }
        }

        if (!hasByteReturn)
            return null;

        var name = UniqueTypeName("TryCopyBorrowedBytes", "Function", names);
        copyName = name;
        var writer = Header(request, "Optional explicit-length borrowed byte copy helper.");
        writer.Line($"namespace {request.Namespace};");
        writer.Line();
        writer.Line("/// <summary>");
        writer.Line("/// Copies exactly byteCount bytes into caller-provided storage.");
        writer.Line("/// Returns false without writing on negative lengths, insufficient capacity or nonempty null pointers.");
        writer.Line("/// </summary>");
        writer.Line("/// <remarks>");
        writer.Line("/// The source must remain valid for byteCount bytes throughout the call.");
        writer.Line("/// The destination must be writable for at least capacity bytes and must not overlap the source.");
        writer.Line("/// Zero bytes may be copied with null pointers. No allocation, decoding, terminator or ownership transfer occurs.");
        writer.Line("/// This unsafe helper cannot validate the actual pointer extents or borrowed lifetimes.");
        writer.Line("/// </remarks>");
        writer.Line($"public unsafe bool {name}(byte* source, int byteCount, byte* destination, int capacity)");
        writer.Line("{");
        writer.Line("    if (byteCount < 0 || capacity < 0 || byteCount > capacity)");
        writer.Line("    {");
        writer.Line("        return false;");
        writer.Line("    }");
        writer.Line();
        writer.Line("    if (byteCount == 0)");
        writer.Line("    {");
        writer.Line("        return true;");
        writer.Line("    }");
        writer.Line();
        writer.Line("    if (source == null || destination == null)");
        writer.Line("    {");
        writer.Line("        return false;");
        writer.Line("    }");
        writer.Line();
        writer.Line("    for (var int index = 0; index < byteCount; index += 1)");
        writer.Line("    {");
        writer.Line("        *(destination + index) = *(source + index);");
        writer.Line("    }");
        writer.Line();
        writer.Line("    return true;");
        writer.Line("}");
        return writer.ToString();
    }
}
