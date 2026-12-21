// Unit tests of snap-core.js, the Snap Board's pixel and geometry rules. Run: node --test tests/web/*.test.js
// The module is loaded the way snap.html loads it, as a classic script, into a context without any DOM.
'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const { image, fill, hexAt, GREY, BLUE, rulerImage, textImage, blockAverages } = require('./images');

const CORE = path.join(__dirname, '..', '..', 'src', 'Pollux.App', 'Assets', 'web', 'snap-core.js');

function loadCore() {
  const context = vm.createContext({});
  vm.runInContext(fs.readFileSync(CORE, 'utf8'), context, { filename: CORE });
  return vm.runInContext('SnapCore', context);
}

const api = loadCore();
/** The API with its results copied into this realm, so deepEqual compares values, not the context's prototypes. */
const core = Object.fromEntries(Object.entries(api).map(([name, f]) => [name, (...args) => {
  const result = f(...args);
  return result !== null && typeof result === 'object' ? structuredClone(result) : result;
}]));

test('loads without a DOM and exposes only plain functions', () => {
  for (const [name, value] of Object.entries(api)) assert.equal(typeof value, 'function', name);
  assert.ok(Object.isFrozen(api));
});

test('normRect: the same box whichever way it was dragged', () => {
  const box = { x: 10, y: 20, w: 30, h: 40 };
  assert.deepEqual(core.normRect({ x: 10, y: 20 }, { x: 40, y: 60 }), box);
  assert.deepEqual(core.normRect({ x: 40, y: 60 }, { x: 10, y: 20 }), box);
  assert.deepEqual(core.normRect({ x: 40, y: 20 }, { x: 10, y: 60 }), box);
});

test('constrain: Shift snaps lines to 45° and boxes to squares', () => {
  const a = { x: 0, y: 0 };
  assert.deepEqual(core.constrain('rect', a, { x: 30, y: 10 }, false), { x: 30, y: 10 });
  assert.deepEqual(core.constrain('rect', a, { x: 30, y: -10 }, true), { x: 30, y: -30 });
  const flat = core.constrain('line', a, { x: 100, y: 10 }, true);
  assert.ok(Math.abs(flat.y) < 1e-9 && Math.abs(flat.x - Math.hypot(100, 10)) < 1e-9);
  const diagonal = core.constrain('arrow', a, { x: 100, y: 90 }, true);
  assert.ok(Math.abs(diagonal.x - diagonal.y) < 1e-9);
});

test('cropArea: the last crop wins; without one, the whole image', () => {
  assert.deepEqual(core.cropArea([], 800, 500), { x: 0, y: 0, w: 800, h: 500 });
  const marks = [
    { kind: 'crop', rect: { x: 10, y: 10, w: 100, h: 100 } },
    { kind: 'rect' },
    { kind: 'crop', rect: { x: 20, y: 30, w: 50, h: 40 } },
    { kind: 'arrow' },
  ];
  assert.deepEqual(core.cropArea(marks, 800, 500), { x: 20, y: 30, w: 50, h: 40 });
});

test('nextStep: counts the steps on the board, so an undone number is reused', () => {
  const marks = [{ kind: 'step', n: 1 }, { kind: 'rect' }, { kind: 'step', n: 2 }];
  assert.equal(core.nextStep(marks), 3);
  marks.pop(); // undo
  assert.equal(core.nextStep(marks), 2);
  assert.equal(core.nextStep([]), 1);
});

test('isLight: dark text on light fills', () => {
  assert.equal(core.isLight('#ffffff'), true);
  assert.equal(core.isLight('#f5a524'), true);
  assert.equal(core.isLight('#111111'), false);
  assert.equal(core.isLight('#e5484d'), false);
});

test('obscureBox: moved by the crop origin, clipped to the canvas, null when nothing is left', () => {
  const crop = { x: 100, y: 50, w: 200, h: 100 };
  assert.deepEqual(core.obscureBox({ x: 110.4, y: 60.6, w: 20, h: 10 }, crop, 200, 100), { x: 10, y: 10, w: 21, h: 11 });
  assert.deepEqual(core.obscureBox({ x: 80, y: 40, w: 50, h: 30 }, crop, 200, 100), { x: 0, y: 0, w: 30, h: 20 });
  assert.deepEqual(core.obscureBox({ x: 280, y: 140, w: 50, h: 30 }, crop, 200, 100), { x: 180, y: 90, w: 20, h: 10 });
  assert.equal(core.obscureBox({ x: 0, y: 0, w: 50, h: 30 }, crop, 200, 100), null);
});

