// Canvas charts for the panel. Widgets hand over their data and options; the theme that draws it (lines and
// gradients, or the Nothing theme's dot matrix) is chosen here, so widgets do not carry theme branches.

export const HIST = 90;

/** E-ink's High contrast look is on (applyTheme): charts then draw a thick line and no pale fill. */
export const highContrast = () => document.body.classList.contains('e-ink-contrast');
/** The green or red of a price change, as a colour a canvas takes: darker for E-ink's High contrast. */
export const changeColor = (green) => (highContrast() ? (green ? '#006b3c' : '#c4001a') : (green ? '#22c55e' : '#ef4444'));

/** An element's inner size, kept by an observer: asking the element itself between two updates lays the page out each time. */
const boxes = new WeakMap();
const boxWatch = new ResizeObserver((entries) => { for (const { target } of entries) boxes.set(target, [target.clientWidth, target.clientHeight]); });
export function boxOf(el) {
  let box = boxes.get(el);
  if (!box) {
    box = [el.clientWidth, el.clientHeight];
    if (box[0] && box[1] && el.nodeType === 1) { boxes.set(el, box); boxWatch.observe(el); } // not laid out yet: ask again next time
  }
  return box;
}

export function sizeCanvas(c, [cw, ch] = [c.clientWidth, c.clientHeight]) {
  const dpr = window.devicePixelRatio || 1;
  const w = Math.max(1, Math.round(cw * dpr)), hh = Math.max(1, Math.round(ch * dpr));
  if (c.width !== w || c.height !== hh) { c.width = w; c.height = hh; }
  return [c.getContext('2d'), w, hh, dpr];
}

export function whiteChartDash(index) {
  return index ? [2 + index, 3] : [];
}

// ---------------------------------------------------------------- the Nothing theme's dot matrix
const dotTheme = () => document.body.dataset.theme === 'nothing';
const cssColor = (name, fallback) => {
  const v = getComputedStyle(document.documentElement).getPropertyValue(name).trim();
  return v || fallback;
};
const accentRed = () => cssColor('--nt-red', '#d71921');

/** A dot-matrix grid over a canvas. Dot centres are (column, row); dot() takes the radius and alpha. */
function dotGrid(g, w, hh, dpr, cell = 6) {
  const cols = Math.max(1, Math.floor(w / (cell * dpr)));
  const rows = Math.max(1, Math.floor(hh / (cell * dpr)));
  const sw = w / cols, sh = hh / rows, unit = Math.min(sw, sh);
  const cx = (c) => (c + 0.5) * sw, cy = (r) => (r + 0.5) * sh;
  const dot = (c, r, radius, alpha = 1) => {
    g.globalAlpha = alpha;
    g.beginPath();
    g.arc(cx(c), cy(r), radius, 0, Math.PI * 2);
    g.fill();
  };
  const background = (style = 'rgba(255, 255, 255, 0.13)') => {
    g.fillStyle = style;
    for (let r = 0; r < rows; r++) for (let c = 0; c < cols; c++) dot(c, r, unit * 0.17, 1);
  };
  return { g, cols, rows, cx, cy, dot, background, radius: unit * 0.36 };
}

/** Shade under a series: from just below each column's lit dot to the bottom, or between it and a baseline row. */
function dotFill(grid, rows, color, baseline = null, alpha = 0.72) {
  grid.g.fillStyle = color;
  for (let c = 0; c < grid.cols; c++) {
    const top = rows[c];
    if (top < 0) continue;
    if (baseline == null) {
      for (let r = top + 1; r < grid.rows; r++) grid.dot(c, r, grid.radius * 0.9, alpha);
    } else {
      const a = Math.min(top, baseline), b = Math.max(top, baseline);
      for (let r = a + 1; r < b; r++) grid.dot(c, r, grid.radius * 0.9, alpha);
    }
  }
}

/** Light the curve itself: one dot per column with a value. */
function dotTops(grid, rows, color, scale = 1, alpha = 1) {
  grid.g.fillStyle = color;
  for (let c = 0; c < grid.cols; c++) {
    if (rows[c] >= 0) grid.dot(c, rows[c], grid.radius * scale, alpha);
  }
}

