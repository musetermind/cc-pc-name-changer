# Changelog

## 1.2.1 — app icon

The app now has its own icon: a bold red CC on a dark rounded square.
It shows in Explorer, the taskbar and the UAC prompt. Nothing else
changed from 1.2.0.

## 1.2.0 — hardcoded paths covered

Renaming the folder used to break every app that stored the absolute
old path (`C:\Users\Old Name`) in its own settings. Two layers now
cover it.

**The link (on by default).** After the rename, a directory junction
is left at the old folder path pointing to the new folder
(`C:\Users\Old` → `C:\Users\New`), so every old saved path keeps
resolving. A checkbox turns it off when the old path must disappear
completely. The link is created after the rename is verified, so the
"old folder is still there" check is not confused by it, and it is
removed first if the rename is ever rolled back.

**The sweep.** After the rename, shortcut targets (and working
directory, arguments and icon location) and registry string values
under the account that contain the old path are rewritten to the new
path, and the log reports what still references the old path. The
registry hive is loaded from NTUSER.DAT into a temp key and unloaded
again no matter what, so a loaded hive is never left behind. The sweep
never fails the rename — the link covers whatever it misses.

**What is never rewritten.** Python virtual environments are detected
(by pyvenv.cfg) and reported, never rewritten — a venv is not
relocatable, so it needs to be recreated under the new name. Config
files are never rewritten (binary/encoding risk) — the link covers
them.

Also: the wording is now "we" throughout, with no "you"/"your" in the
how-to or the window.

## 1.1.3 — final

The window now sizes itself to its content, so it fits without scrolling
on almost any screen, DPI and text size. It measures the laid-out text
and sets the window to fit, capped at the working area — it only scrolls
on a very small screen. If the status text changes, the window re-fits
itself. This replaces the fixed 500×580 size from 1.1.2, which was only
a guess at one screen's text size.

## 1.1.2

Window made bigger (500×580) so the text fits without scrolling at
larger text sizes. Superseded by 1.1.3 before delivery.

## 1.1.1 — reboot mode proven

Fixes the 1.1.0 reboot failure. The boot worker now logs the session off
when the profile is still loaded: Windows signs the last user back in
automatically after a restart, so the profile was already loaded when
the startup task ran and the worker aborted. It now finds the sessions
for the target account, logs them off, and waits up to 60 seconds for
the profile to unload before renaming. Also fixes the exe-copy cleanup:
the worker hands its own deletion to a detached command that runs after
it exits, instead of failing with "access denied".

Proven on real hardware: MyPC → Musetermind on a real PC — schedule,
reboot, auto-sign-in, self-logoff, rename, reboot, done. Re-scheduling
overwrites a stale job, so Cancel first is not required.

## 1.1.0 — reboot mode (default)

Reboot mode is now the default, plus a **Reboot now** button and a
**Cancel** button for a scheduled rename. Reboot mode schedules the
rename as SYSTEM at the next startup, so it works on your own account
mid-usage, with your files on the PC — no second admin account needed.
Rename now (the 1.0 behaviour) is still there as the second mode.

## 1.0.1 — layout fix

The window now stacks its labels in a flow panel so nothing overlaps or
clips at larger text sizes, and the "no other account" message now
explains that you are running as the only account and should run the
tool from Administrator instead.

## 1.0 — first build

Second-admin mode: run from an admin account that is not the one being
renamed. Renames the user account, the profile folder, the registry
path and the computer name, in place, with the files kept.
