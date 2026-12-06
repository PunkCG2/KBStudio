// H83 Studio firmware for the Inland V83P (sold as Hina T Susike H83 Pro).
// Based on the VIA keymap by jonylee@hfd (@jonylee1986), GPL-2.0-or-later.
// Adds: per-key colours (RGB Matrix effect "PER_KEY") controlled by H83 Studio over the VIA custom channel,
// a guarded "jump to bootloader" command, and QK_BOOT on Fn + B.
// SPDX-License-Identifier: GPL-2.0-or-later

#include QMK_KEYBOARD_H
#include "nvm_eeconfig.h"
#include "h83_per_key.h"

// clang-format off
enum __layers {
    WIN_B,
    WIN_FN,
    MAC_B,
    MAC_FN
};

const uint16_t PROGMEM keymaps[][MATRIX_ROWS][MATRIX_COLS] = {

    [WIN_B] = LAYOUT_ansi( /* Base */
        KC_ESC,  KC_F1,   KC_F2,   KC_F3,   KC_F4,   KC_F5,   KC_F6,   KC_F7,   KC_F8,   KC_F9,   KC_F10,  KC_F11,  KC_F12,   KC_DEL,       KC_MUTE,
        KC_GRV,  KC_1,    KC_2,    KC_3,    KC_4,    KC_5,    KC_6,    KC_7,    KC_8,    KC_9,    KC_0,    KC_MINS, KC_EQL,   KC_BSPC,      KC_HOME,
        KC_TAB,  KC_Q,    KC_W,    KC_E,    KC_R,    KC_T,    KC_Y,    KC_U,    KC_I,    KC_O,    KC_P,    KC_LBRC, KC_RBRC,  KC_BSLS,      KC_END,
        KC_CAPS, KC_A,    KC_S,    KC_D,    KC_F,    KC_G,    KC_H,    KC_J,    KC_K,    KC_L,    KC_SCLN, KC_QUOT, KC_ENT,                 KC_PGUP,
        KC_LSFT, KC_Z,    KC_X,    KC_C,    KC_V,    KC_B,    KC_N,    KC_M,    KC_COMM, KC_DOT,  KC_SLSH, KC_RSFT,                KC_UP,   KC_PGDN,
        KC_LCTL, KC_LGUI, KC_LALT,                   KC_SPC,                             KC_RALT, MO(WIN_FN),KC_RCTL,    KC_LEFT,  KC_DOWN, KC_RGHT),

    [WIN_FN] = LAYOUT_ansi( /* FN */
        EE_CLR,  KC_BRID, KC_BRIU, KC_MAIL, KC_WSCH, KC_CALC, KC_MSEL, KC_MPRV, KC_MPLY, KC_MNXT, KC_MUTE, KC_VOLD, KC_VOLU, _______,       RM_TOGG,
        _______, _______, _______, _______, _______, _______, _______, _______, _______, _______, _______, _______, _______, RM_NEXT,       _______,
        _______, _______, _______, _______, _______, _______, _______, _______, _______, _______, _______, _______, _______, _______,       _______,
        _______, _______, _______, _______, _______, _______, _______, _______, _______, _______, _______, _______, _______,                RM_HUEU,
        _______, _______, _______, KC_CALC, _______, QK_BOOT, _______, KC_MUTE, KC_VOLD, KC_VOLU, _______, _______,               RM_VALU,  RM_HUED,
        _______, GU_TOGG, _______,                   _______,                            _______, _______, _______,      RM_SPDD, RM_VALD, RM_SPDU),

    [MAC_B] = LAYOUT_ansi( /* Base */
        KC_ESC,  KC_BRID, KC_BRIU, KC_F3,   KC_F4,   KC_F5,   KC_F6,   KC_MPRV, KC_MPLY, KC_MNXT, KC_MUTE, KC_VOLD, KC_VOLU, KC_DEL,        KC_MUTE,
        KC_GRV,  KC_1,    KC_2,    KC_3,    KC_4,    KC_5,    KC_6,    KC_7,    KC_8,    KC_9,    KC_0,    KC_MINS, KC_EQL,  KC_BSPC,       KC_HOME,
        KC_TAB,  KC_Q,    KC_W,    KC_E,    KC_R,    KC_T,    KC_Y,    KC_U,    KC_I,    KC_O,    KC_P,    KC_LBRC, KC_RBRC, KC_BSLS,       KC_END,
        KC_CAPS, KC_A,    KC_S,    KC_D,    KC_F,    KC_G,    KC_H,    KC_J,    KC_K,    KC_L,    KC_SCLN, KC_QUOT, KC_ENT,                 KC_PGUP,
        KC_LSFT, KC_Z,    KC_X,    KC_C,    KC_V,    KC_B,    KC_N,    KC_M,    KC_COMM, KC_DOT,  KC_SLSH, KC_RSFT,               KC_UP,    KC_PGDN,
        KC_LCTL, KC_LALT, KC_LGUI,                   KC_SPC,                             KC_RGUI, MO(MAC_FN),KC_RCTL,    KC_LEFT, KC_DOWN, KC_RGHT),

    [MAC_FN] = LAYOUT_ansi( /* FN */
        EE_CLR,  KC_F1,   KC_F2,   KC_F3,   KC_F4,   KC_F5,   KC_F6,   KC_F7,   KC_F8,   KC_F9,   KC_F10,  KC_F11,  KC_F12,  _______,       RM_TOGG,
        _______, _______, _______, _______, _______, _______, _______, _______, _______, _______, _______, _______, _______, RM_NEXT,       _______,
        _______, _______, _______, _______, _______, _______, _______, _______, _______, _______, _______, _______, _______, _______,       _______,
        _______, _______, _______, _______, _______, _______, _______, _______, _______, _______, _______, _______, _______,                RM_HUEU,
        _______, _______, _______, KC_CALC, _______, QK_BOOT, _______, KC_MUTE, KC_VOLD, KC_VOLU, _______, _______,                RM_VALU, RM_HUED,
        _______, _______, _______,                   _______,                            _______, _______, _______,       RM_SPDD, RM_VALD, RM_SPDU)
};

