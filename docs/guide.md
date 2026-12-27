# G604 Profiles guide

This is a portable, independent editor for the Logitech G604 on Windows x64 through its C539 LIGHTSPEED receiver. It uses .NET Framework 4.8 and needs neither a service nor a separate installer. The tested firmware is MPM 21.1.14. Changing settings is restricted to this model, firmware and profile format.

## Getting started

1. Use LIGHTSPEED and wake the mouse. The header shows firmware and battery information. The slot list marks the active profile as **In use** and updates while the editor is visible. Use **Refresh** after changing saved settings elsewhere.
2. Select a slot to inspect it. **Use slot** activates an enabled profile. Editing a slot, saving it and activating it are separate actions. Set **Default** to the DPI you want when the slot loads. Review the save before activating it.
3. Rename a slot, check **Enabled** to make it available, or copy another slot's stored settings using **Copy from**. Keep at least one slot enabled. Switch away before disabling an active slot.
4. **Current DPI** in the Sensitivity panel shows the live sensor value even when you edit a different slot. It updates automatically when you change DPI on the mouse. A dash means a reading is unavailable. The editor checks the sensor about every 250 ms in the foreground or 750 ms when unfocused. It pauses while minimized or performing profile operations and stops when closed. Enter one to five increasing DPI steps, 100–25,600 in multiples of 50. **DPI Shift** sets the temporary sensitivity for a button assigned to that function. Edited profiles use a 1 ms report period (1,000 Hz).
5. Click an input or one of the six labels in the side view to change its assignment. With the front of the mouse pointing left, the upper row is G9, G8, G7 and the lower row is G6, G5, G4. The diagram follows the selected layer. Use **Profiles → Cycle profiles** on an accessible button across all enabled profiles to switch without the editor. To use the second layer, give a button on Standard the G-Shift function. Hold that button while pressing another assigned input. Keep both left and right click on Standard.
6. Use the three-dot menu to enter a one-shot keyboard sequence, reset one input, or undo one edit. Choose **Keyboard shortcut** for simultaneous keys like Ctrl+Shift+T. Choose **Edit key sequence** for separate key taps like F3, 4. Punctuation follows the US keyboard layout.
7. Choose **Review & save** and read the change summary before confirming. Avoid competing edits, switching profiles during a write, or disconnecting the receiver. Use a fresh battery if it is low. A slot with the same saved data needs no write.
8. With **App switching** off, closing the editor exits the utility completely. Your G604 keeps its onboard settings.

## Optional app switching

First enable and save the slots you want to use. Select **App switching** in the header and check **Switch onboard slots when I change apps**. Pick a default slot and add an app rule. For example, use slot 1 for ordinary desktop work and slot 2 for chrome.exe. Save the same default DPI in both slots if you want the pointer speed to stay consistent. Selecting a profile can load its saved default DPI.

- Type an executable name to match any copy, or browse for an exact local executable. An exact path takes precedence. Rules apply to Windows programs, so browser tabs share the browser's slot.
- **Apply** saves the rules on this PC. The mouse still handles every assignment. The background process listens for foreground changes, ignores transient Windows menus and the editor itself, and selects existing enabled slots. It never writes profile memory for an app change. Rapid changes are combined before a selection. Some protected apps cannot be identified.
- When switching is enabled, Task Manager can show two processes for the same EXE. One handles switching and the other runs the editor. Closing or minimizing a saved editor ends the editor process. The switcher stays running. Click the tray icon or start the EXE to reopen the editor.
- Minimize with unsaved changes to keep your draft and the editor in memory. Closing with unsaved changes asks before discarding them. A mouse operation already underway must finish before the editor can exit.
- Right-click the tray icon for **Pause switching**, **Resume switching**, or **Exit**. The same controls are available in the editor. Pause survives closing and reopening the editor. Applying new rules resumes switching. **Exit** stops both processes.
- **Start in the tray at sign-in** works independently of app switching. When switching is off, startup leaves the editor closed without monitoring apps or contacting the mouse. Open the tray icon to use the editor. Its window then minimizes normally and closes completely. **Hide the tray icon** also works at sign-in. Run the EXE again to reopen the same instance.
- Turning off app switching keeps your saved rules and startup preference. To remove automatic startup, uncheck **Start in the tray at sign-in** and apply. Do this before moving or deleting the executable. The startup entry runs this EXE with the --background argument for the current user.
- Rules are stored locally in %LOCALAPPDATA%\G604 Profiles\Apps.xml. This file includes your selected paths and mouse identifier. Keep it private. The utility does not log app history or send it anywhere.

The switcher only selects profiles in onboard mode for the configured mouse. It checks the destination before activating it, so a slot change can take a moment. If the receiver is sleeping, it makes a limited number of checks and can try again on the next focus change. If the editor shows **Check mouse**, hover over the button for details. Review the saved slots and reconnect the original receiver as needed. Disable switching before using a different mouse.

## Backups and limits

**Back up all slots** saves the last verified snapshot. Refresh first if you have changed things elsewhere. The editor also checks all 16 sectors against a fresh read and verifies a new backup before every changed save. Each written sector is read back, followed by a full comparison. There is no automatic retry after a failed write. A multiple-sector save can be partially applied if interrupted. If something fails, refresh and inspect the mouse before making further edits. Corrupt directory or profile checksums block normal editing.

Backups live under %LOCALAPPDATA%\G604 Profiles\Backups. Keep them private. They contain the paired mouse identifier, slot contents and macro storage, which may include older unassigned data. To restore, select the destination slot and **Restore this slot**, choose a trusted backup for this mouse, review and save. This restores the corresponding slot, including its enabled flag. Other slots remain unchanged.

After a save error, refresh to check the mouse. The editor retains the draft if the original settings are still on the mouse. If it finds the complete intended changes, it reports success without writing again. If the stored profiles differ from both snapshots, the editor asks before discarding the draft.

The utility supports individual keys, modifier chords, media, mouse, DPI and profile functions and one-shot key sequences of up to 16 taps. The sequence allocator reserves the first macro sector and stages up to 253 bytes of sequence data per edited slot. It leaves unrecognized assignments in place unless explicitly changed. Automatic switching excludes slots with unrecognized macros. It does not create repeat, toggle or Lua macros or update firmware. Some behavior depends on the mouse firmware and has not been tested for every possible binding.

## Build and validation

Run .\build.ps1 from a PowerShell prompt in the extracted source directory. It invokes the .NET Framework compiler and embeds the interface and icon in the executable. Run .\Test-Offline.ps1 to exercise the device model against a simulated receiver. That test excludes the Windows HID transport. The fixture uses the default slot structure with blank macro pages. No real device identifier or previous macros are included in the source package.

To test the interface without connecting to a mouse, run `.\build.ps1 -Test -Target CheckUI.exe` followed by `.\CheckUI.exe` in the source directory. This checks live DPI updates, interrupted readings, draft preservation, button assignments and layout. It writes preview images using simulated data.

Protocol references include the [G604 setup guide](https://www.logitech.com/assets/65839/g604-lightspeed-wireless-gaming-mouse-qsg.pdf), the [Solaar profile structure and sector handling](https://github.com/pwr-Solaar/Solaar/blob/master/lib/logitech_receiver/hidpp20.py#L1439-L1606), [profile selection](https://github.com/pwr-Solaar/Solaar/blob/master/lib/logitech_receiver/settings_templates.py#L494-L533) and the [libratbag HID++ definitions](https://github.com/libratbag/libratbag/blob/master/src/hidpp20.h).
