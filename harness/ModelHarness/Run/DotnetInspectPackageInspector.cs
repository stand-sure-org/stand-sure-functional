namespace ModelHarness.Run;

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// The real inspector: runs the <c>dotnet-inspect</c> global tool as a child process (argument list, no shell).
/// Excluded from coverage: it is a thin process wrapper, exercised by the live with-skill runs, not by unit tests.
/// </summary>
[ExcludeFromCodeCoverage]
public sealed class DotnetInspectPackageInspector(string executable = "dotnet-inspect", TimeSpan? timeout = null) : IPackageInspector
{
    private readonly TimeSpan limit = timeout ?? TimeSpan.FromMinutes(2);

    public async Task<InspectorOutput> InspectAsync(IReadOnlyList<string> arguments, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        var start = new ProcessStartInfo(executable)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add("package");

        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(this.limit);

        try
        {
            using var process = Process.Start(start) ?? throw new InvalidOperationException("no process");
            var stdout = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var stderr = process.StandardError.ReadToEndAsync(timeoutCts.Token);

            try
            {
                await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                process.Kill(entireProcessTree: true);
                return new InspectorOutput("error: dotnet-inspect timed out", false);
            }

            var text = (await stdout.ConfigureAwait(false)) + (await stderr.ConfigureAwait(false));
            return new InspectorOutput(text.TrimEnd(), process.ExitCode == 0);
        }
        catch (Win32Exception)
        {
            return new InspectorOutput($"error: {executable} is not installed", false);
        }
    }
}