#if defined(ENCODER_MAP_ENABLE)
const uint16_t PROGMEM encoder_map[][NUM_ENCODERS][NUM_DIRECTIONS] = {
    [WIN_B] = { ENCODER_CCW_CW(KC_VOLU, KC_VOLD) },
    [WIN_FN] = { ENCODER_CCW_CW(RM_SATU, RM_SATD) },
    [MAC_B] = { ENCODER_CCW_CW(KC_VOLU, KC_VOLD) },
    [MAC_FN] = { ENCODER_CCW_CW(RM_SATU, RM_SATD) },
};
#endif
// clang-format on

// ───────────────────────── Win / Mac switch and indicators (as in the VIA keymap) ─────────────────────────

static bool h83_mac_mode = false;

bool dip_switch_update_user(uint8_t index, bool active) {
    if (index == 0) {
        h83_mac_mode = active;
        default_layer_set(1UL << (active ? MAC_B : WIN_B));
    }
    if (active) {
        keymap_config.no_gui = 0;
    }
    return true;
}

bool rgb_matrix_indicators_advanced_user(uint8_t led_min, uint8_t led_max) {
    if (host_keyboard_led_state().caps_lock) {
        RGB_MATRIX_INDICATOR_SET_COLOR(44, 128, 0, 0); // Caps Lock
    }
    if (keymap_config.no_gui) {
        RGB_MATRIX_INDICATOR_SET_COLOR(73, 128, 0, 0); // GUI lock
    }
    return true;
}

// ───────────────────────── Per-key colours ─────────────────────────

// [led][hue, saturation, value]; persisted in the EEPROM user datablock.
static uint8_t h83_colors[H83_LED_COUNT][3];

hsv_t h83_per_key_get(uint8_t led) {
    if (led >= H83_LED_COUNT) return (hsv_t){0, 0, 0};
    return (hsv_t){h83_colors[led][0], h83_colors[led][1], h83_colors[led][2]};
}

// Called by QMK when the colour datablock is missing or from another layout (first start of this firmware, or an
// EEPROM reset): mark it valid, then store every key as white instead of QMK's default of all zeros (black).
void eeconfig_init_user_datablock(void) {
    nvm_eeconfig_init_user_datablock();
    for (uint8_t i = 0; i < H83_LED_COUNT; i++) {
        h83_colors[i][0] = 0;
        h83_colors[i][1] = 0;
        h83_colors[i][2] = 255;
    }
    eeconfig_update_user_datablock(h83_colors, 0, sizeof(h83_colors));
}

void keyboard_post_init_user(void) {
    eeconfig_read_user_datablock(h83_colors, 0, sizeof(h83_colors));
}

