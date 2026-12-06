// Per-key colour add-on for the factory firmware of the Inland V83P (Hina T Susike H83 Pro).
// Runs inside the original firmware (wireless code untouched). Two hooks redirect existing branches here:
//   0x08005F04 via_custom_value_command_kb stub  -> h83_via()   (VIA custom channel 0 protocol)
//   0x080056B6 b.w indicators_advanced           -> h83_paint() (paint this pass's per-key colours, run the original
//                                                   indicators, then restyle the Caps Lock / battery reds if asked)
// Constraints: no .data (nothing initialises it), no libc, only the vendor functions declared in vendor.ld.
#include <stdint.h>
#include <stddef.h>

#define LED_COUNT        92
#define EE_BASE          1752   // last 296 bytes of the VIA macro area (macros keep 822..1751 = 930 bytes)
#define EE_SIZE          296
#define EE_BASE_V1       1760   // version 1 of the add-on stored 285 bytes here; migrated on first load
#define MAGIC0 'H'
#define MAGIC1 '8'
#define MAGIC2 '3'
#define STORE_VERSION 2

// Factory indicators drawn by the vendor (rgb_matrix_indicators_advanced_kb, 0x08001930) in pure red (255,0,0).
#define LED_CAPS  44   // Caps Lock on
#define LED_SPACE 75   // battery: steady while charging, blinking when low
#define IND_FACTORY 0  // keep the factory red
#define IND_CUSTOM  1  // replace the red with the chosen colour
#define IND_HIDDEN  2  // no indicator: the key keeps its own colour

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
} store_t;
#define STORE_V1_SIZE (9 + LED_COUNT * 3)
_Static_assert(sizeof(store_t) <= EE_SIZE, "store too big");

static store_t  g_store;     // live copy (RAM); saved to EEPROM only on request
static uint8_t  g_loaded;    // 0 until the EEPROM copy has been read (bss is zeroed at boot by crt0? see note)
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

