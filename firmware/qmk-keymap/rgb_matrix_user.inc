// Per-key colour effect: each LED shows the colour stored for it by H83 Studio.
// The stored value (V) is scaled by the global RGB Matrix brightness, so the brightness slider still works.
RGB_MATRIX_EFFECT(PER_KEY)

#ifdef RGB_MATRIX_CUSTOM_EFFECT_IMPLS

#include "h83_per_key.h"

static bool PER_KEY(effect_params_t *params) {
    RGB_MATRIX_USE_LIMITS(led_min, led_max);
    uint8_t global = rgb_matrix_get_val();
    for (uint8_t i = led_min; i < led_max; i++) {
        RGB_MATRIX_TEST_LED_FLAGS();
        hsv_t hsv = h83_per_key_get(i);
        hsv.v     = (uint16_t)hsv.v * global / 255;
        rgb_t rgb = hsv_to_rgb(hsv);
        rgb_matrix_set_color(i, rgb.r, rgb.g, rgb.b);
    }
    return rgb_matrix_check_finished_leds(led_max);
}

#endif