test('pixelBlock: 10 px at 100 %, scaled, never below 4', () => {
  assert.equal(core.pixelBlock(1), 10);
  assert.equal(core.pixelBlock(1.5), 15);
  assert.equal(core.pixelBlock(0.25), 4);
});

test('pixelate: every block becomes the true average of all its pixels', () => {
  // Session bug: blocks were sampled by canvas downscaling, and some over black text stayed black, so it stayed readable.
  const original = textImage(40, 30);
  const pixels = textImage(40, 30);
  core.pixelate(pixels, 10);
  for (const b of blockAverages(original, { x: 0, y: 0, w: 40, h: 30 }, 10))
    for (let y = b.y; y < b.y + b.h; y++) for (let x = b.x; x < b.x + b.w; x++)
      assert.equal(hexAt(pixels, x, y), b.hex, `pixel ${x},${y} of the block at ${b.x},${b.y}`);
});

test('pixelate: no pixel of text stays black', () => {
  const pixels = textImage(40, 30);
  core.pixelate(pixels, 10);
  for (let y = 0; y < 30; y++) for (let x = 0; x < 40; x++) assert.notEqual(hexAt(pixels, x, y), '#000000', `pixel ${x},${y}`);
});

test('pixelate: a block whose middle is dark still averages its light rim', () => {
  // What a sampler reads first: a 4 × 4 black middle in a white 10 × 10 block. 84 of 100 pixels are white: 214.
  const pixels = fill(image(10, 10, '#FFFFFF'), 3, 3, 4, 4, '#000000');
  core.pixelate(pixels, 10);
  assert.equal(hexAt(pixels, 5, 5), '#D6D6D6');
  assert.equal(hexAt(pixels, 0, 0), '#D6D6D6');
});

test('pixelate: edge blocks average only their own pixels and everything becomes opaque', () => {
  const pixels = fill(image(12, 3, '#000000'), 10, 0, 2, 3, '#FFFFFF');
  for (let i = 3; i < pixels.data.length; i += 4) pixels.data[i] = 0;
  core.pixelate(pixels, 10);
  assert.equal(hexAt(pixels, 0, 0), '#000000');
  assert.equal(hexAt(pixels, 11, 2), '#FFFFFF');
  for (let i = 3; i < pixels.data.length; i += 4) assert.equal(pixels.data[i], 255);
});

test('blurArea: radius 8 px × scale (at least 4), reading three radii around the box, within the canvas', () => {
  assert.deepEqual(core.blurArea({ x: 100, y: 100, w: 50, h: 20 }, 1, 400, 300), { radius: 8, x: 76, y: 76, w: 98, h: 68 });
  assert.deepEqual(core.blurArea({ x: 10, y: 5, w: 50, h: 20 }, 1.5, 70, 40), { radius: 12, x: 0, y: 0, w: 70, h: 40 });
  assert.equal(core.blurArea({ x: 0, y: 0, w: 1, h: 1 }, 0.25, 10, 10).radius, 4);
});

test('rulerEnds: both ends snap to the nearest colour edge on the dragged axis', () => {
  const pixels = rulerImage();
  // Session check at 150 %: reach is 18 px, the blue box's sides are at x 200 and 600, its top and bottom at y 150 and 400.
  assert.deepEqual(core.rulerEnds(pixels, { x: 210, y: 300 }, { x: 590, y: 303 }, false, 1.5), { a: { x: 200, y: 300 }, b: { x: 600, y: 300 } });
  assert.deepEqual(core.rulerEnds(pixels, { x: 300, y: 160 }, { x: 302, y: 390 }, false, 1.5), { a: { x: 300, y: 150 }, b: { x: 300, y: 400 } });
  assert.deepEqual(core.rulerEnds(pixels, { x: 590, y: 300 }, { x: 210, y: 300 }, false, 1.5), { a: { x: 600, y: 300 }, b: { x: 200, y: 300 } });
});

test('rulerEnds: searches the pixel row or column the pointer is in, also at a pixel centre', () => {
  // A bar with rounded ends, as #54 found in the VM: row 56 spans x 34..123, rows 55 and 57 only 35..122.
  // At 100 % the pointer's image point is a pixel centre (y 56.5); it lies in row 56, not 57.
  const bar = image(160, 80, GREY);
  fill(bar, 34, 56, 90, 1, BLUE);
  fill(bar, 35, 55, 88, 1, BLUE);
  fill(bar, 35, 57, 88, 1, BLUE);
  assert.deepEqual(core.rulerEnds(bar, { x: 38.5, y: 56.5 }, { x: 120.5, y: 56.5 }, false, 1), { a: { x: 34, y: 56.5 }, b: { x: 124, y: 56.5 } });
  // The same bar standing upright: the column the pointer is in.
  const column = image(80, 160, GREY);
  fill(column, 56, 34, 1, 90, BLUE);
  fill(column, 55, 35, 1, 88, BLUE);
  fill(column, 57, 35, 1, 88, BLUE);
  assert.deepEqual(core.rulerEnds(column, { x: 56.5, y: 38.5 }, { x: 56.5, y: 120.5 }, false, 1), { a: { x: 56.5, y: 34 }, b: { x: 56.5, y: 124 } });
});

