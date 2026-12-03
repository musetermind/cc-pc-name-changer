using Microsoft.Win32;
using System.Diagnostics;
using System.Text;

namespace CCPCNameChanger;

/// <summary>The result of the post-rename sweep.</summary>
public sealed class SweepReport
{
    public int ShortcutsRewritten { get; init; }
    public int RegistryValuesRewritten { get; init; }
    public List<string> ShortcutsStillOld { get; init; } = new();
    public List<string> RegistryValuesStillOld { get; init; } = new();
    public List<string> PythonVenvs { get; init; } = new();
    public List<string> Errors { get; init; } = new();
}

/// <summary>
/// After the rename, rewrites the places that stored the absolute old
/// profile path, and reports what still references it. The junction left
/// at the old path is the safety net for whatever this sweep misses.
///
/// Two layers:
/// - Shortcuts (.lnk): target, working directory, arguments and icon
///   location rewritten through WScript.Shell.
/// - The user's registry hive (NTUSER.DAT, loaded into a temp key):
///   REG_SZ / REG_EXPAND_SZ / REG_MULTI_SZ values containing the old
///   path rewritten.
///
/// Python virtual environments are never rewritten — a venv is not
/// relocatable, so they are reported and the user recreates them. Config
/// files are never rewritten either (binary/encoding risk) — they are
/// covered by the junction.
/// </summary>
public static class PathSweep
{
    private const string TempHiveName = "CCPCNameChangerTemp";

    /// <summary>Case-insensitive string replace (string.Replace is case-sensitive).</summary>
    private static string ReplaceIgnoreCase(string input, string oldValue, string newValue)
    {
        var sb = new StringBuilder();
        var i = 0;
        while (i < input.Length)
        {
            var idx = input.IndexOf(oldValue, i, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) { sb.Append(input, i, input.Length - i); break; }
            sb.Append(input, i, idx - i);
            sb.Append(newValue);
            i = idx + oldValue.Length;
        }
        return sb.ToString();
    }

    private static bool ContainsIgnoreCase(string input, string value) =>
        input.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;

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

