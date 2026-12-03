# CC PC Name Changer

A small window that changes the PC name everywhere, in place, without
creating a new user account — for someone who wants to rename mid-usage
with their files already on the PC.

Type one name and it is applied to all four places, like a fresh setup
would put it:

1. The user account (and its display name).
2. The profile folder (`C:\Users\Old` becomes `C:\Users\New`).
3. The registry path (`ProfileImagePath`), so Windows finds the renamed
   folder on next login.
4. The computer name (hostname), applied after a restart.

Files stay where they are. The account keeps its SID, so file permissions
and settings survive — nothing is moved to a new account.

![CC PC Name Changer](screenshot.png)

## Download

Get the latest release from the
[Releases page](https://github.com/musetermind/cc-pc-name-changer/releases).
The download is a single portable exe — no install, no .NET to install
(the runtime is bundled). Run it and accept the UAC prompt.

## How to use

There are two modes. **Reboot mode is the default.**

**Reboot mode (default)** — rename your own account, mid-usage, with
your files on the PC:
1. Run the exe (it asks for elevation via UAC) — you can be logged in
   as the account you want to rename.
2. Pick the account, type the desired name and press **Schedule rename**.
3. Press **Reboot now** (or reboot the PC yourself). At startup the
   rename runs as SYSTEM, then the PC reboots once more so the new
   computer name applies. Log in with the new name — the desktop and
   files are intact. If Windows signs you back in automatically after
   the restart, the rename logs that session off first so the profile
   is free — save your work before rebooting.
4. To change your mind before rebooting, press **Cancel** (removes the
   scheduled rename).

**Rename now** — rename immediately, from a different admin account:
1. Log in as an admin account that is NOT the one being renamed
   (the built-in Administrator works).
2. Make sure the account being renamed is fully logged out.
3. Run the exe, pick the account, type the desired name and press
   **Change name**.
4. Restart when asked — the restart applies the new computer name and
   lets you log in with the new account name.

The name must be 1–15 characters, letters, numbers and hyphens only, no
spaces — that is the computer-name limit, and it also satisfies the
user-name rules.

## Safety

- The registry key is backed up to a `.reg` file next to the exe before
  anything changes.
- Rename now refuses if the account being renamed is the one it runs
  as, or if the profile is still loaded (the user is logged in).
  Reboot mode has neither restriction — the rename runs at startup
  before anyone logs in. Both modes refuse a domain-joined PC
  (renaming a domain PC needs domain admin credentials).
- Every step is verified. If the computer rename fails after the user
  rename succeeded, the user rename is rolled back.

## Test plan (do this before using it on a real account)

Reboot mode:
1. On a test PC, create a local account named "Test User" and log into
   it once so the profile folder exists.
2. While logged in as "Test User", run the tool, type "TestUser" and
   press **Schedule rename**, then **Reboot now**.
3. After the two reboots, log in as TestUser and confirm the desktop,
   files and settings are intact, the prompt shows `C:\Users\TestUser`,
   and the computer name is TestUser.
4. Delete the test account when done.

Rename now:
1. Log in as Administrator, run the tool, change "Test User" to
   "TestUser", restart, and check the same things.

## Known limits

- It does not rename a domain-joined PC.
- Apps that stored the absolute old path (`C:\Users\Old Name`) in their
  own settings may need to be re-linked — OneDrive is the usual one.
- For a Microsoft account, the name on the login screen comes from the
  Microsoft account online, not from this rename.
- The 15-character limit comes from the computer name. A user-only
  rename (CC Profile Renamer) allows up to 20 characters.

## Versions

- **1.1.3** — the window now sizes itself to its content, so it fits
  without scrolling on almost any screen, DPI and text size (capped at
  the working area; it only scrolls on a very small screen). This
  replaces the fixed 500×580 size from 1.1.2, which was only a guess.
- **1.1.2** — window made bigger (500×580). Superseded by 1.1.3 before
  delivery.
- **1.1.1** — fixes the 1.1.0 reboot failure: the boot worker now logs
  the session off when the profile is still loaded (Windows signs the
  last user back in automatically after a restart, so the profile was
  already loaded when the task ran). Also fixes the exe-copy cleanup:
  the worker hands its own deletion to a detached command that runs
  after it exits, instead of failing with "access denied". **Proven on
  hardware 2026-12-03: MyPC → Musetermind on a real PC** — schedule,
  reboot, auto-sign-in, self-logoff, rename, reboot, done. Re-scheduling
  overwrites a stale job, so Cancel first is not required.
- **1.1.0** — reboot mode (now the default) plus a **Reboot now** button
  and a **Cancel** button for a scheduled rename. Reboot mode schedules
  the rename as SYSTEM at the next startup, so it works on your own
  account mid-usage. Rename now (the 1.0 behaviour) is still there as
  the second mode.
- **1.0.1** — layout fix: the window now stacks its labels in a flow
  panel so nothing overlaps or clips at larger text sizes, and the
  "no other account" message now explains that you are running as the
  only account and should run the tool from Administrator instead.
- **1.0** — first build. Second-admin mode: run from an admin account
  that is not the one being renamed.
