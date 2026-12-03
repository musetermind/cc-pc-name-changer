namespace CCPCNameChanger;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        // Headless boot worker: runs as SYSTEM at startup (reboot mode).
        if (args.Length >= 2 && string.Equals(args[0], "/boot-rename", StringComparison.OrdinalIgnoreCase))
        {
            BootRenamer.Run(args[1]);
            return;
        }

        ApplicationConfiguration.Initialize();
        Application.ThreadException += (_, e) =>
            MessageBox.Show("Unexpected error: " + e.Exception.Message,
                "CC PC Name Changer", MessageBoxButtons.OK, MessageBoxIcon.Error);
        Application.Run(new PcNameForm());
    }
}
