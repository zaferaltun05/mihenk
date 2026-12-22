import { L, bytes, call, el, frame, icon, latency, ms, on, sep, state, toggle } from './core.js';
import * as checks from './checks.js';
import * as internet from './internet.js';
import * as network from './net.js';
import * as security from './security.js';
import * as disk from './disk.js';
import * as organize from './organize.js';
import * as support from './support.js';
import * as settings from './settings.js';

const PAGES = { checks, internet, network, security, disk, organize, support, settings };
const NAV = () => [['checks', '\uE9D5', L('Kontroller', 'Checks')], ['internet', '\uE774', L('İnternet', 'Internet')], ['network', '\uEC27', L('Ağ', 'Network')], ['security', '\uEA18', L('Güvenlik duvarı', 'Firewall')], ['disk', '\uEDA2', 'Disk'], ['organize', '\uE8B7', L('Dosyalar', 'Files')], ['support', '\uE9CE', L('Destek', 'Support')], null, ['settings', '\uE713', L('Ayarlar', 'Settings')]];
const $ = id => document.getElementById(id);
let cleanup = null, turn = 0;
/** Commands lose their words when the bar is too narrow for them; the icons keep a tooltip. */
function fit() { const t = $('tools'); t.classList.remove('tight'); t.classList.toggle('tight', t.scrollWidth > t.clientWidth); }
new ResizeObserver(fit).observe($('tools'));
const lastView = {};

async function go() {
  const me = ++turn;
  let [page, view] = location.hash.slice(2).split('/');
  if (page === 'outages') [page, view] = ['internet', 'line']; // from the tray notification
  if (!PAGES[page]) page = 'checks';
  const mod = PAGES[page], views = mod.views();
  if (!views.some(v => v[0] === view)) view = lastView[page] ?? views[0]?.[0];
  lastView[page] = view;
  cleanup?.(); cleanup = null;
  $('nav').replaceChildren(...NAV().map(n => n ? el('button', { type: 'button', title: n[2], 'aria-label': n[2], 'aria-current': n[0] === page ? 'page' : null, onclick: () => { location.hash = `#/${n[0]}`; } }, icon(n[1]), el('span.l', n[2]), el('span.v.num', { id: `v-${n[0]}` })) : el('span.sp')));
  values();
  const root = el('div', { style: 'height:100%' });
  const tools = items => {
    if (me !== turn) return;
    items = [items].flat(2).filter(Boolean);
    $('tools').replaceChildren(...views.map(([k, n]) => toggle(n, k === view, () => { location.hash = `#/${page}/${k}`; })), ...(views.length && items.length ? [sep()] : []), ...items);
    fit();
  };
  $('main').replaceChildren(root);
  try {
    const c = await mod.mount(root, view, tools);
    if (me === turn) cleanup = c; else c?.();
  } catch (e) {
    if (me === turn) root.replaceChildren(el('p.empty', L(`Bu bölüm yüklenemedi: ${e.message}`, `This section could not be loaded: ${e.message}`)));
  }
  values();
}

/** Small live values in the sidebar; colored only when something needs attention. */
function values() {
  const put = (id, text, cls = '') => { const n = $(`v-${id}`); if (n) { n.textContent = text; n.className = `v num ${cls}`; } };
  if (state.health) put('checks', state.issues || '', 'warn');
  const s = state.status, down = s && ['internet_down', 'local_down', 'no_network'].includes(s.state), r = latency(s);
  if (s) put('internet', s.paused ? L('duraklatıldı', 'paused') : down ? L('kesik', 'down') : r != null ? ms(r) : '', down ? 'bad' : '');
  const c = state.drives[0];
  if (c) put('disk', L(`${bytes(c.freeBytes)} boş`, `${bytes(c.freeBytes)} free`));
}

function windowButtons(maximized) {
  const b = (glyph, name, command) => el('button', { type: 'button', title: name, 'aria-label': name, onclick: () => frame(command) }, glyph);
  $('win').replaceChildren(b('\uE921', L('Küçült', 'Minimize'), 'minimize'), b(maximized ? '\uE923' : '\uE922', maximized ? L('Önceki boyut', 'Restore') : L('Ekranı kapla', 'Maximize'), 'maximize'), b('\uE8BB', L('Kapat', 'Close'), 'close'));
  $('edge').hidden = maximized;
}
const dark = matchMedia('(prefers-color-scheme: dark)');
function theme() {
  const t = state.settings.theme === 'system' ? (dark.matches ? 'dark' : 'light') : state.settings.theme;
  document.documentElement.dataset.theme = t;
  frame(t);
}
async function apply(s) {
  const before = state.lang;
  state.settings = s;
  state.lang = s.language === 'system' ? (await call('app.getInfo')).resolvedLanguage : s.language;
  document.documentElement.lang = state.lang;
  theme();
  if (before !== state.lang) state.health = null; // some check texts come from the host in one language
  return before !== state.lang;
}
$('edge').onmousedown = () => frame('resizeTop');
on('window.state', w => windowButtons(w.maximized));
on('monitor.status', s => { state.status = s; values(); });
on('settings.changed', async s => { if (await apply(s)) { frame('state'); go(); } });
on('targets.changed', async () => { state.targets = await call('targets.list'); values(); });
on('app.navigate', d => { location.hash = `#/${d.view}`; });
dark.addEventListener('change', theme);
addEventListener('hashchange', go);

await apply(await call('settings.get'));
windowButtons(false);
frame('state');
[state.targets, state.status, state.drives] = await Promise.all([call('targets.list'), call('monitor.getStatus'), call('disk.drives')]);
go();
