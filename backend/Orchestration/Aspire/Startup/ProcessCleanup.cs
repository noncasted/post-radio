using System.Diagnostics;
using Infrastructure;

namespace Aspire;

// Kills the leftovers of a previous run of this repository only: other games use the same process names
// (Aspire.AppHost, Silo, ...) and their dev clusters may run side by side on other ports.
public static class ProcessCleanup
{
    public static void Run()
    {
        var root = TelemetryPaths.FindProjectRoot();

        if (root == null)
            throw new InvalidOperationException(
                $"ProcessCleanup: repository root not found above '{AppContext.BaseDirectory}'");

        var rootPrefix = Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar;
        var currentPid = Environment.ProcessId;
        var currentName = Process.GetCurrentProcess().ProcessName;

        var targets = Process.GetProcessesByName(currentName)
                             .Where(p => p.Id != currentPid)
                             .ToList();

        targets.AddRange(Process.GetProcessesByName("Silo"));
        targets.AddRange(Process.GetProcessesByName("MetaGateway"));
        targets.AddRange(Process.GetProcessesByName("ConsoleGateway"));
        targets.AddRange(Process.GetProcessesByName("Coordinator"));
        targets.AddRange(Process.GetProcessesByName("Frontend"));
        targets.AddRange(Process.GetProcessesByName("Monolith"));

        var own = targets.Where(p => IsUnderRoot(p, rootPrefix)).ToList();

        Parallel.ForEach(own, process => {
            try
            {
                Console.WriteLine($"[ProcessCleanup] Killing old process: {process.ProcessName} (pid={process.Id})");
                process.Kill(entireProcessTree: true);
                process.WaitForExit(3000);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[ProcessCleanup] Failed to kill pid={process.Id}: {ex.Message}");
            }
        });
    }

    // A process belongs to this repository when its executable lies under the root. A process whose path
    // cannot be read (another user, already exited) is not ours to kill.
    private static bool IsUnderRoot(Process process, string rootPrefix)
    {
        try
        {
            var path = process.MainModule?.FileName;
            return path != null && path.StartsWith(rootPrefix, StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }
}
