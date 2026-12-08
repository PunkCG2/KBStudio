// Per-key colour add-on for the factory firmware of the Inland V83P (Hina T Susike H83 Pro).
// Runs inside the original firmware (wireless code untouched). Two hooks redirect existing branches here:
//   0x08005F04 via_custom_value_command_kb stub  -> h83_via()   (VIA custom channel 0 protocol)
//   0x080056B6 b.w indicators_advanced           -> h83_paint() (paint this pass's per-key colours, run the original
//                                                   indicators, then restyle the Caps Lock / battery reds if asked)
// Constraints: no .data (nothing initialises it), no libc, only the vendor functions declared in vendor.ld.
#include <stdint.h>
#include <stddef.h>

#define LED_COUNT        92
#define EE_BASE          1736   // last 312 bytes of the VIA macro area (macros keep 822..1735 = 914 bytes)
#define EE_SIZE          312
#define EE_BASE_V2       1752   // version 2 stored 293 bytes here; migrated on first load
#define EE_BASE_V1       1760   // version 1 stored 285 bytes here; migrated on first load
#define MAGIC0 'H'
#define MAGIC1 '8'
#define MAGIC2 '3'
#define STORE_VERSION 3
#define LAYERS 4
#define ROWS 6
#define COLS 16
#define NO_LED 255
#define LEDS_PER_PASS 19           // the factory RGB task renders 19 LEDs per pass (5 passes for 92)
#define PWM_BYTES_PER_DRIVER 192   // SNLED27351 PWM buffer size per driver chip

// Factory indicators drawn by the vendor (rgb_matrix_indicators_advanced_kb, 0x08001930) in pure red (255,0,0).
#define LED_CAPS  44   // Caps Lock on
#define LED_SPACE 75   // battery: steady while charging, blinking when low
#define IND_FACTORY 0  // keep the factory red
#define IND_CUSTOM  1  // replace the red with the chosen colour
#define IND_HIDDEN  2  // no indicator: the key keeps its own colour

// Layer scheme modes (store field layer_mode). The store layout is unchanged from version 3.
#define LAYER_OFF      0
#define LAYER_COLOUR   1  // keys with a function on the held layer take that layer's colour
#define LAYER_BY_TYPE  2  // add-on 3.2: they take a fixed colour by the kind of function (see key_type_hs)
#define ADDON_FEATURES 0x01 // INFO byte 6: bit 0 = LAYER_BY_TYPE supported (3.1 leaves the byte as sent, 0)

extern void eeprom_read_block(void *dst, const void *src_addr, size_t len);
extern void eeprom_update_block(const void *buf, void *dst_addr, size_t len);
extern void led_set_color(int index, uint8_t r, uint8_t g, uint8_t b);
extern void indicators_advanced(void *params);
extern void bootloader_jump(void);
extern volatile uint8_t rgb_matrix_config_addr[];
extern volatile uint8_t last_hit_tracker_addr[];
extern volatile uint8_t led_point_addr[];
extern const uint8_t led_map_addr[];        // per LED: {driver index (bits 0-1), r offset, g offset, b offset}
extern volatile uint8_t pwm_buf_addr[];     // driver PWM buffers, 192 bytes per driver
extern const uint8_t led_matrix_addr[];     // g_led_config.matrix_co[6][16]: LED of each key, 255 = none
extern volatile uint8_t layer_state_addr[];         // uint8 layer_state (momentary layers, e.g. Fn = bit 1 or 3)
extern volatile uint8_t default_layer_state_addr[]; // uint8 default_layer_state (Win/Mac switch: bit 0 or bit 2)
extern uint16_t dynamic_keymap_get_keycode(uint8_t layer, uint8_t row, uint8_t col); // bounds-checked, EEPROM cache

#define HITS 8                     // LED_HITS_TO_REMEMBER in the factory build
#define HIT_COUNT  (last_hit_tracker_addr[0])
#define HIT_X(i)   (last_hit_tracker_addr[1 + (i)])
#define HIT_Y(i)   (last_hit_tracker_addr[9 + (i)])
#define HIT_LED(i) (last_hit_tracker_addr[17 + (i)])
static inline uint16_t hit_tick(int i) {
    return (uint16_t)(last_hit_tracker_addr[25 + 2 * i] | (last_hit_tracker_addr[26 + 2 * i] << 8));
}

