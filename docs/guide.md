# G604 Profiles guide

This is a portable, independent editor for the Logitech G604 on Windows x64 through its C539 LIGHTSPEED receiver. It uses .NET Framework 4.8 and needs neither a service nor a separate installer. The tested firmware is MPM 21.1.14. Changing settings is restricted to this model, firmware and profile format.

## Getting started

1. Use LIGHTSPEED and wake the mouse. The header shows firmware and battery information. The slot list marks the active profile as **In use** and updates while the editor is visible. Use **Refresh** after changing saved settings elsewhere.
2. Select a slot to inspect it. **Use slot** activates an enabled profile. Editing a slot, saving it and activating it are separate actions. Set **Default** to the DPI you want when the slot loads. Review the save before activating it.
3. Rename a slot, check **Enabled** to make it available, or copy another slot's stored settings using **Copy from**. Keep at least one slot enabled. Switch away before disabling an active slot.
4. **Current DPI** in the Sensitivity panel shows the live sensor value even when you edit a different slot. It updates automatically when you change DPI on the mouse. A dash means a reading is unavailable. The editor checks the sensor about every 250 ms in the foreground or 750 ms when unfocused. It pauses while minimized or performing profile operations and stops when closed. Enter one to five increasing DPI steps, 100–25,600 in multiples of 50. **DPI Shift** sets the temporary sensitivity for a button assigned to that function. Edited profiles use a 1 ms report period (1,000 Hz).
5. Click an input or one of the six labels in the side view to change its assignment. With the front of the mouse pointing left, the upper row is G9, G8, G7 and the lower row is G6, G5, G4. The diagram follows the selected layer. Use **Profiles → Cycle profiles** on an accessible button across all enabled profiles to switch without the editor. To use the second layer, give a button on Standard the G-Shift function. Hold that button while pressing another assigned input. Keep both left and right click on Standard.
6. Under **Assignment type**, choose **Modifier key** for a key such as **Left Shift**, **Keyboard shortcut** for a combination like Ctrl+Shift+T, or **Key sequence** for separate taps. Older **Modifiers only** assignments keep their original format. Choose **Factory default** to restore the original factory assignment. **Revert edits** on the main screen discards all unsaved changes to the slot.
7. **Apply to draft** updates the editor. Choose **Review & save**, read the change summary and confirm with **Save to mouse**. Avoid competing edits, switching profiles during a write, or disconnecting the receiver. Use a fresh battery if it is low. A slot with the same saved data needs no write.
8. With **App switching** off, closing the editor exits the utility completely. Your G604 keeps its onboard settings.

## Key sequences

Click an assignment and choose **Key sequence**. Choose **Record** and press the shortcuts to append them. Look for each combination in the step list. **Stop**, Esc or moving focus ends recording. Only the focused Record button listens for keys. Recording adds steps with editable timings. Windows may intercept system shortcuts.

You can also type or paste `Ctrl+Shift+T, Tab, Right Alt+E`. Use commas between steps and `+` within a shortcut. Recorded letters appear in lowercase, with shortcuts shown as `Shift+A` or `Ctrl+A`. When typing names, `a` and `A` refer to the same key. Type `Shift+A` for a capital A with Caps Lock off. `Control` and `Ctrl` both work. Ctrl, Shift, Alt and Win default to the left side. See **Supported keys** for names, including `Esc`, `NumEnter` and `Comma`. Punctuation follows the US keyboard layout.

With **Once** selected, enter `F3, 4, Enter`. Set **Gap after** on the F3 row to 100 and on the 4 row to 350. This requests a 100 ms wait after F3 and a 350 ms wait after 4. The last key has no gap.

![Example key sequence with different hold times and gaps](key-sequence.png)

**Hold** is the time from key down to key up. **Gap after** is the time from key up to the next key down. Use whole milliseconds. Zero omits the wait. For a two-second gap enter `2000`. The editor splits longer waits into instructions of up to 65,535 ms each. The preview shows the programmed waits for one run, excluding any time spent waiting for the physical button to be released. Actual playback can vary.

**Apply first row to all** copies the first hold and gap across the sequence. When the first row has no gap, the button copies holds only. Timing stays with the numbered step in each group. Check the rows after inserting or removing keys.

Choose **Apply to draft**, then **Review & save** and **Save to mouse**. Confirm that the edited slot is in use. A saved sequence runs with the editor closed. If an existing macro uses instructions the editor cannot display, leave **Keep current assignment** selected to preserve it.

To check both modifiers on a spare button, use `Ctrl+A, Shift+A, b` with Caps Lock off. Put some disposable text in an otherwise empty scratch document and leave the caret at the end. Press the mouse button once. The expected result is just `Ab`. Ctrl+A selects the text, Shift+A replaces it with a capital A, and the lowercase b shows that Shift was released.

### Experimental playback

