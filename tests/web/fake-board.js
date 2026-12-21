// Runs snap.html's scripts (snap-core.js, snap.js) in node's vm on a fake browser: just enough DOM, a WebView2 host
// bridge and a 2D canvas with real RGBA pixels. The canvas only paints axis-aligned boxes: a path is filled or stroked
// as the bounding boxes of its pieces, text as a box of its measured width and its font size, and filters and shadows
// are ignored (a blur copies). That keeps what the tests need: the content canvas holds the Snap with the marks drawn
// over it, in the right places, and the view holds the content inside the backdrop.
'use strict';

const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const WEB = path.join(__dirname, '..', '..', 'src', 'Pollux.App', 'Assets', 'web');

// ---------------- colours and pixels ----------------

/** [r, g, b, alpha 0..1] of a CSS colour as snap.js writes them; a gradient paints its first stop. */
function parseColor(c) {
  if (c && typeof c === 'object' && Array.isArray(c.stops)) c = c.stops[0];
  let m = /^#([0-9a-f]{3})$/i.exec(c);
  if (m) return [...m[1]].map(h => parseInt(h + h, 16)).concat(1);
  m = /^#([0-9a-f]{6})$/i.exec(c);
  if (m) return [0, 2, 4].map(i => parseInt(m[1].slice(i, i + 2), 16)).concat(1);
  m = /^rgba?\(([^)]*)\)$/i.exec(c);
  if (m) {
    const p = m[1].split(',').map(Number);
    return [p[0], p[1], p[2], p.length > 3 ? p[3] : 1];
  }
  throw new Error(`fake canvas: unsupported colour ${JSON.stringify(c)}`);
}

/** Composites one colour onto pixel i of d (straight alpha). */
function blend(d, i, r, g, b, a, op) {
  if (a <= 0) return;
  if (op === 'destination-out') { d[i + 3] = Math.round(d[i + 3] * (1 - a)); return; }
  if (op !== 'source-over') throw new Error(`fake canvas: unsupported compositing ${op}`);
  const da = d[i + 3] / 255, oa = a + da * (1 - a);
  d[i] = Math.round((r * a + d[i] * da * (1 - a)) / oa);
  d[i + 1] = Math.round((g * a + d[i + 1] * da * (1 - a)) / oa);
  d[i + 2] = Math.round((b * a + d[i + 2] * da * (1 - a)) / oa);
  d[i + 3] = Math.round(oa * 255);
}

const intersect = (p, q) => ({ x0: Math.max(p.x0, q.x0), y0: Math.max(p.y0, q.y0), x1: Math.min(p.x1, q.x1), y1: Math.min(p.y1, q.y1) });
const boxOf = (x, y, w, h) => ({ x0: Math.min(x, x + w), y0: Math.min(y, y + h), x1: Math.max(x, x + w), y1: Math.max(y, y + h) });
const inflate = (b, by) => ({ x0: b.x0 - by, y0: b.y0 - by, x1: b.x1 + by, y1: b.y1 + by });
const covers = (b, x, y) => x + 0.5 >= b.x0 && x + 0.5 < b.x1 && y + 0.5 >= b.y0 && y + 0.5 < b.y1;

// ---------------- 2D context ----------------

const STATE = {
  fillStyle: '#000000', strokeStyle: '#000000', lineWidth: 1, lineCap: 'butt', lineJoin: 'miter', globalAlpha: 1,
  globalCompositeOperation: 'source-over', filter: 'none', font: '10px sans-serif', textAlign: 'start',
  textBaseline: 'alphabetic', shadowColor: 'rgba(0,0,0,0)', shadowBlur: 0, shadowOffsetX: 0, shadowOffsetY: 0,
  imageSmoothingEnabled: true, imageSmoothingQuality: 'low',
};

class Context2D {
  constructor(canvas) {
    this.canvas = canvas;
    this.reset();
  }

  /** Back to the defaults, as resizing a canvas does. */
  reset() {
    this._s = { ...STATE, e: 0, f: 0, clip: null };
    this._stack = [];
    this._path = [];
  }

  save() { this._stack.push({ ...this._s }); }
  restore() { if (this._stack.length) this._s = this._stack.pop(); }