// EEPROM image: header (4 bytes) + flags + hsv per LED. Fits in EE_SIZE.
typedef struct {
    uint8_t magic[3];
    uint8_t version;
    uint8_t enabled;
    uint8_t react_mode;   // 0 none, 1 flash a colour, 2 rainbow, 3 wave from the key
    uint8_t react_h, react_s;
    uint8_t react_speed;  // 0 slow .. 255 fast
    uint8_t hsv[LED_COUNT][3];
    // version 2:
    uint8_t ind_caps[4];  // mode (IND_*), h, s, v
    uint8_t ind_space[4];
    // version 3: colour scheme while a layer above the base layer is active (Fn)
    uint8_t layer_mode;           // LAYER_OFF, LAYER_COLOUR (one colour per layer) or LAYER_BY_TYPE (add-on 3.2)
    uint8_t layer_dim;            // keys without a function on that layer: their colour x layer_dim/255 (0 = off)
    uint8_t layer_hsv[LAYERS][3]; // colour of the keys that do something on each layer
} store_t;
#define STORE_V1_SIZE (9 + LED_COUNT * 3)
#define STORE_V2_SIZE (STORE_V1_SIZE + 8)
_Static_assert(sizeof(store_t) <= EE_SIZE, "store too big");

static store_t  g_store;     // live copy (RAM); saved to EEPROM only on request
static uint8_t  g_loaded;    // 0 until the EEPROM copy has been read (PRAM is not zeroed at boot: see g_check)
static uint32_t g_check;     // = ~address of g_store when g_loaded is valid (guards against stale RAM)

// Note: PRAM is outside the firmware's .bss, so it is NOT zeroed at boot. g_check proves the values were set by us
// during this power cycle with a pattern that random RAM contents are very unlikely to match.
#define LOADED_TOKEN ((uint32_t)0xC0105EEDu ^ (uint32_t)(uintptr_t)&g_store)

static int header_ok(uint8_t version) {
    return g_store.magic[0] == MAGIC0 && g_store.magic[1] == MAGIC1 && g_store.magic[2] == MAGIC2 && g_store.version == version;
}

static void default_indicators(void) {
    g_store.ind_caps[0] = IND_FACTORY;  g_store.ind_caps[1] = 0;  g_store.ind_caps[2] = 255;  g_store.ind_caps[3] = 255;
    g_store.ind_space[0] = IND_FACTORY; g_store.ind_space[1] = 0; g_store.ind_space[2] = 255; g_store.ind_space[3] = 255;
}

static void default_layers(void) {
    g_store.layer_mode = 0;
    g_store.layer_dim = 40;
    for (int l = 0; l < LAYERS; l++) { g_store.layer_hsv[l][0] = 128; g_store.layer_hsv[l][1] = 255; g_store.layer_hsv[l][2] = 255; } // cyan
    g_store.layer_hsv[3][0] = 191; // Mac Fn: purple
}

static void load_once(void) {
    if (g_loaded == 1 && g_check == LOADED_TOKEN) return;
    eeprom_read_block(&g_store, (const void *)(uintptr_t)EE_BASE, sizeof(g_store));
    if (!header_ok(STORE_VERSION)) {
        // Older versions lived higher in the macro area: keep what they stored, add defaults for the rest.
        eeprom_read_block(&g_store, (const void *)(uintptr_t)EE_BASE_V2, STORE_V2_SIZE);
        if (header_ok(2)) {
            g_store.version = STORE_VERSION;
            default_layers();
        } else if (eeprom_read_block(&g_store, (const void *)(uintptr_t)EE_BASE_V1, STORE_V1_SIZE), header_ok(1)) {
            g_store.version = STORE_VERSION;
            default_indicators();
            default_layers();
        } else {
            // Nothing valid stored (first start, macro reset or EEPROM reset): per-key off, every key white.
            g_store.magic[0] = MAGIC0; g_store.magic[1] = MAGIC1; g_store.magic[2] = MAGIC2;
            g_store.version = STORE_VERSION;
            g_store.enabled = 0;
            g_store.react_mode = 0; g_store.react_h = 0; g_store.react_s = 0; g_store.react_speed = 128;
            for (int i = 0; i < LED_COUNT; i++) { g_store.hsv[i][0] = 0; g_store.hsv[i][1] = 0; g_store.hsv[i][2] = 255; }
            default_indicators();
            default_layers();
        }
    }
    if (g_store.layer_mode > LAYER_BY_TYPE) g_store.layer_mode = LAYER_OFF;
    if (g_store.ind_caps[0] > IND_HIDDEN) g_store.ind_caps[0] = IND_FACTORY;
    if (g_store.ind_space[0] > IND_HIDDEN) g_store.ind_space[0] = IND_FACTORY;
    g_loaded = 1;
    g_check  = LOADED_TOKEN;
}