The new modes, shortcuts within sequences, long waits and multi-sector saves have been tested with simulated profiles. Playback on G604 hardware still needs confirmation. Back up first and try short examples on a spare button with a blank text document focused. Make sure you can still select another profile.

- **Repeat while held** repeats the group. The last gap separates cycles. Try `x` with a 50 ms hold and a 250 ms gap. Release the button to stop repeating. The current cycle may finish first. A repeating sequence needs at least one nonzero hold or gap.
- **On press and release** runs the first group once and waits for button release before the second. Try `a` on press and `b` on release. Both groups need at least one step. Modifiers are released with their step.

![Separate actions for button press and release](sequence-release.png)

### Sequence storage

The editor checks the encoded instructions against available space across all five slots and both layers. Each new step uses six bytes plus the waits. The two key events include the modifier flags. Each wait instruction uses three bytes. The preview shows the sequence size before sector links and padding. Older sequences with separate modifier events keep their original bytes until edited.

Each writable sector holds 253 bytes of commands. The editor reserves sector 6 and stages new data in available sectors 7–15 before changing the slot. Identical sequences in the same save can share space. A sequence can continue into another sector with a five-byte link. With all nine sectors free, a single sequence of plain keys fits 185 taps at the default 50 ms holds and gaps, or 370 taps with no waits, in the simulator. A very short press may be missed by an application.

An edit needs room for its new data while the saved version is still intact. If there is too little space, shorten the sequence or back up and remove unused sequences in a separate save. Copies in another slot may still reference the same data.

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

**Back up profiles** starts with all five slots checked, including disabled profiles. Uncheck the ones you want to omit or use **Clear all** and select individual slots. Choose **Save as…** to pick a folder and name your `.g604` file. The suggested name includes the slots and date. Canceling the file dialog keeps your selection. The editor uses the last verified mouse snapshot. Refresh first if another program changed your settings. Save or revert any pending edits before using either backup action.

**Restore profiles** opens a file picker. Choose a trusted backup from the same mouse and firmware. All included profiles start checked. Missing slots are grayed out. Uncheck any profiles you want to keep as they are. **Review restore** lists the changes for each affected slot. Confirm with **Restore to mouse** to write them. Profiles return to their original slot numbers with their saved enabled flags. The active slot stays selected. Switch slots first if the backup would disable the active slot, and update any app rules that depend on a slot before disabling it.

![A partial backup with slots 1, 3 and 5 available to restore](restore-subset.png)

Full backups, including automatic backups, work with v1.0.0 and include the entire macro bank. Partial backups require v1.1.0 or later and contain only the selected profiles and their referenced sequences. If a selected profile has a macro the editor cannot safely separate, use a full backup. Keep backups private. They contain the paired mouse identifier and may include sensitive key sequences.

Before writing changes, the editor checks all 16 sectors against a fresh read and verifies a full recovery backup in `%LOCALAPPDATA%\G604 Profiles\Backups`. Choosing another folder for a manual backup leaves this automatic location unchanged. Each written sector is read back, followed by a full comparison. An interruption can leave some changes applied. There is no automatic retry. Refresh and inspect the mouse before continuing. If needed, open the recovery file shown in the error message with **Restore profiles**. Corrupt directory or profile checksums block normal editing.

After a save error, refresh to check the mouse. The editor retains the draft if the original settings are still on the mouse. If it finds the complete intended changes, it reports success without writing again. If the stored profiles differ from both snapshots, the editor asks before discarding the draft.

The utility leaves unrecognized assignments in place unless explicitly changed. Automatic switching excludes slots with unrecognized macros. The editor does not create indefinite loops, toggle macros, Lua scripts or firmware updates. Mouse clicks, scrolling and media actions are available as direct assignments only.

## Build and validation

Run .\build.ps1 from a PowerShell prompt in the extracted source directory. It invokes the .NET Framework compiler and embeds the interface and icon in the executable. Run .\Test-Offline.ps1 to exercise the device model against a simulated receiver. That test excludes the Windows HID transport. The fixture uses the default slot structure with blank macro pages. No real device identifier or previous macros are included in the source package.

To test the interface without connecting to a mouse, run `.\build.ps1 -Test -Target CheckUI.exe` followed by `.\CheckUI.exe` in the source directory. This checks live DPI updates, interrupted readings, draft preservation, button assignments and layout. It writes preview images using simulated data.

Protocol references include the [G604 setup guide](https://www.logitech.com/assets/65839/g604-lightspeed-wireless-gaming-mouse-qsg.pdf), the [Solaar profile structure and sector handling](https://github.com/pwr-Solaar/Solaar/blob/master/lib/logitech_receiver/hidpp20.py#L1439-L1606), [profile selection](https://github.com/pwr-Solaar/Solaar/blob/master/lib/logitech_receiver/settings_templates.py#L494-L533) and the [libratbag HID++ definitions](https://github.com/libratbag/libratbag/blob/master/src/hidpp20.h).
