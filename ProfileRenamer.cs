using System.Diagnostics;
using System.Security.Principal;
using Microsoft.Win32;

namespace CCPCNameChanger;

public sealed class LocalProfile
{
    public required string AccountName { get; init; }
    public required string Sid { get; init; }
    public required string ProfilePath { get; init; }
    public bool IsCurrentUser { get; init; }

    public override string ToString() => $"{AccountName}  —  {ProfilePath}";
}

public sealed class RenameResult
{
    public bool Success { get; init; }
    public required string Message { get; init; }
    public string? Sid { get; init; }
    public string? OldName { get; init; }
    public string? NewName { get; init; }
    public string? OldPath { get; init; }
    public string? NewPath { get; init; }
    public string? BackupPath { get; init; }
}

public static class ProfileRenamer
{
    private const string ProfileListKey =
        @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList";

    private static readonly char[] InvalidNameChars = { '\\', '/', ':', '*', '?', '"', '<', '>', '|' };

    // Well-known RIDs that must never be offered for rename.
    private static readonly HashSet<int> ExcludedRids = new() { 500, 501, 503, 504 };

    public static string CurrentUserSamName
    {
        get
        {
            var name = WindowsIdentity.GetCurrent().Name;
            var i = name.IndexOf('\\');
            return i >= 0 ? name[(i + 1)..] : name;
        }
    }