  setTransform(a, b, c, d, e, f) {
    if (a !== 1 || b !== 0 || c !== 0 || d !== 1) throw new Error('fake canvas: only translations are supported');
    this._s.e = e; this._s.f = f;
  }
  resetTransform() { this._s.e = 0; this._s.f = 0; }
  translate(x, y) { this._s.e += x; this._s.f += y; }

  // Paths: a list of pieces, each a box (rect, roundRect, arc, ellipse) or a polyline, in canvas pixels.
  beginPath() { this._path = []; }
  moveTo(x, y) { this._path.push({ points: [this._pt(x, y)] }); }
  lineTo(x, y) {
    if (!this._path.length || this._path[this._path.length - 1].box) this._path.push({ points: [] });
    this._path[this._path.length - 1].points.push(this._pt(x, y));
  }
  closePath() { }
  rect(x, y, w, h) { this._path.push({ box: this._box(x, y, w, h) }); }
  roundRect(x, y, w, h) { this.rect(x, y, w, h); }
  arc(x, y, r) { this.rect(x - r, y - r, 2 * r, 2 * r); }
  ellipse(x, y, rx, ry) { this.rect(x - rx, y - ry, 2 * rx, 2 * ry); }

  fill(rule = 'nonzero') {
    const boxes = this._path.map(p => p.box || this._pointsBox(p.points));
    this._paint(boxes, this.fillStyle, rule);
  }
  stroke() {
    const half = this.lineWidth / 2, boxes = [];
    for (const piece of this._path) {
      if (piece.box) boxes.push(...this._outline(piece.box, half));
      else for (let i = 1; i < piece.points.length; i++) boxes.push(inflate(this._pointsBox([piece.points[i - 1], piece.points[i]]), half));
    }
    this._paint(boxes, this.strokeStyle);
  }
  clip() {
    const boxes = this._path.map(p => p.box || this._pointsBox(p.points));
    const all = boxes.reduce((u, b) => ({ x0: Math.min(u.x0, b.x0), y0: Math.min(u.y0, b.y0), x1: Math.max(u.x1, b.x1), y1: Math.max(u.y1, b.y1) }));
    this._s.clip = this._s.clip ? intersect(this._s.clip, all) : all;
  }

  fillRect(x, y, w, h) { this._paint([this._box(x, y, w, h)], this.fillStyle); }
  strokeRect(x, y, w, h) { this._paint(this._outline(this._box(x, y, w, h), this.lineWidth / 2), this.strokeStyle); }
  clearRect(x, y, w, h) {
    const d = this.canvas.pixels.data;
    this._each([this._box(x, y, w, h)], 'nonzero', i => { d[i] = d[i + 1] = d[i + 2] = d[i + 3] = 0; });
  }

  get _fontSize() { return Number(/(\d+(?:\.\d+)?)px/.exec(this.font)[1]); }
  measureText(text) { return { width: String(text).length * this._fontSize * 0.6 }; }
  fillText(text, x, y) {
    const size = this._fontSize, w = this.measureText(text).width;
    const left = { center: x - w / 2, right: x - w, end: x - w }[this.textAlign] ?? x;
    const top = { top: y, hanging: y, middle: y - size / 2 }[this.textBaseline] ?? y - size;
    this.canvas.log.push({ op: 'fillText', text: String(text), color: this.fillStyle });
    this._paint([this._box(left, top, w, size)], this.fillStyle);
  }
  setLineDash() { }
  createLinearGradient() { return { stops: [], addColorStop(offset, color) { this.stops.push(color); } }; }