    /// <summary>
    /// Rewrites the user's registry hive. Loads NTUSER.DAT into a temp key,
    /// rewrites string values containing the old path, then unloads it.
    /// The hive is unloaded in a finally block — a loaded hive left behind
    /// blocks the next login.
    /// </summary>
    private static (int Rewritten, List<string> StillOld, List<string> Errors) RewriteHive(
        string newProfilePath, string oldPath, string newPath, Action<string> log)
    {
        var stillOld = new List<string>();
        var errors = new List<string>();
        var hiveFile = Path.Combine(newProfilePath, "NTUSER.DAT");
        if (!File.Exists(hiveFile))
        {
            errors.Add("NTUSER.DAT not found at " + hiveFile);
            return (0, stillOld, errors);
        }
        var (code, output) = RunProcess("reg.exe", new[] { "load", @"HKU\" + TempHiveName, hiveFile }, log);
        if (code != 0)
        {
            errors.Add("Could not load the registry hive (reg load failed): " + output);
            return (0, stillOld, errors);
        }
        var rewritten = 0;
        try
        {
            using var root = Registry.Users.OpenSubKey(TempHiveName, writable: true);
            if (root is null)
            {
                errors.Add("Could not open the loaded hive.");
                return (0, stillOld, errors);
            }
            WalkKey(root, TempHiveName, oldPath, newPath, ref rewritten, stillOld, errors);
        }
        finally
        {
            var (code2, output2) = RunProcess("reg.exe", new[] { "unload", @"HKU\" + TempHiveName }, log);
            if (code2 != 0)
                errors.Add("WARNING: could not unload the registry hive (reg unload failed): " + output2);
        }
        return (rewritten, stillOld, errors);
    }

    private static void WalkKey(RegistryKey key, string keyPath, string oldPath, string newPath,
        ref int rewritten, List<string> stillOld, List<string> errors)
    {
        string[] valueNames;
        try { valueNames = key.GetValueNames(); }
        catch { return; }
        foreach (var name in valueNames)
        {
            try
            {
                var kind = key.GetValueKind(name);
                if (kind == RegistryValueKind.String || kind == RegistryValueKind.ExpandString)
                {
                    var value = key.GetValue(name) as string;
                    if (value is not null && ContainsIgnoreCase(value, oldPath))
                    {
                        key.SetValue(name, ReplaceIgnoreCase(value, oldPath, newPath), kind);
                        rewritten++;
                    }
                }
                else if (kind == RegistryValueKind.MultiString)
                {
                    var values = key.GetValue(name) as string[];
                    if (values is null) continue;
                    var changed = false;
                    var replaced = new string[values.Length];
                    for (var i = 0; i < values.Length; i++)
                    {
                        if (ContainsIgnoreCase(values[i], oldPath))
                        {
                            replaced[i] = ReplaceIgnoreCase(values[i], oldPath, newPath);
                            changed = true;
                        }
                        else replaced[i] = values[i];
                    }
                    if (changed)
                    {
                        key.SetValue(name, replaced, kind);
                        rewritten++;
                    }
                }
                // Other kinds (binary, dword, qword, ...) are left alone.
            }
            catch (Exception ex)
            {
                var display = string.IsNullOrEmpty(name) ? "(default)" : name;
                stillOld.Add(keyPath + " \\ " + display);
                errors.Add("Could not rewrite " + keyPath + " \\ " + display + ": " + ex.Message);
            }
        }
        string[] subKeyNames;
        try { subKeyNames = key.GetSubKeyNames(); }
        catch { return; }
        foreach (var subName in subKeyNames)
        {
            try
            {
                using var sub = key.OpenSubKey(subName, writable: true);
                if (sub is null) continue;
                WalkKey(sub, keyPath + "\\" + subName, oldPath, newPath, ref rewritten, stillOld, errors);
            }
            catch { /* skip keys that cannot be opened */ }
        }
    }

    // PowerShell: rewrites shortcut (.lnk) targets through WScript.Shell.
    // Reads the old/new path and the profile path as parameters, scans the
    // profile's Desktop and Start Menu plus the public Desktop and the
    // all-users Start Menu, and prints one line per result.
    private const string ShortcutScript = @"
param([string]$OldPath, [string]$NewPath, [string]$ProfilePath)
function Replace-CI([string]$s, [string]$old, [string]$new) {
    $sb = New-Object System.Text.StringBuilder
    $i = 0
    while ($i -lt $s.Length) {
        $idx = $s.IndexOf($old, $i, [System.StringComparison]::OrdinalIgnoreCase)
        if ($idx -lt 0) { [void]$sb.Append($s.Substring($i)); break }
        [void]$sb.Append($s.Substring($i, $idx - $i))
        [void]$sb.Append($new)
        $i = $idx + $old.Length
    }
    return $sb.ToString()
}
function Has-Old([string]$s) {
    return $s -and ($s.IndexOf($OldPath, [System.StringComparison]::OrdinalIgnoreCase) -ge 0)
}
$shell = New-Object -ComObject WScript.Shell
$roots = @(
    (Join-Path $ProfilePath 'Desktop'),
    (Join-Path $ProfilePath 'AppData\Roaming\Microsoft\Windows\Start Menu'),
    (Join-Path $ProfilePath 'AppData\Roaming\Microsoft\Internet Explorer\Quick Launch'),
    'C:\Users\Public\Desktop',
    'C:\ProgramData\Microsoft\Windows\Start Menu'
)
foreach ($root in $roots) {
    if (-not (Test-Path $root)) { continue }
    Get-ChildItem -Path $root -Filter *.lnk -Recurse -ErrorAction SilentlyContinue -Force | ForEach-Object {
        $path = $_.FullName
        try {
            $lnk = $shell.CreateShortcut($path)
            $changed = $false
            if (Has-Old $lnk.TargetPath) { $lnk.TargetPath = Replace-CI $lnk.TargetPath $OldPath $NewPath; $changed = $true }
            if (Has-Old $lnk.WorkingDirectory) { $lnk.WorkingDirectory = Replace-CI $lnk.WorkingDirectory $OldPath $NewPath; $changed = $true }
            if (Has-Old $lnk.Arguments) { $lnk.Arguments = Replace-CI $lnk.Arguments $OldPath $NewPath; $changed = $true }
            if (Has-Old $lnk.IconLocation) { $lnk.IconLocation = Replace-CI $lnk.IconLocation $OldPath $NewPath; $changed = $true }
            if ($changed) { $lnk.Save(); Write-Output ('REWRITTEN: ' + $path) }
            $lnk2 = $shell.CreateShortcut($path)
            if ((Has-Old $lnk2.TargetPath) -or (Has-Old $lnk2.WorkingDirectory) -or (Has-Old $lnk2.Arguments) -or (Has-Old $lnk2.IconLocation)) {
                Write-Output ('STILL_OLD: ' + $path)
            }
        } catch {
            Write-Output ('ERROR: ' + $path + ' ' + $_.Exception.Message)
        }
    }
}
";

    private static (int Rewritten, List<string> StillOld, List<string> Errors) RewriteShortcuts(
        string oldPath, string newPath, string newProfilePath, Action<string> log)
    {
        var stillOld = new List<string>();
        var errors = new List<string>();
        var rewritten = 0;
        var scriptPath = Path.Combine(Path.GetTempPath(), "CCPCNameChanger-sweep-" + Guid.NewGuid().ToString("N") + ".ps1");
        try
        {
            File.WriteAllText(scriptPath, ShortcutScript);
            var (code, output) = RunProcess("powershell.exe",
                new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", scriptPath,
                        "-OldPath", oldPath, "-NewPath", newPath, "-ProfilePath", newProfilePath }, log);
            if (code != 0)
            {
                errors.Add("The shortcut sweep did not report success (exit " + code + "): " + output);
                return (rewritten, stillOld, errors);
            }
            foreach (var line in output.Split('\n'))
            {
                var trimmed = line.Trim();
                if (trimmed.StartsWith("REWRITTEN: ", StringComparison.Ordinal)) rewritten++;
                else if (trimmed.StartsWith("STILL_OLD: ", StringComparison.Ordinal))
                    stillOld.Add(trimmed["STILL_OLD: ".Length..]);
                else if (trimmed.StartsWith("ERROR: ", StringComparison.Ordinal))
                    errors.Add(trimmed["ERROR: ".Length..]);
            }
        }
        catch (Exception ex)
        {
            errors.Add("The shortcut sweep failed: " + ex.Message);
        }
        finally
        {
            try { if (File.Exists(scriptPath)) File.Delete(scriptPath); } catch { }
        }
        return (rewritten, stillOld, errors);
    }

    /// <summary>
    /// Finds Python virtual environments under the profile (a folder with a
    /// pyvenv.cfg). AppData is skipped — venvs do not live there. A venv is
    /// not descended into once found.
    /// </summary>
    private static List<string> FindPythonVenvs(string profilePath)
    {
        var venvs = new List<string>();
        FindVenvsRecursive(profilePath, venvs, 0);
        return venvs;
    }

    private static void FindVenvsRecursive(string dir, List<string> venvs, int depth)
    {
        if (depth > 6) return;
        try
        {
            if (File.Exists(Path.Combine(dir, "pyvenv.cfg")))
            {
                venvs.Add(dir);
                return;
            }
            foreach (var sub in Directory.GetDirectories(dir))
            {
                var name = Path.GetFileName(sub);
                if (string.Equals(name, "AppData", StringComparison.OrdinalIgnoreCase)) continue;
                FindVenvsRecursive(sub, venvs, depth + 1);
            }
        }
        catch { /* skip directories that cannot be read */ }
    }

    /// <summary>
    /// Runs the sweep after a successful rename. Best effort — a sweep
    /// failure never fails the rename itself, because the junction at the
    /// old path covers whatever the sweep misses. Returns the report.
    /// </summary>
    public static SweepReport Sweep(string oldPath, string newPath, string newProfilePath, Action<string> log)
    {
        log("Sweeping old-path references...");
        var (regRewritten, regStillOld, regErrors) = RewriteHive(newProfilePath, oldPath, newPath, log);
        var (lnkRewritten, lnkStillOld, lnkErrors) = RewriteShortcuts(oldPath, newPath, newProfilePath, log);
        var venvs = FindPythonVenvs(newProfilePath);

        var errors = new List<string>();
        errors.AddRange(regErrors);
        errors.AddRange(lnkErrors);

        log($"Sweep done: {lnkRewritten} shortcut(s) and {regRewritten} registry value(s) rewritten.");
        if (lnkStillOld.Count > 0 || regStillOld.Count > 0)
        {
            log("Still referencing the old path (the link at the old path covers these):");
            foreach (var s in lnkStillOld) log("  shortcut: " + s);
            foreach (var s in regStillOld) log("  registry: " + s);
        }
        if (venvs.Count > 0)
        {
            log("Python virtual environment(s) found — a venv is not relocatable, so it was NOT rewritten. Recreate it under the new name:");
            foreach (var v in venvs) log("  venv: " + v);
        }
        foreach (var e in errors) log("Sweep note: " + e);

        return new SweepReport
        {
            ShortcutsRewritten = lnkRewritten,
            RegistryValuesRewritten = regRewritten,
            ShortcutsStillOld = lnkStillOld,
            RegistryValuesStillOld = regStillOld,
            PythonVenvs = venvs,
            Errors = errors,
        };
    }
}