static void hsv_to_rgb(uint8_t h, uint8_t s, uint8_t v, uint8_t *r, uint8_t *g, uint8_t *b) {
    if (s == 0) { *r = *g = *b = v; return; }
    uint8_t region = h / 43;
    uint8_t rem    = (uint8_t)((h - region * 43) * 6);
    uint8_t p = (uint8_t)((v * (255 - s)) >> 8);
    uint8_t q = (uint8_t)((v * (255 - ((s * rem) >> 8))) >> 8);
    uint8_t t = (uint8_t)((v * (255 - ((s * (255 - rem)) >> 8))) >> 8);
    switch (region) {
        case 0:  *r = v; *g = t; *b = p; break;
        case 1:  *r = q; *g = v; *b = p; break;
        case 2:  *r = p; *g = v; *b = t; break;
        case 3:  *r = p; *g = q; *b = v; break;
        case 4:  *r = t; *g = p; *b = v; break;
        default: *r = v; *g = p; *b = q; break;
    }
}

static uint8_t lerp8(uint8_t a, uint8_t b, uint8_t w) { // w = 0 -> a, 255 -> b
    return (uint8_t)(a + (((int)b - (int)a) * w) / 255);
}

static uint8_t scale8(uint8_t v, uint8_t global) { return (uint8_t)(((uint16_t)v * global) / 255); }

// Reaction length in ms for the stored speed: 1680 ms (slow) .. 150 ms (fast).
static uint16_t react_duration(void) { return (uint16_t)(150 + (255 - g_store.react_speed) * 6); }

// Reaction strength 255 -> 0 over the reaction length, or 0 once over.
static uint8_t fade(uint16_t tick, uint16_t duration) {
    if (tick >= duration) return 0;
    return (uint8_t)(255 - ((uint32_t)tick * 255) / duration);
}

// Approximate distance between two LED points (octagonal approximation, no sqrt).
static uint8_t distance(uint8_t x1, uint8_t y1, uint8_t x2, uint8_t y2) {
    uint8_t dx = x1 > x2 ? x1 - x2 : x2 - x1;
    uint8_t dy = y1 > y2 ? y1 - y2 : y2 - y1;
    uint8_t hi = dx > dy ? dx : dy, lo = dx > dy ? dy : dx;
    uint16_t d = hi + ((lo * 3) >> 3);
    return d > 255 ? 255 : (uint8_t)d;
}

// Reads back what the LED driver holds for one LED (the colour last set this frame).
static void read_led(uint8_t led, uint8_t rgb[3]) {
    const uint8_t *m = &led_map_addr[led * 4];
    volatile uint8_t *buf = pwm_buf_addr + (m[0] & 3) * PWM_BYTES_PER_DRIVER;
    rgb[0] = buf[m[1]]; rgb[1] = buf[m[2]]; rgb[2] = buf[m[3]];
}

// If the factory code just drew its indicator on this LED (red, or black for the "off" half of a blink), apply the
// user's choice instead. A change during the indicators call can only come from the factory indicator code.
static void restyle(uint8_t led, const uint8_t before[3], const uint8_t cfg[4]) {
    if (cfg[0] == IND_FACTORY) return;
    uint8_t now[3];
    read_led(led, now);
    if (before[0] == now[0] && before[1] == now[1] && before[2] == now[2]) return; // untouched by the factory code
    int red = now[0] == 255 && now[1] == 0 && now[2] == 0;
    int black = now[0] == 0 && now[1] == 0 && now[2] == 0;
    if (cfg[0] == IND_CUSTOM && red) {
        uint8_t r, g, b;
        hsv_to_rgb(cfg[1], cfg[2], cfg[3], &r, &g, &b);
        led_set_color(led, r, g, b);
    } else if (cfg[0] == IND_HIDDEN && (red || black)) {
        led_set_color(led, before[0], before[1], before[2]); // the key keeps its colour, no blinking
    }
}

