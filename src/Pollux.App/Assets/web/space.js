// Space Map: draws what takes the space below a folder as nested blocks, each file's area its share of the bytes.
// The host (SpaceMapWindow.cs) scans and sends the tree; this page only draws it and names nodes back by id, never by
// path. Layout, hit testing and the tree rules live in space-core.js; after changing either file run
// node --test tests/web/*.test.js.
'use strict';

const host = window.chrome && window.chrome.webview;
const post = msg => host && host.postMessage(JSON.stringify(msg));

/** One hue per large file type; every other type shares OTHER. Chosen to stay apart in light and dark. */
const PALETTE = ['#4e79a7', '#f28e2b', '#e15759', '#76b7b2', '#59a14f', '#edc948', '#b07aa1', '#ff9da7', '#9c755f', '#2f9fd8', '#8cd17d', '#d37295'];
const OTHER = '#9aa0a6';
const CLOSED = '#7d8793';
const LABEL_MIN_W = 56, LABEL_MIN_H = 16;

const stage = document.getElementById('stage');
const canvas = document.getElementById('map');
const ctx = canvas.getContext('2d');
const base = document.createElement('canvas'); // the drawn map; hover and selection are painted over a copy of it
const bctx = base.getContext('2d');
const $ = id => document.getElementById(id);

const state = {
  root: null,         // the tree the host sent
  rootPath: '',       // the scanned folder's full path
  byId: new Map(),
  view: null,         // the folder the map shows (zoomed into)
  tiles: [],
  hover: null,        // tile under the pointer
  selected: null,     // selected node (a rest block stands for its folder's rest)
  filter: null,       // file type shown in full while the others fade; null = all
  slots: new Map(),   // file type -> PALETTE index, fixed per scan so colors stay while zooming
  requested: new Set(), // folder ids the host was asked to send in detail
  dark: false,
  accent: '#0f6cbd',
  scanning: false,
};

// ---------------- host messages ----------------

if (host) {
  host.addEventListener('message', e => {
    let m;
    try { m = JSON.parse(e.data); } catch { return; }
    switch (m.type) {
      case 'theme': applyTheme(m.dark, m.accent); break;
      case 'scanning': showOverlay('Scanning…', '', m.path || '', 'Cancel'); state.scanning = true; break;
      case 'progress': if (state.scanning) showOverlay('Scanning…', `${Number(m.files).toLocaleString()} files · ${SpaceCore.formatSize(m.bytes)}`, m.folder || '', 'Cancel'); break;
      case 'tree': load(m); break;
      case 'subtree': graft(m.tree); break;
      case 'cancelled': state.scanning = false; showOverlay('Scan cancelled', '', '', 'Scan Again'); break;
      case 'failed': state.scanning = false; showOverlay('Could not scan', m.text || '', '', 'Scan Again'); break;
      case 'status': $('where').textContent = m.text || ''; $('size').textContent = ''; break;
    }
  });
}

window.addEventListener('error', e => post({ type: 'error', message: String(e.message) }));

