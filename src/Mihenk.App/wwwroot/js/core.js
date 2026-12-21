// Bridge, DOM helper, language, formatting, dialogs.
const pending = new Map(), handlers = new Map();
let seq = 0;
const host = window.chrome?.webview;
host?.addEventListener('message', ({ data: m }) => {
  if (m.type === 'event') return handlers.get(m.name)?.forEach(f => f(m.data));
  const p = pending.get(m.id);
  if (!p) return;
  pending.delete(m.id);
  m.ok ? p.resolve(m.result) : p.reject(Object.assign(new Error(m.error.message), { code: m.error.code }));
});
export const call = (method, params = {}) => new Promise((resolve, reject) => {
  const id = `r${++seq}`;
  pending.set(id, { resolve, reject });
  host.postMessage({ type: 'request', id, method, params });
});
/** Subscribes to a host event; returns the unsubscribe function. */
export const on = (name, f) => {
  if (!handlers.has(name)) handlers.set(name, new Set());
  handlers.get(name).add(f);
  return () => handlers.get(name).delete(f);
};

export const state = { lang: 'tr', settings: null, targets: [], health: null, battery: null, internet: null, checkedAt: null };
export const L = (tr, en) => state.lang === 'tr' ? tr : en;
const locale = () => L('tr-TR', 'en-GB');

/** el('p.quiet', {onclick}, 'text', child) - text is always set as text, never as HTML. */
export function el(spec, props, ...kids) {
  const [tag, ...cls] = spec.split('.');
  const e = document.createElement(tag || 'div');
  if (cls.length) e.className = cls.join(' ');
  if (props instanceof Node || Array.isArray(props) || typeof props !== 'object' || props === null) { kids.unshift(props); props = {}; }
  for (const [k, v] of Object.entries(props)) {
    if (v == null) continue;
    if (k in e && k !== 'list') e[k] = v; else e.setAttribute(k, v);
  }
  e.append(...kids.flat(3).filter(k => k != null && k !== false));
  return e;
}