  drawImage(src, ...args) {
    const source = src.pixels;
    if (!source) throw new Error('fake canvas: drawImage source has no pixels (image not loaded?)');
    let [sx, sy, sw, sh] = [0, 0, source.width, source.height], dx, dy, dw, dh;
    if (args.length === 2) [dx, dy, dw, dh] = [args[0], args[1], source.width, source.height];
    else if (args.length === 4) [dx, dy, dw, dh] = args;
    else if (args.length === 8) [sx, sy, sw, sh, dx, dy, dw, dh] = args;
    else throw new Error(`fake canvas: drawImage with ${args.length} arguments`);
    this.canvas.log.push({ op: 'drawImage', filter: this.filter, from: src === this.canvas ? 'self' : src.tagName });
    const s = src === this.canvas ? { ...source, data: source.data.slice() } : source;
    const dest = this._box(dx, dy, dw, dh), d = this.canvas.pixels.data, alpha = this.globalAlpha;
    this._each([dest], 'nonzero', (i, x, y) => {
      // Nearest neighbour, like a canvas drawing a scaled image without smoothing.
      const u = Math.floor(sx + (x + 0.5 - dest.x0) * sw / (dest.x1 - dest.x0));
      const v = Math.floor(sy + (y + 0.5 - dest.y0) * sh / (dest.y1 - dest.y0));
      if (u < 0 || v < 0 || u >= s.width || v >= s.height) return;
      const j = (v * s.width + u) * 4;
      blend(d, i, s.data[j], s.data[j + 1], s.data[j + 2], (s.data[j + 3] / 255) * alpha, this.globalCompositeOperation);
    });
  }

  getImageData(x, y, w, h) {
    const { data: d, width: W, height: H } = this.canvas.pixels;
    const data = new Uint8ClampedArray(w * h * 4);
    for (let yy = 0; yy < h; yy++) for (let xx = 0; xx < w; xx++) {
      const sx = x + xx, sy = y + yy;
      if (sx < 0 || sy < 0 || sx >= W || sy >= H) continue;
      data.set(d.subarray((sy * W + sx) * 4, (sy * W + sx) * 4 + 4), (yy * w + xx) * 4);
    }
    return { data, width: w, height: h };
  }

  /** Like the real one: raw pixels, no transform, clip or compositing. */
  putImageData(img, x, y) {
    const { data: d, width: W, height: H } = this.canvas.pixels;
    this.canvas.log.push({ op: 'putImageData' });
    for (let yy = 0; yy < img.height; yy++) for (let xx = 0; xx < img.width; xx++) {
      const dx = x + xx, dy = y + yy;
      if (dx < 0 || dy < 0 || dx >= W || dy >= H) continue;
      d.set(img.data.subarray((yy * img.width + xx) * 4, (yy * img.width + xx) * 4 + 4), (dy * W + dx) * 4);
    }
  }

  _pt(x, y) { return { x: x + this._s.e, y: y + this._s.f }; }
  _box(x, y, w, h) { return boxOf(x + this._s.e, y + this._s.f, w, h); }
  _pointsBox(points) {
    const xs = points.map(p => p.x), ys = points.map(p => p.y);
    return { x0: Math.min(...xs), y0: Math.min(...ys), x1: Math.max(...xs), y1: Math.max(...ys) };
  }
  _outline(b, half) {
    return [
      inflate({ ...b, y1: b.y0 }, half), inflate({ ...b, y0: b.y1 }, half),
      inflate({ ...b, x1: b.x0 }, half), inflate({ ...b, x0: b.x1 }, half),
    ];
  }

  /** Calls f(index, x, y) for each pixel inside the boxes (by rule), the clip and the canvas. */
  _each(boxes, rule, f) {
    if (!boxes.length) return;
    const { width: W, height: H } = this.canvas.pixels;
    let area = boxes.reduce((u, b) => ({ x0: Math.min(u.x0, b.x0), y0: Math.min(u.y0, b.y0), x1: Math.max(u.x1, b.x1), y1: Math.max(u.y1, b.y1) }));
    area = intersect(area, { x0: 0, y0: 0, x1: W, y1: H });
    if (this._s.clip) area = intersect(area, this._s.clip);
    for (let y = Math.max(0, Math.floor(area.y0)); y < Math.min(H, Math.ceil(area.y1)); y++) {
      for (let x = Math.max(0, Math.floor(area.x0)); x < Math.min(W, Math.ceil(area.x1)); x++) {
        if (!covers(area, x, y)) continue;
        const n = boxes.filter(b => covers(b, x, y)).length;
        if (rule === 'evenodd' ? n % 2 === 1 : n > 0) f((y * W + x) * 4, x, y);
      }
    }
  }

