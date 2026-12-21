// Test images for the Snap Board tests: ImageData-like { data: RGBA bytes, width, height } built from "#RRGGBB".
'use strict';

/** [r, g, b] of a "#RRGGBB" colour. */
function rgb(hex) {
  const v = parseInt(hex.slice(1), 16);
  return [(v >> 16) & 255, (v >> 8) & 255, v & 255];
}

/** An opaque width × height image in one colour. */
function image(width, height, color) {
  const data = new Uint8ClampedArray(width * height * 4);
  const [r, g, b] = rgb(color);
  for (let i = 0; i < data.length; i += 4) { data[i] = r; data[i + 1] = g; data[i + 2] = b; data[i + 3] = 255; }
  return { data, width, height };
}

/** Paints the pixels for which paint(x, y) is true in color (all of the rectangle without paint), opaque. */
function fill(img, x, y, w, h, color, paint = () => true) {
  const [r, g, b] = rgb(color);
  for (let yy = y; yy < y + h; yy++) for (let xx = x; xx < x + w; xx++) {
    if (!paint(xx, yy)) continue;
    const i = (yy * img.width + xx) * 4;
    img.data[i] = r; img.data[i + 1] = g; img.data[i + 2] = b; img.data[i + 3] = 255;
  }
  return img;
}

/** "#RRGGBB" of a pixel. */
function hexAt(img, x, y) {
  const i = (y * img.width + x) * 4;
  return '#' + [0, 1, 2].map(k => img.data[i + k].toString(16).padStart(2, '0')).join('').toUpperCase();
}

/** The first pixel (row by row) in color, or null. */
function find(img, color) {
  for (let y = 0; y < img.height; y++) for (let x = 0; x < img.width; x++) if (hexAt(img, x, y) === color) return { x, y };
  return null;
}

/** The ruler fixture from the session that found the picker bug: light grey with a blue 400 × 250 box at 200,150. */
const GREY = '#F0F0F0', BLUE = '#0F6CBD';
const rulerImage = () => fill(image(800, 500, GREY), 200, 150, 400, 250, BLUE);

/**
 * White with black "text": 2-px strokes every 4 px, 4 of every 6 rows, so a third of the pixels are black and every
 * 4-px or larger block holds white. Sampling a few pixels per block, as canvas downscaling does, leaves blocks black.
 */
const textImage = (width, height) => fill(image(width, height, '#FFFFFF'), 0, 0, width, height, '#000000', (x, y) => x % 4 < 2 && y % 6 < 4);

/** Each block × block square of the region, from its corner, as the rounded average of the original's pixels. */
function blockAverages(img, region, block) {
  const out = [];
  for (let by = 0; by < region.h; by += block) for (let bx = 0; bx < region.w; bx += block) {
    const bw = Math.min(block, region.w - bx), bh = Math.min(block, region.h - by);
    const sum = [0, 0, 0];
    for (let y = 0; y < bh; y++) for (let x = 0; x < bw; x++) {
      const i = ((region.y + by + y) * img.width + region.x + bx + x) * 4;
      for (let k = 0; k < 3; k++) sum[k] += img.data[i + k];
    }
    const avg = sum.map(s => Math.round(s / (bw * bh)));
    out.push({ x: bx, y: by, w: bw, h: bh, hex: '#' + avg.map(v => v.toString(16).padStart(2, '0')).join('').toUpperCase() });
  }
  return out;
}

module.exports = { rgb, image, fill, hexAt, find, GREY, BLUE, rulerImage, textImage, blockAverages };
