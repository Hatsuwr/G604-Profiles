# G604 Profiles

Edit the five onboard profiles on a Logitech G604, save them to the mouse, and close the app. If you want different button layouts for different programs, optional app switching can select a saved slot when you change windows.

**[Download for Windows x64](https://github.com/Hatsuwr/G604-Profiles/releases/latest/download/G604-Profiles.exe)** · [Release notes and checksum](https://github.com/Hatsuwr/G604-Profiles/releases/latest) · [Setup and backup guide](docs/guide.md) · [Report an issue](https://github.com/Hatsuwr/G604-Profiles/issues)

One portable executable, about 246 KiB. No installer or service. G HUB does not need to be running. This is an independent project built with assistance from OpenAI Codex.

![G604 Profiles editor showing the five onboard slots, DPI settings, thumb button map and Standard and G-Shift assignments](docs/editor.png)

## Before you use it

- **Supported setup** — Logitech G604 on the C539 LIGHTSPEED USB receiver, Windows x64 and .NET Framework 4.8. Profile changes require firmware MPM 21.1.14. Bluetooth and other mice are unsupported.
- **First run** — Download `G604-Profiles.exe` from the release assets or build from source. The binary is unsigned. The release includes a SHA-256 checksum.
- **Back up first** — Wake the mouse and choose **Back up profiles**. All five slots start checked. Choose **Save as…** to name the file and select a folder. Keep the backup private. It contains the device identifier and may contain old macros.
- **Saving writes to the mouse.** Avoid concurrent edits in G HUB or another utility. Leave the receiver connected until verification finishes. An interrupted save can leave only some changes applied. The app makes a backup before each changed save and checks the written data.

## What you can change

- Rename, copy, enable and activate slots. Back up or restore any selection of profiles, including disabled slots. [See how backups work](docs/guide.md#backups-and-limits).
- Click G4–G9 on the side view to assign shortcuts, media controls, mouse functions or key sequences. Standard and G-Shift have separate assignments.
- Choose **Modifier key** to assign left or right Ctrl, Shift, Alt or Win on its own. Choose **Keyboard shortcut** to combine keys.
- Choose **Key sequence** to type or record shortcuts, then set the hold and gap for each step. The editor checks the available onboard space. **Once** is the default. **Repeat while held** and **On press and release** are experimental on the G604. [See examples and test instructions](docs/guide.md#key-sequences).
- Set up to five DPI steps, a default and a temporary DPI Shift. See the current DPI as you change it on the mouse. Edited profiles use 1,000 Hz.
- Assign a button to **Cycle profiles** for manual switching with the app closed.

## Optional app switching

Assign an executable to an enabled slot and choose a default for everything else. A full path takes precedence over a filename. Rules are local to the PC. The editor itself leaves the active slot alone so you can test it.

![App switching settings with two example browser rules and a default slot](docs/app-switching.png)

The same EXE runs the editor and switcher in separate processes. The switcher listens for foreground window changes and selects existing slots without rewriting them. Close or minimize the editor after saving to free its memory and leave switching active. Minimizing with unsaved changes keeps the draft in memory. **Exit** stops both processes.

**Start in the tray at sign-in** works independently of switching. If the icon is hidden, run the EXE again to reopen the editor. With switching off, closing the editor exits the app completely.

## Build and test

Run these commands from the extracted repository in Windows PowerShell with .NET Framework 4.8 installed.

```powershell
.\build.ps1
.\Test-Offline.ps1
.\build.ps1 -Test -Target CheckUI.exe
.\CheckUI.exe
```

The tests use a simulated receiver and default profiles. They do not need a mouse. Screenshots show example data. The [guide](docs/guide.md) covers storage limits, recovery, supported assignments and protocol references.

## Testing and limitations

Manual profile changes have been tested on one G604. The automated switching and sequence tests use a simulated receiver. Repeat and release actions, long waits and sequences spanning multiple sectors still need more hardware testing. The app does not update firmware or support Lua scripts.

When reporting a problem, include the version, firmware, Windows version, steps and exact error. Please leave backups, mouse identifiers and local app paths out of public issues.
