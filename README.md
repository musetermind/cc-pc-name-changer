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

## Hardcoded paths: the link and the sweep

Renaming the folder breaks apps that stored the absolute old path
(`C:\Users\Old Name`) in their own settings. Two layers cover it:

- **The link (on by default).** After the rename, a directory junction
  is left at the old folder path pointing to the new folder
  (`C:\Users\Old` → `C:\Users\New`), so every old saved path keeps
  resolving. Turn it off with the checkbox when the old path must
  disappear completely. The link is the safety net for whatever the
  sweep misses.
- **The sweep.** After the rename, shortcut targets (and working
  directory, arguments and icon location) and registry string values
  under the account that contain the old path are rewritten to the new
  path, and the log reports what still references the old path.
  Python virtual environments are never rewritten — a venv is not
  relocatable, so they are reported and need to be recreated under the
  new name. Config files are never rewritten either (binary/encoding
  risk) — the link covers them.

![CC PC Name Changer](screenshot.png)

## Download

Get the latest release from the
[Releases page](https://github.com/musetermind/cc-pc-name-changer/releases).
The download is a single portable exe — no install, no .NET to install
(the runtime is bundled). Run it and accept the UAC prompt.

## How to use

There are two modes. **Reboot mode is the default.**

**Reboot mode (default)** — rename the current account, mid-usage,
with files on the PC:
1. Run the exe (it asks for elevation via UAC) — log in as the account
   to rename.
2. Pick the account, type the desired name and press **Schedule rename**.
   Leave **Keep the old folder path working** ticked (recommended) to
   leave the link at the old folder.
3. Press **Reboot now** (or reboot the PC). At startup the rename runs
   as SYSTEM, then the PC reboots once more so the new computer name
   applies. Log in with the new name — the desktop and files are
   intact. If Windows signs the account back in automatically after
   the restart, the rename logs that session off first so the profile
   is free — save work before rebooting.
4. To undo a scheduled rename before rebooting, press **Cancel** (removes
   the scheduled rename).

**Rename now** — rename immediately, from a different admin account:
1. Log in as an admin account that is NOT the one being renamed
   (the built-in Administrator works).
2. Make sure the account being renamed is fully logged out.
3. Run the exe, pick the account, type the desired name and press
   **Change name**.
4. Restart when asked — the restart applies the new computer name and
   the login uses the new account name.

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
  rename succeeded, the user rename is rolled back (and the link is
  removed first, so the folder can move back).
- The sweep never fails the rename: if it cannot finish, the link at
  the old path covers the rest, and the log says so.

## Test plan (do this before using it on a real account)

Reboot mode:
1. On a test PC, create a local account named "Test User" and log into
   it once so the profile folder exists.
2. While logged in as "Test User", run the tool, type "TestUser" and
   press **Schedule rename**, then **Reboot now**.
3. After the two reboots, log in as TestUser and confirm the desktop,
   files and settings are intact, the prompt shows `C:\Users\TestUser`,
   and the computer name is TestUser.
4. Confirm the link: `C:\Users\Test User` still opens and shows the
   new folder's contents, and a shortcut that pointed at the old path
   now points at the new one.
5. Delete the test account when done.

Rename now:
1. Log in as Administrator, run the tool, change "Test User" to
   "TestUser", restart, and check the same things.

## Known limits

- It does not rename a domain-joined PC.
- A Python virtual environment under the old path is not rewritten —
  recreate it under the new name (the sweep reports where they are).
- Config files are not rewritten — the link at the old path covers
  them, and the sweep reports what still references the old path.
- Renaming twice leaves the first link pointing at the middle name,
  which no longer exists — the link from the latest rename is the one
  that works. Remove a stale link with `rmdir` (never `del`).
- For a Microsoft account, the name on the login screen comes from the
  Microsoft account online, not from this rename.
- The 15-character limit comes from the computer name. A user-only
  rename (CC Profile Renamer) allows up to 20 characters.

## Versions

- **1.2.0** — hardcoded paths are now covered in two layers. After the
  rename, a directory junction is left at the old folder path pointing
  to the new folder (on by default, with a checkbox to turn it off), so
  every old saved path keeps resolving. On top of that, a sweep rewrites
  shortcut targets and registry string values that contain the old path,
  and reports what still references it. Python virtual environments are
  never rewritten — they are reported so they can be recreated. Config
  files are never rewritten — the link covers them. The sweep never
  fails the rename. Also: the wording is now "we" throughout, with no
  "you"/"your" in the how-to.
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
  the rename as SYSTEM at the next startup, so it works on the current
  account mid-usage. Rename now (the 1.0 behaviour) is still there as
  the second mode.
- **1.0.1** — layout fix: the window now stacks its labels in a flow
  panel so nothing overlaps or clips at larger text sizes, and the
  "no other account" message now explains that the tool is running as
  the only account and should run from Administrator instead.
- **1.0** — first build. Second-admin mode: run from an admin account
  that is not the one being renamed.
