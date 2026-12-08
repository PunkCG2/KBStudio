# KBStudio

[![CI](https://github.com/PunkCG2/KBStudio/actions/workflows/ci.yml/badge.svg)](https://github.com/PunkCG2/KBStudio/actions/workflows/ci.yml)
[![Firmware add-on](https://github.com/PunkCG2/KBStudio/actions/workflows/firmware.yml/badge.svg)](https://github.com/PunkCG2/KBStudio/actions/workflows/firmware.yml)
[![Release](https://img.shields.io/github/v/release/PunkCG2/KBStudio)](https://github.com/PunkCG2/KBStudio/releases/latest)
[![License: GPL-3.0](https://img.shields.io/badge/license-GPL--3.0-blue)](LICENSE)

[Español](README.es.md) · **English**

KBStudio is a native Windows app that configures two mechanical keyboards without VIA and without the
manufacturer's software. It is written in C# on .NET 10 with WPF and uses no NuGet packages in the app itself.

| Keyboard | Inside | How KBStudio talks to it |
|---|---|---|
| **Hina T Susike H83 Pro** (the same board as the **Inland V83P**) | WB32FQ95 MCU, QMK/VIA firmware, tri-mode (USB, Bluetooth, 2.4G) | VIA raw HID protocol, plus an open-source firmware add-on for the extra lighting features |
| **AJAZZ AK992** | Telink MCU, proprietary "Evision" HID protocol (no VIA) | The vendor protocol, reverse-engineered for interoperability |

The app is available in English and Spanish, with light and dark themes (gear menu, top right).

![KBStudio, Keys tab with an H83 Pro](docs/images/kbstudio-keys.png)

## Features

Both keyboards get the same tabs: **Keys**, **Lighting**, **Per-key colors**, **Macros**, **Key tester** and
**Backup**. The H83 Pro also has a **Firmware** tab. The window adapts to whatever keyboard is connected.

### Hina T Susike H83 Pro / Inland V83P

- **Keys**: remap every key and the knob on all four layers. Layers are grouped as Windows and Mac, and the active
  mode (side switch) is detected. Right-click a key for transparent / none / copy / paste. The key picker has a
  search box (English and Spanish, accent-insensitive).
- **Lighting**: the 18 factory RGB effects with colour, speed and brightness. Controls that an effect ignores are hidden.
- **Per-key colors** *(needs the firmware add-on)*: a colour for each key, key-press reactions (flash a colour,
  rainbow, or a wave from the key), Caps Lock and battery indicator styles (factory red, your colour, or hidden),
  and a highlight while Fn is held: one colour per layer, or a colour by the key's function.
- **Macros**: block editor and recorder, a macro library shared by both keyboards (`.kbmacros` files), and a
  "Used X of Y bytes" counter.
- **Key tester**: live switch-matrix view with a legend and a press log.
- **Backup**: backups inside the app, `.kbs` export and import, and VIA's JSON layout format (export and import).
- **Firmware**: read the keyboard's firmware and write firmware natively over WinUSB, with verification and
  recovery steps built in.

### AJAZZ AK992 (wired USB)

- **Keys**: remap the 99 keys, including mouse buttons (left, right, middle, back, forward) and system keys
  (power off, sleep, wake). Macro keys can run once, repeat while held, or run N times. The Fn layer lives in the
  keyboard's firmware and cannot be changed. The volume knob is handled by the keyboard.
- **Lighting**: effect, brightness, speed, direction, rainbow and colour. A **System** section toggles the Windows
  key lock and Mac mode.
- **Per-key colors**: the keyboard's three custom colour groups. Select keys, then paint.
- **Macros**: up to 16 macros, an adjustable minimum gap between events, and mouse clicks inside macros.
- **Key tester**: lights each key from what it sends to Windows, with a legend and a press log. Fn sends nothing
  on its own, so it cannot be tested.
- **Backup**: backups inside the app and `.kbs` export and import.
- **Battery level** in the status bar (experimental).

### For both keyboards

- **Undo and redo** (Ctrl+Z / Ctrl+Y, or the buttons at the top) for keys, per-key colours and saved macros.
  **Revert all** returns to the state at connection time.
- **Key tester statistics**: keys not yet tested, chatter with an adjustable threshold, and how many keys are held
  at once (rollover).
- **One window per keyboard**: if a keyboard is already open in another KBStudio window, the new window says so
  and leaves it alone. A second window can still use the other keyboard.
- **Diagnostics** (gear menu): save or copy a report, a live **HID trace** window, and a rotating log. Macro text
  and pressed keys are recorded only when **Detailed log** is on.

Some AK992 features are not yet verified on a real keyboard. See [Known limitations](docs/DETAILS.md#known-limitations-and-unverified-items).

## Download

Get `KBStudio-0.11.0-win-x64.zip` from the [GitHub Releases](https://github.com/PunkCG2/KBStudio/releases) page
(version 0.11.0). Unzip it and run `KBStudio.exe`. Nothing needs to be installed: the app is a self-contained
single-file build for Windows x64, with .NET included.

Keep the `Drivers` folder next to `KBStudio.exe`. It is used only to install the WinUSB driver for the H83 Pro's
bootloader mode.

## H83 Pro: the firmware add-on

Keys, lighting effects, macros, the key tester, backups and firmware reading and writing all work with the
H83 Pro's factory firmware. These features need the open-source **add-on v3.4** applied to your own factory
firmware:

- per-key colours and key-press reactions;
- Caps Lock and battery indicator styles;
- the Fn layer highlight, including colour by function;
- the Win/Mac state report.

**This repository does not contain the factory firmware or any full patched image.** Both contain the
manufacturer's copyrighted code. You build the patched image yourself from the firmware read from your keyboard.
The add-on adds code at `0x08010000` and redirects two existing branches to it. Bluetooth, 2.4G and the battery
code are untouched.

### What you need

- Python 3.
- `arm-none-eabi-nm` on the `PATH` (from the Arm GNU toolchain). `make_image.py` uses it to read the symbol
  addresses from `h83_patch.elf`.
- The files in [`firmware/addon/`](firmware/addon/): `make_image.py`, `h83_patch.elf` and `h83_patch.bin`.

### Steps

1. **Read your factory firmware.** The factory firmware ignores VIA's bootloader-jump command. First assign
   `QK_BOOT` to a key in the Keys tab (for example Fn+B). Press that key to enter bootloader mode. The first time,
   click **Install bootloader mode driver** in the Firmware tab. Then click **Read keyboard firmware**. The app reads
   the flash twice, checks that both reads match, and stores the image. Use the save button next to the entry to
   export it as a `.bin` file.
2. **Build the patched image.**

   ```
   python make_image.py <factory.bin> h83_patch.elf h83_patch.bin <out.bin>
   ```

   The arguments are positional: the factory image, the add-on ELF (for its symbols), the add-on binary, and the
   output path. The script aborts without writing anything if any check fails:
   - the factory image must have SHA256 `1cce12b4b144fa6a7b64859301af0d8aa0cd2bb815ded7899d0ce9fcabaebda6`;
   - the add-on must be at most 4 KB, and the area at `0x08010000` must be empty in the factory image;
   - both hook sites must hold the exact original bytes, and both branch targets must lie inside the add-on.

   On success it prints both hooks and the SHA256 of the new image. With the v3.4 files in this repository the
   result is `2bfc583ad004a33367b44159616976bab59759208ba229dde933c8e6bb7b488b`.
3. **Flash it.** In the Firmware tab, click **Import firmware…** and pick `<out.bin>`. Then click **Write to keyboard**
   on that entry.

If your factory image has a different hash, the script stops. The add-on was built and checked only against that
exact factory firmware.

## Recovery

- **H83 Pro**: hold **Esc** while plugging in the cable. This enters the bootloader and **wipes the EEPROM** (keymap,
  macros and add-on settings). As a last resort, pull the space-bar keycap only (no need to open the case) and bridge
  the **BOOT** pad under it while plugging in. In bootloader mode, write the factory image you saved in step 1.
- **AJAZZ AK992**: hold **Fn+Space** for 3 to 5 seconds to restore the factory settings.

## Building from source

Requirements: Windows and the .NET 10 SDK.

```
dotnet build H83Studio.slnx
dotnet test tests/H83Studio.Core.Tests
```

Release build (self-contained single file for win-x64):

```
dotnet publish src\H83Studio.App\H83Studio.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o release\KBStudio-<version>-win-x64
```

The version comes from `<Version>` in `src/H83Studio.App/H83Studio.App.csproj`. The project folders and namespaces
still say `H83Studio`, the app's old name. The executable is `KBStudio.exe`.

Firmware add-on (Linux or WSL, with `gcc` and the Arm GNU toolchain):

```
cd firmware/addon
gcc -std=c11 -Wall -Wextra -Werror -Wno-unused-function -I. host_test.c -o host_test && ./host_test
./build.sh                      # add-on only
./build.sh <your-factory.bin>   # also writes out/v83p-factory-perkey.bin
```

### Continuous integration

- **CI** (`.github/workflows/ci.yml`): builds the solution with warnings as errors and runs the unit tests on Windows.
- **Firmware add-on** (`firmware.yml`): runs the host test bench and builds the add-on with the Arm toolchain. It
  checks the 4 KB size limit and compares the result with the committed `h83_patch.bin`.
- **Release** (`release.yml`): on a `vX.Y.Z` tag, it tests, publishes the win-x64 package (with
  `packaging/LEEME.txt`) and attaches the zip to the GitHub Release.

See [CONTRIBUTING.md](CONTRIBUTING.md) for the rules and the release steps, and [CHANGELOG.md](CHANGELOG.md) for the
changes in each version.

### Repository layout

| Path | Contents |
|---|---|
| `H83Studio.slnx`, `src/H83Studio.App`, `src/H83Studio.Core`, `tests/H83Studio.Core.Tests` | The app (WPF front end, device and format logic, unit tests) |
| `firmware/addon/` | The H83 firmware add-on: `h83_patch.c`, `vendor.ld`, `build.sh`, `host_test.c`, `make_image.py`, and the compiled `h83_patch.bin` and `h83_patch.elf` (v3.4) |
| `firmware/qmk-keymap/` | An earlier QMK keymap for `inland/v83p` (GPL, QMK) |
| `definition/h83pro.json` | A VIA definition for the H83 Pro |
| `docs/` | The AK992 protocol notes (Spanish), `factory-re-notes.md`, the analysis report, the feature-ideas review, and [DETAILS.md](docs/DETAILS.md) |
| `tools/` | Helper scripts: `probe.ps1` with `ViaProbe.cs`, `select-tab.ps1`, `capture-window.ps1`, `make-icon.ps1` |
| `packaging/` | `LEEME.txt` included in the release zip |
| `.github/` | Workflows (CI, firmware add-on, release), Dependabot, and issue and pull request templates |

## Where the app keeps its data

Everything lives in `%AppData%\KBStudio`:

- saved firmware images and backups (`ak992-backups` for the AK992);
- effect and macro names, and the macro library;
- the app's copy of the AK992 keys and macros (the keyboard cannot report them back);
- language, theme and settings (`settings.json`), and the logs (`logs`).

If you used the app under its old name, `%AppData%\H83Studio` is moved there on the first start.

## More detail

[docs/DETAILS.md](docs/DETAILS.md) covers the architecture, the add-on design, the AK992 protocol, testing, known
limitations and the project history.

## Security

See [SECURITY.md](SECURITY.md) for how to report a problem privately.

## License and disclaimer

KBStudio is licensed under the **GNU General Public License v3.0** (GPL-3.0); this covers the whole repository.
The WB32 WinUSB driver in `src/H83Studio.App/Drivers/wb32` comes unchanged from WestberryTech's
`wb32-dfu-updater` and is licensed under Apache-2.0.

This is an unofficial project. It is not affiliated with or endorsed by Inland, Hina, Susike, AJAZZ, WestberryTech
or VIA. All product names belong to their owners. **Flashing firmware is at your own risk.** The AK992 protocol was
reverse-engineered for interoperability only.
