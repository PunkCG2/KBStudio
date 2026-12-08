# Changelog

All notable changes to KBStudio and to the H83 Pro firmware add-on. Dates are YYYY-MM-DD.
The app (`vX.Y.Z` tags) and the add-on (`addon-vX.Y` tags) are versioned separately.
Sources for app versions before 0.11.0 were not kept, so the history starts there.

## App

### [0.11.0] - 2026-12-08

Added:
- Undo and redo (Ctrl+Z / Ctrl+Y and buttons) for keys, per-key colors and saved macros on both keyboards.
- "Revertir todo" (Revert all), outlined in the accent color when there are changes since the keyboard connected.
- One instance per keyboard: a named lock per VID/PID; another window can still use the other keyboard.
- Diagnostics in the gear menu: save or copy a report, a live "Traza HID" (HID trace) window, and a rotating log in
  `%AppData%\KBStudio\logs`. Macro text and key states are only logged with "Registro detallado" on.
- Backups:
  - `.kbs` backup files for both keyboards.
  - A new Backup tab for the AK992.
  - VIA JSON import and export for the H83 Pro.
- Search box in both key pickers (Spanish and English, accent-insensitive).
- AK992: mouse button key type (0x10) and system key type (0x40).
- Macros:
  - A shared macro library (`.kbmacros`).
  - A "used X of Y bytes" indicator.
  - AK992: a minimum gap between events and mouse clicks inside macros.
- AK992: Windows key lock and Mac mode (Lighting › Sistema), and a battery level in the status bar (experimental).
- Key tester: keys still to test, chatter detection with an adjustable threshold, and keys held at once.
- H83 Pro: the Fn highlight can color each key by its function (needs add-on 3.2 or later).

Fixed:
- AK992: the Windows lock and Mac mode use 0x00/0xFF (verified on the keyboard). The battery is read from byte 0
  of the 0x1A status.
- Disabled undo and redo icons are now dimmed.
- Errors in the AK992 Backup tab are logged and shown instead of being lost.

Verified on the keyboard: AK992 mouse keys and mouse clicks in macros.

### 0.10.0 - 2026-12-06

- English user interface and light/dark themes.
- AK992: drawing that follows the manual, and a key tester.
- Right-click menus on keys.
- The app was renamed from "H83 Studio" to KBStudio. Its data folder moves from `%AppData%\H83Studio` to
  `%AppData%\KBStudio` automatically.

## H83 Pro firmware add-on

### [addon-v3.4] - 2026-12-08
- Lighting keys are always highlighted while Fn is held, even with per-key colors on.

### [addon-v3.3] - 2026-12-08
- Colour by function: layers are violet and lighting is cyan.

### [addon-v3.2] - 2026-12-08
- Fn highlight colored by function (`layer_mode` 2), with a fixed palette.
- The INFO reply has a features byte (bit 0 = color by function).

### [addon-v3.1] - 2026-12-06
- Fn layer color scheme, Win/Mac state report, and per-pass painting, so the factory indicators stay visible.
- Store v3 at EEPROM 1736, with migration from v1 and v2.

### [addon-v2] - 2026-12-06
- Caps Lock and battery indicator styles.

### [addon-v1] - 2026-12-06
- Per-key colors and key-press reactions.

[0.11.0]: https://github.com/PunkCG2/KBStudio/releases/tag/v0.11.0
[addon-v3.4]: https://github.com/PunkCG2/KBStudio/tree/addon-v3.4/firmware/addon
[addon-v3.3]: https://github.com/PunkCG2/KBStudio/tree/addon-v3.3/firmware/addon
[addon-v3.2]: https://github.com/PunkCG2/KBStudio/tree/addon-v3.2/firmware/addon
[addon-v3.1]: https://github.com/PunkCG2/KBStudio/tree/addon-v3.1/firmware/addon
[addon-v2]: https://github.com/PunkCG2/KBStudio/tree/addon-v2/firmware/addon
[addon-v1]: https://github.com/PunkCG2/KBStudio/tree/addon-v1/firmware/addon
