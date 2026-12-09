using System.Diagnostics;
using Cvolo.Bindgen.Core.Diagnostics;

namespace Cvolo.Bindgen.Clang.Parsing;

internal static class ClangProcess
{
    public static async Task<(int ExitCode, string StdOut, string StdErr)> RunAsync(
        string executable,
        IEnumerable<string> arguments,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = startInfo };
        process.Start();

        var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);

        return (process.ExitCode, await stdout, await stderr);
    }

    public static void ThrowIfFailed((int ExitCode, string StdOut, string StdErr) result, string operation)
    {
        if (result.ExitCode != 0)
            throw new InvalidOperationException($"clang failed while {operation} (exit {result.ExitCode}):\n{result.StdErr}");
    }
}