/** A row of smaller dots every `step` columns, for a baseline or an average/max marker. */
function dotRow(grid, row, color, scale = 1, alpha = 1, step = 1) {
  grid.g.fillStyle = color;
  for (let c = 0; c < grid.cols; c += step) grid.dot(c, row, grid.radius * scale, alpha);
}

/** An area chart: the curve and its shading are lit dots on a dot-matrix grid. */
function dotMatrixChart(g, w, hh, dpr, series) {
  const grid = dotGrid(g, w, hh, dpr, 6);
  grid.background();
  const step = w / (HIST - 1);
  const plots = series.filter((s) => s.data.length >= 2).map((s) => {
    const data = s.data, max = s.max || 1;
    const x0 = w - (data.length - 1) * step;
    const tops = new Array(grid.cols).fill(-1);
    for (let c = 0; c < grid.cols; c++) {
      const xL = c * w / grid.cols, xR = (c + 1) * w / grid.cols;
      let i0 = Math.ceil((xL - x0) / step), i1 = Math.floor((xR - x0) / step);
      if (i0 > i1) { const mid = Math.round(((xL + xR) / 2 - x0) / step); i0 = i1 = mid; }
      if (i1 < 0 || i0 > data.length - 1) continue;
      let v = -Infinity;
      for (let i = Math.max(0, i0); i <= Math.min(data.length - 1, i1); i++) v = Math.max(v, data[i]);
      if (!Number.isFinite(v)) continue;
      tops[c] = Math.round((1 - Math.max(0, Math.min(1, v / max))) * (grid.rows - 1));
    }
    return { ...s, tops };
  });
  // Fill every series first, then light its top dots, so one series' columns never cover another's edge.
  for (const p of plots) dotFill(grid, p.tops, p.color);
  for (const p of plots) dotTops(grid, p.tops, p.color);
  // A single series marks its newest value with the theme's red dot, like Nothing's own widget.
  if (plots.length === 1) {
    const tops = plots[0].tops;
    for (let c = grid.cols - 1; c >= 0; c--) if (tops[c] >= 0) {
      grid.g.fillStyle = accentRed();
      grid.dot(c, tops[c], grid.radius, 1);
      break;
    }
  }
  g.globalAlpha = 1;
}

/** Draws series as area charts. series: [{ data, color, max }] */
export function chart(canvas, series, opts = {}) {
  const box = boxOf(canvas); // drawn with every state, between other widgets' updates
  if (!box[0]) return;
  const [g, w, hh, dpr] = sizeCanvas(canvas, box);
  g.clearRect(0, 0, w, hh);
  const white = document.body.dataset.theme === 'white', strong = highContrast();
  if (dotTheme()) {
    dotMatrixChart(g, w, hh, dpr, series);
    return;
  }
  if (opts.grid) {
    g.strokeStyle = strong ? '#666' : white ? '#bcbcbc' : 'rgba(255,255,255,0.06)';
    g.lineWidth = 1;
    for (let i = 1; i < 4; i++) { const y = Math.round((hh * i) / 4) + 0.5; g.beginPath(); g.moveTo(0, y); g.lineTo(w, y); g.stroke(); }
  }
  const top = 4 * dpr, step = w / (HIST - 1);
  const rendered = (white ? series.map((s, i) => ({ ...s, dash: whiteChartDash(i) })) : series)
    .filter(s => s.data.length >= 2);
  const trace = ({ data, max = 1 }) => {
    max = max || 1;
    const x0 = w - (data.length - 1) * step;
    const y = v => hh - (Math.min(v, max) / max) * (hh - top);
    g.beginPath();
    g.moveTo(x0, y(data[0]));
    for (let i = 1; i < data.length; i++) g.lineTo(x0 + i * step, y(data[i]));
    return x0;
  };
  // Draw all shading first so a higher series cannot paint over a different series' line.
  // On e-ink with High contrast there is none: a pale fill is dithered into grey dots.
  if (!strong) for (const s of rendered) {
    const x0 = trace(s);
    g.lineTo(w, hh);
    g.lineTo(x0, hh);
    g.closePath();
    const grad = g.createLinearGradient(0, 0, 0, hh);
    grad.addColorStop(0, s.color + (white ? '18' : '55'));
    grad.addColorStop(1, s.color + '00');
    g.fillStyle = grad;
    g.fill();
  }
  g.lineWidth = (strong ? 3 : 1.6) * dpr;
  g.lineJoin = 'round';
  for (const s of rendered) {
    trace(s);
    g.strokeStyle = s.color;
    if (white) g.setLineDash(s.dash.map(length => length * dpr));
    g.stroke();
  }
  if (white) g.setLineDash([]);
}

