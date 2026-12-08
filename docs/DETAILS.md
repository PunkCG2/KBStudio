# KBStudio: detailed documentation

[Español](DETALLES.md) · **English** · [Back to the README](../README.md)

This document describes how KBStudio works inside, how the H83 Pro firmware add-on is built, what is known about
the AJAZZ AK992 protocol, how the project is tested, and what is still unverified. It describes version 0.11.0 and
add-on v3.4.

- [Architecture](#architecture)
- [H83 Pro](#h83-pro)
- [AJAZZ AK992](#ajazz-ak992)
- [Features in 0.11.0](#features-in-0110)
- [Testing](#testing)
- [Known limitations and unverified items](#known-limitations-and-unverified-items)
- [Project history](#project-history)
- [Other documents](#other-documents)

---

## Architecture

### App and Core

The solution `H83Studio.slnx` has two projects and one test project. The folder and namespace names (`H83Studio.*`)
come from the app's old name. The executable is `KBStudio.exe`.

| Project | Target | Role |
|---|---|---|
| `src/H83Studio.Core` | `net10.0` (no WPF) | Everything that can be tested without a window: HID transport, the VIA client, the AK992 protocol, firmware image checks and the WB32 bootloader protocol, keycodes, macros, lighting maths, backups and file formats, the key tester counters, the undo stack, diagnostics and the texts (`L.cs`). |
| `src/H83Studio.App` | `net10.0-windows` (WPF) | The window and its panels, the stores under `%AppData%\KBStudio`, settings, themes, Raw Input for the AK992 tester, and the flashing UI. |
| `tests/H83Studio.Core.Tests` | `net10.0` | xUnit tests for Core. |

The app has no NuGet dependencies. The test project uses xUnit, the .NET test SDK and coverlet.

Main areas of Core:

- `Hid/`: `RawHidDevice` (overlapped raw HID with timeouts), `HidReportChannel` (fixed-size report exchange,
  mockable in tests), `SupportedKeyboard` (the list of models), `KeyboardLock` (one instance per keyboard),
  `ScanCodes`.
- `Via/`: `ViaClient` (VIA protocol 12) and `ViaLayoutFile` (VIA's JSON layout format).
- `KeyboardSession.cs`: the H83 session (see below).
- `Ajazz/`: `Ak992Protocol`, `Ak992Device`, `Ak992Keymap`, `Ak992Layout`, `Ak992Lighting`, `Ak992CustomColors`,
  `Ak992Macros`, `Ak992Backup`, `Ak992KeyFinder`, `Ak992Status`.
- `Firmware/`: `FirmwareImage` (load and check `.bin` and Intel `.hex`), `Wb32Bootloader` (ROM bootloader protocol),
  `WinUsbDevice`.
- `Lighting/`, `Macros/`, `Keycodes/`, `Tester/`, `Undo/`, `Diagnostics/`, `KbsFile.cs`.

The App splits `MainWindow` into partial classes by area (`MainWindow.Keymap.cs`, `.Lighting.cs`, `.Macros.cs`,
`.Tester.cs`, `.Backup.cs`, `.Undo.cs`, `.Diagnostics.cs`, `.Settings.cs` and the `Ak992` ones). The AK992 tabs are
separate controls under `Controls/` (`Ak992KeysPanel`, `Ak992LightingPanel`, `Ak992ColorsPanel`, `Ak992TesterPanel`,
`Ak992BackupPanel`). The macro editor (`MacroEditor`) is shared by both keyboards.

### Sessions and the adaptive window

`SupportedKeyboard` lists the two models and the HID collection that identifies each one:

| Model | VID:PID | Usage page / usage |
|---|---|---|
| H83 Pro (Inland V83P) | `FFFE:001B` | `0xFF60` / `0x61` (VIA raw HID) |
| AJAZZ AK992 | `320F:50C2` | `0xFF1C` / `0x92` (interface MI_01) |

When a keyboard is found, the app opens a session for it: `KeyboardSession` (over `ViaClient`) for the H83,
`Ak992Device` for the AK992. The window then shows the matching set of tabs:

- H83 Pro connected: all H83 tabs.
- H83 in bootloader mode, or a firmware write pending: only the Firmware tab.
- AK992 connected: the AK992 tabs.
- Nothing connected: a "connect a compatible keyboard" screen.

### HID layer

All H83 traffic goes through `RawHidDevice.Transact`, and all AK992 traffic goes through `Ak992Device.Transact`.
These two choke points are also where diagnostics are recorded.

Windows delivers every input report to every open handle. If another tool talks to the H83 at the same time, its
replies arrive in KBStudio too. `RawHidDevice` therefore accepts only a reply that echoes the command byte (or VIA's
`0xFF` "unhandled"). It skips up to 8 other reports and then fails with a message that another application may be
using the keyboard.

### One instance per keyboard

`KeyboardLock` takes a named mutex `Local\KBStudio.Device.<VID>-<PID>` while a session is open on a keyboard. A second
KBStudio window that finds the mutex taken tells the user and does not touch that keyboard. It can still open the
other keyboard. If the process holding the mutex dies, the mutex is abandoned and the next instance takes it.
Firmware work uses a separate mutex, `Local\H83Studio.Bootloader` (its name was kept after the rename).

### Diagnostics

- `HidTrace` receives one entry per device transaction and per app event (connect, disconnect, flash, errors).
- `RotatingLog` writes the entries to `%AppData%\KBStudio\logs`, about 1 MB per file, 5 files.
- The gear menu has **HID trace** (a live window), a diagnostics report that can be saved or copied, and the
  **Detailed log** setting.
- Privacy: macro text, the key matrix and payload bytes are never recorded unless **Detailed log** is on. Exception
  messages have quoted text hidden in the same way.

### Files

The app writes its files under `%AppData%\KBStudio` (`firmware`, `backups`, `ak992-backups`, `ak992-keymap.json`,
`ak992-macros.json`, `macro-library.json`, `settings.json`, `logs`, `error.log`, and `flash-incomplete.json` while a
firmware write is unfinished). Writes go through `DurableFile`. On the first start after the rename, `AppFiles` moves
`%AppData%\H83Studio` to the new folder, or keeps using the old one if the move fails.

---

## H83 Pro

### Hardware facts

- USB product "V83P", VID `0xFFFE`, PID `0x001B`. VIA raw HID on usage page `0xFF60`, protocol 12. The keyboard is not
  in VIA's supported list; `definition/h83pro.json` is a VIA definition for it.
- MCU WB32FQ95: 256 KB flash at `0x08000000`, 36 KB SRAM. An erased flash page reads `0x00`.
- ROM bootloader on USB `342D:DFA0`, used through WinUSB with WestberryTech's driver.
- Tri-mode: Bluetooth (three hosts), 2.4G and a battery. Upstream QMK `inland/v83p` has no wireless code, so
  replacing the factory firmware with an upstream build loses all of it. KBStudio only ever patches the factory image.
- A side switch selects Windows or Mac: base layer 0 = Windows, base layer 2 = Mac; Fn gives layer 1 or 3.

### How KBStudio uses VIA

`ViaClient` implements the VIA protocol 12 commands the app needs: protocol version, dynamic keymap (keys and
encoder), macro buffer, the switch matrix for the key tester, lighting through VIA custom channel 3 (the factory
RGB matrix menu), and custom channel 0 for the add-on. The macro buffer is written only up to the usable size, so
bytes after it (where the add-on keeps its settings) are never touched.

The factory firmware does not honour VIA's bootloader-jump command (`0x0B`). To reach the bootloader, assign
`QK_BOOT` to a key, or use the recovery paths below.

### The firmware add-on (v3.4)

The add-on is a small C program (`firmware/addon/h83_patch.c`) that runs inside the unchanged factory firmware.
It is compiled with `arm-none-eabi-gcc -mcpu=cortex-m3 -mthumb -Os -ffreestanding -nostdlib` against
`vendor.ld`, which gives the addresses of the factory functions and RAM it uses. It has no `.data` section and no
libc. The v3.4 binary is 2,698 bytes; the area reserved for it is 4 KB.

The factory firmware was analysed statically (disassembly, plus byte-pattern matching against a symbolised upstream
QMK build). Nothing was executed to find these addresses. See `docs/factory-re-notes.md`.

#### Placement and hooks

- Code at `0x08010000` (free flash; the factory code ends at `0xBDFC`).
- Variables in 512 bytes of unused heap at `0x20006C00`, clear of the bootloader magic word at `0x20006FFC`.
  This RAM is not zeroed at boot, so a token derived from the store's address proves the copy was loaded during
  the current power cycle.
- Two existing branches are redirected:

| Address | Original | Redirected to | Purpose |
|---|---|---|---|
| `0x08005F04` | the weak stub `via_custom_value_command_kb` (`movs r3,#0xff; strb r3,[r0]; bx lr`) | `h83_via` (`b.w` + `nop`) | VIA custom channel 0 |
| `0x080056B6` | `b.w indicators_advanced` at the end of the RGB rendering state | `h83_paint` | Per-key painting |

#### Per-pass painting

The factory RGB task renders the 92 LEDs in 5 passes of 19 LEDs. After each pass it calls `indicators_advanced`,
which draws the factory indicators for that pass. `h83_paint` reads the pass number from the same parameter block
and paints only that pass's LEDs, in this order:

1. Per-key colours and the key-press reaction (if per-key colours are enabled), scaled by the global brightness.
2. The Fn layer scheme (if a layer above the base layer is held).
3. The original `indicators_advanced`, so the factory indicators (Caps Lock, battery, Win lock, wireless) still draw
   on top.
4. If the user chose another style, the Caps Lock (LED 44) and battery (LED 75, under the space bar) indicators are
   restyled. The add-on compares the LED before and after step 3. It changes it only if the factory code just drew
   it in pure red (or black, the off half of a blink).

Add-on v1 painted all 92 LEDs on every pass. Later passes then painted over indicators the factory code had already
drawn. Per-pass painting fixes this.

Reactions use the factory firmware's record of the last 8 key presses: mode 1 flashes a colour on the pressed key,
mode 2 sweeps the key's hue (rainbow), and mode 3 draws a ring that grows from the pressed key (wave).

#### EEPROM store

- Store version 3 sits at EEPROM offset 1736 and uses 307 of the 312 bytes reserved there (1736 to 2047). That space is
  the end of the VIA macro area, so with the add-on the macro area is 914 bytes (822 to 1735) instead of 1226.
- Layout: magic `H83` and version (4 bytes), enable flag, reaction (mode, hue, saturation, speed), 92 × HSV, Caps Lock
  indicator (mode, h, s, v), battery indicator (mode, h, s, v), layer mode, dim level, and 4 × layer HSV.
- Changes are live in RAM. They are written to EEPROM only on VIA's custom "save" command on channel 0.
- Migration on first load: a version 2 store (293 bytes at 1752) keeps everything and gets default layer settings. A
  version 1 store (285 bytes at 1760) also gets default indicator settings. With no valid store (first start, or
  after an EEPROM wipe), per-key colours are off and every key is white.

#### VIA custom channel 0

Commands are VIA's custom set (`0x07`), get (`0x08`) and save (`0x09`) on channel 0. Any other channel is answered as
unhandled, as the factory stub did. The app uses the same numbers (`PerKeyValue` in Core).

| Value id | Name | Direction | Data |
|---|---|---|---|
| `0x01` | INFO | get | store version (3), LED count (92), enabled, kind `'F'` (factory patch), macro bytes (high, low), features |
| `0x02` | COLORS | get / set | start, count (up to 9), then H, S, V per LED |
| `0x03` | FILL | set | H, S, V for every LED |
| `0x04` | ENABLE | set | 0 or 1 |
| `0x05` | REACTION | get / set | mode 0-3 (none, flash, rainbow, wave), H, S, speed |
| `0x06` | INDICATORS | get / set | Caps Lock mode, H, S, V, then battery mode, H, S, V; mode 0 = factory red, 1 = custom colour, 2 = hidden |
| `0x07` | LAYERS | get / set | `layer_mode`, dim, then H, S, V for layers 0-3 |
| `0x08` | STATE | get | `layer_state`, `default_layer_state` (held layers and the Win/Mac switch) |
| `0x7E` | PEEK | get | SRAM read; compiled only with `-DH83_DIAG`, not in the released binary |
| `0x7F` | BOOTLOADER | set | the word `BOOT`; jumps to the bootloader (KBStudio 0.11.0 does not send it) |

Malformed set requests (out-of-range LEDs, unknown modes) are refused and change nothing.

**INFO features byte** (byte 6): bit 0 = colour by function (`layer_mode` 2) is supported. Add-on v3.1 leaves this
byte as the host sent it (0). The app reads it to decide whether to offer the "by function" mode.

**`layer_mode`**:

- 0: off.
- 1: while a layer above the base layer is held, keys that do something on that layer take that layer's colour.
  The other keys are dimmed.
- 2: the same keys take a fixed colour by the kind of function their keycode has (add-on 3.2 and later).

A key "does something" when its keycode on the held layer is not `KC_NO` or `KC_TRNS`.

#### Colour-by-function palette (`layer_mode` 2)

The colour has full saturation and the global brightness. Hues are on QMK's 0-255 scale. The table is
`key_type_hs` in the add-on and must match `PerKeyEditor.LayerTypeColors` in the app.

| Kind of keycode | Colour | Hue |
|---|---|---|
| Everything else (letters, F keys, navigation) | white | (saturation 0) |
| Media and system (volume, play, screen brightness) | green | 85 |
| Mouse keys | yellow | 43 |
| Shortcuts with modifiers, mod-tap, one-shot mods | orange | 21 |
| Layer keys (MO, TG, TO, LT, LM, DF, OSL, TT) | violet | 191 |
| Macros | magenta | 213 |
| Lighting | cyan | 128 |
| Factory keys (Bluetooth, 2.4G, battery) | blue | 160 |
| Bootloader, reboot, debug, clear EEPROM | red | 0 |

### Native WinUSB flashing

The Firmware tab replaces WestberryTech's command-line tool. `Wb32Bootloader` is a port of the protocol used by
`wb32-dfu-updater` (Apache-2.0). It works in 256-byte pages and never touches read protection, option bytes or chip
erase. The driver for bootloader mode is installed from `Drivers\wb32` next to the executable.

Safety measures, as implemented in `FirmwarePanel` and `Wb32Bootloader`:

- **Image checks**: an image is written only if it is trusted and compatible: its size fits, its stack pointer and
  vectors are valid, and it identifies itself as this keyboard (USB `FFFE:001B` and "V83P"). A missing raw HID
  interface is only a warning. The factory image's SHA256 is listed as known good.
- **Device checks**: the chip must answer as a WB32FQ95. Its current firmware must identify as this keyboard, or be
  a partial write between the journal's backup and target. Anything else needs the user to type `H83`.
- **Before any change**: the flash is read twice and the two reads must match. A durable backup of the current
  flash is saved and re-read from disk. A self-test erases, programs, verifies and restores a blank page outside the
  firmware. A journal with hashes is written.
- **The write**: only pages that differ are written. Page 0 (the vector table) is erased first and programmed last.
  Each page is erased, programmed and read back, with up to 3 attempts and resynchronisation between tries. The whole
  flash is verified at the end.
- **Interrupted writes**: while a journal exists, the app does not offer to leave bootloader mode. It offers retry,
  restore the previous copy, or check the memory. The journal is removed only after a read-back shows the flash
  holds the target or the backup.
- **Leaving bootloader mode**: the app first reads the flash and refuses to boot anything that is not a valid
  firmware for this keyboard.
- **Environment**: the PC is kept awake and shutdown is held during a write. Only one instance can flash at a time.
- **Driver install**: the elevated script copies the driver package into a new folder that only Administrators and
  SYSTEM can write to. It checks the package's SHA256 there before installing.
- **Backups**: entering bootloader mode from the app first saves a configuration backup.

### Recovery

- **Esc held while plugging in**: the factory firmware's bootmagic jumps to the bootloader and **wipes the EEPROM**
  (keymap, macros and the add-on store). This works as long as the firmware still boots far enough to scan the matrix.
- **BOOT pad**: under the space-bar keycap. Pull that keycap only (the case does not need opening) and bridge the
  pad while plugging in.
- In bootloader mode, write the factory image saved from your keyboard.

---

## AJAZZ AK992

### Protocol summary

The protocol was recovered by static analysis of the vendor's configuration program and its data files, then
checked with read-only probes and a few writes on a real keyboard. The full notes, in Spanish, are in
`docs/ak992-protocol.md`.

- USB `320F:50C2`, manufacturer string "Telink". There is no VIA interface.
- Commands go over interface MI_01, collection COL04 (vendor page `0xFF1C`, usage `0x92`), as 64-byte reports with
  report ID `0x04`.
- **Frame**: byte 0 = report ID; bytes 1-2 = checksum; byte 3 = command; byte 4 = data length of this block; bytes
  5-6 = offset (little-endian); byte 7 = 0; bytes 8-63 = data.
- **Checksum**: the 16-bit unsigned sum of bytes 3 to 63, stored little-endian in bytes 1-2.
- **Reply**: echoes the request header; data starts at byte 8. A status of `0xFF` or `0xFE` in byte 7 is an error.
- Long transfers use 56-byte blocks. Most writes are wrapped in a session: `0x01` (begin) … `0x02` (end).
- **Info** (`0x03`): 128 key slots, and macro space of 24 × 128 = 3072 bytes.

### Command whitelist

`Ak992Protocol.BuildPacket` refuses any command that is not in `AllowedCommands`:

| Command | Use |
|---|---|
| `0x01` / `0x02` | begin / end of a write session |
| `0x03` | device info |
| `0x05` / `0x06` | read / write the lighting and system record |
| `0x07` / `0x09` | read / write the keymap |
| `0x0A` / `0x0B` | read / write per-key colours |
| `0x15` | write the macro blob |
| `0x1B` | read one byte per key slot (meaning unclear) |
| `0x1A` | read the 6-byte status record; allowed only as a 6-byte read at offset 0 |

**Never sent**: `0x0D` (factory reset: it wipes keymap, lighting and macros), `0x17` (used by the vendor program only
for its mouse) and `0x1C` (meaning unknown). They are absent from the whitelist on purpose. The vendor package also
contains a firmware updater whose name refers to a different chip; KBStudio never runs it.

### The app keeps its own copies

The keyboard cannot report back what was written:

- Command `0x07` always returns the factory keymap, never what `0x09` wrote.
- Macros cannot be read at all.

KBStudio therefore keeps the last keymap and macros it wrote in `%AppData%\KBStudio\ak992-keymap.json` and
`ak992-macros.json`. These files are the only copy of that configuration on the PC. Back them up with the Backup tab
(`.kbs`).

### Keymap

- 3 bytes per slot: `[type, b1, b2]`. Written with `0x01`, then `0x09` in 56-byte chunks, then `0x02`.
- `Ak992Layout` maps the 99 physical keys to their slots. It was taken from the vendor program's skin, and the
  drawing positions follow the user manual's line drawing. The volume knob is not part of the keymap.
- Types the app writes: `0x20` keyboard key (b1 = modifier mask, b2 = HID usage), `0x30` media (Consumer usage),
  `0x10` mouse button, `0x40` system (power off, sleep, wake), `0x70` / `0x71` macro.
- Macro key modes: `70 i 00` runs once; `70 i 03` repeats while the key is held; `71 i N` runs N times.
- There is no layer field in the protocol. The Fn combinations live in the firmware and cannot be edited.

### Lighting record

- 29 bytes (`0x1D`) per profile, at offset `profile × 0x1D`. Byte 0 of the area is the active profile.
- Read with `0x05` (no session). This reflects the live state, including changes made with Fn on the keyboard.
- Written with `0x01`, `0x06`, `0x02`; the app debounces writes by 250 ms.
- The app edits bytes 1-8 (mode, brightness 0-4, speed 0-4 stored inverted, direction, rainbow, R, G, B), byte
  `0x19` (custom colour group) and the two system flags below. Every other byte is written back as it was read.
- The colour picker is hidden for modes that use their own colours. The speed and direction controls appear only for
  the modes that use them.

### Per-key colour groups

- Three groups (on the keyboard: Fn+1/2/3), each holding RGB for every keymap slot. The groups are `0x180` bytes apart.
- Read with `0x0A` and written with `0x0B`, without a `0x01`/`0x02` session, as the vendor program does.
- The groups are shown in custom mode `0x13`. The keyboard loads the group only when it **enters** that mode. To switch
  groups, the app therefore writes the previous effect first, then mode `0x13` with the new group.

### Macros blob

- One blob, written from offset 0 with `0x15` inside a `0x01`/`0x02` session; 16 macro slots in KBStudio.
- Header: magic `AA 55`, total length, macro count, reserved bytes, then one offset per macro.
- Each macro: event count, two reserved bytes (written as 0), then 4-byte events: 16-bit delay in ms, type (with
  `0x80` added for "down"), code. Type `0x0A` = key (HID usage), `0x09` = modifier mask.
- The macro text is compiled by `Ak992Macros`: US-layout characters, keys and modifiers. The minimum gap between
  events is adjustable from 1 to 255 ms (10 ms by default). "Wait" blocks are kept.
- Mouse clicks inside macros (0.11.0): type 1 (plus 0x80 when pressed) with the button mask as code. Verified on the
  keyboard on 2026-12-08.

### System flags and battery (0.11.0)

- **Windows key lock**: byte `0x15` of the lighting record (`WinFlag`).
- **Mac mode**: byte `0x1B` of the lighting record (`MacMode`). This is a byte offset in the record, not command `0x1B`.
- Both use **0x00 = off and 0xFF = on** (verified on 2026-12-08: Fn+left Win and Fn+A/Fn+S change them, and writing
  them from the app locks the Windows key at once and is kept by the keyboard). Byte `0x14` reads 0xFF in every state.
  If the keyboard reports another value, the app shows it as unknown and leaves it alone.
- **Battery** (experimental): command `0x1A` returns a 6-byte record; over the cable it read `64 02 00 00 00 00`.
  KBStudio shows byte 0 (0x64 = 100) as the battery level. Byte 1 (2) is probably the connection mode. The keyboard's
  own battery display (Fn+Backspace) shows nothing over the cable, so the level is not cross-checked yet.

---

## Features in 0.11.0

The 0.11.0 release added eleven improvements plus undo. The codes refer to `docs/ideas-consolidado.md`.

| Code | Feature | Keyboards |
|---|---|---|
| C2 | **Undo, redo and "Revert all"** for keys (and the H83 knob), per-key colours and saved macros. `UndoStack` holds whole snapshots of an area with a label for each step. Rapid edits of the same thing (for example a colour drag) merge into one step within 2 s. A step moves to the other history only after the write to the keyboard succeeded. | both |
| C3 | **One window per keyboard** (`KeyboardLock`). | both |
| C8 | **Diagnostics**: rotating log, saved or copied report, live HID trace, "Detailed log" setting. | both |
| C6 | **Backup tab for the AK992** and the shared `.kbs` format: a versioned JSON envelope (`kbstudio-backup`, version 1, model `h83pro` or `ak992`). Files for another model, newer versions and malformed payloads are refused. | both |
| C20 | **VIA JSON import and export**: layers, knob and macros. VIA's file has no per-key colours. Imported macros are shown for review before restoring. | H83 |
| C10 | **Mouse buttons** (type `0x10`) and **system keys** (type `0x40`) in the key picker. | AK992 |
| C14 | **Search in the key picker** (Spanish and English, accent-insensitive). | both |
| C15 | **Macro library** (`.kbmacros`, shared by both keyboards), "Used X of Y bytes", an adjustable minimum gap and mouse clicks in AK992 macros. | both |
| C1 | **System section** in Lighting: Windows key lock (`0x15`) and Mac mode (`0x1B`). | AK992 |
| C13 | **Battery level** in the status bar, read-only through `0x1A` (experimental). | AK992 |
| C21 | **Key tester statistics** (`KeyTestSession`): untested keys, chatter with an adjustable threshold (5-100 ms), current and highest rollover. | both |
| — | **Colour by function** for the Fn highlight (`layer_mode` 2). Needs add-on 3.2 or later; 3.4 recommended. | H83 |

Backups imported from another PC are reviewed before they are restored: the app lists every non-empty macro and every
key that runs a macro, enters the bootloader or wipes the keyboard's settings.

---

## Testing

- **App**: 311 unit tests in `tests/H83Studio.Core.Tests` (xUnit). They cover the VIA and AK992 encodings, keycodes
  and the picker search, macros and the macro library, per-key data, backups and file formats, firmware image checks,
  the key tester counters, undo and diagnostics. Run them with `dotnet test tests/H83Studio.Core.Tests`.
- **Add-on**: `firmware/addon/host_test.c` compiles `h83_patch.c` on the PC with fake vendor functions, a fake LED
  driver, a fake keymap and a fake EEPROM. It runs 71 checks, covering:
  - per-pass painting and the factory indicators drawn on top;
  - the reactions and indicator styles;
  - both layer modes and the colour-by-function palette;
  - the custom channel 0 protocol and its refusals;
  - saving and reloading, and the migrations from store versions 1 and 2.

  Build it with any host C compiler, for example `cc host_test.c -o host_test`.
- **On the keyboards**: most features were also checked by hand on real keyboards. The items that were not are listed
  in the next section.
- **Continuous integration**: GitHub Actions runs on every push and pull request.
  - `ci.yml` builds the solution with warnings as errors and runs the unit tests on Windows.
  - `firmware.yml` runs the host test bench and builds the add-on with the Arm toolchain (14.2.Rel1), within the
    4 KB limit.
  - `release.yml` publishes the win-x64 package for a `vX.Y.Z` tag and attaches it to the GitHub Release.

---

## Known limitations and unverified items

- **AK992 "Create backup"**: reported once as saving nothing; it could not be reproduced on 2026-12-08 (the backup is
  saved and listed). The panel now logs and shows any exception. Note that "Exportar estado actual…" only writes a
  `.kbs` file and does not add an entry to the list.
- **AK992, not yet tested on the keyboard**: the system key types (power off, sleep, wake) and the battery level read
  wirelessly. Mouse keys and mouse steps in macros were verified on 2026-12-08.
- **AK992 Fn key**: it sends nothing on its own, so the key tester cannot show it, and the Fn layer cannot be edited.
- **H83 key tester chatter**: the app polls the switch matrix over VIA every 40 ms, so chatter shorter than that cannot
  be seen.
- **H83 bootloader-mode view**: the window that shows only the Firmware tab while the keyboard is in bootloader mode has
  not been verified live.
- **VIA JSON import**: it was written from the file format and has not been tested with a file saved by VIA itself.
  Known gaps: how VIA escapes literal braces in macros, characters outside printable ASCII, and keycode names newer than
  the app's catalog. A macro or key the app cannot parse makes it refuse the whole file instead of dropping it.
- **Add-on bootloader command**: the add-on answers `0x7F` "BOOT", but the app's "Enter bootloader mode" button sends
  VIA's `0x0B`, which the factory firmware ignores. Use a `QK_BOOT` key.
- **Factory firmware version**: `make_image.py` accepts exactly one factory image (SHA256 `1cce12b4…bda6`). Other factory
  versions are not supported.
- **Two instances**: two copies of the app on one H83 used to corrupt each other's replies. 0.11.0 prevents this with
  the per-keyboard lock, but other programs (VIA web, the vendor software) can still interfere while KBStudio is open.

---

## Project history

1. **H83 Studio**: a native WPF replacement for VIA for the H83 Pro: keys, lighting, macros with a block editor and
   recorder, key tester, backups and native WinUSB flashing. An independent review (security, performance,
   simplification) followed; the report is `docs/analysis-2026-12-06.md`.
2. **Add-on v1**: per-key colours and key-press reactions, added to the factory firmware. It painted every LED on every
   pass, which hid the factory indicators.
3. **Add-on v2**: Caps Lock and battery indicator styles (store moved, migration from v1).
4. **Add-on v3 / v3.1**: the Fn layer colour scheme, the Win/Mac state report and per-pass painting (store v3 at 1736,
   migration from v1 and v2).
5. **Add-on v3.2**: colour by function (`layer_mode` 2) and the INFO features byte. No change to the store layout.
6. **Add-on v3.3**: layer keys shown in violet and lighting keys in cyan.
7. **Add-on v3.4**: lighting keys are always highlighted. Versions 3.2 and 3.3 hid the effect, hue, saturation and speed
   keys while per-key colours were on; v3.4 drops that rule.
8. **Rename to KBStudio**: new executable name, window title and texts. Data moved to `%AppData%\KBStudio`.
9. **AJAZZ AK992 support**: the adaptive window, then the Keys, Lighting, Per-key colors and Macros tabs, each checked
   on the real keyboard.
10. **0.10.0**: English, light and dark themes, the AK992 drawn from the manual, the AK992 key tester, a legend and
    press log in the key tester, and right-click menus on keys.
11. **0.11.0**: the eleven improvements and undo listed above.

---

## Other documents

- `docs/factory-re-notes.md`: addresses found in the H83 factory firmware and the original patch design.
- `docs/ak992-protocol.md`: the full AK992 protocol notes (Spanish).
- `docs/analysis-2026-12-06.md`: the independent review report (Spanish).
- `docs/ideas-consolidado.md`: the feature-ideas review with the decision for each idea (Spanish).
