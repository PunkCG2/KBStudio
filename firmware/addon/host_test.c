// Host-side test bench for h83_patch.c: fakes the vendor functions/RAM and checks the painting and protocol logic.
#include <stdio.h>
#include <string.h>
#include <stdint.h>
#include <stdlib.h>

volatile uint8_t rgb_matrix_config_addr[8];
volatile uint8_t last_hit_tracker_addr[41];
volatile uint8_t led_point_addr[92 * 2];
const uint8_t led_map_addr[92 * 4] = { // two drivers, 46 LEDs each, distinct offsets like the real table
    0, 0, 64, 128, 0, 1, 65, 129, 0, 2, 66, 130, 0, 3, 67, 131, 0, 4, 68, 132, 0, 5, 69, 133, 0, 6, 70, 134, 0, 7, 71, 135, 0, 8, 72, 136, 0, 9, 73, 137, 0, 10, 74, 138, 0, 11, 75, 139, 0, 12, 76, 140, 0, 13, 77, 141, 0, 14, 78, 142, 0, 15, 79, 143, 0, 16, 80, 144, 0, 17, 81, 145, 0, 18, 82, 146, 0, 19, 83, 147, 0, 20, 84, 148, 0, 21, 85, 149, 0, 22, 86, 150, 0, 23, 87, 151, 0, 24, 88, 152, 0, 25, 89, 153, 0, 26, 90, 154, 0, 27, 91, 155, 0, 28, 92, 156, 0, 29, 93, 157, 0, 30, 94, 158, 0, 31, 95, 159, 0, 32, 96, 160, 0, 33, 97, 161, 0, 34, 98, 162, 0, 35, 99, 163, 0, 36, 100, 164, 0, 37, 101, 165, 0, 38, 102, 166, 0, 39, 103, 167, 0, 40, 104, 168, 0, 41, 105, 169, 0, 42, 106, 170, 0, 43, 107, 171, 0, 44, 108, 172, 0, 45, 109, 173, 1, 0, 64, 128, 1, 1, 65, 129, 1, 2, 66, 130, 1, 3, 67, 131, 1, 4, 68, 132, 1, 5, 69, 133, 1, 6, 70, 134, 1, 7, 71, 135, 1, 8, 72, 136, 1, 9, 73, 137, 1, 10, 74, 138, 1, 11, 75, 139, 1, 12, 76, 140, 1, 13, 77, 141, 1, 14, 78, 142, 1, 15, 79, 143, 1, 16, 80, 144, 1, 17, 81, 145, 1, 18, 82, 146, 1, 19, 83, 147, 1, 20, 84, 148, 1, 21, 85, 149, 1, 22, 86, 150, 1, 23, 87, 151, 1, 24, 88, 152, 1, 25, 89, 153, 1, 26, 90, 154, 1, 27, 91, 155, 1, 28, 92, 156, 1, 29, 93, 157, 1, 30, 94, 158, 1, 31, 95, 159, 1, 32, 96, 160, 1, 33, 97, 161, 1, 34, 98, 162, 1, 35, 99, 163, 1, 36, 100, 164, 1, 37, 101, 165, 1, 38, 102, 166, 1, 39, 103, 167, 1, 40, 104, 168, 1, 41, 105, 169, 1, 42, 106, 170, 1, 43, 107, 171, 1, 44, 108, 172, 1, 45, 109, 173 };
volatile uint8_t pwm_buf_addr[2 * 192];
const uint8_t led_matrix_addr[96] = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 255, 255, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 255, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 255, 43, 44, 45, 46, 47, 48, 49, 50, 51, 52, 53, 54, 55, 255, 56, 255, 57, 58, 59, 60, 61, 62, 63, 64, 65, 66, 67, 68, 255, 255, 69, 70, 71, 72, 73, 74, 255, 255, 75, 255, 255, 255, 76, 77, 78, 255, 79, 80, 81 };
volatile uint8_t layer_state_addr[1], default_layer_state_addr[1];
static uint16_t keymap[4][6][16];
uint16_t dynamic_keymap_get_keycode(uint8_t layer, uint8_t row, uint8_t col) {
    if (layer > 3 || row > 5 || col > 15) { printf("FAIL keymap index\n"); exit(1); }
    return keymap[layer][row][col];
}
static int caps_on, space_state; // fake factory indicator state: space 0 none, 1 red (charging), 2 black (blink off)
static uint8_t eeprom[2048];
static uint8_t leds[92][3];
static int set_calls, indicator_calls, boot_calls;

