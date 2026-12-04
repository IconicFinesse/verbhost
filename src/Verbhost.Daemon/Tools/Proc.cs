using System.Diagnostics;

namespace Verbhost.Daemon.Tools;

/// <summary>Runs a fixed command with a fixed argument list — never a
/// shell, never a string an agent supplied. Callers build the argv from
/// validated pieces only. Output is captured and bounded by the caller.</summary>
internal static class Proc
{
    public sealed record Result(int ExitCode, string StdOut, string StdErr, bool TimedOut);

    public static async Task<Result> RunAsync(
        string fileName, IReadOnlyList<string> args,
        string? workingDir, TimeSpan timeout)
    {
        var psi = new ProcessStartInfo(fileName)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = workingDir ?? "/",
        };
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);

        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException($"Could not start {fileName}.");
        var outTask = proc.StandardOutput.ReadToEndAsync();
        var errTask = proc.StandardError.ReadToEndAsync();

        using var cts = new CancellationTokenSource(timeout);
        try
        {
            await proc.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { /* already gone */ }
            return new Result(-1, "", $"timed out after {timeout.TotalSeconds:0}s", true);
        }

        return new Result(proc.ExitCode, await outTask, await errTask, false);
    }

    /// <summary>The tail of a command's combined output, bounded — enough
    /// to see what happened without flooding the caller.</summary>
    public static string Tail(string text, int maxChars = 2000)
    {
        var trimmed = text.Trim();
        return trimmed.Length <= maxChars ? trimmed : trimmed[^maxChars..];
    }
}
