/* Addresses inside the factory firmware (see ../factory-re-notes.md). Even addresses: the CPU is Thumb-only, so the linker emits Thumb BL/B.W to them. */
eeprom_read_block      = 0x08003DE0;  /* (void *dst, const void *src_addr, size_t len) */
eeprom_update_block    = 0x08003D50;  /* (const void *buf, void *dst_addr, size_t len) */
led_set_color          = 0x08005BB4;  /* rgb_matrix_driver.set_color(int index, uint8_t r, uint8_t g, uint8_t b) */
indicators_advanced    = 0x080055DC;  /* original target of the hooked b.w at 0x080056B6 (r0 = params) */
bootloader_jump        = 0x080073CC;
led_map_addr           = 0x0800AF7C;  /* SNLED27351 LED table: {driver (bits 0-1), r, g, b offsets} x 92 (read by set_color 0x08005BB4) */
pwm_buf_addr           = 0x20002279;  /* driver PWM buffers, 192 bytes each (set_color writes here) */
led_matrix_addr        = 0x0800BB10;  /* g_led_config.matrix_co[6][16] (255 = no LED) */
layer_state_addr       = 0x2000104E;  /* uint8 layer_state: Fn = 0x02 (Win) / 0x08 (Mac), checked live 2026-12-06 */
default_layer_state_addr = 0x2000104A; /* uint8 default_layer_state: 0x01 Win, 0x04 Mac (side switch), checked live */
dynamic_keymap_get_keycode = 0x080068E6; /* (layer, row, col) -> keycode, bounds-checked, big-endian from EEPROM 38.. */
rgb_matrix_config_addr = 0x20002244;
last_hit_tracker_addr  = 0x200019A4;  /* packed: count, x[8], y[8], index[8], uint16 tick[8] (ms since the hit) */
led_point_addr         = 0x20000D6C;  /* g_led_config.point[92] {x, y}: g_led_config (0x20000D0C) + 96 */  /* byte0: enable(bits 0-1) | mode << 2; byte3: value (brightness) */

MEMORY
{
  PATCH (rx) : ORIGIN = 0x08010000, LENGTH = 4K
  PRAM  (rw) : ORIGIN = 0x20006C00, LENGTH = 512   /* unused heap region, clear of the bootloader magic at 0x20006FFC */
}
SECTIONS
{
  .text : { KEEP(*(.h83_entry*)) *(.text*) *(.rodata*) } > PATCH
  .bss (NOLOAD) : { *(.bss*) *(COMMON) } > PRAM
  /DISCARD/ : { *(.data*) *(.ARM.exidx*) *(.comment) }
}
