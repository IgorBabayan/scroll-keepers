using System.Diagnostics;
using System.Globalization;

namespace ScrollKeeper.Services.Updates;

/// <summary>Runs a /bin/sh script that outlives this process (Linux and macOS updates).</summary>
internal static class UpdateScript
{
    /// <summary>Starts <paramref name="script"/> with this process' id as $1, followed by <paramref name="args"/>.</summary>
    public static void RunAfterExit(string script, params string[] args) =>
        Process.Start(CreateStartInfo(script, Environment.ProcessId, args))?.Dispose();

    /// <summary>
    /// Arguments are passed as separate argv entries (never spliced into the script), so paths with spaces, quotes
    /// or <c>$</c> are safe.
    /// </summary>
    internal static ProcessStartInfo CreateStartInfo(string script, int processId, params string[] args)
    {
        var info = new ProcessStartInfo("/bin/sh") { UseShellExecute = false };
        info.ArgumentList.Add("-c");
        info.ArgumentList.Add(script);
        info.ArgumentList.Add("scrollkeeper-updater"); // $0
        info.ArgumentList.Add(processId.ToString(CultureInfo.InvariantCulture));
        foreach (var arg in args)
            info.ArgumentList.Add(arg);

        return info;
    }
}
