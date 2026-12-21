// Unit tests of space-core.js, the Space Map's layout and tree rules. Run: node --test tests/web/*.test.js
// The module is loaded the way space.html loads it, as a classic script, into a context without any DOM.
'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const CORE = path.join(__dirname, '..', '..', 'src', 'Pollux.App', 'Assets', 'web', 'space-core.js');

function loadCore() {
  const context = vm.createContext({});
  vm.runInContext(fs.readFileSync(CORE, 'utf8'), context, { filename: CORE });
  return vm.runInContext('SpaceCore', context);
}

const core = loadCore();
const plain = value => JSON.parse(JSON.stringify(value));
const area = r => r.w * r.h;
const close = (a, b) => Math.abs(a - b) < 1e-6;

/** A tree the way the host sends it. */
function tree() {
  return {
    i: 0, n: 'root', s: 100, d: true, c: [
      { i: 1, n: 'videos', s: 60, d: true, c: [{ i: 4, n: 'a.mp4', s: 50 }, { i: 5, n: 'b.MP4', s: 10 }] },
      { i: 2, n: 'notes.txt', s: 25 },
      { i: 3, n: 'src', s: 15, d: true, r: 15, rc: 300 },
    ],
  };
}

test('loads without a DOM and exposes only plain functions', () => {
  for (const [name, value] of Object.entries(core)) assert.equal(typeof value, 'function', name);
  assert.ok(Object.isFrozen(core));
});

test('squarify fills the rectangle with areas proportional to the values', () => {
  const values = [6, 6, 4, 3, 2, 2, 1];
  const rects = core.squarify(values, 10, 20, 60, 40);
  const total = values.reduce((a, b) => a + b, 0);
  rects.forEach((r, k) => assert.ok(close(area(r), (values[k] / total) * 2400), `rect ${k}`));
  for (const r of rects) {
    assert.ok(r.x >= 10 - 1e-9 && r.y >= 20 - 1e-9 && r.x + r.w <= 70 + 1e-9 && r.y + r.h <= 60 + 1e-9, JSON.stringify(r));
  }
  for (let a = 0; a < rects.length; a++) {
    for (let b = a + 1; b < rects.length; b++) {
      const p = rects[a], q = rects[b];
      const overlap = Math.max(0, Math.min(p.x + p.w, q.x + q.w) - Math.max(p.x, q.x)) * Math.max(0, Math.min(p.y + p.h, q.y + q.h) - Math.max(p.y, q.y));
      assert.ok(overlap < 1e-6, `rects ${a} and ${b} overlap`);
    }
  }
});

test('squarify keeps blocks close to squares', () => {
  const rects = core.squarify(Array(16).fill(1), 0, 0, 400, 400);
  for (const r of rects) assert.ok(Math.max(r.w / r.h, r.h / r.w) < 1.5, JSON.stringify(r));
});

test('squarify of nothing or an empty area gives empty rectangles', () => {
  assert.deepEqual(plain(core.squarify([], 0, 0, 10, 10)), []);
  assert.deepEqual(plain(core.squarify([1, 2], 0, 0, 0, 10)).map(area), [0, 0]);
});

test('items puts the rest block in size order', () => {
  const root = tree();
  const list = core.items(root.c[0]);
  assert.deepEqual(plain(list.map(n => n.n)), ['a.mp4', 'b.MP4']);
  const parent = { i: 9, n: 'x', s: 30, d: true, c: [{ i: 10, n: 'big', s: 20 }, { i: 11, n: 'small', s: 2 }], r: 8, rc: 4 };
  const withRest = core.items(parent);
  assert.deepEqual(plain(withRest.map(n => n.rest ? 'rest' : n.n)), ['big', 'rest', 'small']);
  assert.equal(withRest[1].rc, 4);
  assert.equal(withRest[1].p, parent);
});

test('layout lists parents before children and every file inside its folder', () => {
  const root = tree();
  core.index(root);
  const tiles = core.layout(root, 0, 0, 200, 100);
  const byNode = new Map(tiles.map(t => [t.node, t]));
  assert.equal(tiles[0].node, root);
  assert.deepEqual(plain(tiles.map(t => t.kind)).sort(), ['file', 'file', 'file', 'folder', 'folder', 'folder', 'rest']);
  const videos = byNode.get(root.c[0]);
  const a = byNode.get(root.c[0].c[0]);
  assert.ok(tiles.indexOf(videos) < tiles.indexOf(a));
  assert.ok(a.x >= videos.x + 1 && a.y >= videos.y + 1 && a.x + a.w <= videos.x + videos.w - 1 + 1e-9);
  assert.ok(close(area(byNode.get(root.c[1])), 200 * 100 * 0.25));
});

test('a folder too small to frame its children is closed', () => {
  const root = tree();
  const tiles = core.layout(root, 0, 0, 6, 4);
  assert.ok(tiles.some(t => t.node === root.c[0] && t.kind === 'closed'));
});

test('hit finds the deepest tile under the point', () => {
  const root = tree();
  const tiles = core.layout(root, 0, 0, 200, 100);
  const a = tiles.find(t => t.node.n === 'a.mp4');
  assert.equal(core.hit(tiles, a.x + 1, a.y + 1).node.n, 'a.mp4');
  assert.equal(core.hit(tiles, -1, 5), null);
});

test('graft replaces a summarised folder with the host detail and keeps parents', () => {
  const root = tree();
  const byId = core.index(root);
  const src = core.graft(byId, { i: 3, n: 'src', s: 15, d: true, c: [{ i: 7, n: 'main.cs', s: 15 }] });
  assert.equal(src, root.c[2]);
  assert.equal(src.r, undefined);
  assert.equal(byId.get(7).p, src);
  assert.deepEqual(plain(core.trail(byId.get(7)).map(n => n.n)), ['root', 'src', 'main.cs']);
  assert.equal(core.relativePath(byId.get(7), root), 'src\\main.cs');
  assert.equal(core.graft(byId, { i: 99, n: 'gone', s: 1 }), null);
});

test('extension is lower case and ignores dot files', () => {
  assert.equal(core.extension('Movie.MP4'), 'mp4');
  assert.equal(core.extension('a.tar.gz'), 'gz');
  assert.equal(core.extension('.gitignore'), '');
  assert.equal(core.extension('Makefile'), '');
  assert.equal(core.extension('trailing.'), '');
});

test('types sums files by extension, largest first, and slots colors for the largest', () => {
  const list = plain(core.types(tree()));
  assert.deepEqual(list, [{ ext: 'mp4', bytes: 60, files: 2 }, { ext: 'txt', bytes: 25, files: 1 }]);
  const slots = core.colorSlots(list, 1);
  assert.equal(slots.get('mp4'), 0);
  assert.equal(slots.has('txt'), false);
});

test('sizes and shares read like the rest of Pollux', () => {
  assert.equal(core.formatSize(612), '612 B');
  assert.equal(core.formatSize(1536), '1.5 K');
  assert.equal(core.formatSize(30 * 1024 * 1024), '30.0 M');
  assert.equal(core.percent(1, 4), '25.0 %');
  assert.equal(core.percent(1, 100000), '<0.1 %');
  assert.equal(core.percent(1, 0), '');
});