    public static bool IsAdministrator()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    /// <summary>Local user profiles (paths under a Users folder), except built-in accounts.</summary>
    public static List<LocalProfile> GetLocalProfiles()
    {
        var result = new List<LocalProfile>();
        var currentSid = WindowsIdentity.GetCurrent().User?.Value;

        using var profileList = Registry.LocalMachine.OpenSubKey(ProfileListKey);
        if (profileList is null) return result;

        foreach (var sid in profileList.GetSubKeyNames())
        {
            var dash = sid.LastIndexOf('-');
            if (dash >= 0 && int.TryParse(sid[(dash + 1)..], out var rid) && ExcludedRids.Contains(rid))
                continue;

            using var sub = profileList.OpenSubKey(sid);
            if (sub is null) continue;
            var rawPath = sub.GetValue("ProfileImagePath") as string;
            if (string.IsNullOrWhiteSpace(rawPath)) continue;
            var path = Environment.ExpandEnvironmentVariables(rawPath);
            if (!path.Contains(@"\Users\", StringComparison.OrdinalIgnoreCase)) continue;

            string accountName;
            try
            {
                var nt = (NTAccount)new SecurityIdentifier(sid).Translate(typeof(NTAccount));
                var full = nt.Value;
                var sep = full.IndexOf('\\');
                accountName = sep >= 0 ? full[(sep + 1)..] : full;
            }
            catch { continue; } // SID that no longer maps to an account

            result.Add(new LocalProfile
            {
                AccountName = accountName,
                Sid = sid,
                ProfilePath = path,
                IsCurrentUser = string.Equals(sid, currentSid, StringComparison.OrdinalIgnoreCase),
            });
        }

        result.Sort((a, b) => string.Compare(a.AccountName, b.AccountName, StringComparison.OrdinalIgnoreCase));
        return result;
    }

    /// <summary>True when the profile hive is loaded — the user is logged in (or a process holds it).</summary>
    public static bool IsProfileLoaded(string sid)
    {
        return Registry.Users.GetSubKeyNames().Contains(sid, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Validates the new name. Returns an error message, or null when valid.</summary>
    public static string? ValidateNewName(string newName, LocalProfile target, List<LocalProfile> allProfiles)
    {
        if (string.IsNullOrWhiteSpace(newName)) return "Enter a new name.";
        newName = newName.Trim();
        if (newName.Length > 20) return "Windows user names are at most 20 characters.";
        if (newName.Any(char.IsWhiteSpace)) return "The new name must not contain spaces.";
        if (newName.IndexOfAny(InvalidNameChars) >= 0)
            return "The new name contains a character Windows does not allow in user names.";
        if (string.Equals(newName, target.AccountName, StringComparison.OrdinalIgnoreCase))
            return "The new name is the same as the current name.";
        if (allProfiles.Any(p => !string.Equals(p.Sid, target.Sid, StringComparison.OrdinalIgnoreCase) &&
                                  string.Equals(p.AccountName, newName, StringComparison.OrdinalIgnoreCase)))
            return $"An account named '{newName}' already exists.";
        var parent = Path.GetDirectoryName(target.ProfilePath);
        if (parent is null) return "Could not work out the profile folder.";
        var newPath = Path.Combine(parent, newName);
        if (Directory.Exists(newPath)) return $"The folder '{newPath}' already exists.";
        if (allProfiles.Any(p => !string.Equals(p.Sid, target.Sid, StringComparison.OrdinalIgnoreCase) &&
                                  string.Equals(p.ProfilePath, newPath, StringComparison.OrdinalIgnoreCase)))
            return $"Another profile already uses the folder '{newPath}'.";
        return null;
    }

    private static string PsQuote(string s) => "'" + s.Replace("'", "''") + "'";

    private static (int ExitCode, string Output) RunProcess(string file, IEnumerable<string> args, Action<string> log)
    {
        var psi = new ProcessStartInfo
        {
            FileName = file,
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

    private static (int ExitCode, string Output) RunPowerShell(string command, Action<string> log) =>
        RunProcess("powershell.exe", new[] { "-NoProfile", "-NonInteractive", "-Command", command }, log);

    /// <summary>Renames the account (SAM name) and keeps the display name in step.</summary>
    private static bool RenameAccount(string oldName, string newName, Action<string> log)
    {
        var (code, _) = RunPowerShell(
            $"Rename-LocalUser -Name {PsQuote(oldName)} -NewName {PsQuote(newName)}", log);
        if (code != 0) return false;
        var (code2, _) = RunPowerShell(
            $"Set-LocalUser -Name {PsQuote(newName)} -FullName {PsQuote(newName)}", log);
        if (code2 != 0)
            log("Note: the display name could not be updated — the account itself was renamed.");
        return true;
    }

    /// <summary>
    /// Creates a directory junction at <paramref name="linkPath"/> pointing at
    /// <paramref name="targetPath"/> (mklink /J). The link makes the old path
    /// keep resolving after the folder moved, so apps that stored the absolute
    /// old path keep working. Returns true on success. Not fatal when it fails
    /// — the rename itself is already done.
    /// </summary>
    private static bool CreateJunction(string linkPath, string targetPath, Action<string> log)
    {
        var (code, output) = RunProcess("cmd.exe",
            new[] { "/c", "mklink", "/J", linkPath, targetPath }, log);
        if (code != 0)
        {
            log($"WARNING: could not create the link at '{linkPath}' — old saved paths will not resolve. {output}");
            return false;
        }
        log($"Link created: '{linkPath}' -> '{targetPath}'. Old saved paths keep working.");
        return true;
    }

    /// <summary>True when the path is a reparse point (a junction or symlink).</summary>
    private static bool IsReparsePoint(string path)
    {
        try
        {
            if (!Directory.Exists(path) && !File.Exists(path)) return false;
            var attr = File.GetAttributes(path);
            return (attr & FileAttributes.ReparsePoint) != 0;
        }
        catch { return false; }
    }

    /// <summary>
    /// Deletes a junction at <paramref name="linkPath"/> (the link itself,
    /// never the folder it points at). Best effort — used before moving a
    /// folder back during a rollback.
    /// </summary>
    private static void DeleteJunction(string linkPath, Action<string> log)
    {
        if (!IsReparsePoint(linkPath)) return;
        var (code, _) = RunProcess("cmd.exe", new[] { "/c", "rmdir", linkPath }, log);
        if (code != 0)
            log($"WARNING: could not remove the link at '{linkPath}'.");
        else
            log($"Link removed: '{linkPath}'.");
    }

    public static string BackupProfileListKey(string sid, Action<string> log)
    {
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var fileName = $"ProfileList-{sid}-backup-{stamp}.reg";
        var backupPath = Path.Combine(AppContext.BaseDirectory, fileName);
        var key = $"HKLM\\{ProfileListKey}\\{sid}";
        var (code, _) = RunProcess("reg.exe", new[] { "export", key, backupPath, "/y" }, log);
        if (code != 0 || !File.Exists(backupPath))
            throw new InvalidOperationException("Could not back up the registry key. Nothing was changed.");
        log($"Registry backup saved: {backupPath}");
        return backupPath;
    }

    public static void RestoreRegistryBackup(string backupPath, Action<string> log)
    {
        var (code, _) = RunProcess("reg.exe", new[] { "import", backupPath }, log);
        if (code != 0)
            log("WARNING: the registry restore did not report success — check the .reg backup file.");
    }

    /// <summary>
    /// Undoes a user rename that already succeeded (registry, folder, account).
    /// Used when a later step (the computer rename) fails.
    /// </summary>
    public static void RevertUserRename(string sid, string currentName, string originalName,
        string currentPath, string originalPath, string? backupPath, Action<string> log)
    {
        log("Reverting the user rename...");
        if (backupPath is not null)
        {
            try { RestoreRegistryBackup(backupPath, log); } catch { /* best effort */ }
        }
        // Remove the link at the old path first, or the folder cannot move back.
        DeleteJunction(originalPath, log);
        if (Directory.Exists(currentPath) && !Directory.Exists(originalPath))
        {
            try { Directory.Move(currentPath, originalPath); log("Folder moved back."); }
            catch (Exception ex) { log("Could not move the folder back: " + ex.Message); }
        }
        if (!string.Equals(currentName, originalName, StringComparison.OrdinalIgnoreCase))
        {
            RenameAccount(currentName, originalName, log);
            log("Account renamed back.");
        }
    }

    /// <summary>Runs the full rename: account, folder, registry, then verify. Rolls back on failure.</summary>
    public static RenameResult Rename(LocalProfile target, string newName, Action<string> log, bool createJunction = true)
    {
        // Re-read the live state — the account list may have changed since the UI loaded.
        var all = GetLocalProfiles();
        var fresh = all.FirstOrDefault(p => string.Equals(p.Sid, target.Sid, StringComparison.OrdinalIgnoreCase));
        if (fresh is null)
            return Fail("The account is no longer listed. Nothing was changed.", log);
        var validationError = ValidateNewName(newName, fresh, all);
        if (validationError is not null)
            return Fail("Validation failed: " + validationError, log);
        if (fresh.IsCurrentUser)
            return Fail("The tool is running as this account. Run it from a different admin account.", log);
        if (IsProfileLoaded(fresh.Sid))
            return Fail("The profile is still loaded — the account is logged in somewhere. Log it out fully first.", log);

        var oldName = fresh.AccountName;
        var oldPath = fresh.ProfilePath;
        var parent = Path.GetDirectoryName(oldPath)!;
        var newPath = Path.Combine(parent, newName);

        var accountRenamed = false;
        var folderMoved = false;
        string? backupPath = null;

        try
        {
            log($"Renaming '{oldName}' to '{newName}'...");
            log($"  Account: {oldName}");
            log($"  Folder:  {oldPath} -> {newPath}");

            // 0. Registry backup (before anything changes).
            backupPath = BackupProfileListKey(fresh.Sid, log);

            // 1. Rename the account.
            if (!RenameAccount(oldName, newName, log))
                return Fail("The account rename failed. Nothing else was changed.", log);
            accountRenamed = true;
            log("Account renamed.");

            // 2. Rename the profile folder.
            try
            {
                Directory.Move(oldPath, newPath);
            }
            catch (Exception ex)
            {
                return Fail($"Could not rename the folder: {ex.Message}", log,
                    () => RenameAccount(newName, oldName, log));
            }
            folderMoved = true;
            log("Folder renamed.");

            // 3. Point the registry at the new folder.
            try
            {
                using var sub = Registry.LocalMachine.OpenSubKey($"{ProfileListKey}\\{fresh.Sid}", writable: true)
                    ?? throw new InvalidOperationException("The ProfileList entry for this account was not found.");
                sub.SetValue("ProfileImagePath", newPath, RegistryValueKind.ExpandString);
            }
            catch (Exception ex)
            {
                return Fail($"Could not update ProfileImagePath: {ex.Message}", log, () =>
                {
                    try { Directory.Move(newPath, oldPath); } catch { /* best effort */ }
                    RenameAccount(newName, oldName, log);
                });
            }
            log("Registry updated.");

            // 4. Verify everything lines up.
            var verify = Verify(fresh.Sid, newName, oldPath, newPath, log);
            if (!verify.Success)
                return Fail(verify.Message, log, () =>
                {
                    RestoreRegistryBackup(backupPath!, log);
                    if (Directory.Exists(newPath) && !Directory.Exists(oldPath))
                    {
                        try { Directory.Move(newPath, oldPath); } catch { /* best effort */ }
                    }
                    RenameAccount(newName, oldName, log);
                });

            // 5. Leave a link at the old path (the safety net for hardcoded
            // paths). Created after verify, so the "old folder is still
            // there" check is not confused by the link. Not fatal when it
            // fails — the rename itself is already done.
            if (createJunction)
                CreateJunction(oldPath, newPath, log);

            log($"Done. Log out and log in as '{newName}' to check the desktop and files.");
            return new RenameResult
            {
                Success = true,
                Message = $"Renamed '{oldName}' to '{newName}'.",
                Sid = fresh.Sid,
                OldName = oldName,
                NewName = newName,
                OldPath = oldPath,
                NewPath = newPath,
                BackupPath = backupPath,
            };
        }
        catch (Exception ex)
        {
            return Fail($"Unexpected error: {ex.Message}", log, () =>
            {
                if (backupPath is not null)
                {
                    try { RestoreRegistryBackup(backupPath, log); } catch { /* best effort */ }
                }
                DeleteJunction(oldPath, log);
                if (folderMoved && Directory.Exists(newPath) && !Directory.Exists(oldPath))
                {
                    try { Directory.Move(newPath, oldPath); } catch { /* best effort */ }
                }
                if (accountRenamed) RenameAccount(newName, oldName, log);
            });
        }
    }

    private static RenameResult Fail(string message, Action<string> log, Action? rollback = null)
    {
        log("FAILED: " + message);
        if (rollback is not null)
        {
            log("Rolling back...");
            try { rollback(); log("Rollback finished."); }
            catch (Exception ex) { log("Rollback hit a problem: " + ex.Message); }
        }
        return new RenameResult { Success = false, Message = message };
    }

    private static string? ReadProfileImagePathRaw(string sid)
    {
        using var sub = Registry.LocalMachine.OpenSubKey($"{ProfileListKey}\\{sid}");
        return sub?.GetValue("ProfileImagePath") as string;
    }

    private static RenameResult Verify(string sid, string newName, string oldPath, string newPath, Action<string> log)
    {
        try
        {
            var nt = (NTAccount)new SecurityIdentifier(sid).Translate(typeof(NTAccount));
            var full = nt.Value;
            var sep = full.IndexOf('\\');
            var current = sep >= 0 ? full[(sep + 1)..] : full;
            if (!string.Equals(current, newName, StringComparison.OrdinalIgnoreCase))
                return new RenameResult { Success = false, Message = $"Verification failed: the account still resolves as '{current}'." };
        }
        catch (Exception ex)
        {
            return new RenameResult { Success = false, Message = "Verification failed (account lookup): " + ex.Message };
        }

        if (!Directory.Exists(newPath))
            return new RenameResult { Success = false, Message = "Verification failed: the new profile folder does not exist." };
        if (Directory.Exists(oldPath))
            return new RenameResult { Success = false, Message = "Verification failed: the old profile folder is still there." };

        var imagePath = ReadProfileImagePathRaw(sid);
        if (imagePath is null ||
            !string.Equals(Environment.ExpandEnvironmentVariables(imagePath), newPath, StringComparison.OrdinalIgnoreCase))
            return new RenameResult { Success = false, Message = "Verification failed: ProfileImagePath does not point at the new folder." };

        log("Verified: account, folder and registry all point at the new name.");
        return new RenameResult { Success = true, Message = "Verified." };
    }
}