// Highest active layer, or -1 when only the base layer (Win/Mac switch) is active.
static int overlay_layer(void) {
    uint8_t base = default_layer_state_addr[0], all = (uint8_t)(layer_state_addr[0] | base);
    int top = -1, low = -1;
    for (int l = LAYERS - 1; l >= 0; l--) if (all & (1u << l)) { top = l; break; }
    for (int l = 0; l < LAYERS; l++) if (base & (1u << l)) { low = l; break; }
    return top > low ? top : -1;
}

// Lighting keys whose change cannot be seen while per-key colours are on (the add-on paints over the effect):
// effect next/previous and direct effect choice, hue, saturation and speed. Toggle and brightness stay useful.
static int hidden_by_per_key(uint16_t kc) {
    return (kc >= 0x7821 && kc <= 0x7826)   // RGB_MOD, RGB_RMOD, RGB_HUI/HUD, RGB_SAI/SAD
        || (kc >= 0x7829 && kc <= 0x783F)   // RGB_SPI/SPD and RGB_M_* (direct effect choice)
        || (kc >= 0x7843 && kc <= 0x7848)   // RM_NEXT/PREV, RM_HUEU/HUED, RM_SATU/SATD
        || (kc >= 0x784B && kc <= 0x784C);  // RM_SPDU/SPDD
}

// Fixed colour (hue, saturation) by the kind of function a keycode has; value comes from the global brightness.
// Keycode ranges as in VIA protocol 12 (keycodes.json of the app).
static void key_type_hs(uint16_t kc, uint8_t *h, uint8_t *s) {
    *s = 255;
    if (kc >= 0x00A5 && kc <= 0x00C2) *h = 85;                       // media and system (volume, play, screen brightness): green
    else if (kc >= 0x00CD && kc <= 0x00DF) *h = 43;                  // mouse keys: yellow
    else if ((kc >= 0x0100 && kc <= 0x3FFF) || (kc >= 0x52A0 && kc <= 0x52BF)) *h = 21; // shortcuts with mods, MT, OSM: orange
    else if (kc >= 0x4000 && kc <= 0x52DF) *h = 191;                 // layer keys (LT, LM, TO, MO, DF, TG, OSL, TT): violet
    else if (kc >= 0x7700 && kc <= 0x777F) *h = 213;                 // macros: magenta
    else if (kc >= 0x7800 && kc <= 0x78FF) *h = 128;                 // lighting: cyan
    else if (kc >= 0x7E00 && kc <= 0x7EFF) *h = 160;                 // factory keys (Bluetooth, 2.4G, battery): blue
    else if (kc >= 0x7C00 && kc <= 0x7C03) *h = 0;                   // bootloader, reboot, debug, clear EEPROM: red
    else { *h = 0; *s = 0; }                                         // everything else (letters, F keys, navigation): white
}

