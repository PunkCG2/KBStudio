# Security / Seguridad

## Reporting

Please report security problems privately with GitHub's **"Report a vulnerability"** button on the repository's
Security tab, not in a public issue. Include the KBStudio version and, if relevant, the add-on version.

Reporta los problemas de seguridad en privado con el botón **"Report a vulnerability"** de la pestaña Security del
repositorio, no en un issue público.

## Scope

- **The app (KBStudio.exe).** It talks to the keyboards over USB HID and WinUSB.
  - It only installs the bundled WB32 bootloader driver, and only when the user asks (with administrator rights).
  - Imported backups and macro files are validated, and their macros are shown before they are applied, because macros
    type text and press keys.
- **The H83 firmware add-on.** It runs on the keyboard.
  - It only answers VIA custom channel 0.
  - Its memory-read command (PEEK) exists only in diagnostic builds (`-DH83_DIAG`), never in published images.

## Flashing

Flashing firmware is at your own risk. The app checks every image before writing it. Each keyboard can be recovered:
- **H83 Pro:** hold Esc while plugging it in, or use the BOOT pad under the space bar.
- **AK992:** hold Fn+Space for 3-5 seconds.
