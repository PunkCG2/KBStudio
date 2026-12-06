# Factory firmware analysis — Inland V83P (Hina T Susike H83 Pro)

Target: `firmware/v83p-factory-20261206-051120.bin` (SHA256 1cce12b4…bda6), WB32FQ95, flash at 0x08000000.
Code ends at 0xBDFC (48 636 bytes). Flash is 256 KB, so about 200 KB is free. Analysis was static only: nothing was run or written.

Method:
- Disassembly with `arm-none-eabi-objdump -b binary -marm -Mforce-thumb`. Ghidra (REA) maps raw ARM but does not decode Thumb correctly.
- Functions were located by matching byte runs against a symbolised upstream QMK build (`inland_v83p:via`), using `tools/scratch/match.py` and `match2.py`, and checked by reading the disassembly.

## Wireless
- Upstream QMK `inland/v83p` has no wireless code.
- The factory firmware contains the BT names "V83P-1/2/3", plus the 2.4G and battery features (Fn+Space shows the battery level).
- Replacing the firmware with an upstream build loses all of this. Patching the factory image keeps it.

## Located (observed in the disassembly)
| What | Address | Notes |
|---|---|---|
| Reset handler / crt0 | 0x080001B8 → 0x080000E0 | Main stack 0x20000000–0x400. Data at 0x20000C00–0x20000FF8 (copied from 0x0800BA04). BSS up to 0x200026B4. |
| Core allocator init | 0x08007E0C | nextmem=0x200026B8, endmem=0x20007000. Only the init refers to it: no dynamic allocation, so the region is free. |
| Bootloader magic | 0x080073E0 | Magic word 0xDEADBEEF at 0x20006FFC (end of ram0). Keep clear. |
| bootloader_jump | 0x080073CC | |
| reset_keyboard (QK_BOOT) | 0x08001BB4 | |
| Bootmagic | 0x0800353C | Scans the matrix twice. If row 0 bit 0 (Esc) is pressed: eeconfig_disable(), then bootloader_jump. Runs at boot, before the RGB task. Recovery path that does not require opening the case. |
| via_custom_value_command | 0x08005FE2 | Channel 3 goes to via_qmk_rgb_matrix_command (0x08005FBE); any other channel goes to the stub. |
| via_custom_value_command_kb (weak stub) | 0x08005F04 | `movs r3,#0xff; strb r3,[r0]; bx lr` (6 bytes). **Hook point for the protocol.** |
| rgb_matrix_config | RAM 0x20002244 | byte0 = enable(bits0-1) + mode(>>2); byte1 h; byte2 s; byte3 v; then speed. |
| rgb_matrix_get_val / get_mode | 0x08005918 / 0x08005878 | Mode count: 18 (0 = off, then 1..17). |
| rgb_matrix_task state machine | ~0x08005620 | RENDERING: `bl 0x080054B0` (render). If effect ≠ 0: `bl 0x080055D0` (indicators), then **`b.w 0x080055DC` at 0x080056B6** (indicators_advanced(&params), r0 = params). **Hook point for per-key paint.** |
| rgb_matrix_update_pwm_buffers | 0x080049C8 | Calls the driver's flush. |
| LED driver table (rgb_matrix_driver) | 0x0800B4D4 | {init 0x08005A70, set_color 0x08005BB4 (index ≤ 91, r, g, b), set_color_all 0x08005BF4, flush 0x08005A5A}. Two SNLED27351 chips at I2C 0x74 / 0x77. |
| hsv_to_rgb_impl | 0x08004368 | |
| eeprom_read_block(dst, src, len) | 0x08003DE0 | |
| eeprom_update_block(buf, addr, len) | 0x08003D50 | |
| Wear-leveling EEPROM cache | RAM 0x20001138, 2048 bytes | Logical EEPROM size 2048. |

## Inferred
- EEPROM map. **Inferred from VIA numbers, not verified in code:** 4 layers × 6 × 16 × 2 = 768 B of keymap, plus 1226 B of macros, ending at 2047. That gives keymap 54–821 and macros 822–2047. To be confirmed before choosing the colour storage.

## Patch design (proposed, not built yet)
- New code goes in free flash (e.g. 0x08010000), compiled with arm-none-eabi-gcc -mthumb -mcpu=cortex-m3, with the vendor function addresses above as linker symbols.
- Hook 1: replace the stub at 0x08005F04 with `b.w h83_via_handler(data, length)`. It implements the same channel-0 protocol as firmware-src/h83studio (INFO, COLORS, FILL, save, plus an ENABLE flag).
- Hook 2: replace `b.w 0x080055DC` at 0x080056B6 with `b.w h83_paint`. If per-key mode is enabled, it paints the 92 LEDs from the table through driver set_color, scaled by rgb_matrix_config.v, then tail-calls 0x080055DC with r0 unchanged. Caps Lock and the other indicators still draw on top.
- RAM for the live table: about 280 B in the unused heap region (e.g. 0x20006C00–0x20006E00), clear of the magic word.
- Persistence: the last ~280 B of the macro area (EEPROM 1768–2047), written with eeprom_update_block on "save". The app would then limit macros to about 946 B.
- Safety:
  - Per-key painting runs only after the app enables it (flag in EEPROM).
  - If the patch misbehaves, bootmagic (Esc held while plugging in) still reaches the bootloader and clears the EEPROM, which also clears the flag. The factory image can then be written back without opening the case.