// While Fn (or any layer above the base) is held: keys that do something on that layer take the layer colour
// (LAYER_COLOUR) or a colour by their kind of function (LAYER_BY_TYPE), the others are dimmed. Only this pass's
// LEDs are touched; the factory indicators still draw afterwards.
static void paint_layer(int layer, uint8_t first, uint8_t last) {
    uint8_t global_v = rgb_matrix_config_addr[3];
    uint8_t r, g, b, cur[3];
    hsv_to_rgb(g_store.layer_hsv[layer][0], g_store.layer_hsv[layer][1], scale8(g_store.layer_hsv[layer][2], global_v), &r, &g, &b);
    for (uint8_t led = first; led < last; led++) { // dim everything first (side LEDs have no key)
        read_led(led, cur);
        led_set_color(led, scale8(cur[0], g_store.layer_dim), scale8(cur[1], g_store.layer_dim), scale8(cur[2], g_store.layer_dim));
    }
    for (uint8_t row = 0; row < ROWS; row++)
        for (uint8_t col = 0; col < COLS; col++) {
            uint8_t led = led_matrix_addr[row * COLS + col];
            if (led == NO_LED || led < first || led >= last) continue;
            uint16_t kc = dynamic_keymap_get_keycode((uint8_t)layer, row, col);
            if (kc <= 1) continue;                                   // 0 = KC_NO, 1 = KC_TRNS: no function of its own
            if (g_store.enabled && hidden_by_per_key(kc)) continue;  // does nothing visible: shown like a key without one
            if (g_store.layer_mode == LAYER_BY_TYPE) {
                uint8_t h, s, tr, tg, tb;
                key_type_hs(kc, &h, &s);
                hsv_to_rgb(h, s, global_v, &tr, &tg, &tb);
                led_set_color(led, tr, tg, tb);
            } else {
                led_set_color(led, r, g, b);
            }
        }
}

// Hook 2: called where the firmware would call indicators_advanced(params) after rendering an effect.
__attribute__((section(".h83_entry.paint"), used))
void h83_paint(void *params) {
    load_once();
    // The firmware renders in passes of 19 LEDs; params[0] is the pass number (1..5), exactly as indicators_advanced reads it.
    // Painting only this pass's LEDs keeps the factory indicators (drawn per pass) visible.
    uint8_t top = (uint8_t)(((const uint8_t *)params)[0] * LEDS_PER_PASS);
    uint8_t first = (uint8_t)(top - LEDS_PER_PASS);
    uint8_t last = top > LED_COUNT ? LED_COUNT : top;
    if (g_store.enabled) {
        uint8_t global_v = rgb_matrix_config_addr[3];
        uint8_t mode = g_store.react_mode;
        uint16_t duration = react_duration();
        uint8_t count = HIT_COUNT > HITS ? HITS : HIT_COUNT;
        uint8_t rr, rg, rb; // reaction colour at full intensity (scaled by the global brightness)
        hsv_to_rgb(g_store.react_h, g_store.react_s, global_v, &rr, &rg, &rb);

        for (int i = first; i < last; i++) {
            uint8_t h = g_store.hsv[i][0], s = g_store.hsv[i][1], v = scale8(g_store.hsv[i][2], global_v);
            uint8_t r, g, b;
            uint8_t strongest = 0; // strongest reaction reaching this LED

            if (mode != 0) {
                for (uint8_t k = 0; k < count; k++) {
                    uint8_t f = fade(hit_tick(k), duration);
                    if (f == 0) continue;
                    uint8_t w;
                    if (mode == 3) {
                        // Ring that grows from the pressed key: radius 0..112 over the reaction, 20 wide.
                        uint8_t radius = (uint8_t)(((uint32_t)(255 - f) * 112) / 255);
                        uint8_t d = distance(led_point_addr[i * 2], led_point_addr[i * 2 + 1], HIT_X(k), HIT_Y(k));
                        uint8_t off = d > radius ? d - radius : radius - d;
                        w = off >= 20 ? 0 : (uint8_t)(((uint16_t)(20 - off) * f) / 20);
                    } else {
                        w = HIT_LED(k) == i ? f : 0;
                    }
                    if (w > strongest) strongest = w;
                }
            }

            if (mode == 2 && strongest) {
                // Rainbow: the key's hue sweeps away and comes back as the reaction fades.
                h = (uint8_t)(h + ((uint16_t)strongest * 128) / 255);
                s = 255;
                if (v < global_v / 2) v = global_v / 2; // visible even on dark keys
                hsv_to_rgb(h, s, v, &r, &g, &b);
            } else {
                hsv_to_rgb(h, s, v, &r, &g, &b);
                if (strongest) { r = lerp8(r, rr, strongest); g = lerp8(g, rg, strongest); b = lerp8(b, rb, strongest); }
            }
            led_set_color(i, r, g, b);
        }
    }
    if (g_store.layer_mode) {
        int layer = overlay_layer();
        if (layer >= 0) paint_layer(layer, first, last);
    }
    uint8_t before_caps[3], before_space[3];
    read_led(LED_CAPS, before_caps);
    read_led(LED_SPACE, before_space);
    indicators_advanced(params); // factory indicators (Caps Lock, battery, Win lock, wireless) draw on top
    restyle(LED_CAPS, before_caps, g_store.ind_caps);
    restyle(LED_SPACE, before_space, g_store.ind_space);
}

