// H83 Studio firmware configuration (Inland V83P / Hina T Susike H83 Pro)
#pragma once

// Per-key colours: 3 bytes (hue, saturation, value) for each of the 92 RGB Matrix LEDs, kept in the user datablock.
#define H83_LED_COUNT 92
#define EECONFIG_USER_DATA_SIZE (H83_LED_COUNT * 3)

// Open the keyboard on the per-key effect the first time this firmware starts (until the user picks another).
#define RGB_MATRIX_DEFAULT_MODE RGB_MATRIX_CUSTOM_PER_KEY