export const num = (v, d = 0) => v == null ? '–' : v.toLocaleString(locale(), { maximumFractionDigits: d });
export const pct = (v, d = 1) => v == null ? '–' : L(`%${num(v, d)}`, `${num(v, d)}%`);
export const ms = v => v == null ? '–' : `${num(v, v < 10 ? 1 : 0)} ms`;
/** Average ping of the internet targets over the last minute; router and DNS lookups are left out. */
export function latency(status) {
  const v = status.targets.filter(t => t.window.rttAvgMs != null && state.targets.find(x => x.id === t.targetId)?.kind === 'icmp').map(t => t.window.rttAvgMs);
  return v.length ? v.reduce((a, b) => a + b) / v.length : null;
}
export function bytes(b) {
  const u = ['B', 'KB', 'MB', 'GB', 'TB'];
  let i = 0;
  while (b >= 1024 && i < 4) { b /= 1024; i++; }
  return `${num(b, i > 2 ? 1 : 0)} ${u[i]}`;
}
export const time = t => new Date(t).toLocaleTimeString(locale(), { hour: '2-digit', minute: '2-digit' });
export const dateTime = t => new Date(t).toLocaleString(locale(), { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' });
export function duration(v) {
  const s = Math.round(v / 1000), m = Math.floor(s / 60), h = Math.floor(m / 60);
  if (h) return L(`${h} sa ${m % 60} dk`, `${h} h ${m % 60} min`);
  if (m) return L(`${m} dk ${s % 60} sn`, `${m} min ${s % 60} s`);
  return L(`${s} sn`, `${s} s`);
}

let toastTimer;
export function toast(text) {
  const t = document.getElementById('toast');
  t.textContent = text;
  t.classList.add('on');
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => t.classList.remove('on'), 5000);
}
export function fail(e) {
  if (e.code === 'cancelled') return toast(L('Durduruldu.', 'Stopped.'));
  toast(e.code === 'not_found' ? L(`Bulunamadı: ${e.message}`, `Not found: ${e.message}`) : L(`İşlem tamamlanmadı: ${e.message}`, `That did not finish: ${e.message}`));
}
export const saved = r => r?.saved && toast(L(`Kaydedildi: ${r.path}`, `Saved: ${r.path}`));

/** Asks before anything that changes the computer. Resolves to true only on the confirm button. */
export const confirm = ({ title, text, command, action }) => new Promise(done => {
  const d = document.getElementById('dlg');
  d.replaceChildren(el('h2', title), el('p', text), command ? el('pre', command) : '',
    el('div.row', el('button', { onclick: () => d.close('') }, L('Vazgeç', 'Cancel')), el('button.main', { onclick: () => d.close('yes') }, action)));
  d.returnValue = '';
  d.onclose = () => done(d.returnValue === 'yes');
  d.showModal();
});

/** Button that disables itself while its work runs and reports failures. */
export const btn = (label, work, cls = '') => {
  const b = el('button' + cls, { type: 'button' }, label);
  b.onclick = async () => {
    b.disabled = true;
    try { await work(b); } catch (e) { fail(e); } finally { b.disabled = false; }
  };
  return b;
};
export const head = (title, sub, ...actions) => el('div.top', el('div', el('h1', title), sub ? el('p.quiet', sub) : ''), el('div.row', actions));
export const facts = pairs => el('dl.facts', pairs.map(([k, v, c]) => el('div', el('dt', k), el('dd' + (c ? '.' + c : ''), v))));
export function table(cols, rows, cls = '') {
  return el('table' + cls,
    el('colgroup', cols.map(([, w]) => { const c = el('col'); if (w) c.style.width = w; return c; })),
    el('thead', el('tr', cols.map(([n]) => el('th', n)))), el('tbody', rows));
}
export const check = (label, checked, onchange) => el('label.check', el('input', { type: 'checkbox', checked, onchange: e => onchange?.(e.target.checked) }), label);

/** Line chart; null values break the line. */
export function chart(points, { height = 190, unit = '', label, from, to, xlabel = time }) {
  const NS = 'http://www.w3.org/2000/svg', box = el('div');
  const s = (t, a, txt) => { const e = document.createElementNS(NS, t); for (const k in a) e.setAttribute(k, a[k]); if (txt) e.textContent = txt; return e; };
  const draw = () => {
    const W = box.clientWidth; if (!W) return;
    const left = 58, bottom = 24, H = height, good = points.filter(p => p.y != null);
    const top = Math.max(1, ...good.map(p => p.y)) * 1.15, x0 = from ?? points[0]?.x, x1 = to ?? points.at(-1)?.x;
    const X = x => left + (x - x0) / ((x1 - x0) || 1) * (W - left - 4), Y = y => 6 + (1 - y / top) * (H - bottom - 6);
    const g = s('svg', { class: 'chart', height: H, viewBox: `0 0 ${W} ${H}`, role: 'img', 'aria-label': label });
    for (const f of [0, .5, 1]) {
      const v = top * f;
      g.append(s('line', { x1: left, x2: W, y1: Y(v), y2: Y(v), stroke: 'var(--line)', 'stroke-width': 1 }), s('text', { x: left - 8, y: Y(v) + 4, 'text-anchor': 'end' }, `${num(v)}${unit}`));
    }
    let d = '', open = false;
    for (const p of points) { if (p.y == null) { open = false; continue; } d += `${open ? 'L' : 'M'}${X(p.x).toFixed(1)} ${Y(p.y).toFixed(1)}`; if (!open) d += 'h.01'; open = true; }
    g.append(s('path', { d, fill: 'none', stroke: 'var(--ink)', 'stroke-width': 1.75, 'stroke-linejoin': 'round', 'stroke-linecap': 'round' }));
    g.append(s('text', { x: left, y: H - 4 }, xlabel(x0)), s('text', { x: W, y: H - 4, 'text-anchor': 'end' }, xlabel(x1)));
    box.replaceChildren(g);
  };
  new ResizeObserver(draw).observe(box);
  return box;
}
