// Bridge, DOM helpers, language, formatting, dialogs.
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
/** Window frame commands: minimize, maximize, close, resizeTop, dark, light, state. */
export const frame = command => host.postMessage({ window: command });
/** Subscribes to a host event; returns the unsubscribe function. */
export const on = (name, f) => {
  if (!handlers.has(name)) handlers.set(name, new Set());
  handlers.get(name).add(f);
  return () => handlers.get(name).delete(f);
};

export const state = { lang: 'tr', settings: null, targets: [], status: null, health: null, battery: null, drives: [] };
export const L = (tr, en) => state.lang === 'tr' ? tr : en;
const locale = () => L('tr-TR', 'en-GB');

/** el('p.q', {onclick}, 'text', child) - text is always set as text, never as HTML. */
export function el(spec, props, ...kids) {
  const [tag, ...cls] = spec.split('.');
  const e = document.createElement(tag || 'div');
  if (cls.length) e.className = cls.join(' ');
  if (props instanceof Node || Array.isArray(props) || typeof props !== 'object' || props === null) { kids.unshift(props); props = {}; }
  for (const [k, v] of Object.entries(props)) {
    if (v == null) continue;
    if (k in e) e[k] = v; else e.setAttribute(k, v);
  }
  e.append(...kids.flat(3).filter(k => k != null && k !== false && k !== ''));
  return e;
}
export const icon = glyph => el('i.ic', { 'aria-hidden': 'true' }, glyph);

export const num = (v, d = 0) => v == null ? '–' : v.toLocaleString(locale(), { maximumFractionDigits: d });
export const pct = (v, d = 1) => v == null ? '–' : L(`%${num(v, d)}`, `${num(v, d)}%`);
export const ms = v => v == null ? '–' : `${num(v, v < 10 ? 1 : 0)} ms`;
export function bytes(b) {
  const u = ['B', 'KB', 'MB', 'GB', 'TB'];
  let i = 0;
  while (b >= 1024 && i < 4) { b /= 1024; i++; }
  return `${num(b, i > 2 && b < 100 ? 1 : 0)} ${u[i]}`;
}
export const time = t => new Date(t).toLocaleTimeString(locale(), { hour: '2-digit', minute: '2-digit' });
export const day = t => new Date(t).toLocaleDateString(locale(), { day: 'numeric', month: 'short' });
export function dateTime(t) {
  const today = new Date().toDateString() === new Date(t).toDateString();
  return `${today ? L('Bugün', 'Today') : new Date(t).toLocaleDateString(locale(), { day: 'numeric', month: 'long' })} ${time(t)}`;
}
export function duration(v) {
  const s = Math.round(v / 1000), m = Math.floor(s / 60), h = Math.floor(m / 60);
  if (h) return L(`${h} sa ${m % 60} dk`, `${h} h ${m % 60} min`);
  if (m) return L(`${m} dk ${s % 60} sn`, `${m} min ${s % 60} s`);
  return L(`${s} sn`, `${s} s`);
}
/** Average ping of the internet targets over the last minute; router and DNS lookups are left out. */
export function latency(status) {
  const v = (status?.targets ?? []).filter(t => t.window.rttAvgMs != null && state.targets.find(x => x.id === t.targetId)?.kind === 'icmp').map(t => t.window.rttAvgMs);
  return v.length ? v.reduce((a, b) => a + b) / v.length : null;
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
  toast(e.code === 'cancelled' ? L('Durduruldu.', 'Stopped.') : e.code === 'not_found' ? L(`Bulunamadı: ${e.message}`, `Not found: ${e.message}`) : L(`İşlem tamamlanmadı: ${e.message}`, `That did not finish: ${e.message}`));
}
export const saved = r => r?.saved && toast(L(`Kaydedildi: ${r.path}`, `Saved: ${r.path}`));
/** Runs a save call and says where the file went. */
export const save = (method, params) => async () => saved(await call(method, params));

