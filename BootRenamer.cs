using System.Diagnostics;
using System.Text.Json;

namespace CCPCNameChanger;

/// <summary>
/// Reboot mode: the rename is scheduled as a startup task that runs as
/// SYSTEM, so it can rename the account the user is currently running
/// as. The task runs the same exe headless with /boot-rename, does the
/// rename, then reboots so the new computer name applies.
///
/// The profile is not guaranteed to be unloaded at startup: Windows
/// signs the last user back in automatically after a restart ("use my
/// sign-in info to automatically finish setting up"), so the profile
/// can already be loaded when the task runs. When that happens the
/// worker logs that session off, waits for the profile to unload, and
/// then renames.
/// </summary>
public static class BootRenamer
{
    public const string TaskName = "CC PC Name Changer Boot Rename";

    public static readonly string DataDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "CCPCNameChanger");
    public static string JobPath => Path.Combine(DataDir, "job.json");
    public static string LogPath => Path.Combine(DataDir, "boot-rename.log");
    public static string ExeCopyPath => Path.Combine(DataDir, "CCPCNameChanger.exe");

    public sealed record RebootJob(string Sid, string NewName, string OldComputerName, string ScheduledAt, bool CreateJunction = true);

    public static void SaveJob(RebootJob job)
    {
        Directory.CreateDirectory(DataDir);
        File.WriteAllText(JobPath, JsonSerializer.Serialize(job));
    }

    public static RebootJob? LoadJob()
    {
        if (!File.Exists(JobPath)) return null;
        try { return JsonSerializer.Deserialize<RebootJob>(File.ReadAllText(JobPath)); }
        catch { return null; }
    }

    public static bool JobExists => File.Exists(JobPath);

    private static (int ExitCode, string Output) RunProcess(string fileName, string[] args, Action<string> log)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEnd();
        var stderr = p.StandardError.ReadToEnd();
        p.WaitForExit();
        var output = (stdout + Environment.NewLine + stderr).Trim();
        if (!string.IsNullOrEmpty(output))
            log("  " + output.Replace(Environment.NewLine, Environment.NewLine + "  "));
        return (p.ExitCode, output);
    }

    /// <summary>
    /// Copies the exe to ProgramData (so the boot task does not depend on
    /// the original location), writes the job file and creates the startup
    /// task. Returns true when the task exists afterwards.
    /// </summary>
    public static bool Schedule(RebootJob job, Action<string> log)
    {
        var exe = Environment.ProcessPath ?? Application.ExecutablePath;
        Directory.CreateDirectory(DataDir);
        File.Copy(exe, ExeCopyPath, overwrite: true);
        SaveJob(job);
        var tr = $"\"{ExeCopyPath}\" /boot-rename \"{JobPath}\"";
        var (code, _) = RunProcess("schtasks.exe",
            new[] { "/create", "/tn", TaskName, "/tr", tr, "/sc", "onstart", "/ru", "SYSTEM", "/rl", "highest", "/f" }, log);
        if (code != 0) { log("schtasks /create failed."); return false; }
        return TaskExists();
    }

    public static bool TaskExists()
    {
        var (code, _) = RunProcess("schtasks.exe", new[] { "/query", "/tn", TaskName }, _ => { });
        return code == 0;
    }

    public static void DeleteTask(Action<string> log)
    {
        RunProcess("schtasks.exe", new[] { "/delete", "/tn", TaskName, "/f" }, log);
    }

    private static void TryDelete(string path, Action<string> log)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) { log("Could not delete " + path + ": " + ex.Message); }
    }

    /// <summary>
    /// Session ids (from qwinsta) to log off: the console session, and any
    /// session whose username is the target account. The username is the
    /// tokens between the session name and the id, joined with spaces, so
    /// an account name with a space in it still matches.
    /// </summary>
    private static List<int> GetSessionsToLogOff(LocalProfile target)
    {
        var ids = new List<int>();
        var (code, output) = RunProcess("qwinsta.exe", Array.Empty<string>(), _ => { });
        if (code != 0) return ids;
        foreach (var line in output.Split('\n'))
        {
            var tokens = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length < 2) continue;
            // the session id is the first purely numeric token
            var idIndex = -1;
            var id = 0;
            for (var i = 0; i < tokens.Length; i++)
            {
                if (int.TryParse(tokens[i], out id)) { idIndex = i; break; }
            }
            if (idIndex < 1) continue;
            var user = string.Join(" ", tokens, 1, idIndex - 1);
            var isConsole = string.Equals(tokens[0], "console", StringComparison.OrdinalIgnoreCase);
            if ((isConsole || string.Equals(user, target.AccountName, StringComparison.OrdinalIgnoreCase)) && !ids.Contains(id))
                ids.Add(id);
        }
        return ids;
    }

    /// <summary>
    /// Makes sure the profile is unloaded. If it is still loaded (the
    /// account was signed in again after the restart), logs that user's
    /// sessions off and waits for the hive to unload. Returns false if
    /// the profile is still loaded after 60 seconds.
    /// </summary>
    private static bool EnsureProfileUnloaded(LocalProfile target, Action<string> log)
    {
        if (!ProfileRenamer.IsProfileLoaded(target.Sid)) return true;
        log("The profile is still loaded — the account was signed in again after the restart (Windows signs the last user back in automatically). Logging that session off so the rename can run...");
        var ids = GetSessionsToLogOff(target);
        if (ids.Count == 0)
        {
            log("ERROR: could not find a session for " + target.AccountName + " to log off.");
            return false;
        }
        foreach (var id in ids)
        {
            log($"Logging off session {id}...");
            RunProcess("logoff.exe", new[] { id.ToString() }, _ => { });
        }
        for (var i = 0; i < 30; i++)
        {
            Thread.Sleep(2000);
            if (!ProfileRenamer.IsProfileLoaded(target.Sid))
            {
                log("The profile is now unloaded.");
                return true;
            }
        }
        log("ERROR: the profile is still loaded after 60 seconds.");
        return false;
    }

    /// <summary>
    /// The worker IS the exe copy, so it cannot delete itself while
    /// running. Hand the cleanup (and the reboot, on success) to a
    /// detached cmd that runs after this process exits.
    /// </summary>
    private static void FinishAndExit(bool reboot, Action<string> log)
    {
        try
        {
            var cmd = $"ping -n 6 127.0.0.1 >nul & del /f /q {ExeCopyPath}" + (reboot ? " & shutdown /r /t 0" : "");
            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("/c");
            psi.ArgumentList.Add(cmd);
            Process.Start(psi);
        }
        catch (Exception ex) { log("Could not hand off cleanup: " + ex.Message); }
    }

    /// <summary>Headless boot worker: runs as SYSTEM at startup. No UI.</summary>
    public static void Run(string jobPath)
    {
        var log = new Action<string>(line =>
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                File.AppendAllText(LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {line}{Environment.NewLine}");
            }
            catch { }
        });
        try
        {
            log("---- boot rename started ----");
            RebootJob? job;
            try { job = JsonSerializer.Deserialize<RebootJob>(File.ReadAllText(jobPath)); }
            catch (Exception ex) { log("ERROR: could not read the job file: " + ex.Message); CleanupAfterFailure(log); return; }
            if (job is null) { log("ERROR: the job file is empty."); CleanupAfterFailure(log); return; }

            var target = ProfileRenamer.GetLocalProfiles()
                .FirstOrDefault(p => string.Equals(p.Sid, job.Sid, StringComparison.OrdinalIgnoreCase));
            if (target is null) { log($"ERROR: no profile found for SID {job.Sid}."); CleanupAfterFailure(log); return; }
            if (!EnsureProfileUnloaded(target, log))
            {
                log("FAILED: could not unload the profile. The job file and log are kept for diagnosis.");
                CleanupAfterFailure(log);
                return;
            }

            var ok = PcRenamer.RenameEverywhere(target, job.NewName, job.OldComputerName, log, job.CreateJunction);
            if (!ok)
            {
                log("FAILED: the rename did not complete. The job file and log are kept for diagnosis.");
                CleanupAfterFailure(log);
                return;
            }

            DeleteTask(log);
            TryDelete(JobPath, log);
            log("SUCCESS. Rebooting to apply the new computer name.");
            FinishAndExit(reboot: true, log);
        }
        catch (Exception ex)
        {
            try { File.AppendAllText(LogPath, $"[{DateTime.Now}] ERROR: {ex}{Environment.NewLine}"); } catch { }
            try { DeleteTask(_ => { }); } catch { }
            try { FinishAndExit(reboot: false, _ => { }); } catch { }
        }
    }

    private static void CleanupAfterFailure(Action<string> log)
    {
        DeleteTask(log);
        // keep the job file and the log for diagnosis
        FinishAndExit(reboot: false, log);
    }
}
