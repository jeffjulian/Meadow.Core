# Wilderness Labs logo — 13×8 LED matrix frame

Monochrome frame for the Arduino UNO Q 8×13 LED matrix (8 rows × 13 columns = 104 pixels; the `Arduino_LED_Matrix` canvas and the `*-13x8.*` filenames refer to the same canvas as 13 columns by 8 rows), derived from `wilderness-labs-icon.svg` (the 69×36 Wilderness Labs wordmark: two A-shaped glyphs flanking a mountain peak).

## Files

- `wilderness-logo-13x8.txt` — human-readable frame. 8 lines × 13 characters: `#` = lit, `.` = off.
- `wilderness-logo-13x8.packed.txt` — one line of 13 lowercase hex bytes: the packed raw framebuffer used by the companion sketch.

## Frame

```text
......#......
.....##......
.##..###..##.
.##.#####.##.
.#.###.###.#.
#..##...##..#
#####...#####
..#.......#..
```

45 of the 104 pixels are lit.

## Orientation and packing

- **Text grid:** row 0 is the top row and column 0 is the left column. Row increases downward; column increases to the right.
- **Packed framebuffer:** LED index `i = row * 13 + col`; byte index `i / 8` (integer division); bit within byte `i % 8`, LSB-first (bit 0 = `0x01`).
- 13 bytes = 104 bits exactly, so byte 12 uses bits 0..7 with no spare bits.
- This matches a `matrixWrite`-style raw byte framebuffer as described above.
- **Physical panel orientation has not been visually confirmed on hardware.** The companion accepts the 13-byte packed frames through `matrix/begin`/`matrix/frame`/`matrix/clear`/`matrix/end`, including this logo and the top-left `L` orientation pattern, but a remote verification setup may have no usable camera or visual observer. Depending on how the panel is mounted and scanned, the image may come out rotated 180°, mirrored, or row/column order may differ (for example serpentine scanning). Adjust in the sample after a physical hardware check (flip/rotate the 8×13 grid before packing, or transform the framebuffer in software).

## Packed bytes

```text
40 00 0c 98 33 fb a6 bb 32 e6 c7 27 20
```

## Generation

1. Rendered `wilderness-labs-icon.svg` in Edge headless at 20× scale (1380×720, transparent background), monochrome (all three paths black).
2. Cropped to the ink bounding box (1367×715) and composited onto white to get ink coverage.
3. Aspect-fit to 13 columns wide, which gives 6.8 rows; snapped/stretched vertically to all 8 rows (about 18% taller than exact aspect) so the matrix is filled, then downsampled with Lanczos resampling.
4. Thresholded the coverage, then cleaned the result by hand for LED legibility: dropped anti-aliasing speckles, made the left and right letterforms symmetric, placed the base bars on row 6 and the small descender feet on row 7, and kept the mountain notch at column 6.
5. Packed with `i = row * 13 + col`, `byte = i / 8`, `bit = i % 8` (LSB-first).

## Decoding / verification

To decode, iterate `i` from 0 to 103, take `(packed[i / 8] >> (i % 8)) & 1`, and place the pixel at `row = i / 13`, `col = i % 13`. Decoding the 13 bytes above reproduces the 8×13 grid exactly (45 lit pixels, 104 bits).
