// Space Map core: the layout and tree rules of space.js, without the DOM, so node can test them
// (tests/web/space-core.test.js). space.html loads it as a classic script before space.js; everything is on SpaceCore.
// A tree node is what the host sends (Pollux.Core SpaceMapJson): { i: id, n: name, s: bytes, d: folder?, c: children
// largest first, r: rest bytes, rc: rest items }. index() adds p (the parent) to every node.
'use strict';

const SpaceCore = (() => {
  /**
   * Squarified treemap (Bruls, Huizing, van Wijk): rectangles for values (largest first, all > 0) that fill the
   * rectangle x, y, w, h in order and stay as close to squares as the order allows.
   */
  function squarify(values, x, y, w, h) {
    const out = new Array(values.length);
    let total = 0;
    for (const v of values) total += v;
    if (!(total > 0) || w <= 0 || h <= 0) {
      for (let k = 0; k < values.length; k++) out[k] = { x, y, w: 0, h: 0 };
      return out;
    }

    const scale = (w * h) / total;
    let i = 0;
    while (i < values.length) {
      const side = Math.min(w, h);
      const first = values[i] * scale;
      let sum = 0, j = i, best = Infinity;
      while (j < values.length) {
        const area = values[j] * scale;
        const s = sum + area;
        // The worst aspect ratio of the row i..j laid along the short side: the first is its largest, j its smallest.
        const worst = Math.max((side * side * first) / (s * s), (s * s) / (side * side * area));
        if (worst > best) break;
        best = worst;
        sum = s;
        j++;
      }

      const thick = side > 0 ? sum / side : 0;
      let along = 0;
      for (let k = i; k < j; k++) {
        const len = thick > 0 ? (values[k] * scale) / thick : 0;
        out[k] = w >= h ? { x, y: y + along, w: thick, h: len } : { x: x + along, y, w: len, h: thick };
        along += len;
      }

      if (w >= h) { x += thick; w = Math.max(0, w - thick); }
      else { y += thick; h = Math.max(0, h - thick); }
      i = j;
    }

    return out;
  }

  /** What a folder shows: its children and, where the host left items out, one rest block, largest first. */
  function items(node) {
    const list = node.c ? node.c.slice() : [];
    if (node.r > 0) {
      const rest = { rest: true, s: node.r, rc: node.rc, p: node };
      let at = list.findIndex(c => c.s < rest.s);
      if (at < 0) at = list.length;
      list.splice(at, 0, rest);
    }
    return list;
  }

  /**
   * Tiles for node in the rectangle x, y, w, h: parents before their children, so the last tile that contains a point
   * is the deepest. A folder is inset by pad to frame its children; one too small for that is closed, drawn as a block.
   * Kinds: 'folder', 'closed' (a folder drawn as a block), 'file', 'rest'.
   */
  function layout(root, x, y, w, h, pad = 1, minSide = 3) {
    const tiles = [];
    const stack = [{ node: root, x, y, w, h, depth: 0 }];
    while (stack.length > 0) {
      const t = stack.pop();
      const node = t.node;
      if (node.rest) { t.kind = 'rest'; tiles.push(t); continue; }
      if (!node.d) { t.kind = 'file'; tiles.push(t); continue; }
      const inset = t.depth === 0 ? 0 : pad;
      const iw = t.w - 2 * inset, ih = t.h - 2 * inset;
      const list = items(node);
      if (list.length === 0 || iw < minSide || ih < minSide) { t.kind = 'closed'; tiles.push(t); continue; }
      t.kind = 'folder';
      tiles.push(t);
      const rects = squarify(list.map(c => c.s), t.x + inset, t.y + inset, iw, ih);
      // Pushed in reverse so the largest child is laid out (and listed) first.
      for (let k = list.length - 1; k >= 0; k--) {
        const r = rects[k];
        if (r.w > 0.5 && r.h > 0.5) stack.push({ node: list[k], x: r.x, y: r.y, w: r.w, h: r.h, depth: t.depth + 1 });
      }
    }
    return tiles;
  }

  /** The deepest tile at x, y, or null. */
  function hit(tiles, x, y) {
    for (let k = tiles.length - 1; k >= 0; k--) {
      const t = tiles[k];
      if (x >= t.x && x < t.x + t.w && y >= t.y && y < t.y + t.h) return t;
    }
    return null;
  }

  /** Sets p (the parent) on every node below root and returns them by id. */
  function index(root, byId = new Map()) {
    const stack = [root];
    while (stack.length > 0) {
      const node = stack.pop();
      byId.set(node.i, node);
      if (node.c) for (const c of node.c) { c.p = node; stack.push(c); }
    }
    return byId;
  }

  /** Puts the host's detailed subtree in place of the node with the same id; returns that node, or null. */
  function graft(byId, subtree) {
    const node = byId.get(subtree.i);
    if (!node) return null;
    node.c = subtree.c;
    node.r = subtree.r;
    node.rc = subtree.rc;
    node.s = subtree.s;
    if (node.c) for (const c of node.c) c.p = node;
    index(node, byId);
    return node;
  }

  /** The nodes from root down to node, both included. */
  function trail(node) {
    const list = [];
    for (let n = node; n; n = n.p) list.unshift(n);
    return list;
  }

  /** The names from root to node joined with backslashes, root left out. */
  function relativePath(node, root) {
    const names = [];
    for (let n = node; n && n !== root; n = n.p) names.unshift(n.n);
    return names.join('\\');
  }

  /** The lower-case extension of a file name ("tar.gz" counts as "gz"); '' for none or a dot file like ".gitignore". */
  function extension(name) {
    const dot = name.lastIndexOf('.');
    return dot > 0 && dot < name.length - 1 ? name.slice(dot + 1).toLowerCase() : '';
  }

  /** File types below root by total size, largest first: [{ ext, bytes, files }]. Rest blocks are not typed. */
  function types(root) {
    const totals = new Map();
    const stack = [root];
    while (stack.length > 0) {
      const node = stack.pop();
      if (node.c) { for (const c of node.c) stack.push(c); continue; }
      if (node.d) continue;
      const ext = extension(node.n);
      const t = totals.get(ext) || { ext, bytes: 0, files: 0 };
      t.bytes += node.s;
      t.files++;
      totals.set(ext, t);
    }
    return [...totals.values()].sort((a, b) => b.bytes - a.bytes || (a.ext < b.ext ? -1 : 1));
  }

  /** Each of the count largest types gets its own color slot (0..count-1); every other type shares -1. */
  function colorSlots(typeList, count) {
    const slots = new Map();
    typeList.slice(0, count).forEach((t, k) => slots.set(t.ext, k));
    return slots;
  }

  /** Compact binary size like Pollux's Format.Size: "612 B", "1.2 K", "30.0 M". */
  function formatSize(bytes) {
    if (bytes < 1024) return bytes + ' B';
    const units = ['B', 'K', 'M', 'G', 'T'];
    let value = bytes, unit = 0;
    while (value >= 1024 && unit < units.length - 1) { value /= 1024; unit++; }
    return value.toFixed(1) + ' ' + units[unit];
  }

  /** "12.3 %" of total, "<0.1 %" for a sliver. */
  function percent(part, total) {
    if (!(total > 0)) return '';
    const p = (part / total) * 100;
    return p > 0 && p < 0.1 ? '<0.1 %' : p.toFixed(1) + ' %';
  }

  return Object.freeze({ squarify, items, layout, hit, index, graft, trail, relativePath, extension, types, colorSlots, formatSize, percent });
})();
