// SVG gauge rings for the panel; widgets hand over their values and these return the ring markup.

export function ringSvg(pct, elapsed) {
  const r = 42, c = 2 * Math.PI * r;
  const off = c * (1 - Math.max(0, Math.min(100, pct)) / 100);
  let tick = '';
  if (elapsed != null) {
    const a = elapsed * 2 * Math.PI;
    const p = (rad) => [50 + Math.cos(a) * rad, 50 + Math.sin(a) * rad].map((v) => v.toFixed(1));
    const [x1, y1] = p(35), [x2, y2] = p(49);
    const points = `x1="${x1}" y1="${y1}" x2="${x2}" y2="${y2}"`;
    tick = `<line class="pace-outline" ${points}/><line class="pace" ${points}/>`;
  }
  return `<svg viewBox="0 0 100 100"><circle class="bg" cx="50" cy="50" r="${r}"/>` +
    `<circle class="fg" cx="50" cy="50" r="${r}" stroke-dasharray="${c.toFixed(1)}" stroke-dashoffset="${off.toFixed(1)}"/>${tick}</svg>`;
}

const METER_SWEEP = 60; // degrees from the middle of the scale to either end

/** How far the needle leans at a reading of 0 to 100: -60 degrees at the left end, 60 at the right one. */
export const needleAngle = (pct) => (Math.max(0, Math.min(100, pct || 0)) / 100 - 0.5) * 2 * METER_SWEEP;

/** The needle meter (the Gauge's Look): an arc with eleven marks and a needle that points up at half the scale. `hot`, from
    0 to 1, is where the red end of the arc begins; without it the arc has none. Drawn once: a reading only turns .nm-needle. */
export function meterSvg(hot) {
  const at = (part, r) => {
    const a = needleAngle(part * 100) * Math.PI / 180;
    return `${(50 + r * Math.sin(a)).toFixed(1)} ${(53 - r * Math.cos(a)).toFixed(1)}`;
  };
  const arc = (from, to, r) => `M${at(from, r)}A${r} ${r} 0 0 1 ${at(to, r)}`;
  let marks = '';
  for (let i = 0; i <= 10; i++) marks += `<path class="nm-mark${i % 5 ? '' : ' nm-main'}" d="M${at(i / 10, 44)}L${at(i / 10, i % 5 ? 39 : 35.5)}"/>`;
  const red = hot > 0 && hot < 1 ? `<path class="nm-hot" d="${arc(hot, 1, 46.5)}"/>` : '';
  return `<svg viewBox="0 0 100 58" aria-hidden="true"><path class="nm-arc" d="${arc(0, 1, 44)}"/>${red}${marks}` +
    '<path class="nm-needle" d="M48.4 53L49.4 12h1.2L51.6 53z"/><circle class="nm-hub" cx="50" cy="53" r="4"/></svg>';
}

// Concentric outer/inner rings with individual pace markers; SVG is rotated -90deg by CSS so 0 is 12 o'clock.
export function dualRingSvg(pct1, el1, col1, pct2, el2, col2) {
  const layer = (r, pct, el, cls, style, t1, t2) => {
    const c = 2 * Math.PI * r;
    const off = c * (1 - Math.max(0, Math.min(100, pct)) / 100);
    let tick = '';
    if (el != null) {
      const a = el * 2 * Math.PI;
      const pt = (rad) => [50 + Math.cos(a) * rad, 50 + Math.sin(a) * rad].map((v) => v.toFixed(1));
      const [x1, y1] = pt(t1), [x2, y2] = pt(t2);
      const pts = `x1="${x1}" y1="${y1}" x2="${x2}" y2="${y2}"`;
      tick = `<line class="pace-outline" ${pts}/><line class="pace" ${pts}/>`;
    }
    return `<circle class="bg ${cls}" cx="50" cy="50" r="${r}"/>` +
      `<circle class="fg ${cls}" cx="50" cy="50" r="${r}" stroke-dasharray="${c.toFixed(1)}" stroke-dashoffset="${off.toFixed(1)}" style="${style}"/>${tick}`;
  };
  // Each pace marker stays on its own ring's track (stroke 7: outer 39.5-46.5, inner 27.5-34.5).
  return `<svg viewBox="0 0 100 100">${layer(43, pct1, el1, 'qr-out', `stroke:${col1}`, 39.5, 47)}${layer(31, pct2, el2, 'qr-in', `stroke:${col2}`, 27.5, 35)}</svg>`;
}
