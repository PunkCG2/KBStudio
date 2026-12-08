# Notices / Avisos

KBStudio is licensed under the GNU General Public License v3.0 (see `LICENSE`).
It is an unofficial project, not affiliated with or endorsed by Inland, Hina, Susike, AJAZZ, WestberryTech, the VIA
project or QMK. Product names are used only to identify the supported hardware.

KBStudio se distribuye bajo la GNU General Public License v3.0 (ver `LICENSE`). Es un proyecto no oficial, sin relación
con Inland, Hina, Susike, AJAZZ, WestberryTech, el proyecto VIA ni QMK.

## Third-party material / Material de terceros

- `src/H83Studio.App/Drivers/wb32/`: WinUSB driver package for the WestberryTech WB32 ROM bootloader, taken unchanged
  from [WestberryTech/wb32-dfu-updater](https://github.com/WestberryTech/wb32-dfu-updater) (Apache-2.0). It includes
  Microsoft's WinUSB/WDF co-installers as shipped in that package.
- `src/H83Studio.Core/Resources/keycodes.json`: keycode catalog in the format of the VIA app (GPL-3.0).
- `firmware/qmk-keymap/`: keymap for QMK's `inland/v83p` keyboard (QMK is GPL-2.0-or-later).

## Firmware

This repository does **not** contain the H83 Pro factory firmware or any full firmware image, because those contain the
manufacturer's code. It only contains the open-source add-on (`firmware/addon/`), which `make_image.py` applies to the
factory image that each user reads from their own keyboard.

Este repositorio **no** incluye el firmware de fábrica del H83 Pro ni imágenes completas, porque contienen código del
fabricante. Solo incluye el add-on de código abierto (`firmware/addon/`), que `make_image.py` aplica a la imagen de
fábrica que cada usuario lee de su propio teclado.

## Reverse engineering

The AK992 protocol notes (`docs/ak992-protocol.md`) and the factory firmware notes (`docs/factory-re-notes.md`) were
written for interoperability. They describe behaviour and addresses; they do not contain vendor code.

Flashing firmware and writing to keyboards is at your own risk. / Flashear firmware y escribir en los teclados es bajo tu
propia responsabilidad.
