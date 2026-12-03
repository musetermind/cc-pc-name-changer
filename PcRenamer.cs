namespace CCPCNameChanger;

public static class PcRenamer
{
    /// <summary>
    /// Renames the user account (account, profile folder, registry) and the
    /// computer name. Returns true on success. If the computer rename fails
    /// after the user rename succeeded, the user rename is rolled back.
    /// Shared by the immediate rename and the boot-time worker.
    /// </summary>
    public static bool RenameEverywhere(LocalProfile target, string newName, string oldComputer, Action<string> log)
    {
        var userResult = ProfileRenamer.Rename(target, newName, log);
        if (!userResult.Success) return false;

        if (string.Equals(oldComputer, newName, StringComparison.OrdinalIgnoreCase))
        {
            log("Computer name is already '" + newName + "' — nothing to change there.");
        }
        else
        {
            log("Renaming the computer...");
            if (!ComputerRenamer.RenameComputer(newName, log))
            {
                log("FAILED: the computer rename failed. Reverting the user rename...");
                ProfileRenamer.RevertUserRename(userResult.Sid!, userResult.NewName!, userResult.OldName!,
                    userResult.NewPath!, userResult.OldPath!, userResult.BackupPath, log);
                return false;
            }
            if (!ComputerRenamer.VerifyComputerName(newName, log))
            {
                log("FAILED: verification failed. Reverting everything...");
                ComputerRenamer.RevertComputerName(oldComputer, log);
                ProfileRenamer.RevertUserRename(userResult.Sid!, userResult.NewName!, userResult.OldName!,
                    userResult.NewPath!, userResult.OldPath!, userResult.BackupPath, log);
                return false;
            }
        }

        log($"Done. The PC name is now '{newName}' — user account, profile folder, registry and computer name.");
        return true;
    }
}