test('rulerEnds: a point with no edge in reach stays where it is', () => {
  const pixels = rulerImage();
  assert.deepEqual(core.rulerEnds(pixels, { x: 20, y: 50 }, { x: 120, y: 50 }, false, 1.5), { a: { x: 20, y: 50 }, b: { x: 120, y: 50 } });
  // 25 px from the edge: beyond the 18 px reach at 150 %.
  assert.equal(core.rulerEnds(pixels, { x: 175, y: 300 }, { x: 400, y: 300 }, false, 1.5).a.x, 175);
  // 15 px: within reach at 150 %, not at 100 %.
  assert.equal(core.rulerEnds(pixels, { x: 185, y: 300 }, { x: 400, y: 300 }, false, 1.5).a.x, 200);
  assert.equal(core.rulerEnds(pixels, { x: 185, y: 300 }, { x: 400, y: 300 }, false, 1).a.x, 185);
});

test('rulerEnds: Alt measures freely, outside the image and without pixels nothing snaps', () => {
  const pixels = rulerImage();
  const a = { x: 210, y: 300 }, b = { x: 590, y: 303 };
  assert.deepEqual(core.rulerEnds(pixels, a, b, true, 1.5), { a, b });
  assert.deepEqual(core.rulerEnds(pixels, { x: 210, y: 600 }, { x: 590, y: 600 }, false, 1.5), { a: { x: 210, y: 600 }, b: { x: 590, y: 600 } });
  assert.deepEqual(core.rulerEnds(null, a, b, false, 1.5), { a, b: { x: 590, y: 300 } });
});

test('rulerLabel: the length, the sides of a slanted ruler and the size at 100 %', () => {
  const ruler = { a: { x: 200, y: 300 }, b: { x: 600, y: 300 } };
  assert.equal(core.rulerLabel(ruler, 1.5), '400 px · 267 at 100 %');
  assert.equal(core.rulerLabel(ruler, 1), '400 px');
  assert.equal(core.rulerLabel({ a: { x: 0, y: 0 }, b: { x: 30, y: 40 } }, 1), '50 px (30 × 40)');
});

test('rulerLabelBox: centred under the ruler, kept inside the crop at every edge', () => {
  const area = { x: 0, y: 0, w: 806, h: 604 };
  // Room everywhere: centred on the ruler's middle, below it.
  assert.deepEqual(core.rulerLabelBox(400, 300, 280, 200, 30, area), { x: 300, y: 300 });
  // A ruler near the left edge (the disk bar at x 23..162 at 150 %): the label starts at the edge, not before it.
  assert.deepEqual(core.rulerLabelBox(92.5, 556, 529, 200, 30, area), { x: 0, y: 556 });
  // Near the right edge: it ends at the edge.
  assert.deepEqual(core.rulerLabelBox(790, 300, 280, 200, 30, area), { x: 606, y: 300 });
  // Near the bottom: above the ruler instead.
  assert.deepEqual(core.rulerLabelBox(400, 590, 570, 200, 30, area), { x: 300, y: 540 });
  // A cropped Snap: the crop's own edges count.
  assert.deepEqual(core.rulerLabelBox(110, 300, 280, 200, 30, { x: 100, y: 50, w: 400, h: 300 }), { x: 100, y: 300 });
  // Wider than the crop: starts at its left edge.
  assert.deepEqual(core.rulerLabelBox(50, 10, 0, 200, 30, { x: 0, y: 0, w: 100, h: 20 }), { x: 0, y: 0 });
});

test("colorAt: the pixels' own colour at an image point, \"\" outside", () => {
  const pixels = rulerImage();
  assert.equal(core.colorAt(pixels, { x: 400, y: 325 }), BLUE);
  assert.equal(core.colorAt(pixels, { x: 199.9, y: 300 }), GREY);
  assert.equal(core.colorAt(pixels, { x: 200, y: 300 }), BLUE);
  assert.equal(core.colorAt(pixels, { x: -1, y: 0 }), '');
  assert.equal(core.colorAt(pixels, { x: 800, y: 0 }), '');
  assert.equal(core.colorAt(null, { x: 1, y: 1 }), '');
});