// Protocol on VIA custom channel 0 (same layout as the H83 Studio firmware, plus ENABLE):
//   get 0x01 INFO   -> [STORE_VERSION, LED count, enabled, kind 'F' (factory patch), macro bytes hi, lo, features]
//   get 0x02 COLORS [start, count<=9] -> [start, count, h,s,v ...]
//   set 0x02 COLORS [start, count<=9, h,s,v ...]   (live)
//   set 0x03 FILL   [h, s, v]                       (live)
//   set 0x04 ENABLE [0|1]                           (live)
//   get/set 0x05 REACTION [mode 0-3, h, s, speed]   (live)
//   get/set 0x06 INDICATORS [caps mode,h,s,v, space mode,h,s,v]  (live; mode 0 factory red, 1 colour, 2 hidden)
//   get/set 0x07 LAYERS [mode 0-2, dim, h,s,v x 4 layers]      (live; mode 2 = colour by type, add-on 3.2)
//   get 0x08 STATE  -> [layer_state, default_layer_state]     (Win/Mac switch and held layers)
//   get 0x7E PEEK [address (4 bytes, little endian), count] -> [.., count, bytes]  (SRAM only; only with -DH83_DIAG)
//   set 0x7F BOOTLOADER ['B','O','O','T']
//   save            -> writes the colours and the enable flag to EEPROM
#define ID_CUSTOM_SET 0x07
#define ID_CUSTOM_GET 0x08
#define ID_CUSTOM_SAVE 0x09
#define ID_UNHANDLED 0xFF
#define MAX_PER_PACKET 9
#define MACRO_BASE 822          // VIA macro area starts here in the factory EEPROM layout
// Value ids on VIA custom channel 0 (same numbers as PerKeyValue in the app)
#define PK_INFO       0x01
#define PK_COLORS     0x02
#define PK_FILL       0x03
#define PK_ENABLE     0x04
#define PK_REACTION   0x05
#define PK_INDICATORS 0x06
#define PK_LAYERS     0x07
#define PK_STATE      0x08
#define PK_PEEK       0x7E
#define PK_BOOT       0x7F
#define MACRO_BYTES (EE_BASE - MACRO_BASE)

