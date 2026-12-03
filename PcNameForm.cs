namespace CCPCNameChanger;

public sealed class PcNameForm : Form
{
    private readonly FlowLayoutPanel _panel = new();
    private readonly Label _nowLabel = new();
    private readonly Label _accountLabel = new();
    private readonly ComboBox _accountBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Visible = false };
    private readonly RadioButton _rebootModeRadio = new();
    private readonly RadioButton _immediateModeRadio = new();
    private readonly CheckBox _junctionBox = new() { Checked = true };
    private readonly TextBox _nameBox = new();
    private readonly Button _changeButton = new() { Text = "Schedule rename" };
    private readonly Button _rebootButton = new() { Text = "Reboot now", Enabled = false };
    private readonly Button _cancelButton = new() { Text = "Cancel", Enabled = false };
    private readonly TextBox _logBox = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
    private readonly Label _statusLabel = new();

    private const int ContentWidth = 468;

    private List<LocalProfile> _profiles = new();
    private bool _running;

    public PcNameForm()
    {
        Text = "CC PC Name Changer";
        ClientSize = new Size(500, 580);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;

        // Flow layout: every label measures its own wrapped height and the
        // panel stacks them, so nothing can overlap or clip at any text size.
        _panel.Dock = DockStyle.Fill;
        _panel.FlowDirection = FlowDirection.TopDown;
        _panel.WrapContents = false;
        _panel.AutoScroll = true;
        _panel.Padding = new Padding(16, 12, 16, 12);
        Controls.Add(_panel);

        var descLabel = new Label
        {
            Text = "This app changes the PC name both internally and externally without creating a new user account.",
            AutoSize = true,
            MaximumSize = new Size(ContentWidth, 0),
            Margin = new Padding(0, 0, 0, 8),
        };
        _nowLabel.AutoSize = true;
        _nowLabel.MaximumSize = new Size(ContentWidth, 0);
        _nowLabel.Margin = new Padding(0, 0, 0, 8);

        _accountLabel.AutoSize = true;
        _accountLabel.MaximumSize = new Size(ContentWidth, 0);
        _accountLabel.Margin = new Padding(0, 0, 0, 8);

        _accountBox.Size = new Size(ContentWidth, 24);
        _accountBox.Margin = new Padding(0, 0, 0, 8);
        _accountBox.SelectedIndexChanged += (_, _) => { OnAccountSelected(); UpdateButtonState(); };

        _rebootModeRadio.Text = "Reboot mode (default) — rename at next startup, works on the current account";
        _rebootModeRadio.AutoSize = true;
        _rebootModeRadio.MaximumSize = new Size(ContentWidth, 0);
        _rebootModeRadio.Margin = new Padding(0, 0, 0, 4);
        _rebootModeRadio.CheckedChanged += (_, _) => UpdateButtonState();

        _immediateModeRadio.Text = "Rename now — from another admin account, target must be logged out";
        _immediateModeRadio.AutoSize = true;
        _immediateModeRadio.MaximumSize = new Size(ContentWidth, 0);
        _immediateModeRadio.Margin = new Padding(0, 0, 0, 8);
        _immediateModeRadio.CheckedChanged += (_, _) => UpdateButtonState();

        _junctionBox.Text = "Keep the old folder path working (recommended) — leaves a link at the old folder pointing to the new one, so apps with the old path saved keep working";
        _junctionBox.AutoSize = true;
        _junctionBox.MaximumSize = new Size(ContentWidth, 0);
        _junctionBox.Margin = new Padding(0, 0, 0, 8);

        var promptLabel = new Label
        {
            Text = "Enter the desired name for the PC.",
            AutoSize = true,
            MaximumSize = new Size(ContentWidth, 0),
            Margin = new Padding(0, 0, 0, 4),
        };
        _nameBox.Size = new Size(ContentWidth, 26);
        _nameBox.Font = new Font(_nameBox.Font.FontFamily, 12);
        _nameBox.Margin = new Padding(0, 0, 0, 4);

        var hint = new Label
        {
            Text = "1–15 characters, letters, numbers and hyphens only. No spaces.",
            AutoSize = true,
            MaximumSize = new Size(ContentWidth, 0),
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(0, 0, 0, 8),
        };

        var buttonsPanel = new Panel { Size = new Size(ContentWidth, 32), Margin = new Padding(0, 0, 0, 8) };
        _changeButton.Location = new Point(0, 0);
        _changeButton.Size = new Size(140, 32);
        _changeButton.Click += (_, _) => OnChange();
        _rebootButton.Location = new Point(150, 0);
        _rebootButton.Size = new Size(140, 32);
        _rebootButton.Click += (_, _) => OnRebootNow();
        _cancelButton.Location = new Point(300, 0);
        _cancelButton.Size = new Size(100, 32);
        _cancelButton.Click += (_, _) => OnCancelScheduled();
        buttonsPanel.Controls.Add(_changeButton);
        buttonsPanel.Controls.Add(_rebootButton);
        buttonsPanel.Controls.Add(_cancelButton);

        _logBox.Size = new Size(ContentWidth, 120);
        _logBox.Margin = new Padding(0, 0, 0, 8);

        _statusLabel.AutoSize = true;
        _statusLabel.MaximumSize = new Size(ContentWidth, 0);

        _panel.Controls.AddRange(new Control[]
        {
            descLabel, _nowLabel, _accountLabel, _accountBox,
            _rebootModeRadio, _immediateModeRadio, _junctionBox,
            promptLabel, _nameBox, hint, buttonsPanel, _logBox, _statusLabel,
        });

        // Reboot mode is the default. Set it here (after the handlers are
        // attached) so the button state updates.
        _rebootModeRadio.Checked = true;

        Load += (_, _) => { RefreshProfiles(); FitWindowToContent(); };
    }

    private LocalProfile? SelectedProfile()
    {
        if (_accountBox.Visible) return _accountBox.SelectedItem as LocalProfile;
        return _profiles.FirstOrDefault();
    }

    private void OnAccountSelected()
    {
        var p = SelectedProfile();
        if (p is not null)
            _nowLabel.Text = $"Now — PC: {ComputerRenamer.CurrentComputerName}  •  User: {p.AccountName}";
    }

    private void RefreshStatus()
    {
        if (_running) { _statusLabel.Text = "Working..."; }
        else
        {
            var job = BootRenamer.LoadJob();
            if (job is not null)
            {
                _statusLabel.Text = $"A rename to '{job.NewName}' is already scheduled. Reboot to apply it.";
            }
            else
            {
                var target = SelectedProfile();
                if (!_rebootModeRadio.Checked && target is not null && target.IsCurrentUser)
                {
                    _statusLabel.Text = "Rename now needs a different admin account — switch to Reboot mode to rename the current account.";
                }
                else if (!_rebootModeRadio.Checked && target is not null && ProfileRenamer.IsProfileLoaded(target.Sid))
                {
                    _statusLabel.Text = "That account is logged in somewhere — log it out fully, or switch to Reboot mode.";
                }
                else
                {
                    _statusLabel.Text = "";
                }
            }
        }
        if (IsHandleCreated) FitWindowToContent();
    }

    /// <summary>
    /// Sizes the window to its content, so it fits without scrolling on
    /// almost any screen, DPI and text size. Capped at the working area;
    /// on a very small screen the panel scrolls instead.
    /// </summary>
    private void FitWindowToContent()
    {
        _panel.PerformLayout();
        var bottom = 0;
        var right = 0;
        foreach (Control c in _panel.Controls)
        {
            if (!c.Visible) continue;
            bottom = Math.Max(bottom, c.Bottom);
            right = Math.Max(right, c.Right);
        }
        var needed = new Size(right + _panel.Padding.Right, bottom + _panel.Padding.Bottom);
        var wa = Screen.FromControl(this).WorkingArea;
        var size = new Size(Math.Min(needed.Width, wa.Width), Math.Min(needed.Height, wa.Height));
        if (ClientSize != size) ClientSize = size;
    }

    private void UpdateButtonState()
    {
        var target = SelectedProfile();
        if (_running || target is null)
        {
            _changeButton.Enabled = false;
        }
        else if (_rebootModeRadio.Checked)
        {
            _changeButton.Text = "Schedule rename";
            _changeButton.Enabled = true;
        }
        else
        {
            _changeButton.Text = "Change name";
            _changeButton.Enabled = !target.IsCurrentUser && !ProfileRenamer.IsProfileLoaded(target.Sid);
        }
        RefreshStatus();
    }

    private void UpdateScheduleButtons()
    {
        var pending = BootRenamer.JobExists;
        _rebootButton.Enabled = !_running && pending;
        _cancelButton.Enabled = !_running && pending;
    }

    private void RefreshProfiles()
    {
        _profiles = ProfileRenamer.GetLocalProfiles();

        if (_profiles.Count == 0)
        {
            _accountLabel.Text = "No local account found on this PC.";
            _accountBox.Visible = false;
            _nowLabel.Text = $"Now — PC: {ComputerRenamer.CurrentComputerName}";
        }
        else if (_profiles.Count == 1)
        {
            _accountLabel.Text = $"Account: {_profiles[0].AccountName}  —  {_profiles[0].ProfilePath}";
            _accountBox.Visible = false;
            _nowLabel.Text = $"Now — PC: {ComputerRenamer.CurrentComputerName}  •  User: {_profiles[0].AccountName}";
        }
        else
        {
            _accountLabel.Text = "Account:";
            _accountBox.Visible = true;
            _accountBox.Items.Clear();
            foreach (var p in _profiles) _accountBox.Items.Add(p);
            var current = _profiles.FindIndex(p => p.IsCurrentUser);
            _accountBox.SelectedIndex = current >= 0 ? current : 0;
            OnAccountSelected();
        }

        var job = BootRenamer.LoadJob();
        if (job is not null && string.IsNullOrEmpty(_nameBox.Text))
            _nameBox.Text = job.NewName;

        UpdateButtonState();
        UpdateScheduleButtons();
        Log($"Found {_profiles.Count} local profile(s). Running as {ProfileRenamer.CurrentUserSamName}.");
        if (!ProfileRenamer.IsAdministrator())
            Log("WARNING: this process is not elevated. The rename will fail — restart the tool and accept the UAC prompt.");
    }

    private void Log(string line)
    {
        if (_logBox.InvokeRequired)
        {
            _logBox.BeginInvoke(new Action<string>(Log), line);
            return;
        }
        _logBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {line}{Environment.NewLine}");
    }

    private void SetRunning(bool running)
    {
        _running = running;
        _rebootModeRadio.Enabled = !running;
        _immediateModeRadio.Enabled = !running;
        _accountBox.Enabled = !running;
        _nameBox.Enabled = !running;
        UpdateButtonState();
        UpdateScheduleButtons();
    }

    private async void OnChange()
    {
        if (_running) return;
        var target = SelectedProfile();
        if (target is null)
        {
            MessageBox.Show("No account to rename.", "CC PC Name Changer",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        var newName = _nameBox.Text.Trim();

        var error = ComputerRenamer.ValidateComputerName(newName)
            ?? ProfileRenamer.ValidateNewName(newName, target, _profiles);
        if (error is not null)
        {
            Log("Validation: " + error);
            MessageBox.Show(error, "Cannot rename", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (ComputerRenamer.IsDomainJoined())
        {
            Log("Validation: this PC is joined to a domain.");
            MessageBox.Show("This PC is joined to a domain. Renaming a domain PC needs domain admin credentials — this tool only renames workgroup PCs.",
                "Cannot rename", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (_rebootModeRadio.Checked)
        {
            await ScheduleRenameAsync(target, newName);
            return;
        }

        // immediate mode
        if (target.IsCurrentUser)
        {
            MessageBox.Show("This is the account the tool is running as. Run it from a different admin account, or switch to Reboot mode.",
                "Cannot rename", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (ProfileRenamer.IsProfileLoaded(target.Sid))
        {
            Log("Validation: the profile is still loaded — the account is logged in somewhere. Log it out fully first.");
            MessageBox.Show("The profile is still loaded — the account is logged in somewhere. Log it out fully first.",
                "Cannot rename", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var oldComputer = ComputerRenamer.CurrentComputerName;
        var newPath = Path.Combine(Path.GetDirectoryName(target.ProfilePath)!, newName);
        var confirm = MessageBox.Show(
            $"Change the PC name to '{newName}'?\n\n" +
            $"User: {target.AccountName} -> {newName}\n" +
            $"Folder: {target.ProfilePath}\n    -> {newPath}\n" +
            $"Computer: {oldComputer} -> {newName}\n\n" +
            "Files stay where they are — nothing is moved to a new account.\n" +
            "A restart is needed to apply the new computer name.",
            "Confirm", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
        if (confirm != DialogResult.OK) return;

        SetRunning(true);
        Log("----");
        var ok = await Task.Run(() => PcRenamer.RenameEverywhere(target, newName, oldComputer, Log, _junctionBox.Checked));
        SetRunning(false);
        if (ok)
        {
            var restart = MessageBox.Show(
                $"Done. The name is now '{newName}' everywhere.\n\nRestart now to apply the new computer name and log in with the new account name?",
                "Done", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (restart == DialogResult.Yes) ComputerRenamer.RestartComputer();
            RefreshProfiles();
        }
        else
        {
            MessageBox.Show("The rename failed. See the log. The registry backup (.reg) is saved next to the exe.",
                "Failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task ScheduleRenameAsync(LocalProfile target, string newName)
    {
        var oldComputer = ComputerRenamer.CurrentComputerName;
        var newPath = Path.Combine(Path.GetDirectoryName(target.ProfilePath)!, newName);
        var confirm = MessageBox.Show(
            $"Schedule a rename to '{newName}' at the next startup?\n\n" +
            $"User: {target.AccountName} -> {newName}\n" +
            $"Folder: {target.ProfilePath}\n    -> {newPath}\n" +
            $"Computer: {oldComputer} -> {newName}\n\n" +
            "The PC reboots. At startup the rename runs as SYSTEM, then the PC reboots once more so the new computer name applies. Files stay where they are.\n\n" +
            "If Windows signs the account back in automatically after the restart, the rename logs that session off first so the profile is free — save work before rebooting.",
            "Schedule rename", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
        if (confirm != DialogResult.OK) return;

        SetRunning(true);
        Log("----");
        var job = new BootRenamer.RebootJob(target.Sid, newName, oldComputer, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), _junctionBox.Checked);
        var ok = await Task.Run(() => BootRenamer.Schedule(job, Log));
        SetRunning(false);
        if (!ok)
        {
            MessageBox.Show("Could not schedule the rename. See the log.", "Failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        Log($"Scheduled. Task '{BootRenamer.TaskName}' will run at the next startup.");
        MessageBox.Show(
            $"Scheduled. The rename to '{newName}' will run at the next startup.\n\nPress 'Reboot now' (or reboot the PC) to apply it.",
            "Scheduled", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void OnRebootNow()
    {
        var confirm = MessageBox.Show(
            "Reboot now? At startup the scheduled rename runs as SYSTEM, then the PC reboots once more to apply the new computer name. Save work first.",
            "Reboot now", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
        if (confirm != DialogResult.OK) return;
        ComputerRenamer.RestartComputer();
    }

    private void OnCancelScheduled()
    {
        var confirm = MessageBox.Show(
            "Cancel the scheduled rename? The PC name will stay as it is.",
            "Cancel scheduled rename", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
        if (confirm != DialogResult.OK) return;
        BootRenamer.DeleteTask(Log);
        try { if (File.Exists(BootRenamer.JobPath)) File.Delete(BootRenamer.JobPath); }
        catch (Exception ex) { Log("Could not delete the job file: " + ex.Message); }
        try { if (File.Exists(BootRenamer.ExeCopyPath)) File.Delete(BootRenamer.ExeCopyPath); }
        catch (Exception ex) { Log("Could not delete the exe copy: " + ex.Message); }
        Log("Scheduled rename cancelled.");
        UpdateButtonState();
        UpdateScheduleButtons();
    }
}
