import { L, call, el, latency, ms, on, state } from './core.js';
import { overview } from './overview.js';
import * as internet from './internet.js';
import * as health from './health.js';
import * as files from './files.js';
import * as support from './support.js';
import { settings } from './settings.js';

const ROUTES = () => ({
  overview: [L('Genel bakış', 'Overview'), overview],
  internet: [L('İnternet', 'Internet'), { live: [L('Canlı', 'Live'), internet.live], outages: [L('Kesintiler', 'Outages'), internet.outages], test: [L('Ağ testi', 'Network test'), internet.test] }],
  health: [L('Sağlık', 'Health'), { checks: [L('Kontroller', 'Checks'), health.checks], repair: [L('Onarım', 'Repair'), health.repair], battery: [L('Pil', 'Battery'), health.battery] }],
  files: [L('Disk ve dosyalar', 'Disk and files'), { space: [L('Yer analizi', 'Disk space'), files.space], organize: [L('Düzenleyici', 'Organizer'), files.organize] }],
  support: [L('Destek', 'Support'), { bundle: [L('Destek paketi', 'Support bundle'), support.bundle], logs: [L('Günlükler', 'Logs'), support.logs] }],
  settings: [L('Ayarlar', 'Settings'), settings],
});
const main = document.getElementById('main'), nav = document.getElementById('nav');
let cleanup = null, turn = 0;

async function go() {
  const me = ++turn, routes = ROUTES();
  let [page, tab] = location.hash.slice(2).split('/');
  if (page === 'outages') [page, tab] = ['internet', 'outages']; // from the tray notification
  if (!routes[page]) page = 'overview';
  const target = routes[page][1], tabs = typeof target === 'function' ? null : target;
  if (tabs && !tabs[tab]) tab = Object.keys(tabs)[0];
  cleanup?.(); cleanup = null;
  nav.replaceChildren(el('div.brand', el('img', { src: 'icon.png', alt: '' }), 'Mihenk'), ...Object.entries(routes).map(([k, [n]]) =>
    el('a', { href: `#/${k}`, 'aria-current': k === page ? 'page' : null }, n, k === 'internet' ? el('span.live', { id: 'live' }) : '')));
  showLive();
  const root = el('div');
  main.replaceChildren(tabs ? el('div.tabs', Object.entries(tabs).map(([k, [n]]) => el('a', { href: `#/${page}/${k}`, 'aria-current': k === tab ? 'page' : null }, n))) : '', root);
  main.scrollTop = 0;
  try {
    const c = await (tabs ? tabs[tab][1] : target)(root);
    if (me === turn) cleanup = c; else c?.();
  } catch (e) {
    if (me === turn) root.append(el('p.note.bad', L(`Bu bölüm yüklenemedi: ${e.message}`, `This section could not be loaded: ${e.message}`)));
  }
}
let last = null;
function showLive() {
  const n = document.getElementById('live');
  if (!n || !last) return;
  const r = latency(last), down = ['internet_down', 'local_down', 'no_network'].includes(last.state);
  n.className = 'live' + (down ? ' bad' : '');
  n.textContent = last.paused ? L('duraklatıldı', 'paused') : down ? L('kesik', 'down') : r != null ? ms(r) : '';
}
const dark = matchMedia('(prefers-color-scheme: dark)');
const theme = () => document.documentElement.dataset.theme = state.settings.theme === 'system' ? (dark.matches ? 'dark' : 'light') : state.settings.theme;
async function apply(s) {
  const before = state.lang;
  state.settings = s;
  state.lang = s.language === 'system' ? (await call('app.getInfo')).resolvedLanguage : s.language;
  document.documentElement.lang = state.lang;
  theme();
  if (before !== state.lang) state.health = null; // check texts come from the host in one language
  return before !== state.lang;
}
on('monitor.status', s => { last = s; showLive(); });
on('settings.changed', async s => { if (await apply(s)) go(); });
on('app.navigate', d => location.hash = `#/${d.view}`);
dark.addEventListener('change', theme);
window.addEventListener('hashchange', go);
const loadTargets = async () => { state.targets = await call('targets.list'); showLive(); };
on('targets.changed', loadTargets);
await apply(await call('settings.get'));
await loadTargets();
last = await call('monitor.getStatus');
go();