static void load_once(void) {
    if (g_loaded == 1 && g_check == LOADED_TOKEN) return;
    eeprom_read_block(&g_store, (const void *)(uintptr_t)EE_BASE, sizeof(g_store));
    if (!header_ok(STORE_VERSION)) {
        // Version 1 (colours and reaction only) lived 8 bytes higher: keep the user's colours, add default indicators.
        eeprom_read_block(&g_store, (const void *)(uintptr_t)EE_BASE_V1, STORE_V1_SIZE);
        if (header_ok(1)) {
            g_store.version = STORE_VERSION;
            default_indicators();
        } else {
            // Nothing valid stored (first start, macro reset or EEPROM reset): per-key off, every key white.
            g_store.magic[0] = MAGIC0; g_store.magic[1] = MAGIC1; g_store.magic[2] = MAGIC2;
            g_store.version = STORE_VERSION;
            g_store.enabled = 0;
            g_store.react_mode = 0; g_store.react_h = 0; g_store.react_s = 0; g_store.react_speed = 128;
            for (int i = 0; i < LED_COUNT; i++) { g_store.hsv[i][0] = 0; g_store.hsv[i][1] = 0; g_store.hsv[i][2] = 255; }
            default_indicators();
        }
    }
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
    volatile uint8_t *buf = pwm_buf_addr + (m[0] & 3) * 192;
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

// Hook 2: called where the firmware would call indicators_advanced(params) after rendering an effect.
__attribute__((section(".h83_entry.paint"), used))
void h83_paint(void *params) {
    load_once();
    // The firmware renders in passes of 19 LEDs; params[0] is the pass number (1..5), exactly as indicators_advanced reads it.
    // Painting only this pass's LEDs keeps the factory indicators (drawn per pass) visible.
    uint8_t top = (uint8_t)(((const uint8_t *)params)[0] * 19);
    uint8_t first = (uint8_t)(top - 19);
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
    uint8_t before_caps[3], before_space[3];
    read_led(LED_CAPS, before_caps);
    read_led(LED_SPACE, before_space);
    indicators_advanced(params); // factory indicators (Caps Lock, battery, Win lock, wireless) draw on top
    restyle(LED_CAPS, before_caps, g_store.ind_caps);
    restyle(LED_SPACE, before_space, g_store.ind_space);
}

// Protocol on VIA custom channel 0 (same layout as the H83 Studio firmware, plus ENABLE):
//   get 0x01 INFO   -> [protocol 1, LED count, enabled, kind 'F' (factory patch), macro bytes hi, lo]
//   get 0x02 COLORS [start, count<=9] -> [start, count, h,s,v ...]
//   set 0x02 COLORS [start, count<=9, h,s,v ...]   (live)
//   set 0x03 FILL   [h, s, v]                       (live)
//   set 0x04 ENABLE [0|1]                           (live)
//   get/set 0x05 REACTION [mode 0-3, h, s, speed]   (live)
//   get/set 0x06 INDICATORS [caps mode,h,s,v, space mode,h,s,v]  (live; mode 0 factory red, 1 colour, 2 hidden)
//   get 0x7E PEEK [address (4 bytes, little endian), count] -> [.., count, bytes]  (SRAM only, diagnostics)
//   set 0x7F BOOTLOADER ['B','O','O','T']
//   save            -> writes the colours and the enable flag to EEPROM
#define ID_CUSTOM_SET 0x07
#define ID_CUSTOM_GET 0x08
#define ID_CUSTOM_SAVE 0x09
#define ID_UNHANDLED 0xFF
#define MAX_PER_PACKET 9
#define MACRO_BYTES (EE_BASE - 822)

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
        if (value == 0x01 && room >= 6) {
            d[0] = STORE_VERSION; d[1] = LED_COUNT; d[2] = g_store.enabled; d[3] = 'F';
            d[4] = (uint8_t)(MACRO_BYTES >> 8); d[5] = (uint8_t)(MACRO_BYTES & 0xFF);
            return;
        }
        if (value == 0x05 && room >= 4) {
            d[0] = g_store.react_mode; d[1] = g_store.react_h; d[2] = g_store.react_s; d[3] = g_store.react_speed;
            return;
        }
        if (value == 0x06 && room >= 8) {
            for (int i = 0; i < 4; i++) { d[i] = g_store.ind_caps[i]; d[4 + i] = g_store.ind_space[i]; }
            return;
        }
        if (value == 0x7E && room >= 5) {
            uint32_t addr = (uint32_t)d[0] | ((uint32_t)d[1] << 8) | ((uint32_t)d[2] << 16) | ((uint32_t)d[3] << 24);
            uint8_t count = d[4];
            if (count > room - 5) count = (uint8_t)(room - 5);
            if (addr < 0x20000000u || addr >= 0x20007000u || addr + count > 0x20007000u) { data[0] = ID_UNHANDLED; return; }
            const volatile uint8_t *src = (const volatile uint8_t *)(uintptr_t)addr;
            for (uint8_t i = 0; i < count; i++) d[5 + i] = src[i];
            return;
        }
        if (value == 0x02 && room >= 2) {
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
        if (value == 0x02 && room >= 2) {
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
        if (value == 0x03 && room >= 3) {
            for (int i = 0; i < LED_COUNT; i++) { g_store.hsv[i][0] = d[0]; g_store.hsv[i][1] = d[1]; g_store.hsv[i][2] = d[2]; }
            return;
        }
        if (value == 0x04 && room >= 1) {
            g_store.enabled = d[0] ? 1 : 0;
            return;
        }
        if (value == 0x05 && room >= 4) {
            if (d[0] > 3) { data[0] = ID_UNHANDLED; return; }
            g_store.react_mode = d[0]; g_store.react_h = d[1]; g_store.react_s = d[2]; g_store.react_speed = d[3];
            return;
        }
        if (value == 0x06 && room >= 8) {
            if (d[0] > IND_HIDDEN || d[4] > IND_HIDDEN) { data[0] = ID_UNHANDLED; return; }
            for (int i = 0; i < 4; i++) { g_store.ind_caps[i] = d[i]; g_store.ind_space[i] = d[4 + i]; }
            return;
        }
        if (value == 0x7F && room >= 4 && d[0] == 'B' && d[1] == 'O' && d[2] == 'O' && d[3] == 'T') {
            bootloader_jump();
            return;
        }
    } else if (command == ID_CUSTOM_SAVE) {
        eeprom_update_block(&g_store, (void *)(uintptr_t)EE_BASE, sizeof(g_store));
        return;
    }
    data[0] = ID_UNHANDLED;
}
