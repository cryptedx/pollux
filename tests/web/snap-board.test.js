// Tests of the Snap Board page (snap.html: snap-core.js and snap.js) on the fake browser of fake-board.js: the wiring
// snap-core.test.js cannot see, such as which pixels the picker reads and what pixelate writes into the canvas.
// Run: node --test tests/web/*.test.js
'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const { openBoard } = require('./fake-board');
const { image, hexAt, find, GREY, BLUE, rulerImage, textImage, blockAverages } = require('./images');

/** A value from the page's context as plain data of this realm, for deepEqual. */
const plain = v => JSON.parse(JSON.stringify(v));
const lastMark = board => plain(board.run('state.marks[state.marks.length - 1]'));

test('snap.html loads snap-core.js before snap.js', () => {
  assert.deepEqual(openBoard().scripts, ['snap-core.js', 'snap.js']);
});

test('the globals that CDP checks call stay reachable', () => {
  const board = openBoard();
  for (const name of ['state', 'canvas', 'setTool', 'setColor', 'add', 'load', 'undo', 'redo', 'colorAt', 'rulerEnds', 'setFrame', 'render', 'SnapCore'])
    assert.notEqual(board.run(`typeof ${name}`), 'undefined', name);
});

test("picker: copies the Snap's own colour under a ruler label, also after a crop", async () => {
  // Session bug: the picker read the rendered canvas and copied the label's white (#FFFFFF), not the Snap's blue.
  const board = openBoard();
  await board.load(rulerImage(), { scale: 1.5 });
  board.run("setTool('ruler')");
  board.drag({ x: 210, y: 300 }, { x: 590, y: 300 });
  const label = find(board.content.pixels, '#FFFFFF');
  assert.ok(label, 'the ruler label is drawn in white over the blue box');

  board.run("setTool('picker')");
  board.click(label);
  assert.equal(board.last('copyText').text, BLUE);
  board.pointer('move', label);
  assert.equal(board.last('status').color, BLUE, 'the status line shows the same colour on hover');

  board.run("setTool('crop')");
  board.drag({ x: 150, y: 100 }, { x: 650, y: 450 });
  assert.deepEqual(plain(board.run('cropArea()')), { x: 150, y: 100, w: 500, h: 350 });
  const inView = { x: label.x - 150, y: label.y - 100 };
  assert.equal(hexAt(board.content.pixels, inView.x, inView.y), '#FFFFFF', 'the label is still drawn there');
  board.run("setTool('picker')");
  board.click(inView);
  assert.equal(board.last('copyText').text, BLUE);
  board.click({ x: 20, y: 20 }); // image 170,120
  assert.equal(board.last('copyText').text, GREY);
  assert.equal(board.last('error'), undefined);
});

test('pixelate: burns the true block averages into the canvas, also after a crop', async () => {
  // Session bug: canvas downscaling sampled a few pixels per block; blocks over black text stayed black and readable.
  const board = openBoard();
  const snap = textImage(100, 60);
  await board.load(snap);
  board.run("setTool('crop')");
  board.drag({ x: 5, y: 5 }, { x: 95, y: 55 });
  board.run("setTool('pixelate')");
  board.drag({ x: 5, y: 5 }, { x: 45, y: 25 }); // image 10,10 to 50,30: canvas 5,5, 40 × 20

  const content = board.content.pixels;
  for (const b of blockAverages(snap, { x: 10, y: 10, w: 40, h: 20 }, 10))
    for (let y = b.y; y < b.y + b.h; y++) for (let x = b.x; x < b.x + b.w; x++)
      assert.equal(hexAt(content, 5 + x, 5 + y), b.hex, `canvas ${5 + x},${5 + y} in the block at ${b.x},${b.y}`);
  for (let y = 5; y < 25; y++) for (let x = 5; x < 45; x++) assert.notEqual(hexAt(content, x, y), '#000000', `canvas ${x},${y}`);
  assert.equal(hexAt(content, 4, 4), hexAt(snap, 9, 9), 'outside the box the Snap is untouched');
  assert.equal(hexAt(content, 45, 25), hexAt(snap, 50, 30), 'outside the box the Snap is untouched');
});

test('pixelate: blocks grow with the display scale', async () => {
  const board = openBoard();
  const snap = textImage(60, 40);
  await board.load(snap, { scale: 1.5 });
  board.run("setTool('pixelate')");
  board.drag({ x: 0, y: 0 }, { x: 45, y: 30 });
  const content = board.content.pixels;
  for (const b of blockAverages(snap, { x: 0, y: 0, w: 45, h: 30 }, 15))
    for (let y = b.y; y < b.y + b.h; y++) for (let x = b.x; x < b.x + b.w; x++)
      assert.equal(hexAt(content, x, y), b.hex, `pixel ${x},${y} in the 15-px block at ${b.x},${b.y}`);
});

test('blur: draws the area around its box twice through blur(8 px × scale)', async () => {
  // The fake canvas does not blur; this checks that the canvas filter is used, with the scaled radius.
  const board = openBoard();
  await board.load(textImage(200, 100), { scale: 1.5 });
  board.run("setTool('blur')");
  board.drag({ x: 50, y: 20 }, { x: 150, y: 60 });
  board.content.log.length = 0;
  board.run('render()');
  const draws = board.content.log.filter(l => l.op === 'drawImage').map(l => l.filter);
  assert.deepEqual(draws, ['none', 'blur(12px)', 'blur(12px)']);
});