void eeprom_read_block(void *dst, const void *src, size_t len) { memcpy(dst, eeprom + (uintptr_t)src, len); }
void eeprom_update_block(const void *buf, void *dst, size_t len) {
    if ((uintptr_t)dst + len > sizeof eeprom) { printf("FAIL eeprom overflow\n"); exit(1); }
    memcpy(eeprom + (uintptr_t)dst, buf, len);
}
void led_set_color(int i, uint8_t r, uint8_t g, uint8_t b) {
    if (i < 0 || i >= 92) { printf("FAIL led index %d\n", i); exit(1); }
    leds[i][0] = r; leds[i][1] = g; leds[i][2] = b; set_calls++;
    const uint8_t *m = &led_map_addr[i * 4];
    pwm_buf_addr[(m[0] & 3) * 192 + m[1]] = r; pwm_buf_addr[(m[0] & 3) * 192 + m[2]] = g; pwm_buf_addr[(m[0] & 3) * 192 + m[3]] = b;
}
// Same pass arithmetic and drawing as the factory 0x080055DC / 0x08001930.
void indicators_advanced(void *p) {
    indicator_calls++;
    uint8_t top = (uint8_t)(((uint8_t *)p)[0] * 19), first = (uint8_t)(top - 19), last = top > 92 ? 92 : top;
    if (space_state == 1) led_set_color(75, 255, 0, 0);
    if (space_state == 2) led_set_color(75, 0, 0, 0);
    if (caps_on && first <= 44 && last > 44) led_set_color(44, 255, 0, 0);
}
void bootloader_jump(void) { boot_calls++; }

#include "h83_patch.c"

static void frame(void) { for (uint8_t pass = 1; pass <= 5; pass++) h83_paint(&pass); }

static void via(uint8_t cmd, uint8_t value, const uint8_t *args, int n, uint8_t *out) {
    uint8_t d[32] = {cmd, 0, value};
    if (n) memcpy(d + 3, args, n);
    h83_via(d, 32);
    if (out) memcpy(out, d, 32);
}
static void hit(int slot, int led, uint16_t tick) {
    last_hit_tracker_addr[0] = slot + 1;
    last_hit_tracker_addr[1 + slot] = led_point_addr[led * 2];
    last_hit_tracker_addr[9 + slot] = led_point_addr[led * 2 + 1];
    last_hit_tracker_addr[17 + slot] = (uint8_t)led;
    last_hit_tracker_addr[25 + 2 * slot] = tick & 0xFF;
    last_hit_tracker_addr[26 + 2 * slot] = tick >> 8;
}
#define CHECK(c, msg) do { if (!(c)) { printf("FAIL %s\n", msg); return 1; } else printf("ok   %s\n", msg); } while (0)

