// SVG gauge rings for the panel. A ring's progress is drawn as a solid arc for most themes and as a
// clipped dotted layer for the Dot matrix theme, so widgets only hand over their values.
const center = 'cx="50" cy="50"';
const maskOwnerIds = new WeakMap();
let nextMaskOwnerId = 0;

function maskOwnerSuffix(maskOwner) {
  if (!maskOwner || (typeof maskOwner !== 'object' && typeof maskOwner !== 'function')) return '';
  let id = maskOwnerIds.get(maskOwner);
  if (id === undefined) { id = ++nextMaskOwnerId; maskOwnerIds.set(maskOwner, id); }
  return '-' + id;
}

/** One ring's background, progress arcs and optional pace tick; its clip circle goes into the shared mask. */
function ringLayer({ r, pct, cls = '', style = '', tick = null, clipWidth = 9 }, mask) {
  const c = 2 * Math.PI * r;
  const off = c * (1 - Math.max(0, Math.min(100, pct)) / 100);
  const dash = `stroke-dasharray="${c.toFixed(1)}" stroke-dashoffset="${off.toFixed(1)}"`;
  let mark = '';
  if (tick) {
    const a = tick.elapsed * 2 * Math.PI;
    const pt = (rad) => [50 + Math.cos(a) * rad, 50 + Math.sin(a) * rad].map((v) => v.toFixed(1));
    const [x1, y1] = pt(tick.r1), [x2, y2] = pt(tick.r2);
    const pts = `x1="${x1}" y1="${y1}" x2="${x2}" y2="${y2}"`;
    mark = `<line class="pace-outline" ${pts}/><line class="pace" ${pts}/>`;
  }
  const space = cls ? ` ${cls}` : '';
  const paint = style ? ` style="${style}"` : '';
  return {
    clip: `<circle class="fg-clip${space}" ${center} r="${r}" fill="none" stroke="#fff" stroke-width="${clipWidth}" ${dash}/>`,
    body: `<circle class="bg${space}" ${center} r="${r}"/>` +
      `<circle class="fg-dots${space}" ${center} r="${r}" mask="url(#${mask})"${paint}/>` +
      `<circle class="fg${space}" ${center} r="${r}" ${dash}${paint}/>${mark}`,
  };
}

function ringsSvg(layers, maskOwner) {
  const id = 'pbr-' + layers.map(({ r, pct }) => `${r}-${Math.max(0, Math.min(100, pct)).toFixed(1).replace('.', '_')}`).join('-') + maskOwnerSuffix(maskOwner);
  const parts = layers.map((layer) => ringLayer(layer, id));
  return `<svg viewBox="0 0 100 100"><defs><mask id="${id}">${parts.map((p) => p.clip).join('')}</mask></defs>` +
    `${parts.map((p) => p.body).join('')}</svg>`;
}

export function ringSvg(pct, elapsed, maskOwner) {
  return ringsSvg([{ r: 42, pct, tick: elapsed == null ? null : { elapsed, r1: 35, r2: 49 } }], maskOwner);
}

// Concentric outer/inner rings with individual pace markers; SVG is rotated -90deg by CSS so 0 is 12 o'clock.
export function dualRingSvg(pct1, el1, col1, pct2, el2, col2, maskOwner) {
  // Each pace marker stays on its own ring's track (stroke 7: outer 39.5-46.5, inner 27.5-34.5).
  return ringsSvg([
    { r: 43, pct: pct1, cls: 'qr-out', style: `stroke:${col1}`, tick: el1 == null ? null : { elapsed: el1, r1: 39.5, r2: 47 }, clipWidth: 7 },
    { r: 31, pct: pct2, cls: 'qr-in', style: `stroke:${col2}`, tick: el2 == null ? null : { elapsed: el2, r1: 27.5, r2: 35 }, clipWidth: 7 },
  ], maskOwner);
}