test("ruler: ends snap to the Snap's colour edges, not to marks; the label gives the size at 100 %; Alt measures freely", async () => {
  const board = openBoard();
  await board.load(rulerImage(), { scale: 1.5 });
  board.run("setTool('ruler')");
  board.drag({ x: 210, y: 300 }, { x: 590, y: 303 });
  let m = lastMark(board);
  assert.deepEqual([m.a, m.b], [{ x: 200, y: 300 }, { x: 600, y: 300 }]);
  assert.ok(board.content.log.some(l => l.op === 'fillText' && l.text === '400 px · 267 at 100 %'), 'label drawn');

  board.drag({ x: 300, y: 160 }, { x: 302, y: 390 });
  m = lastMark(board);
  assert.deepEqual([m.a, m.b], [{ x: 300, y: 150 }, { x: 300, y: 400 }]);

  board.drag({ x: 20, y: 50 }, { x: 120, y: 50 });
  m = lastMark(board);
  assert.deepEqual([m.a, m.b], [{ x: 20, y: 50 }, { x: 120, y: 50 }], 'no edge in reach: the points stay');

  board.drag({ x: 210, y: 300 }, { x: 590, y: 303 }, { altKey: true });
  m = lastMark(board);
  assert.deepEqual([m.a, m.b], [{ x: 210, y: 300 }, { x: 590, y: 303 }], 'Alt: free');

  // A red rectangle's side at x 100 is a mark, not part of the Snap: a ruler starting 5 px from it does not snap.
  board.run("setTool('rect')");
  board.drag({ x: 100, y: 40 }, { x: 130, y: 80 });
  board.run("setTool('ruler')");
  board.drag({ x: 95, y: 60 }, { x: 160, y: 60 });
  m = lastMark(board);
  assert.equal(m.a.x, 95);
});

test('steps: numbers follow undo, so the next step after an undo reuses the number', async () => {
  const board = openBoard();
  await board.load(image(300, 200, GREY));
  board.run("setTool('step')");
  board.click({ x: 50, y: 50 });
  board.click({ x: 100, y: 50 });
  board.key('z', { ctrlKey: true });
  board.click({ x: 150, y: 50 });
  const steps = () => plain(board.run("state.marks.filter(m => m.kind === 'step').map(m => m.n)"));
  assert.deepEqual(steps(), [1, 2]);
  assert.equal(lastMark(board).a.x, 150);
  board.key('z', { ctrlKey: true });
  board.key('y', { ctrlKey: true });
  assert.deepEqual(steps(), [1, 2]);
  board.click({ x: 200, y: 50 });
  assert.deepEqual(steps(), [1, 2, 3]);
});

test('spotlight: darkens everything outside its boxes once, nothing inside', async () => {
  const board = openBoard();
  await board.load(image(300, 100, GREY));
  board.run("setTool('spotlight')");
  board.drag({ x: 20, y: 20 }, { x: 100, y: 80 });
  board.drag({ x: 180, y: 20 }, { x: 260, y: 80 });
  const px = board.content.pixels;
  assert.equal(hexAt(px, 60, 50), GREY);
  assert.equal(hexAt(px, 220, 50), GREY);
  // #F0F0F0 under black at 55 %: 240 × 0.45 = 108, for both spotlights together.
  assert.equal(hexAt(px, 140, 50), '#6C6C6C');
  assert.equal(hexAt(px, 5, 5), '#6C6C6C');
});

test('backdrop: the view frames the content canvas; pointer positions, crop and export follow it', async () => {
  const board = openBoard();
  await board.load(rulerImage());
  board.run('setFrame({ on: true, preset: 4, padding: 48, radius: 0, shadow: false })');
  const view = board.view;
  assert.deepEqual([board.content.width, board.content.height], [800, 500], 'the content canvas holds only the Snap');
  assert.deepEqual([view.width, view.height], [896, 596]);
  assert.equal(hexAt(view.pixels, 5, 5), '#334155', 'Graphite backdrop');
  assert.equal(hexAt(view.pixels, 48 + 250, 48 + 200), BLUE);
  assert.equal(hexAt(view.pixels, 48 + 10, 48 + 10), GREY);

  board.run("setTool('rect')");
  board.drag({ x: 48 + 10, y: 48 + 20 }, { x: 48 + 60, y: 48 + 40 });
  const m = lastMark(board);
  assert.deepEqual([m.a, m.b], [{ x: 10, y: 20 }, { x: 60, y: 40 }], 'a drag on the view lands in image pixels');

  board.run("setTool('crop')");
  board.drag({ x: 48 + 150, y: 48 + 100 }, { x: 48 + 650, y: 48 + 450 });
  assert.deepEqual([board.content.width, board.content.height], [500, 350]);
  assert.deepEqual([view.width, view.height], [596, 446]);
  assert.equal(hexAt(view.pixels, 48 + 100, 48 + 100), BLUE, 'image 250,200 inside the frame');
  board.run("setTool('picker')");
  board.click({ x: 48 + 100, y: 48 + 100 });
  assert.equal(board.last('copyText').text, BLUE);

  board.key('c', { ctrlKey: true });
  assert.equal(board.last('export').action, 'copy');
  assert.equal(board.last('status').size, '596 × 446', 'the export is the view: content plus backdrop');
});

test('a new Snap replaces the marks and the pixels the picker reads', async () => {
  const board = openBoard();
  await board.load(rulerImage());
  board.run("setTool('picker')");
  board.click({ x: 300, y: 300 });
  assert.equal(board.last('copyText').text, BLUE);
  board.run("add({ kind: 'rect', color: '#e5484d', width: 4, a: { x: 1, y: 1 }, b: { x: 9, y: 9 } })");

  await board.load(image(400, 300, '#123456'));
  assert.equal(board.run('state.marks.length'), 0);
  board.click({ x: 300, y: 200 });
  assert.equal(board.last('copyText').text, '#123456');
});
