using System.Globalization;
using System.Runtime.InteropServices;
using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Pipeline;

namespace Cvolo.Bindgen.Khronos.OpenGL;

/// <summary>
/// Describes the scalar data model of supported OpenGL registry targets.
/// XML does not contain compiler-measured ABI facts. Do not infer widths
/// from the generator process when an explicit target is requested.
/// </summary>
internal static class OpenGLTargetAbi
{
    private sealed record DataModel(int PointerSize, int LongSize, bool IsApple);

    public static void Apply(BindingModel model, BindingRequest request)
    {
        if (request.ClangArgumentList.Count != 0)
            throw new NotSupportedException("OpenGL registry generation does not accept Clang arguments.");

        var target = request.Target;
        var abi = string.IsNullOrWhiteSpace(target) ? ResolveHost() : ResolveTarget(target);
        model.Metadata["sizeof.pointer"] = abi.PointerSize.ToString(CultureInfo.InvariantCulture);
        model.Metadata["sizeof.long"] = abi.LongSize.ToString(CultureInfo.InvariantCulture);
        model.Metadata["abi.glhandle_arb"] = abi.IsApple ? "pointer" : "uint";
        model.Metadata["abi.data_model.source"] = string.IsNullOrWhiteSpace(target)
            ? "OpenGL host platform defaults"
            : "OpenGL target table";

        // Host platform defaults are not a measured compiler target triple.
        if (!string.IsNullOrWhiteSpace(target))
            model.Metadata["target"] = target;
    }

    /// <summary>
    /// An explicit allowlist avoids confusing x32, unusual data models or
    /// unsupported environments with conventional Linux/Windows/macOS ABIs.
    /// These are source-generation defaults, not compiler transport proof.
    /// </summary>
    private static DataModel ResolveTarget(string target)
    {
        return target switch
        {
            "x86_64-unknown-linux-gnu" or "aarch64-unknown-linux-gnu" or
            "x86_64-unknown-linux-musl" or "aarch64-unknown-linux-musl" => new DataModel(8, 8, false),
            "i386-unknown-linux-gnu" or "i686-unknown-linux-gnu" or
            "armv7-unknown-linux-gnueabihf" => new DataModel(4, 4, false),
            "x86_64-pc-windows-msvc" or "aarch64-pc-windows-msvc" or
            "x86_64-w64-windows-gnu" => new DataModel(8, 4, false),
            "i686-pc-windows-msvc" or "i686-w64-windows-gnu" => new DataModel(4, 4, false),
            "x86_64-apple-darwin" or "aarch64-apple-darwin" or "arm64-apple-darwin" => new DataModel(8, 8, true),
            _ => throw new NotSupportedException($"OpenGL registry target '{target}' has no supported scalar ABI data model.")
        };
    }

    /// <summary>
    /// Preserves generation without --target on supported host platforms.
    /// Process architecture, not OS architecture, identifies the host ABI.
    /// </summary>
    private static DataModel ResolveHost()
    {
        var architecture = RuntimeInformation.ProcessArchitecture;
        if (OperatingSystem.IsWindows() && architecture is Architecture.X64 or Architecture.Arm64 or Architecture.X86)
            return new DataModel(IntPtr.Size, 4, false);

        if (OperatingSystem.IsLinux() && architecture is Architecture.X64 or Architecture.Arm64 or Architecture.X86 or Architecture.Arm)
            return new DataModel(IntPtr.Size, IntPtr.Size, false);

        if (OperatingSystem.IsMacOS() && architecture is Architecture.X64 or Architecture.Arm64)
            return new DataModel(8, 8, true);

        throw new NotSupportedException("OpenGL registry generation requires --target on an unsupported host platform.");
    }
}