/** A small line sparkline; the Nothing theme draws the same data as dots with a red latest value. */
export function sparkLine(canvas, data, col) {
  if (!canvas.clientWidth || !data || data.length < 2) return;
  const [g, w, hh, dpr] = sizeCanvas(canvas);
  g.clearRect(0, 0, w, hh);
  const min = Math.min(...data), max = Math.max(...data), span = max - min || 1;
  if (dotTheme()) {
    const grid = dotGrid(g, w, hh, dpr, 4);
    grid.background();
    const tops = [];
    for (let c = 0; c < grid.cols; c++) {
      const i = Math.round((c / Math.max(1, grid.cols - 1)) * (data.length - 1));
      tops.push(Math.round((1 - (data[i] - min) / span) * (grid.rows - 1)));
    }
    dotFill(grid, tops, col);
    dotTops(grid, tops, col);
    g.fillStyle = accentRed();
    grid.dot(grid.cols - 1, tops[tops.length - 1], grid.radius, 1);
    g.globalAlpha = 1;
    return;
  }
  g.beginPath();
  data.forEach((v, i) => { const x = (i / (data.length - 1)) * w, y = hh - 2 * dpr - ((v - min) / span) * (hh - 4 * dpr); i ? g.lineTo(x, y) : g.moveTo(x, y); });
  g.strokeStyle = col; g.lineWidth = (highContrast() ? 3 : 1.5) * dpr; g.lineJoin = 'round'; g.stroke();
}