__attribute__((section(".h83_entry.via"), used))
void h83_via(uint8_t *data, uint8_t length) {
    uint8_t  command = data[0];
    uint8_t  channel = data[1];
    uint8_t  value   = data[2];
    uint8_t *d       = &data[3];
    uint8_t  room    = length > 3 ? (uint8_t)(length - 3) : 0;

    if (channel != 0) { data[0] = ID_UNHANDLED; return; }
    load_once();

    if (command == ID_CUSTOM_GET) {
        if (value == PK_INFO && room >= 6) {
            d[0] = STORE_VERSION; d[1] = LED_COUNT; d[2] = g_store.enabled; d[3] = 'F';
            d[4] = (uint8_t)(MACRO_BYTES >> 8); d[5] = (uint8_t)(MACRO_BYTES & 0xFF);
            if (room >= 7) d[6] = ADDON_FEATURES;
            return;
        }
        if (value == PK_REACTION && room >= 4) {
            d[0] = g_store.react_mode; d[1] = g_store.react_h; d[2] = g_store.react_s; d[3] = g_store.react_speed;
            return;
        }
        if (value == PK_INDICATORS && room >= 8) {
            for (int i = 0; i < 4; i++) { d[i] = g_store.ind_caps[i]; d[4 + i] = g_store.ind_space[i]; }
            return;
        }
        if (value == PK_LAYERS && room >= 2 + LAYERS * 3) {
            d[0] = g_store.layer_mode; d[1] = g_store.layer_dim;
            for (int i = 0; i < LAYERS * 3; i++) d[2 + i] = g_store.layer_hsv[i / 3][i % 3];
            return;
        }
        if (value == PK_STATE && room >= 2) {
            d[0] = layer_state_addr[0]; d[1] = default_layer_state_addr[0];
            return;
        }
#ifdef H83_DIAG
        // Diagnostics only (build with -DH83_DIAG): reads SRAM, which includes key and wireless state, so normal
        // images leave it out and any program with HID access cannot dump the keyboard's memory.
        if (value == PK_PEEK && room >= 5) {
            uint32_t addr = (uint32_t)d[0] | ((uint32_t)d[1] << 8) | ((uint32_t)d[2] << 16) | ((uint32_t)d[3] << 24);
            uint8_t count = d[4];
            if (count > room - 5) count = (uint8_t)(room - 5);
            if (addr < 0x20000000u || addr >= 0x20007000u || addr + count > 0x20007000u) { data[0] = ID_UNHANDLED; return; }
            const volatile uint8_t *src = (const volatile uint8_t *)(uintptr_t)addr;
            for (uint8_t i = 0; i < count; i++) d[5 + i] = src[i];
            return;
        }
#endif
        if (value == PK_COLORS && room >= 2) {
            uint8_t start = d[0], count = d[1];
            if (count > MAX_PER_PACKET) count = MAX_PER_PACKET;
            if (start >= LED_COUNT) count = 0;
            else if (start + count > LED_COUNT) count = (uint8_t)(LED_COUNT - start);
            if (2 + count * 3 > room) count = (uint8_t)((room - 2) / 3);
            d[1] = count;
            for (uint8_t i = 0; i < count; i++) {
                d[2 + i * 3] = g_store.hsv[start + i][0];
                d[3 + i * 3] = g_store.hsv[start + i][1];
                d[4 + i * 3] = g_store.hsv[start + i][2];
            }
            return;
        }
    } else if (command == ID_CUSTOM_SET) {
        if (value == PK_COLORS && room >= 2) {
            uint8_t start = d[0], count = d[1];
            if (count > MAX_PER_PACKET || start >= LED_COUNT || start + count > LED_COUNT || 2 + count * 3 > room) {
                data[0] = ID_UNHANDLED; return; // malformed: refuse, change nothing
            }
            for (uint8_t i = 0; i < count; i++) {
                g_store.hsv[start + i][0] = d[2 + i * 3];
                g_store.hsv[start + i][1] = d[3 + i * 3];
                g_store.hsv[start + i][2] = d[4 + i * 3];
            }
            return;
        }
        if (value == PK_FILL && room >= 3) {
            for (int i = 0; i < LED_COUNT; i++) { g_store.hsv[i][0] = d[0]; g_store.hsv[i][1] = d[1]; g_store.hsv[i][2] = d[2]; }
            return;
        }
        if (value == PK_ENABLE && room >= 1) {
            g_store.enabled = d[0] ? 1 : 0;
            return;
        }
        if (value == PK_REACTION && room >= 4) {
            if (d[0] > 3) { data[0] = ID_UNHANDLED; return; }
            g_store.react_mode = d[0]; g_store.react_h = d[1]; g_store.react_s = d[2]; g_store.react_speed = d[3];
            return;
        }
        if (value == PK_INDICATORS && room >= 8) {
            if (d[0] > IND_HIDDEN || d[4] > IND_HIDDEN) { data[0] = ID_UNHANDLED; return; }
            for (int i = 0; i < 4; i++) { g_store.ind_caps[i] = d[i]; g_store.ind_space[i] = d[4 + i]; }
            return;
        }
        if (value == PK_LAYERS && room >= 2 + LAYERS * 3) {
            if (d[0] > LAYER_BY_TYPE) { data[0] = ID_UNHANDLED; return; }
            g_store.layer_mode = d[0]; g_store.layer_dim = d[1];
            for (int i = 0; i < LAYERS * 3; i++) g_store.layer_hsv[i / 3][i % 3] = d[2 + i];
            return;
        }
        if (value == PK_BOOT && room >= 4 && d[0] == 'B' && d[1] == 'O' && d[2] == 'O' && d[3] == 'T') {
            bootloader_jump();
            return;
        }
    } else if (command == ID_CUSTOM_SAVE) {
        eeprom_update_block(&g_store, (void *)(uintptr_t)EE_BASE, sizeof(g_store));
        return;
    }
    data[0] = ID_UNHANDLED;
}