  _paint(boxes, style, rule = 'nonzero') {
    const [r, g, b, a] = parseColor(style), d = this.canvas.pixels.data;
    this._each(boxes, rule, i => blend(d, i, r, g, b, a * this.globalAlpha, this.globalCompositeOperation));
  }
}
for (const name of Object.keys(STATE))
  Object.defineProperty(Context2D.prototype, name, { get() { return this._s[name]; }, set(v) { this._s[name] = v; } });

// ---------------- DOM ----------------

class ClassList {
  constructor() { this._set = new Set(); }
  add(...c) { c.forEach(x => this._set.add(x)); }
  remove(...c) { c.forEach(x => this._set.delete(x)); }
  contains(c) { return this._set.has(c); }
  toggle(c, force) {
    const on = force === undefined ? !this._set.has(c) : !!force;
    if (on) this._set.add(c); else this._set.delete(c);
    return on;
  }
}

class Style {
  setProperty(name, value) { this[name] = value; }
  getPropertyValue(name) { return this[name] ?? ''; }
}

class FakeElement {
  constructor(tag, id = '') {
    Object.assign(this, {
      tagName: tag.toUpperCase(), id, style: new Style(), classList: new ClassList(), children: [], parentNode: null,
      listeners: {}, hidden: false, value: '', checked: false, textContent: '', title: '', innerHTML: '', className: '',
      clientWidth: 4000, clientHeight: 3000, scrollLeft: 0, scrollTop: 0, selectionStart: 0, selectionEnd: 0,
    });
  }
  addEventListener(type, f) { (this.listeners[type] ??= []).push(f); }
  removeEventListener(type, f) { this.listeners[type] = (this.listeners[type] || []).filter(g => g !== f); }
  dispatch(type, event) { for (const f of this.listeners[type] || []) f(event); }
  appendChild(child) { child.remove(); child.parentNode = this; this.children.push(child); return child; }
  insertBefore(child, ref) {
    child.remove();
    child.parentNode = this;
    const i = this.children.indexOf(ref);
    if (i < 0) this.children.push(child); else this.children.splice(i, 0, child);
    return child;
  }
  remove() {
    if (!this.parentNode) return;
    this.parentNode.children = this.parentNode.children.filter(c => c !== this);
    this.parentNode = null;
  }
  focus() { }
  setPointerCapture() { }
  releasePointerCapture() { }
  getBoundingClientRect() { return { left: 0, top: 0, width: this.clientWidth, height: this.clientHeight }; }
}

class FakeCanvas extends FakeElement {
  constructor(id) {
    super('canvas', id);
    this.log = [];
    this._w = 300; this._h = 150;
    this._alloc();
  }
  get width() { return this._w; }
  set width(v) { this._w = Math.max(0, Math.floor(v)); this._alloc(); }
  get height() { return this._h; }
  set height(v) { this._h = Math.max(0, Math.floor(v)); this._alloc(); }
  _alloc() {
    this.pixels = { data: new Uint8ClampedArray(this._w * this._h * 4), width: this._w, height: this._h };
    if (this._ctx) this._ctx.reset();
  }
  getContext(type) {
    if (type !== '2d') return null;
    return (this._ctx ??= new Context2D(this));
  }
  toDataURL() { return 'data:image/png;base64,' + Buffer.from(this.pixels.data.subarray(0, 64)).toString('base64'); }
  /** CSS size from layout()'s style, else one CSS pixel per canvas pixel. */
  getBoundingClientRect() {
    const w = parseFloat(this.style.width), h = parseFloat(this.style.height);
    return { left: 0, top: 0, width: Number.isFinite(w) ? w : this._w, height: Number.isFinite(h) ? h : this._h };
  }
}

/** The elements with an id in the page's markup, canvases as canvases, with their hidden attribute. */
function elementsOf(html) {
  const byId = new Map();
  for (const m of html.matchAll(/<(\w+)\b([^>]*?)\bid="([^"]+)"([^>]*)>/g)) {
    const [, tag, before, id, after] = m;
    const el = tag.toLowerCase() === 'canvas' ? new FakeCanvas(id) : new FakeElement(tag, id);
    el.hidden = /\shidden(\s|=|$)/.test(` ${before} ${after}`);
    byId.set(id, el);
  }
  return byId;
}

// ---------------- the board ----------------

