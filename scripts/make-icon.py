#!/usr/bin/env python3
"""Generate the macOS app icon.

PLACEHOLDER ART, not designed art. The mark is four prose lines with one
highlighted — what the app does to a chapter — drawn well enough to be legible
in the Dock and at 16px in a Finder list. Replace it whenever there is a real
icon; nothing depends on the drawing itself.

Writes packaging/AppIcon.png (1024px master) and packaging/Deslopify.icns. Both
are committed, so scripts/make-app-bundle.sh never needs Python. Uses the
standard library only, plus macOS's own sips and iconutil for the .icns.

    python3 scripts/make-icon.py
"""

from __future__ import annotations

import pathlib
import shutil
import struct
import subprocess
import sys
import tempfile
import zlib

SIZE = 1024
SUPERSAMPLE = 2          # render big, box-filter down: cheap anti-aliasing
CANVAS = SIZE * SUPERSAMPLE

BACKGROUND = (0x23, 0x2A, 0x36)      # slate, the editor's dark chrome
LINE = (0xE6, 0xE9, 0xEE)            # prose
HIGHLIGHT = (0xE0, 0xA0, 0x2C)       # amber — the app's own "flagged" colour

# Prose lines as (y centre, width), both as fractions of the rounded square.
LINES = [
    (0.30, 0.78, LINE),
    (0.45, 0.62, HIGHLIGHT),
    (0.60, 0.84, LINE),
    (0.75, 0.50, LINE),
]


def rounded_rect(x: float, y: float, w: float, h: float, r: float):
    """Returns a predicate: is this point inside the rounded rectangle?"""
    x1, y1 = x + w, y + h
    r = min(r, w / 2, h / 2)

    def inside(px: float, py: float) -> bool:
        if not (x <= px <= x1 and y <= py <= y1):
            return False
        # Only the four corner boxes need the distance test.
        cx = x + r if px < x + r else (x1 - r if px > x1 - r else px)
        cy = y + r if py < y + r else (y1 - r if py > y1 - r else py)
        return (px - cx) ** 2 + (py - cy) ** 2 <= r * r

    return inside


def render() -> bytearray:
    """Draws the mark at CANVAS resolution as RGBA, then box-filters to SIZE."""
    big = bytearray(CANVAS * CANVAS * 4)

    # The squircle: Apple's app-icon grid leaves roughly a tenth of the canvas
    # as padding, with a corner radius near 22% of the shape.
    margin = CANVAS * 0.10
    shape = CANVAS - 2 * margin
    body = rounded_rect(margin, margin, shape, shape, shape * 0.2237)

    bars = []
    bar_height = shape * 0.075
    for centre, width, colour in LINES:
        bar_width = shape * width
        bx = margin + (shape - bar_width) / 2
        by = margin + shape * centre - bar_height / 2
        bars.append((rounded_rect(bx, by, bar_width, bar_height, bar_height / 2), colour))

    for py in range(CANVAS):
        row = py * CANVAS * 4
        fy = py + 0.5
        for px in range(CANVAS):
            if not body(px + 0.5, fy):
                continue
            colour = BACKGROUND
            for inside, bar_colour in bars:
                if inside(px + 0.5, fy):
                    colour = bar_colour
                    break
            i = row + px * 4
            big[i:i + 4] = bytes((*colour, 0xFF))

    # Box-filter down by SUPERSAMPLE.
    out = bytearray(SIZE * SIZE * 4)
    n = SUPERSAMPLE * SUPERSAMPLE
    for y in range(SIZE):
        for x in range(SIZE):
            totals = [0, 0, 0, 0]
            for dy in range(SUPERSAMPLE):
                base = ((y * SUPERSAMPLE + dy) * CANVAS + x * SUPERSAMPLE) * 4
                for dx in range(SUPERSAMPLE):
                    i = base + dx * 4
                    for c in range(4):
                        totals[c] += big[i + c]
            i = (y * SIZE + x) * 4
            out[i:i + 4] = bytes(t // n for t in totals)
    return out


def write_png(path: pathlib.Path, pixels: bytearray) -> None:
    raw = bytearray()
    for y in range(SIZE):
        raw.append(0)                                    # filter type: none
        raw += pixels[y * SIZE * 4:(y + 1) * SIZE * 4]

    def chunk(kind: bytes, data: bytes) -> bytes:
        return (struct.pack(">I", len(data)) + kind + data
                + struct.pack(">I", zlib.crc32(kind + data) & 0xFFFFFFFF))

    path.write_bytes(
        b"\x89PNG\r\n\x1a\n"
        + chunk(b"IHDR", struct.pack(">IIBBBBB", SIZE, SIZE, 8, 6, 0, 0, 0))
        + chunk(b"IDAT", zlib.compress(bytes(raw), 9))
        + chunk(b"IEND", b""))


def build_icns(master: pathlib.Path, icns: pathlib.Path) -> None:
    if not (shutil.which("sips") and shutil.which("iconutil")):
        print("sips/iconutil not found — .icns skipped (macOS only).", file=sys.stderr)
        return

    with tempfile.TemporaryDirectory() as tmp:
        iconset = pathlib.Path(tmp) / "Deslopify.iconset"
        iconset.mkdir()
        for size in (16, 32, 128, 256, 512):
            for scale, name in ((1, f"icon_{size}x{size}.png"), (2, f"icon_{size}x{size}@2x.png")):
                subprocess.run(
                    ["sips", "-z", str(size * scale), str(size * scale), str(master),
                     "--out", str(iconset / name)],
                    check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        subprocess.run(["iconutil", "-c", "icns", str(iconset), "-o", str(icns)], check=True)


def main() -> int:
    packaging = pathlib.Path(__file__).resolve().parent.parent / "packaging"
    packaging.mkdir(exist_ok=True)

    master = packaging / "AppIcon.png"
    write_png(master, render())
    print(f"wrote {master}")

    icns = packaging / "Deslopify.icns"
    build_icns(master, icns)
    if icns.exists():
        print(f"wrote {icns}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