function applyTheme(dark, accent) {
  state.dark = !!dark;
  if (typeof accent === 'string' && /^#[0-9a-f]{6}$/i.test(accent)) state.accent = accent;
  document.documentElement.classList.toggle('dark', state.dark);
  render();
}

function showOverlay(title, text, path, button) {
  $('overlay').hidden = false;
  $('ovTitle').textContent = title;
  $('ovText').textContent = text;
  $('ovPath').textContent = path;
  $('cancel').textContent = button;
}

function load(m) {
  state.scanning = false;
  state.root = m.tree;
  state.rootPath = m.path || '';
  state.byId = SpaceCore.index(state.root);
  state.requested = new Set([state.root.i]);
  state.view = state.root;
  state.selected = null;
  state.hover = null;
  state.filter = null;
  state.slots = SpaceCore.colorSlots(SpaceCore.types(state.root), PALETTE.length);
  describe(null); // the path under the pointer of the last scan
  const notes = [];
  if (m.unreadable > 0) notes.push(`${m.unreadable} folder(s) could not be read and count as empty.`);
  if (m.onlineOnly > 0) notes.push(`${Number(m.onlineOnly).toLocaleString()} online-only cloud file(s) take no space here.`);
  if (m.hardLinks > 0) notes.push(`${Number(m.hardLinks).toLocaleString()} more hard link(s) to files counted elsewhere take no space here.`);
  $('note').textContent = notes.join(' ');
  $('overlay').hidden = true;
  render();
}

function graft(tree) {
  if (!state.root || !tree) return;
  const node = SpaceCore.graft(state.byId, tree);
  if (node && isWithin(state.view, node)) render();
  else if (node && isWithin(node, state.view)) render();
}

/** True when node is a or below it. */
function isWithin(node, a) {
  for (let n = node; n; n = n.p) if (n === a) return true;
  return false;
}

// ---------------- drawing ----------------

function render() {
  const w = stage.clientWidth, h = stage.clientHeight, dpr = window.devicePixelRatio || 1;
  for (const c of [canvas, base]) {
    c.width = Math.max(1, Math.round(w * dpr));
    c.height = Math.max(1, Math.round(h * dpr));
  }
  canvas.style.width = w + 'px';
  canvas.style.height = h + 'px';
  bctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  bctx.fillStyle = state.dark ? '#101010' : '#bdbdbd';
  bctx.fillRect(0, 0, w, h);
  if (!state.view) { paint(); return; }
  state.tiles = SpaceCore.layout(state.view, 0, 0, w, h);
  bctx.font = "11px 'Segoe UI Variable Text','Segoe UI',sans-serif";
  bctx.textBaseline = 'top';
  for (const t of state.tiles) drawTile(t);
  renderCrumbs();
  renderTypes();
  updateButtons();
  paint();
}

function colorOf(t) {
  if (t.kind === 'rest') return null;
  if (t.kind === 'closed') return CLOSED;
  const slot = state.slots.get(SpaceCore.extension(t.node.n));
  return slot === undefined ? OTHER : PALETTE[slot];
}

function drawTile(t) {
  if (t.kind === 'folder') {
    bctx.fillStyle = state.dark ? 'rgba(255,255,255,.10)' : 'rgba(0,0,0,.16)';
    if (t.depth > 0) bctx.fillRect(t.x, t.y, t.w, t.h);
    return;
  }

  // A hairline between neighbours where the block is large enough to spare it.
  const gap = t.w >= 3 && t.h >= 3 ? 0.5 : 0;
  const x = t.x + gap, y = t.y + gap, w = t.w - 2 * gap, h = t.h - 2 * gap;
  const faded = state.filter !== null && (t.kind !== 'file' || SpaceCore.extension(t.node.n) !== state.filter);
  bctx.globalAlpha = faded ? 0.18 : 1;
  if (t.kind === 'rest') {
    bctx.fillStyle = state.dark ? '#3a3a3a' : '#d4d4d4';
    bctx.fillRect(x, y, w, h);
    hatch(x, y, w, h);
  } else {
    const color = colorOf(t);
    if (w * h >= 48) {
      // A cushion: lighter towards the top left, darker towards the bottom right, so equal blocks stay apart.
      const g = bctx.createLinearGradient(x, y, x + w, y + h);
      g.addColorStop(0, shade(color, 0.28));
      g.addColorStop(1, shade(color, -0.22));
      bctx.fillStyle = g;
    } else bctx.fillStyle = color;
    bctx.fillRect(x, y, w, h);
  }

  if (w >= LABEL_MIN_W && h >= LABEL_MIN_H) label(t, x, y, w, h);
  bctx.globalAlpha = 1;
}

function hatch(x, y, w, h) {
  bctx.save();
  bctx.beginPath();
  bctx.rect(x, y, w, h);
  bctx.clip();
  bctx.strokeStyle = state.dark ? 'rgba(255,255,255,.08)' : 'rgba(0,0,0,.08)';
  bctx.lineWidth = 1;
  bctx.beginPath();
  for (let d = -h; d < w; d += 6) { bctx.moveTo(x + d, y + h); bctx.lineTo(x + d + h, y); }
  bctx.stroke();
  bctx.restore();
}

function label(t, x, y, w, h) {
  const text = t.kind === 'rest' ? `${Number(t.node.rc).toLocaleString()} smaller items` : t.node.n;
  const size = SpaceCore.formatSize(t.node.s);
  bctx.fillStyle = t.kind === 'rest' ? (state.dark ? '#bbb' : '#444') : 'rgba(0,0,0,.78)';
  bctx.fillText(fit(text, w - 8), x + 4, y + 3);
  if (h >= 30) {
    bctx.fillStyle = t.kind === 'rest' ? (state.dark ? '#999' : '#666') : 'rgba(0,0,0,.55)';
    bctx.fillText(fit(size, w - 8), x + 4, y + 16);
  }
}

/** text cut with an ellipsis to width pixels. */
function fit(text, width) {
  if (bctx.measureText(text).width <= width) return text;
  let lo = 0, hi = text.length;
  while (lo < hi) {
    const mid = (lo + hi + 1) >> 1;
    if (bctx.measureText(text.slice(0, mid) + '…').width <= width) lo = mid; else hi = mid - 1;
  }
  return lo === 0 ? '' : text.slice(0, lo) + '…';
}

/** hex lightened (amount > 0) or darkened (amount < 0) by a share of the way to white or black. */
function shade(hex, amount) {
  const v = parseInt(hex.slice(1), 16);
  const ch = c => Math.round(amount > 0 ? c + (255 - c) * amount : c * (1 + amount));
  return `rgb(${ch((v >> 16) & 255)},${ch((v >> 8) & 255)},${ch(v & 255)})`;
}

/** The map copy plus the selection and hover outlines. */
function paint() {
  ctx.setTransform(1, 0, 0, 1, 0, 0);
  ctx.drawImage(base, 0, 0);
  const dpr = window.devicePixelRatio || 1;
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  const sel = state.selected && state.tiles.find(t => t.node === state.selected);
  if (sel) outline(sel, state.accent, 3);
  if (state.hover) {
    // The folder that holds the hovered block, then the block itself.
    const parent = state.hover.node.p && state.tiles.find(t => t.node === state.hover.node.p && t.depth > 0);
    if (parent) outline(parent, state.dark ? 'rgba(255,255,255,.55)' : 'rgba(0,0,0,.55)', 1);
    outline(state.hover, state.dark ? '#fff' : '#000', 1.5);
  }
}

function outline(t, color, width) {
  ctx.strokeStyle = color;
  ctx.lineWidth = width;
  ctx.strokeRect(t.x + width / 2, t.y + width / 2, Math.max(0, t.w - width), Math.max(0, t.h - width));
}

// ---------------- chrome ----------------

function renderCrumbs() {
  const crumbs = $('crumbs');
  crumbs.textContent = '';
  SpaceCore.trail(state.view).forEach((node, k) => {
    if (k > 0) {
      const sep = document.createElement('i');
      sep.textContent = '›';
      crumbs.append(sep);
    }
    const a = document.createElement('a');
    a.textContent = k === 0 ? state.rootPath || node.n : node.n;
    a.title = `${SpaceCore.formatSize(node.s)}`;
    a.addEventListener('click', () => zoom(node));
    crumbs.append(a);
  });
  $('up').disabled = !state.view.p;
}

function renderTypes() {
  const list = $('types');
  list.textContent = '';
  const types = SpaceCore.types(state.view);
  const total = state.view.s;
  let otherBytes = 0, otherFiles = 0;
  for (const t of types) {
    const slot = state.slots.get(t.ext);
    if (slot === undefined) { otherBytes += t.bytes; otherFiles += t.files; continue; }
    list.append(typeRow(PALETTE[slot], t.ext ? '.' + t.ext : '(no extension)', t, total, t.ext));
  }
  if (otherFiles > 0) list.append(typeRow(OTHER, 'Other types', { bytes: otherBytes, files: otherFiles }, total, null));
}

function typeRow(color, name, t, total, ext) {
  const li = document.createElement('li');
  li.title = `${t.files.toLocaleString()} file(s) · ${SpaceCore.formatSize(t.bytes)} · ${SpaceCore.percent(t.bytes, total)}`;
  const swatch = document.createElement('i');
  swatch.style.background = color;
  const label = document.createElement('span');
  label.textContent = name;
  const size = document.createElement('em');
  size.textContent = SpaceCore.formatSize(t.bytes);
  li.append(swatch, label, size);
  if (ext !== null) {
    li.classList.toggle('on', state.filter === ext);
    li.addEventListener('click', () => { state.filter = state.filter === ext ? null : ext; render(); });
  }
  return li;
}

function updateButtons() {
  const none = !selectedId();
  for (const id of ['reveal', 'open', 'copy']) $(id).disabled = none;
}

function describe(t) {
  if (!t) { $('where').textContent = ''; $('size').textContent = ''; return; }
  const node = t.kind === 'rest' ? t.node.p : t.node;
  const rel = SpaceCore.relativePath(node, state.root);
  const path = rel ? `${state.rootPath.replace(/[\\/]+$/, '')}\\${rel}` : state.rootPath;
  $('where').textContent = t.kind === 'rest' ? `${path}  ·  ${Number(t.node.rc).toLocaleString()} smaller items` : path;
  $('size').textContent = `${SpaceCore.formatSize(t.node.s)}  ${SpaceCore.percent(t.node.s, state.view.s)}`;
}

// ---------------- actions ----------------

/** The id the host acts on: the selected node, or the folder of a selected rest block. */
function selectedId() {
  const n = state.selected;
  if (!n) return null;
  return n.rest ? n.p.i : n.i;
}

function act(type) {
  const id = selectedId();
  if (id !== null) post({ type, id });
}

function zoom(node) {
  if (!node || !node.d || node === state.view) return;
  state.view = node;
  state.hover = null;
  if (!state.requested.has(node.i) && hasRest(node)) {
    state.requested.add(node.i);
    post({ type: 'detail', id: node.i });
  }
  render();
}

function zoomOut() {
  if (state.view && state.view.p) {
    const from = state.view;
    zoom(state.view.p);
    state.selected = from;
    paint();
    updateButtons();
  }
}

/** True when the host left anything out below node, so a zoom should ask for detail. */
function hasRest(node) {
  const stack = [node];
  while (stack.length > 0) {
    const n = stack.pop();
    if (n.r > 0) return true;
    if (n.c) for (const c of n.c) if (c.d) stack.push(c);
  }
  return false;
}

/** The folder a double click zooms into: a folder itself, else the folder that holds the block. */
function folderOf(t) {
  if (t.kind === 'folder' || t.kind === 'closed') return t.node;
  return t.node.p;
}

function point(e) {
  const r = canvas.getBoundingClientRect();
  return { x: e.clientX - r.left, y: e.clientY - r.top };
}

canvas.addEventListener('mousemove', e => {
  if (!state.view) return;
  const { x, y } = point(e);
  const t = SpaceCore.hit(state.tiles, x, y);
  if (t === state.hover) return;
  state.hover = t && t.depth > 0 ? t : null;
  describe(state.hover);
  paint();
});

canvas.addEventListener('mouseleave', () => {
  state.hover = null;
  describe(state.selected && state.tiles.find(t => t.node === state.selected));
  paint();
});

canvas.addEventListener('click', e => {
  if (!state.view) return;
  const { x, y } = point(e);
  const t = SpaceCore.hit(state.tiles, x, y);
  state.selected = t && t.depth > 0 ? t.node : null;
  updateButtons();
  paint();
});

canvas.addEventListener('dblclick', e => {
  if (!state.view) return;
  const { x, y } = point(e);
  const t = SpaceCore.hit(state.tiles, x, y);
  if (t && t.depth > 0) zoom(folderOf(t));
});

canvas.addEventListener('wheel', e => {
  if (!state.view) return;
  e.preventDefault();
  if (e.deltaY > 0) { zoomOut(); return; }
  // Wheel up goes one level down, towards the block under the pointer.
  const { x, y } = point(e);
  const t = SpaceCore.hit(state.tiles, x, y);
  if (!t || t.depth === 0) return;
  const step = SpaceCore.trail(t.node).find(n => n.p === state.view);
  if (step && step.d) zoom(step);
}, { passive: false });

window.addEventListener('keydown', e => {
  const ctrl = e.ctrlKey || e.metaKey;
  if (e.key === 'Escape') {
    e.preventDefault();
    if (state.scanning) post({ type: 'cancel' });
    else if (state.filter !== null) { state.filter = null; render(); }
    else post({ type: 'close' });
  } else if (e.key === 'Backspace' || (e.altKey && e.key === 'ArrowUp')) {
    e.preventDefault();
    zoomOut();
  } else if (e.key === 'Enter' && ctrl) {
    e.preventDefault();
    act('open');
  } else if (e.key === 'Enter') {
    e.preventDefault();
    if (state.selected && state.selected.d && e.shiftKey) zoom(state.selected);
    else act('reveal');
  } else if (ctrl && (e.key === 'c' || e.key === 'C')) {
    e.preventDefault();
    act('copyPath');
  } else if (e.key === 'F5') {
    e.preventDefault();
    post({ type: 'rescan' });
  }
});

$('up').addEventListener('click', zoomOut);
$('reveal').addEventListener('click', () => act('reveal'));
$('open').addEventListener('click', () => act('open'));
$('copy').addEventListener('click', () => act('copyPath'));
$('rescan').addEventListener('click', () => post({ type: 'rescan' }));
$('cancel').addEventListener('click', () => post({ type: state.scanning ? 'cancel' : 'rescan' }));

let resizeTimer = 0;
new ResizeObserver(() => {
  clearTimeout(resizeTimer);
  resizeTimer = setTimeout(render, 60);
}).observe(stage);

post({ type: 'ready' });
