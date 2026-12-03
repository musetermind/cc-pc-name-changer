using System.Diagnostics;
using Microsoft.Win32;

namespace CCPCNameChanger;

public static class ComputerRenamer
{
    private const string ComputerNameKey =
        @"SYSTEM\CurrentControlSet\Control\ComputerName\ComputerName";

    public static string CurrentComputerName => Environment.MachineName;

    /// <summary>
    /// Validates a name against the computer-name (NetBIOS/hostname) rules,
    /// which are stricter than the user-name rules. Returns an error, or null when valid.
    /// </summary>
    public static string? ValidateComputerName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Enter a name.";
        name = name.Trim();
        if (name.Length > 15) return "A computer name is at most 15 characters.";
        if (name.Any(c => !(char.IsLetterOrDigit(c) || c == '-')))
            return "A computer name can only use letters, numbers and hyphens.";
        if (name.StartsWith('-') || name.EndsWith('-'))
            return "A computer name cannot start or end with a hyphen.";
        if (name.All(char.IsDigit)) return "A computer name cannot be all numbers.";
        return null;
    }

    /// <summary>
    /// True when this PC is joined to a domain. Renaming a domain PC needs
    /// domain credentials, which this tool does not do.
    /// </summary>
    public static bool IsDomainJoined()
    {
        var (code, output) = RunPowerShell(
            "(Get-CimInstance Win32_ComputerSystem).PartOfDomain", _ => { });
        if (code != 0) return false; // could not tell — let the rename try and report
        return output.Trim().Equals("True", StringComparison.OrdinalIgnoreCase);
    }

    private static string PsQuote(string s) => "'" + s.Replace("'", "''") + "'";

    private static (int ExitCode, string Output) RunPowerShell(string command, Action<string> log)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-NonInteractive");
        psi.ArgumentList.Add("-Command");
        psi.ArgumentList.Add(command);
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEnd();
        var stderr = p.StandardError.ReadToEnd();
        p.WaitForExit();
        var output = (stdout + Environment.NewLine + stderr).Trim();
        if (!string.IsNullOrEmpty(output))
            log("  " + output.Replace(Environment.NewLine, Environment.NewLine + "  "));
        return (p.ExitCode, output);
    }

    /// <summary>Renames the computer. No restart here — the caller restarts once at the end.</summary>
    public static bool RenameComputer(string newName, Action<string> log)
    {
        var (code, _) = RunPowerShell($"Rename-Computer -NewName {PsQuote(newName)} -Force", log);
        return code == 0;
    }

    /// <summary>Renames the computer back (rollback). Best effort.</summary>
    public static void RevertComputerName(string originalName, Action<string> log)
    {
        log("Renaming the computer back...");
        var (code, _) = RunPowerShell($"Rename-Computer -NewName {PsQuote(originalName)} -Force", log);
        if (code != 0)
            log("WARNING: could not rename the computer back — check the computer name in Settings.");
    }

    /// <summary>The name Windows will use after the next restart (Rename-Computer stages it here).</summary>
    public static string? GetPendingComputerName()
    {
        using var sub = Registry.LocalMachine.OpenSubKey(ComputerNameKey);
        return sub?.GetValue("ComputerName") as string;
    }

    public static bool VerifyComputerName(string newName, Action<string> log)
    {
        var pending = GetPendingComputerName();
        if (string.Equals(pending, newName, StringComparison.OrdinalIgnoreCase))
        {
            log("Verified: the computer name will be '" + newName + "' after the restart.");
            return true;
        }
        log($"Verification failed: the pending computer name is '{pending ?? "(none)"}', expected '{newName}'.");
        return false;
    }

    public static void RestartComputer()
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = "shutdown.exe",
            Arguments = "/r /t 5 /c \"PC name changed - restarting to apply the new name.\"",
            UseShellExecute = false,
            CreateNoWindow = true,
        });
    }
}
