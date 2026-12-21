// Snap Board core: the pixel and geometry rules of snap.js, without the DOM, so node can test them
// (tests/web/snap-core.test.js). snap.html loads it as a classic script before snap.js; everything is on SnapCore.
// Points and rectangles are in image pixels unless a name says canvas; pixel buffers are ImageData-like
// { data: RGBA bytes, width, height }.
'use strict';

const SnapCore = (() => {
  /** The box between two corners, whichever way it was dragged. */
  function normRect(a, b) {
    return { x: Math.min(a.x, b.x), y: Math.min(a.y, b.y), w: Math.abs(b.x - a.x), h: Math.abs(b.y - a.y) };
  }

  /** Shift: lines snap to 45°, boxes become squares and circles. */
  function constrain(kind, a, b, shift) {
    if (!shift) return b;
    const dx = b.x - a.x, dy = b.y - a.y;
    if (kind === 'line' || kind === 'arrow') {
      const angle = Math.round(Math.atan2(dy, dx) / (Math.PI / 4)) * (Math.PI / 4);
      const len = Math.hypot(dx, dy);
      return { x: a.x + Math.cos(angle) * len, y: a.y + Math.sin(angle) * len };
    }
    const side = Math.max(Math.abs(dx), Math.abs(dy));
    return { x: a.x + Math.sign(dx || 1) * side, y: a.y + Math.sign(dy || 1) * side };
  }

  /** The area of the image that is exported: the last crop among the marks, or the whole width × height image. */
  function cropArea(marks, width, height) {
    for (let i = marks.length - 1; i >= 0; i--) if (marks[i].kind === 'crop') return marks[i].rect;
    return { x: 0, y: 0, w: width, h: height };
  }

  /** The number of the next step mark: one more than the steps on the board, so an undone step's number is reused. */
  function nextStep(marks) {
    return marks.filter(m => m.kind === 'step').length + 1;
  }

  /** Dark text suits a "#RRGGBB" fill. */
  function isLight(hex) {
    const v = parseInt(hex.slice(1), 16);
    return ((v >> 16) & 255) * 0.299 + ((v >> 8) & 255) * 0.587 + (v & 255) * 0.114 > 160;
  }

  // ---------------- blur and pixelate ----------------

  /**
   * The canvas pixels a blur or pixelate box covers: the box moved by the crop's origin (the content canvas starts
   * there) and clipped to the canvasWidth × canvasHeight canvas, in whole pixels; null when nothing is left.
   */
  function obscureBox(rect, crop, canvasWidth, canvasHeight) {
    const x = Math.max(0, Math.floor(rect.x - crop.x)), y = Math.max(0, Math.floor(rect.y - crop.y));
    const w = Math.min(canvasWidth, Math.ceil(rect.x + rect.w - crop.x)) - x;
    const h = Math.min(canvasHeight, Math.ceil(rect.y + rect.h - crop.y)) - y;
    return w < 1 || h < 1 ? null : { x, y, w, h };
  }

  /** Edge of a pixelate block in image pixels: 10 at 100 %, more on scaled monitors, never below 4. */
  const pixelBlock = scale => Math.max(4, Math.round(10 * scale));

  /**
   * Pixelates the pixels in place: each block × block square (smaller at the right and bottom edges) becomes the true
   * average of all its pixels, opaque. Averaging every pixel is the point: canvas downscaling samples only a few per
   * block, and blocks over dark text then stay dark enough to read it.
   */
  function pixelate(pixels, block) {
    const { data: d, width: w, height: h } = pixels;
    for (let by = 0; by < h; by += block) {
      for (let bx = 0; bx < w; bx += block) {
        const bw = Math.min(block, w - bx), bh = Math.min(block, h - by);
        let r = 0, g = 0, b = 0;
        for (let yy = by; yy < by + bh; yy++) for (let xx = bx; xx < bx + bw; xx++) {
          const i = (yy * w + xx) * 4; r += d[i]; g += d[i + 1]; b += d[i + 2];
        }
        const n = bw * bh; r = Math.round(r / n); g = Math.round(g / n); b = Math.round(b / n);
        for (let yy = by; yy < by + bh; yy++) for (let xx = bx; xx < bx + bw; xx++) {
          const i = (yy * w + xx) * 4; d[i] = r; d[i + 1] = g; d[i + 2] = b; d[i + 3] = 255;
        }
      }
    }
    return pixels;
  }

  /**
   * The blur for a box of canvas pixels: its radius (8 at 100 %, never below 4) and the area it reads, the box plus
   * three radii on each side clipped to the canvas, so the blur near the box's edges mixes in real neighbours.
   */
  function blurArea(box, scale, canvasWidth, canvasHeight) {
    const radius = Math.max(4, Math.round(8 * scale));
    const pad = radius * 3;
    const x = Math.max(0, box.x - pad), y = Math.max(0, box.y - pad);
    return { radius, x, y, w: Math.min(canvasWidth, box.x + box.w + pad) - x, h: Math.min(canvasHeight, box.y + box.h + pad) - y };
  }

  // ---------------- ruler and picker ----------------

  function pixelDiff(d, w, x1, y1, x2, y2) {
    const i = (y1 * w + x1) * 4, j = (y2 * w + x2) * 4;
    return Math.abs(d[i] - d[j]) + Math.abs(d[i + 1] - d[j + 1]) + Math.abs(d[i + 2] - d[j + 2]);
  }

  /**
   * The nearest colour edge to v along one axis (a pixel boundary where neighbours differ clearly), searched reach
   * pixels both ways on row (horizontal) or column at; v itself when there is none, or no pixels. The row or column
   * is the pixel at lies in: a pointer at a pixel centre (56.5 at 100 %) is on row 56, not 57.
   */
  function snapToEdge(pixels, v, at, horizontal, reach) {
    if (!pixels) return v;
    const w = pixels.width, h = pixels.height, d = pixels.data;
    const max = horizontal ? w : h, line = Math.floor(at);
    if (line < 0 || line >= (horizontal ? h : w)) return v;
    const start = Math.round(v);
    for (let k = 0; k <= reach; k++) {
      for (const b of [start - k, start + k]) { // boundary b lies between pixel b-1 and pixel b
        if (b <= 0 || b >= max) continue;
        const diff = horizontal ? pixelDiff(d, w, b - 1, line, b, line) : pixelDiff(d, w, line, b - 1, line, b);
        if (diff > 60) return b;
      }
    }
    return v;
  }

  /**
   * A ruler from a to b over the Snap's own pixels: straight along the dragged axis, each end on the nearest colour
   * edge within 12 px × scale. free (Alt) keeps both points as they are.
   */
  function rulerEnds(pixels, a, b, free, scale) {
    if (free) return { a, b };
    const horizontal = Math.abs(b.x - a.x) >= Math.abs(b.y - a.y);
    const reach = Math.round(12 * scale);
    if (horizontal) {
      const y = a.y;
      return { a: { x: snapToEdge(pixels, a.x, y, true, reach), y }, b: { x: snapToEdge(pixels, b.x, y, true, reach), y } };
    }
    const x = a.x;
    return { a: { x, y: snapToEdge(pixels, a.y, x, false, reach) }, b: { x, y: snapToEdge(pixels, b.y, x, false, reach) } };
  }

  /** "240 px", plus the size at 100 % when the Snap came from a scaled monitor ("240 px · 160 at 100 %"). */
  function rulerLabel(m, scale) {
    const dx = Math.abs(Math.round(m.b.x - m.a.x)), dy = Math.abs(Math.round(m.b.y - m.a.y));
    const len = dx && dy ? Math.round(Math.hypot(dx, dy)) : dx + dy;
    let text = `${len} px`;
    if (dx && dy) text += ` (${dx} × ${dy})`;
    if (scale !== 1) text += ` · ${Math.round(len / scale)} at 100 %`;
    return text;
  }

  /**
   * Where a ruler's label box (w × h) goes: centred on the ruler's middle mx, its top at below; above the ruler
   * (bottom at above) when it would run past the bottom; and moved to stay inside area, the crop, so no edge cuts it.
   */
  function rulerLabelBox(mx, below, above, w, h, area) {
    const y = below + h > area.y + area.h ? above - h : below;
    return {
      x: Math.max(area.x, Math.min(mx - w / 2, area.x + area.w - w)),
      y: Math.max(area.y, Math.min(y, area.y + area.h - h)),
    };
  }

  /**
   * The colour of the pixels at image point p as "#RRGGBB"; "" outside them. Pass the Snap's own pixels, never the
   * rendered canvas: that one holds the marks (a ruler's white label) and starts at the crop's origin.
   */
  function colorAt(pixels, p) {
    const x = Math.floor(p.x), y = Math.floor(p.y);
    if (!pixels || x < 0 || y < 0 || x >= pixels.width || y >= pixels.height) return '';
    const i = (y * pixels.width + x) * 4, d = pixels.data;
    return '#' + [d[i], d[i + 1], d[i + 2]].map(v => v.toString(16).padStart(2, '0')).join('').toUpperCase();
  }

  return Object.freeze({
    normRect, constrain, cropArea, nextStep, isLight,
    obscureBox, pixelBlock, pixelate, blurArea,
    snapToEdge, rulerEnds, rulerLabel, rulerLabelBox, colorAt,
  });
})();