/** The 2-minute (collector) or 60-second (RTSS) FPS chart: filled area, average and max dashed (or dotted in Nothing). */
export function gameChart(cv, hist, avg, max, opts) {
  const dpr = Math.min(2, window.devicePixelRatio || 1);
  const w = cv.clientWidth, hgt = cv.clientHeight;
  if (!w || !hgt) return;
  if (cv.width !== Math.round(w * dpr) || cv.height !== Math.round(hgt * dpr)) { cv.width = Math.round(w * dpr); cv.height = Math.round(hgt * dpr); }
  const g = cv.getContext('2d');
  g.setTransform(dpr, 0, 0, dpr, 0, 0);
  g.clearRect(0, 0, w, hgt);
  const fullWidth = !!(opts && opts.fullWidth);
  const clean = Array.isArray(hist) ? hist.filter((v) => typeof v === 'number' && Number.isFinite(v) && v >= 0) : [];
  const top = Math.max(max || 0, avg || 0, ...(clean.length ? clean : [0]));
  const ceil = fullWidth
    ? Math.max(30, Math.ceil((top * 1.12) / 10) * 10)
    : ([30, 60, 120, 144, 240, 360, 480, 720, 1000].find((v) => v >= top * 1.15) || Math.max(30, Math.ceil(top * 1.2)));
  const padTop = fullWidth ? 6 : 8;
  const padBot = fullWidth ? 4 : 4;
  const usableH = Math.max(1, hgt - padTop - padBot);
  const yOf = (v) => hgt - padBot - (Math.min(Math.max(0, v), ceil) / ceil) * usableH;
  const accent = getComputedStyle(cv).getPropertyValue('--accent').trim() || '#60a5fa';
  // --accent is rgb(...) on the panel: appending a hex alpha would be an invalid color and throw
  const withAlpha = (a, hexSuffix, numAlpha) => {
    if (/^#[0-9a-f]{6}$/i.test(a)) return a + hexSuffix;
    const m = a.match(/(\d+)[^\d]+(\d+)[^\d]+(\d+)/);
    return m ? `rgba(${m[1]},${m[2]},${m[3]},${numAlpha})` : a;
  };
  const strong = highContrast();
  const n = Math.max(2, clean.length);
  const x0 = fullWidth ? 2 : w - Math.min(w, n * 3) + 8;   // collector fills from right; RTSS spans full chart width
  const xEnd = fullWidth ? w - 2 : w - 8;
  const spanX = Math.max(1, xEnd - x0);
  if (dotTheme()) {
    const grid = dotGrid(g, w, hgt, 1, 5);
    grid.background();
    const rowOf = (v) => Math.round((1 - Math.min(Math.max(0, v), ceil) / ceil) * (grid.rows - 1));
    const rows = new Array(grid.cols).fill(-1);
    for (let c = 0; c < grid.cols; c++) {
      const t = (grid.cx(c) - x0) / spanX;
      if (t < 0 || t > 1) continue;
      rows[c] = rowOf(clean[Math.round(t * Math.max(0, clean.length - 1))]);
    }
    dotFill(grid, rows, accent);
    dotTops(grid, rows, accent);
    if (max != null) dotRow(grid, rowOf(max), '#f87171', 0.55, 0.8, 2);
    if (avg != null) dotRow(grid, rowOf(avg), '#4ade80', 0.55, 0.8, 2);
    g.globalAlpha = 1;
    return;
  }
  if (fullWidth) {
    g.strokeStyle = strong ? '#666' : 'rgba(255,255,255,0.08)';
    g.lineWidth = 1;
    g.beginPath();
    g.moveTo(0, hgt - padBot + 0.5);
    g.lineTo(w, hgt - padBot + 0.5);
    g.moveTo(0, yOf(ceil / 2));
    g.lineTo(w, yOf(ceil / 2));
    g.stroke();
  }
  if (clean.length) {
    const grad = g.createLinearGradient(0, 0, 0, hgt);
    grad.addColorStop(0, withAlpha(accent, '55', 0.33));
    grad.addColorStop(1, withAlpha(accent, '08', 0.03));
    g.beginPath();
    if (clean.length === 1) {
      const y = yOf(clean[0]);
      g.moveTo(x0, y);
      g.lineTo(xEnd, y);
    } else {
      clean.forEach((v, i) => {
        const x = x0 + spanX * (i / (clean.length - 1));
        i ? g.lineTo(x, yOf(v)) : g.moveTo(x, yOf(v));
      });
    }
    g.strokeStyle = accent;
    g.lineWidth = strong ? 3 : 1.6;
    g.stroke();
    g.lineTo(xEnd, hgt - padBot);
    g.lineTo(x0, hgt - padBot);
    g.closePath();
    g.fillStyle = grad;
    if (!strong) g.fill();
  }
  const dash = (v, color) => {
    if (v == null || !clean.length) return;
    g.beginPath();
    g.setLineDash([4, 4]);
    g.strokeStyle = color;
    g.lineWidth = 1;
    g.moveTo(0, yOf(v));
    g.lineTo(w, yOf(v));
    g.stroke();
    g.setLineDash([]);
  };
  dash(max, '#f87171');
  dash(avg, '#4ade80');
}

/** A Stocks chart tile: intraday area over yesterday's close, average/max markers or the Nothing dot matrix. */
export function stockChart(canvas, q, opts = {}) {
  const greenUp = opts.greenUp === true, emptyText = opts.emptyText || '';
  const [ctx, w, hh, dpr] = sizeCanvas(canvas);
  const W2 = w, H2 = hh;
  ctx.clearRect(0, 0, W2, H2);
  // frame: the day's open as baseline; prices scale to the data with padding
  const pts = q.points || [];
  if (pts.length < 2) {
    // visible reason instead of a blank tile
    ctx.fillStyle = '#888';
    ctx.font = '11px sans-serif';
    ctx.textAlign = 'center';
    ctx.fillText(emptyText, W2 / 2, H2 / 2);
    return;
  }
  const prices = pts.map((p) => p[1]);
  const open = prices[0];
  // prevClose is the 0% baseline; the scale must include it and the last price
  const prev = q.prevClose > 0 ? q.prevClose : open;
  const last = prices[prices.length - 1];
  const lo = Math.min(...prices, prev), hi = Math.max(...prices, prev);
  const span = (hi - lo) || Math.abs(hi) * 0.001 || 1;
  const pad = H2 * 0.10;
  const up = last >= prev;
  const strong = highContrast();
  const col = changeColor(up === greenUp);
  // grid lines (3 horizontal)
  ctx.strokeStyle = strong ? '#666' : 'rgba(128,128,128,0.18)';
  ctx.lineWidth = 1;
  for (let i = 1; i < 3; i++) {
    const y = pad + ((H2 - pad * 2) * i) / 3;
    ctx.beginPath(); ctx.moveTo(0, y); ctx.lineTo(W2, y); ctx.stroke();
  }
  // 0% baseline (yesterday's close) dashed
  const oy = pad + (H2 - pad * 2) * (1 - (prev - lo) / span);
  ctx.setLineDash([3, 3]);
  ctx.strokeStyle = strong ? '#000' : 'rgba(128,128,128,0.45)';
  ctx.beginPath(); ctx.moveTo(0, oy); ctx.lineTo(W2, oy); ctx.stroke();
  ctx.setLineDash([]);
  // x mapping: by clock time on the market's full-day axis, so a
  // half-day chart only fills the left part (like 同花顺). Codes:
  // sh/sz = A-shares (09:15 auction .. 15:30), hk = 09:30..16:00,
  // anything else falls back to index-based spread.
  const t0 = String(pts[0][0] || '');
  let total = 0, elapsed = (i) => i;
  if (t0.length === 4 && /^\d{4}$/.test(t0)) {
    const mins = (s) => ((+s.slice(0, 2)) * 60 + (+s.slice(2)));
    if (/^(sh|sz)/.test(String(q.code || ''))) {
      const start = mins('0915');               // auction included
      total = mins('1530') - start;             // to 15:30 after-hours
      elapsed = (i) => mins(pts[i][0]) - start;
    } else if (/^hk/.test(String(q.code || ''))) {
      const start = mins('0930');
      total = mins('1600') - start;
      elapsed = (i) => mins(pts[i][0]) - start;
    }
  }
  const n = pts.length;
  const x = (i) => (total > 0
    ? (elapsed(i) / total) * W2
    : (i / (n - 1)) * W2);
  const y = (p) => pad + (H2 - pad * 2) * (1 - (p - lo) / span);
  const lastLabel = String(Math.round(last * 100) / 100);
  if (dotTheme()) {
    const grid = dotGrid(ctx, W2, H2, dpr, 5);
    grid.background();
    const baseRow = Math.round((1 - (prev - lo) / span) * (grid.rows - 1));
    const rows = new Array(grid.cols).fill(-1);
    pts.forEach(([, p], i) => {
      const c = Math.max(0, Math.min(grid.cols - 1, Math.floor((x(i) / W2) * grid.cols)));
      rows[c] = Math.round((1 - (p - lo) / span) * (grid.rows - 1));
    });
    dotFill(grid, rows, col, baseRow);
    dotRow(grid, baseRow, 'rgba(255, 255, 255, 0.38)', 0.5, 1);
    dotTops(grid, rows, col);
    ctx.globalAlpha = 1;
    ctx.fillStyle = col;
    ctx.font = `${Math.max(10, Math.round(H2 * 0.12))}px "PB Nothing Mono", monospace`;
    ctx.textAlign = 'right';
    ctx.fillText(lastLabel, W2 - 2, pad - 1);
    return;
  }
  ctx.strokeStyle = col;
  ctx.lineWidth = strong ? 3 : Math.max(1.5, dpr > 1 ? 1.5 : 1);
  ctx.beginPath();
  pts.forEach(([t, p], i) => {
    const px = x(i), py = y(p);
    if (i === 0) ctx.moveTo(px, py); else ctx.lineTo(px, py);
  });
  ctx.stroke();
  // fill between the line and the 0% baseline (prevClose), gradient fading down
  ctx.lineTo(x(n - 1), y(prev));
  ctx.lineTo(x(0), y(prev));
  ctx.closePath();
  const g = ctx.createLinearGradient(0, pad, 0, H2);
  const c = (up !== greenUp) ? '239,68,68' : '34,197,94';
  g.addColorStop(0, `rgba(${c},0.22)`);
  g.addColorStop(1, `rgba(${c},0.03)`);
  ctx.fillStyle = g;
  if (!strong) ctx.fill();
  // last price label (top-right; the name lives in the tile header, not here)
  ctx.fillStyle = col;
  ctx.font = `${Math.max(10, Math.round(H2 * 0.12))}px sans-serif`;
  ctx.textAlign = 'right';
  ctx.fillText(lastLabel, W2 - 2, pad - 1);
}
