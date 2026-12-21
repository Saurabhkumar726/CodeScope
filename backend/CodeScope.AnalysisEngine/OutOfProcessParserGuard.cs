using System.Diagnostics;

namespace CodeScope.AnalysisEngine;

/// <summary>
/// Executes untrusted parsing inside a restricted child process with cleared secret env vars
/// and a strict wall-clock timeout (blueprint section 07 & 09 isolation baseline).
/// </summary>
public sealed class OutOfProcessParserGuard
{
    public sealed record ProcessRunResult(bool Succeeded, bool TimedOut, int ExitCode, string StdOut, string StdErr);

    public static async Task<ProcessRunResult> RunIsolatedAsync(
        string executablePath,
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        var psi = new ProcessStartInfo
        {
            FileName = executablePath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        // Strip potentially sensitive environment variables from parser subprocess
        foreach (var key in psi.Environment.Keys.ToList())
        {
            if (key.Contains("SECRET", StringComparison.OrdinalIgnoreCase) ||
                key.Contains("PASSWORD", StringComparison.OrdinalIgnoreCase) ||
                key.Contains("TOKEN", StringComparison.OrdinalIgnoreCase) ||
                key.Contains("CONNECTION", StringComparison.OrdinalIgnoreCase) ||
                key.Contains("APIKEY", StringComparison.OrdinalIgnoreCase))
            {
                psi.Environment.Remove(key);
            }
        }

        foreach (var arg in arguments)
            psi.ArgumentList.Add(arg);

        using var process = new Process { StartInfo = psi };
        process.Start();

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);

        try
        {
            var outTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var errTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);
            await process.WaitForExitAsync(timeoutCts.Token);

            var stdOut = await outTask;
            var stdErr = await errTask;
            return new ProcessRunResult(process.ExitCode == 0, false, process.ExitCode, stdOut, stdErr);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            return new ProcessRunResult(false, true, -1, string.Empty, "Parser subprocess exceeded wall-clock timeout and was terminated.");
        }
    }
}