/**
 * Opens snap.html: runs its scripts in order in a fresh context and returns a driver. Coordinates given to the
 * pointer methods are CSS pixels on the view canvas, which at the default fit are view canvas pixels.
 */
function openBoard() {
  const html = fs.readFileSync(path.join(WEB, 'snap.html'), 'utf8');
  const byId = elementsOf(html);
  const posts = [], hostListeners = [], images = new Map(), errors = [];
  const documentListeners = new FakeElement('document');
  const document = {
    documentElement: new FakeElement('html'),
    getElementById: id => byId.get(id) || null,
    createElement: tag => (tag.toLowerCase() === 'canvas' ? new FakeCanvas() : new FakeElement(tag)),
    addEventListener: (type, f) => documentListeners.addEventListener(type, f),
  };
  const store = new Map();

  class FakeImage {
    constructor() { Object.assign(this, { onload: null, onerror: null, naturalWidth: 0, naturalHeight: 0, crossOrigin: null, tagName: 'IMG' }); }
    get src() { return this._src; }
    set src(url) {
      this._src = url;
      setImmediate(() => {
        try {
          const px = images.get(url);
          if (!px) { this.onerror?.(); return; }
          this.pixels = px;
          this.naturalWidth = px.width;
          this.naturalHeight = px.height;
          this.onload?.();
        } catch (e) { errors.push(e); }
      });
    }
  }

  const window = {
    console, setTimeout, clearTimeout, document, Image: FakeImage, devicePixelRatio: 1,
    localStorage: { getItem: k => (store.has(k) ? store.get(k) : null), setItem: (k, v) => store.set(k, String(v)), removeItem: k => store.delete(k) },
    chrome: {
      webview: {
        postMessage: json => posts.push(JSON.parse(json)),
        addEventListener: (type, f) => { if (type === 'message') hostListeners.push(f); },
      },
    },
    Worker: class { constructor(url) { this.url = url; } postMessage() { } },
    getComputedStyle: () => ({ getPropertyValue: name => (name === '--accent' ? '#0f6cbd' : '') }),
    addEventListener: () => { },
  };
  window.window = window;
  const context = vm.createContext(window);

  const scripts = [...html.matchAll(/<script\b[^>]*\bsrc="([^"]+)"[^>]*>/g)].map(m => m[1]);
  for (const src of scripts) {
    const file = path.join(WEB, src);
    vm.runInContext(fs.readFileSync(file, 'utf8'), context, { filename: file });
  }

  const view = byId.get('board');
  const run = code => vm.runInContext(code, context);
  const event = (extra = {}) => ({
    button: 0, pointerId: 1, shiftKey: false, altKey: false, ctrlKey: false, metaKey: false,
    preventDefault() { }, stopPropagation() { }, ...extra,
  });
  let loads = 0;

  const board = {
    scripts, posts, run, view,
    /** The content canvas: the cropped Snap with its marks. */
    get content() { return run('canvas'); },
    /** Sends the host's load message with this Snap and waits for the page's "loaded". */
    async load(pixels, { scale = 1 } = {}) {
      const url = `https://pollux.snap/image?${++loads}`;
      images.set(url, pixels);
      const before = posts.length;
      board.host({ type: 'load', url, scale, dark: false });
      for (let i = 0; i < 10 && !posts.slice(before).some(p => p.type === 'loaded'); i++) await new Promise(r => setImmediate(r));
      if (errors.length) throw errors[0];
      if (!posts.slice(before).some(p => p.type === 'loaded')) throw new Error('the board did not post "loaded"');
    },
    host(msg) { for (const f of hostListeners) f({ data: JSON.stringify(msg) }); },
    pointer(type, p, extra) { view.dispatch('pointer' + type, event({ clientX: p.x, clientY: p.y, ...extra })); },
    click(p, extra) { board.pointer('down', p, extra); board.pointer('up', p, extra); },
    drag(from, to, extra) { board.pointer('down', from, extra); board.pointer('move', to, extra); board.pointer('up', to, extra); },
    key(key, extra) { documentListeners.dispatch('keydown', event({ key, ...extra })); },
    /** The last message of this type the page posted to the host. */
    last(type) { return posts.filter(p => p.type === type).pop(); },
  };
  return board;
}

module.exports = { openBoard };
