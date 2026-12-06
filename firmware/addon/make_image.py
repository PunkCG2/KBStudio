"""Builds the patched factory image: factory bytes + per-key add-on at 0x08010000 + two redirected branches.

Every precondition is checked; any mismatch aborts without writing an image.
"""
import hashlib
import struct
import subprocess
import sys

FACTORY_SHA256 = "1cce12b4b144fa6a7b64859301af0d8aa0cd2bb815ded7899d0ce9fcabaebda6"
FLASH_BASE = 0x08000000
PATCH_BASE = 0x08010000
PATCH_MAX = 4096

# Hook sites: (address, exact original bytes, symbol to branch to, bytes to write after the branch)
HOOKS = [
    # via_custom_value_command_kb stub: movs r3,#0xff ; strb r3,[r0] ; bx lr
    (0x08005F04, bytes.fromhex("ff23037070 47".replace(" ", "")), "h83_via", bytes.fromhex("00bf")),
    # b.w 0x080055dc (indicators_advanced) at the end of the RENDERING state
    (0x080056B6, bytes.fromhex("fff791bf"), "h83_paint", b""),
]


def bw(from_addr: int, to_addr: int) -> bytes:
    """Thumb-2 B.W (encoding T4) from from_addr to to_addr."""
    off = to_addr - (from_addr + 4)
    if off % 2 or not -(1 << 24) <= off < (1 << 24):
        raise ValueError("branch out of range")
    imm = off & 0x1FFFFFF
    s = (imm >> 24) & 1
    i1 = (imm >> 23) & 1
    i2 = (imm >> 22) & 1
    imm10 = (imm >> 12) & 0x3FF
    imm11 = (imm >> 1) & 0x7FF
    j1 = (~(i1 ^ s)) & 1
    j2 = (~(i2 ^ s)) & 1
    hw1 = 0xF000 | (s << 10) | imm10
    hw2 = 0x9000 | (j1 << 13) | (j2 << 11) | imm11
    return struct.pack("<HH", hw1, hw2)


def symbols(elf: str) -> dict:
    out = subprocess.run(["arm-none-eabi-nm", elf], capture_output=True, text=True, check=True).stdout
    return {p[2]: int(p[0], 16) for p in (l.split() for l in out.splitlines()) if len(p) == 3}


def main(factory_path, elf, blob_path, out_path):
    image = bytearray(open(factory_path, "rb").read())
    if hashlib.sha256(image).hexdigest() != FACTORY_SHA256:
        sys.exit("factory image hash mismatch")
    blob = open(blob_path, "rb").read()
    if not 0 < len(blob) <= PATCH_MAX:
        sys.exit(f"bad add-on size {len(blob)}")
    off = PATCH_BASE - FLASH_BASE
    if any(image[off:off + PATCH_MAX]):
        sys.exit("patch area is not empty in the factory image")
    syms = symbols(elf)
    image[off:off + len(blob)] = blob

    for addr, original, sym, tail in HOOKS:
        o = addr - FLASH_BASE
        if bytes(image[o:o + len(original)]) != original:
            sys.exit(f"unexpected bytes at 0x{addr:08x}")
        target = syms[sym] & ~1
        if not PATCH_BASE <= target < PATCH_BASE + len(blob):
            sys.exit(f"{sym} is outside the add-on")
        new = bw(addr, target) + tail
        if len(new) != len(original):
            sys.exit("hook length mismatch")
        image[o:o + len(new)] = new
        print(f"hook 0x{addr:08x}: {original.hex()} -> {new.hex()} (b.w {sym} @ 0x{target:08x})")

    open(out_path, "wb").write(image)
    print(f"add-on {len(blob)} bytes at 0x{PATCH_BASE:08x}")
    print(f"{hashlib.sha256(image).hexdigest()}  {out_path}")


if __name__ == "__main__":
    main(*sys.argv[1:5])