// ───────────────────────── H83 Studio protocol (VIA custom channel 0) ─────────────────────────
//
// Request:  [command, channel = 0 (id_custom_channel), value id, data...]   (32 bytes)
//   get  0x01 INFO       -> data: [protocol version, LED count, per-key effect mode, Win/Mac switch (1 = Mac)]
//   get  0x02 COLORS     [start, count<=9] -> data: [start, count, h,s,v x count]
//   set  0x02 COLORS     [start, count<=9, h,s,v x count]   live only, not saved
//   set  0x03 FILL       [h, s, v]                          live only, not saved
//   set  0x7F BOOTLOADER ['B','O','O','T']                  restarts into the ROM bootloader after replying
//   save                                                    writes the colour table to EEPROM
// Anything else is answered with id_unhandled so the app can tell what this firmware supports.

#define H83_PROTOCOL_VERSION 1
#define H83_MAX_PER_PACKET 9

enum h83_value_id {
    H83_INFO       = 0x01,
    H83_COLORS     = 0x02,
    H83_FILL       = 0x03,
    H83_BOOTLOADER = 0x7F,
};

static bool     h83_jump_pending = false;
static uint32_t h83_jump_timer   = 0;

void via_custom_value_command_kb(uint8_t *data, uint8_t length) {
    uint8_t *command_id = &data[0];
    uint8_t  channel_id = data[1];
    uint8_t  value_id   = data[2];
    uint8_t *d          = &data[3];
    uint8_t  room       = length > 3 ? length - 3 : 0;

    if (channel_id != id_custom_channel) {
        *command_id = id_unhandled;
        return;
    }

    switch (*command_id) {
        case id_custom_get_value:
            if (value_id == H83_INFO && room >= 4) {
                d[0] = H83_PROTOCOL_VERSION;
                d[1] = H83_LED_COUNT;
                d[2] = RGB_MATRIX_CUSTOM_PER_KEY;
                d[3] = h83_mac_mode ? 1 : 0;
                return;
            }
            if (value_id == H83_COLORS && room >= 2) {
                uint8_t start = d[0];
                uint8_t count = d[1];
                if (count > H83_MAX_PER_PACKET) count = H83_MAX_PER_PACKET;
                if (start >= H83_LED_COUNT) count = 0;
                else if (start + count > H83_LED_COUNT) count = H83_LED_COUNT - start;
                if (2 + count * 3 > room) count = (room - 2) / 3;
                d[1] = count;
                for (uint8_t i = 0; i < count; i++) {
                    d[2 + i * 3]     = h83_colors[start + i][0];
                    d[2 + i * 3 + 1] = h83_colors[start + i][1];
                    d[2 + i * 3 + 2] = h83_colors[start + i][2];
                }
                return;
            }
            break;

        case id_custom_set_value:
            if (value_id == H83_COLORS && room >= 2) {
                uint8_t start = d[0];
                uint8_t count = d[1];
                if (count > H83_MAX_PER_PACKET || start >= H83_LED_COUNT || start + count > H83_LED_COUNT || 2 + count * 3 > room) {
                    *command_id = id_unhandled; // reject malformed requests instead of guessing
                    return;
                }
                for (uint8_t i = 0; i < count; i++) {
                    h83_colors[start + i][0] = d[2 + i * 3];
                    h83_colors[start + i][1] = d[2 + i * 3 + 1];
                    h83_colors[start + i][2] = d[2 + i * 3 + 2];
                }
                return;
            }
            if (value_id == H83_FILL && room >= 3) {
                for (uint8_t i = 0; i < H83_LED_COUNT; i++) {
                    h83_colors[i][0] = d[0];
                    h83_colors[i][1] = d[1];
                    h83_colors[i][2] = d[2];
                }
                return;
            }
            if (value_id == H83_BOOTLOADER && room >= 4 && d[0] == 'B' && d[1] == 'O' && d[2] == 'O' && d[3] == 'T') {
                h83_jump_pending = true;
                h83_jump_timer   = timer_read32();
                return;
            }
            break;

        case id_custom_save:
            eeconfig_update_user_datablock(h83_colors, 0, sizeof(h83_colors));
            return;
    }
    *command_id = id_unhandled;
}

// The bootloader jump happens a moment after the reply was sent, so the app gets its answer.
void housekeeping_task_user(void) {
    if (h83_jump_pending && timer_elapsed32(h83_jump_timer) > 100) {
        h83_jump_pending = false;
        reset_keyboard();
    }
}