int main(void) {
    for (int i = 0; i < 92; i++) { led_point_addr[i * 2] = (uint8_t)((i % 16) * 15); led_point_addr[i * 2 + 1] = (uint8_t)((i / 16) * 12); }
    rgb_matrix_config_addr[3] = 255;
    memset(eeprom, 0xAB, sizeof eeprom); // garbage: must not be taken as valid colours

    uint8_t out[32];
    via(0x08, 0x01, NULL, 0, out);
    CHECK(out[0] == 0x08 && out[3] == 3 && out[4] == 92 && out[5] == 0 && out[6] == 'F' && (out[7] << 8 | out[8]) == 914, "INFO: version 3, 92 LEDs, off, factory kind, 914 macro bytes");
    CHECK(out[9] == 0x01, "INFO: features byte reports the colour-by-type layer scheme (3.2)");

    frame();
    CHECK(set_calls == 0 && indicator_calls == 5, "disabled: paints nothing, indicators still run every pass");

    uint8_t red[] = {0, 255, 255};
    via(0x07, 0x03, red, 3, out);             // FILL red
    uint8_t on[] = {1};
    via(0x07, 0x04, on, 1, out);              // ENABLE
    frame();
    CHECK(set_calls == 92 && leds[0][0] > 240 && leds[0][1] < 10 && leds[91][0] > 240, "enabled: 92 LEDs painted red");

    uint8_t set[] = {5, 2, 170, 255, 255, 85, 255, 128};
    via(0x07, 0x02, set, sizeof set, out);    // COLORS 5..6
    uint8_t q[] = {4, 4};
    via(0x08, 0x02, q, 2, out);
    CHECK(out[4] == 4 && out[5] == 0 && out[8] == 170 && out[11] == 85 && out[13] == 128, "COLORS round trip");

    uint8_t bad[] = {90, 5, 1, 1, 1};
    via(0x07, 0x02, bad, sizeof bad, out);
    CHECK(out[0] == 0xFF, "COLORS out of range rejected");
    uint8_t badmode[] = {9, 0, 0, 0};
    via(0x07, 0x05, badmode, 4, out);
    CHECK(out[0] == 0xFF, "REACTION invalid mode rejected");

    rgb_matrix_config_addr[3] = 128;
    frame();
    CHECK(leds[0][0] > 120 && leds[0][0] < 135, "global brightness scales the colours");
    rgb_matrix_config_addr[3] = 255;

    // Flash reaction: white flash on LED 0, fading back to red
    uint8_t flash[] = {1, 0, 0, 255};         // mode 1, white, fastest (150 ms)
    via(0x07, 0x05, flash, 4, out);
    hit(0, 0, 0);    frame(); uint8_t g0 = leds[0][1];
    hit(0, 0, 75);   frame(); uint8_t g1 = leds[0][1];
    hit(0, 0, 150);  frame(); uint8_t g2 = leds[0][1];
    CHECK(g0 > 240 && g1 > 100 && g1 < 160 && g2 < 10, "flash: white at the hit, half way at 75 ms, back to red at 150 ms");
    CHECK(leds[1][1] < 10, "flash: other keys untouched");

    // Rainbow reaction
    uint8_t rainbow[] = {2, 0, 0, 255};
    via(0x07, 0x05, rainbow, 4, out);
    hit(0, 0, 10); frame();
    CHECK(!(leds[0][0] > 240 && leds[0][1] < 10), "rainbow: pressed key changes hue");
    hit(0, 0, 1000); frame();
    CHECK(leds[0][0] > 240 && leds[0][1] < 10, "rainbow: back to its colour afterwards");

    // Wave reaction: ring reaches farther keys later
    uint8_t wave[] = {3, 85, 255, 128};       // green wave, ~912 ms
    via(0x07, 0x05, wave, 4, out);
    hit(0, 40, 0); frame();
    CHECK(leds[40][1] > 200 && leds[60][1] < 20, "wave: starts at the pressed key");
    hit(0, 40, 300); frame();
    int touched = 0; for (int i = 0; i < 92; i++) if (i != 40 && leds[i][1] > 40) touched++;
    CHECK(touched > 0 && leds[40][1] < 200, "wave: ring has moved away from the key");
    last_hit_tracker_addr[0] = 200;            // corrupt count: must be clamped
    frame();
    CHECK(1, "wave: corrupt hit count clamped without crashing");

    // Factory indicators over per-key colours (the bug of version 1: later passes painted over Caps Lock)
    uint8_t none[] = {0, 0, 0, 255};
    via(0x07, 0x05, none, 4, out);
    uint8_t blue[] = {170, 255, 255};
    via(0x07, 0x03, blue, 3, out);
    caps_on = 1; space_state = 1; frame();
    CHECK(leds[44][0] == 255 && leds[44][1] == 0 && leds[44][2] == 0, "Caps Lock: factory red survives the later passes");
    CHECK(leds[75][0] == 255 && leds[75][2] == 0, "battery: factory red on the space bar");
    CHECK(leds[43][2] > 240 && leds[43][0] < 10, "other keys keep their colour");
    uint8_t ind[] = {1, 85, 255, 200, 2, 0, 0, 0}; // Caps Lock green, battery hidden
    via(0x07, 0x06, ind, 8, out);
    frame();
    CHECK(leds[44][1] > 190 && leds[44][0] < 10, "Caps Lock: custom colour instead of red");
    CHECK(leds[75][2] > 240 && leds[75][0] < 10, "battery hidden: space keeps its own colour");
    space_state = 2; frame();
    CHECK(leds[75][2] > 240, "battery hidden: no black blink either");
    caps_on = 0; space_state = 0; frame();
    CHECK(leds[44][2] > 240 && leds[44][1] < 10, "Caps Lock off: key back to its colour");
    uint8_t ind2[] = {1, 85, 255, 200, 1, 213, 255, 255}; // battery purple
    via(0x07, 0x06, ind2, 8, out);
    space_state = 1; frame();
    CHECK(leds[75][0] > 200 && leds[75][2] > 200 && leds[75][1] < 10, "battery: custom colour while charging");
    space_state = 2; frame();
    CHECK(leds[75][0] == 0 && leds[75][1] == 0 && leds[75][2] == 0, "battery custom: low-battery blink still goes dark");
    space_state = 0;
    uint8_t badind[] = {3, 0, 0, 0, 0, 0, 0, 0};
    via(0x07, 0x06, badind, 8, out);
    CHECK(out[0] == 0xFF, "INDICATORS invalid mode rejected");
    via(0x08, 0x06, NULL, 0, out);
    CHECK(out[3] == 1 && out[4] == 85 && out[7] == 1 && out[8] == 213, "INDICATORS round trip");
    uint8_t peek[] = {0, 0, 0, 0, 4};
    via(0x08, 0x7E, peek, 5, out);
    CHECK(out[0] == 0xFF, "PEEK outside SRAM rejected");
    uint8_t peek2[] = {0xFE, 0x6F, 0x00, 0x20, 8};
    via(0x08, 0x7E, peek2, 5, out);
    CHECK(out[0] == 0xFF, "PEEK crossing the end of SRAM rejected");
    // Layer scheme: Win base (layer 0), Fn held -> layer 1. Keys with a function on layer 1 take its colour.
    default_layer_state_addr[0] = 0x01;
    for (int c = 1; c <= 12; c++) keymap[1][0][c] = 0x00A0 + c; // F-row media keys on layer 1
    keymap[1][0][0] = 0x7C03;                                   // Esc: QK_CLEAR_EEPROM
    keymap[1][1][1] = 1;                                        // KC_TRNS: no function of its own
    uint8_t layers[] = {1, 0, 128, 255, 255, 0, 0, 0, 0, 0, 0, 0, 0, 0}; // on, others off, layer 0 cyan..
    layers[2 + 3 * 1] = 85; layers[3 + 3 * 1] = 255; layers[4 + 3 * 1] = 255; // layer 1 green
    via(0x07, 0x07, layers, sizeof layers, out);
    CHECK(out[0] == 0x07, "LAYERS accepted");
    frame();
    CHECK(leds[1][2] > 240 && leds[1][1] < 10, "no layer held: per-key colours as usual");
    layer_state_addr[0] = 0x02; frame();
    CHECK(leds[1][1] > 240 && leds[1][0] < 10 && leds[0][1] > 240, "Fn held: assigned keys green");
    CHECK(leds[15][0] == 0 && leds[15][1] == 0 && leds[15][2] == 0, "Fn held: KC_TRNS key off (dim 0)");
    CHECK(leds[85][2] == 0, "Fn held: side LEDs dimmed too");
    caps_on = 1; frame();
    CHECK(leds[44][1] > 190 && leds[44][0] < 10, "Fn held: Caps Lock indicator still drawn on top (custom green)");
    caps_on = 0;
    layers[1] = 128; via(0x07, 0x07, layers, sizeof layers, out); frame();
    CHECK(leds[15][2] > 100 && leds[15][2] < 140, "dim 128: unassigned keys at half their colour");
    via(0x08, 0x08, NULL, 0, out);
    CHECK(out[3] == 0x02 && out[4] == 0x01, "STATE: layer_state and default_layer_state");
    default_layer_state_addr[0] = 0x04; layer_state_addr[0] = 0; frame();
    CHECK(leds[1][2] > 240, "Mac base alone: no overlay");
    layer_state_addr[0] = 0x08; frame();
    CHECK(leds[1][2] > 240 || leds[1][0] < 250, "Mac Fn (layer 3, empty keymap): keys dimmed, no crash");
    CHECK(leds[1][2] < 140, "Mac Fn: unassigned keys dimmed");
    layer_state_addr[0] = 0; default_layer_state_addr[0] = 0x01;
    uint8_t badl[14] = {3};
    via(0x07, 0x07, badl, sizeof badl, out);
    CHECK(out[0] == 0xFF, "LAYERS invalid mode rejected");
    via(0x08, 0x07, NULL, 0, out);
    CHECK(out[3] == 1 && out[4] == 128 && out[8] == 85, "LAYERS round trip");

    // Colour by type (mode 2, add-on 3.2). Row 2 of the fake matrix: column c -> LED 29 + c.
    keymap[1][2][1] = 0x7821; // RGB_MOD: invisible while per-key colours are on
    keymap[1][2][2] = 0x7827; // RGB_VAI: lighting, violet
    keymap[1][2][3] = 0x5221; // MO(1): layer, cyan
    keymap[1][2][4] = 0x7E00; // factory BT1: blue
    keymap[1][2][5] = 0x7700; // macro 0: magenta
    keymap[1][2][6] = 0x0204; // LSFT(KC_A): shortcut, orange
    keymap[1][2][7] = 0x00D1; // KC_MS_BTN1: mouse, yellow
    uint8_t bytype[14];
    memcpy(bytype, layers, sizeof bytype);
    bytype[0] = 2;
    via(0x07, 0x07, bytype, sizeof bytype, out);
    CHECK(out[0] == 0x07, "LAYERS mode 2 (by type) accepted");
    via(0x08, 0x07, NULL, 0, out);
    CHECK(out[3] == 2, "LAYERS mode 2 round trip");
    layer_state_addr[0] = 0x02; frame();
    CHECK(leds[0][0] == 255 && leds[0][1] == 0 && leds[0][2] == 0, "by type: QK_CLEAR_EEPROM red");
    CHECK(leds[1][0] == 255 && leds[1][1] == 255 && leds[1][2] == 255, "by type: basic key (0xA1) white");
    CHECK(leds[5][0] < 10 && leds[5][1] == 255 && leds[5][2] == 0, "by type: media key (0xA5) green");
    CHECK(leds[31][0] == 0 && leds[31][1] == 255 && leds[31][2] > 240, "by type: RGB_VAI cyan even with per-key on");
    CHECK(leds[32][0] == 114 && leds[32][1] == 0 && leds[32][2] == 255, "by type: MO(1) violet");
    CHECK(leds[33][0] == 0 && leds[33][2] == 255 && leds[33][1] < 100, "by type: factory BT1 blue");
    CHECK(leds[34][0] > 240 && leds[34][1] == 0 && leds[34][2] == 255, "by type: macro magenta");
    CHECK(leds[35][0] == 255 && leds[35][1] > 100 && leds[35][1] < 150 && leds[35][2] == 0, "by type: LSFT(KC_A) orange");
    CHECK(leds[36][0] > 240 && leds[36][1] == 255 && leds[36][2] == 0, "by type: mouse button yellow");
    uint8_t as_mod[3] = {leds[30][0], leds[30][1], leds[30][2]};
    keymap[1][2][1] = 1; frame();
    CHECK(leds[30][0] == as_mod[0] && leds[30][1] == as_mod[1] && leds[30][2] == as_mod[2], "by type: RGB_MOD with per-key on shown like a key without function");
    keymap[1][2][1] = 0x7821;
    rgb_matrix_config_addr[3] = 128; frame();
    CHECK(leds[1][0] == 128 && leds[1][1] == 128 && leds[1][2] == 128, "by type: follows the global brightness");
    rgb_matrix_config_addr[3] = 255;
    layers[0] = 1; via(0x07, 0x07, layers, sizeof layers, out); frame();
    CHECK(leds[31][1] > 240 && leds[31][0] < 10, "one colour per layer: RGB_VAI in the layer colour");
    CHECK(leds[30][0] == as_mod[0] && leds[30][1] == as_mod[1] && leds[30][2] == as_mod[2], "one colour per layer: RGB_MOD with per-key on not highlighted");
    uint8_t off[] = {0};
    via(0x07, 0x04, off, 1, out); frame();
    CHECK(leds[30][1] > 240 && leds[30][0] < 10, "per-key off: RGB_MOD highlighted again");
    via(0x07, 0x04, on, 1, out);
    for (int c = 1; c <= 7; c++) keymap[1][2][c] = 0;
    layer_state_addr[0] = 0;
    uint8_t wave2[] = {3, 85, 255, 128};
    via(0x07, 0x05, wave2, 4, out);

    // Save and reload
    via(0x09, 0x00, NULL, 0, out);
    CHECK(memcmp(eeprom + 1736, "H83", 3) == 0 && eeprom[1739] == 3 && eeprom[1740] == 1 && eeprom[1741] == 3, "SAVE: header v3, enabled and wave reaction at EEPROM 1736");
    CHECK(eeprom[1735] == 0xAB && 1736 + sizeof(store_t) <= 2048, "SAVE: nothing written below 1736, store fits in the EEPROM");
    g_loaded = 0;
    memset(&g_store, 0, sizeof g_store);
    via(0x08, 0x05, NULL, 0, out);
    CHECK(out[3] == 3 && out[4] == 85 && out[6] == 128, "reload from EEPROM keeps the reaction");
    via(0x08, 0x06, NULL, 0, out);
    CHECK(out[3] == 1 && out[8] == 213, "reload from EEPROM keeps the indicators");
    via(0x08, 0x07, NULL, 0, out);
    CHECK(out[3] == 1 && out[4] == 128 && out[8] == 85, "reload from EEPROM keeps the layer scheme");

    // Migration from version 2 (293 bytes at 1752)
    memset(eeprom, 0, sizeof eeprom);
    uint8_t v2[9 + 92 * 3 + 8] = {'H', '8', '3', 2, 1, 3, 40, 50, 60};
    for (int i = 0; i < 92; i++) { v2[9 + i * 3] = (uint8_t)(i + 1); v2[10 + i * 3] = 77; v2[11 + i * 3] = 88; }
    uint8_t v2ind[8] = {1, 85, 255, 200, 2, 0, 0, 0};
    memcpy(v2 + 9 + 92 * 3, v2ind, 8);
    memcpy(eeprom + 1752, v2, sizeof v2);
    g_loaded = 0;
    via(0x08, 0x01, NULL, 0, out);
    CHECK(out[3] == 3 && out[5] == 1, "v2 store migrated: enabled flag kept");
    via(0x08, 0x02, q, 2, out);
    CHECK(out[5] == 5 && out[6] == 77 && out[7] == 88, "v2 store migrated: colours kept");
    via(0x08, 0x06, NULL, 0, out);
    CHECK(out[3] == 1 && out[4] == 85 && out[7] == 2, "v2 store migrated: indicators kept");
    via(0x08, 0x07, NULL, 0, out);
    CHECK(out[3] == 0 && out[4] == 40, "v2 store migrated: layer scheme off by default");

    // Migration from version 1 (285 bytes at 1760)
    memset(eeprom, 0, sizeof eeprom);
    uint8_t v1[9 + 92 * 3] = {'H', '8', '3', 1, 1, 2, 10, 20, 30};
    for (int i = 0; i < 92; i++) { v1[9 + i * 3] = (uint8_t)i; v1[10 + i * 3] = 200; v1[11 + i * 3] = 100; }
    memcpy(eeprom + 1760, v1, sizeof v1);
    g_loaded = 0;
    via(0x08, 0x01, NULL, 0, out);
    CHECK(out[3] == 3 && out[5] == 1, "v1 store migrated: enabled flag kept");
    uint8_t q2[] = {50, 2};
    via(0x08, 0x02, q2, 2, out);
    CHECK(out[5] == 50 && out[6] == 200 && out[7] == 100 && out[8] == 51, "v1 store migrated: colours kept");
    via(0x08, 0x05, NULL, 0, out);
    CHECK(out[3] == 2 && out[4] == 10 && out[6] == 30, "v1 store migrated: reaction kept");
    via(0x08, 0x06, NULL, 0, out);
    CHECK(out[3] == 0 && out[7] == 0, "v1 store migrated: factory indicators");

    uint8_t boot[] = {'B', 'O', 'O', 'X'};
    via(0x07, 0x7F, boot, 4, out);
    CHECK(boot_calls == 0, "BOOTLOADER needs the exact word");
    via(0x01, 0x01, NULL, 0, out);
    uint8_t other[32] = {0x08, 0x03, 0x01};
    h83_via(other, 32);
    CHECK(other[0] == 0xFF, "other channels stay unhandled");
    printf("sizeof(store_t) = %zu\n", sizeof(store_t));
    return 0;
}