function ask(kids, action, danger) {
  return new Promise(done => {
    const d = document.getElementById('dlg');
    d.replaceChildren(...kids.filter(Boolean), el('div.foot', el('button.btn', { onclick: () => d.close('') }, L('Vazgeç', 'Cancel')), el('button.btn.pri', { onclick: () => d.close('yes') }, action)));
    d.returnValue = '';
    d.onclose = () => done(d.returnValue === 'yes');
    d.showModal();
  });
}
/** Asks before anything that changes the computer. Resolves to true only on the confirm button. */
export const confirm = ({ title, text, command, action }) => ask([el('h1', title), el('p', text), command && el('pre', command)], action);
export async function prompt({ title, text, placeholder, action, secret }) {
  const input = el('input', { type: secret ? 'password' : 'text', placeholder, 'aria-label': title, spellcheck: false, onkeydown: e => { if (e.key === 'Enter' && input.value.trim()) document.getElementById('dlg').close('yes'); } });
  setTimeout(() => input.focus());
  return await ask([el('h1', title), el('p', text), input], action) ? secret ? input.value : input.value.trim() : '';
}

const guard = (b, work) => async () => {
  b.disabled = true;
  try { await work(b); } catch (e) { fail(e); } finally { b.disabled = false; }
};
/** Button that disables itself while its work runs and reports failures. */
export const btn = (label, work, cls = '') => { const b = el('button.btn' + cls, { type: 'button' }, label); b.onclick = guard(b, work); return b; };
export const pri = (label, work) => btn(label, work, '.pri');
/** Toolbar command: icon plus label; on narrow windows only the icon stays. */
export const cmd = (glyph, label, work) => { const b = el('button', { type: 'button', title: label, 'aria-label': label }, icon(glyph), el('span.tl', label)); b.onclick = guard(b, work); return b; };
export const toggle = (label, pressed, onclick) => el('button', { type: 'button', 'aria-pressed': String(!!pressed), onclick }, label);
export const sep = () => el('hr');
export const sw = (label, checked, onchange) => el('input.sw', { type: 'checkbox', role: 'switch', checked, 'aria-label': label, onchange: e => onchange(e.target.checked) });
export const line = (label, checked, onchange) => el('label.line', sw(label, checked, onchange), el('span', label));

export const facts = rows => el('table.num', el('tbody', rows.filter(Boolean).map(([k, v]) => el('tr', el('td', k), el('td', v)))));
export const foot = (...kids) => el('div.foot', kids);

/** Selectable list on the left, details of the selected item on the right. */
export function split({ items = [], row, detail, cls = '', label, above, below, empty }) {
  const list = el('div.list' + cls, { role: 'listbox', tabIndex: 0, 'aria-label': label }), pane = el('div.pane.insp');
  let cur = -1;
  const api = {
    el: el('div.split', el('div.left', above, list, below), pane), pane, get index() { return cur; },
    set(next, index = 0) {
      items = next;
      list.replaceChildren(...(items.length ? items.map((it, i) => el('div.li', { role: 'option', id: `o${i}` }, row(it))) : [el('p.empty', empty ?? '')]));
      items.length ? api.pick(Math.min(index, items.length - 1)) : (cur = -1, pane.replaceChildren(...[detail(null)].flat().filter(Boolean)));
    },
    pick(i) {
      cur = Math.max(0, Math.min(items.length - 1, i));
      [...list.children].forEach((r, k) => r.setAttribute('aria-selected', String(k === cur)));
      list.setAttribute('aria-activedescendant', `o${cur}`);
      list.children[cur].scrollIntoView({ block: 'nearest' });
      pane.replaceChildren(...[detail(items[cur])].flat().filter(Boolean));
      pane.scrollTop = 0;
    },
  };
  list.onmousedown = e => { const r = e.target.closest('.li'); if (r) api.pick([...list.children].indexOf(r)); };
  list.onkeydown = e => {
    const to = { ArrowDown: cur + 1, ArrowUp: cur - 1, Home: 0, End: items.length - 1, PageDown: cur + 10, PageUp: cur - 10 }[e.key];
    if (to != null && items.length) { api.pick(to); e.preventDefault(); }
  };
  api.set(items);
  return api;
}

/** SVG node. */
export function svg(tag, attrs, text) {
  const e = document.createElementNS('http://www.w3.org/2000/svg', tag);
  for (const k in attrs) e.setAttribute(k, attrs[k]);
  if (text != null) e.textContent = text;
  return e;
}
