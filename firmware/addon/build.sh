#!/usr/bin/env bash
# Builds the add-on and, when given your own factory image, the patched image. Writes nothing to any device.
# Usage: ./build.sh [factory.bin] [out-dir]   (needs arm-none-eabi-gcc and python3)
set -euo pipefail
cd "$(dirname "$0")"
FACTORY=${1:-}
OUT=${2:-out}
arm-none-eabi-gcc -mcpu=cortex-m3 -mthumb -Os -ffreestanding -fno-builtin -nostdlib -ffunction-sections -Wall -Wextra -Werror \
    -fno-common -T vendor.ld -Wl,--gc-sections -Wl,-Map=h83_patch.map -o h83_patch.elf h83_patch.c
arm-none-eabi-objcopy -O binary -j .text h83_patch.elf h83_patch.bin
arm-none-eabi-nm -n h83_patch.elf | grep -E " [Tt] h83_| [Bb] g_"
if [ -n "$FACTORY" ]; then
    mkdir -p "$OUT"
    python3 make_image.py "$FACTORY" h83_patch.elf h83_patch.bin "$OUT/v83p-factory-perkey.bin"
fi
