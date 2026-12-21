// The mark a check leaves on the stone: many fine hairlines, like metal rubbed on slate.
const LOOK = {
  healthy: { len: .97, gaps: .05, colors: ['#b8892b', '#d3a647', '#a37822'], alpha: .9 },
  warning: { len: .72, gaps: .12, short: true, colors: ['#b8892b', '#cfa044'], alpha: .9 },
  critical: { len: .3, gaps: .2, colors: ['#a63d2f', '#c25542'], alpha: .95 },
  unknown: { len: .97, gaps: .8, colors: ['#93a29e'], alpha: .22 },
};
function random(seed) {
  let a = 2166136261;
  for (const c of seed) a = Math.imul(a ^ c.charCodeAt(0), 16777619);
  return () => { a = Math.imul(a ^ (a >>> 15), a | 1); a ^= a + Math.imul(a ^ (a >>> 7), a | 61); return ((a ^ (a >>> 14)) >>> 0) / 4294967296; };
}
export function streak(canvas, severity, seed, part = 1) {
  const dpr = devicePixelRatio || 1, W = canvas.clientWidth, H = canvas.clientHeight, c = canvas.getContext('2d');
  if (canvas.width !== Math.round(W * dpr)) { canvas.width = Math.round(W * dpr); canvas.height = Math.round(H * dpr); }
  c.setTransform(dpr, 0, 0, dpr, 0, 0);
  c.clearRect(0, 0, W, H);
  const k = LOOK[severity] ?? LOOK.unknown, r = random(seed), thick = severity === 'unknown' ? 5 : 15, limit = W * part;
  // Breaks shared by all hairlines, so a warning reads as a broken mark and not as a paler one.
  const breaks = severity === 'warning' ? [.2, .43, .66, .85].map(x => [x + r() * .04, .02 + r() * .025]) : [];
  for (let y = (H - thick) / 2; y < (H + thick) / 2; y += .55) {
    const edge = Math.abs(y - H / 2) / (thick / 2), full = W * k.len;
    let x = r() * 10 * (1 + edge * 2);
    const end = full - r() * (12 + 46 * edge);
    c.lineWidth = .5 + r() * .5;
    while (x < end) {
      const run = k.short ? 5 + r() * 12 : 14 + r() * 90, gone = r() < k.gaps * (.3 + edge * .8), a = x, b = Math.min(x + run, end, limit);
      const f = (a + b) / 2 / full, broken = breaks.some(([p, w]) => Math.abs(f - p) < w);
      const color = k.colors[Math.floor(r() * k.colors.length)], alpha = k.alpha * (.55 + r() * .45);
      if (!gone && !broken && b > a) { c.strokeStyle = color; c.globalAlpha = alpha; c.beginPath(); c.moveTo(a, y); c.lineTo(b, y + (r() - .5) * .4); c.stroke(); }
      x += run;
    }
  }
  c.globalAlpha = 1;
}
/** Draws all marks once, left to right, one shortly after the other. */
export function rub(items) {
  if (matchMedia('(prefers-reduced-motion: reduce)').matches) return items.forEach(i => streak(i.canvas, i.severity, i.id));
  const t0 = performance.now(), each = 620, lag = 70;
  const step = t => {
    let busy = false;
    items.forEach((i, n) => {
      const p = Math.min(1, Math.max(0, (t - t0 - n * lag) / each));
      if (i.done || !i.canvas.isConnected) return;
      streak(i.canvas, i.severity, i.id, 1 - (1 - p) ** 3);
      if (p < 1) busy = true; else i.done = true;
    });
    if (busy) requestAnimationFrame(step);
  };
  requestAnimationFrame(step);
}
