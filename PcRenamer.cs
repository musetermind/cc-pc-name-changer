namespace CCPCNameChanger;

public static class PcRenamer
{
    /// <summary>
    /// Renames the user account (account, profile folder, registry) and the
    /// computer name. Returns true on success. If the computer rename fails
    /// after the user rename succeeded, the user rename is rolled back.
    /// Shared by the immediate rename and the boot-time worker.
    /// The sweep runs last, only after both renames succeeded — it rewrites
    /// the old path out of shortcuts and registry values, and reports what
    /// still references it. A sweep failure never fails the rename itself:
    /// the junction at the old path covers whatever the sweep misses.
    /// </summary>
    public static bool RenameEverywhere(LocalProfile target, string newName, string oldComputer, Action<string> log, bool createJunction = true)
    {
        var userResult = ProfileRenamer.Rename(target, newName, log, createJunction);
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

        try
        {
            PathSweep.Sweep(userResult.OldPath!, userResult.NewPath!, userResult.NewPath!, log);
        }
        catch (Exception ex)
        {
            log("Sweep note: the sweep did not finish: " + ex.Message + " The link at the old path covers the rest.");
        }

        log($"Done. The PC name is now '{newName}' — user account, profile folder, registry and computer name.");
        return true;
    }
}
