import { L, btn, call, el, head, latency, ms, num, pct, state, time } from './core.js';
import { rub, streak } from './streak.js';

const NAMES = () => ({
  internet: L('İnternet', 'Internet'), disk: L('Disk alanı', 'Disk space'), temp: L('Geçici dosyalar', 'Temporary files'),
  update: L('Windows Update', 'Windows Update'), startup: L('Açılış programları', 'Startup programs'), drivers: L('Sürücüler', 'Drivers'),
  eventlog: L('Sistem hataları', 'System errors'), services: L('Windows hizmetleri', 'Windows services'), battery: L('Pil', 'Battery'),
});
const GO = { internet: 'internet/live', disk: 'files/space', temp: 'health/repair', eventlog: 'support/logs', battery: 'health/battery' };
const GO_LABEL = () => ({
  internet: L('Bağlantıya bak', 'Look at the connection'), disk: L('Yer kaplayanları bul', 'Find what takes space'), temp: L('Temizliğe git', 'Go to cleanup'),
  eventlog: L('Kayıtları aç', 'Open the logs'), battery: L('Pile bak', 'Look at the battery'),
});

async function internetCheck() {
  let s = await call('monitor.getStatus');
  for (let i = 0; i < 12 && !s.ts && !s.paused; i++) { await new Promise(r => setTimeout(r, 700)); s = await call('monitor.getStatus'); }
  const now = Date.now(), day = await call('stats.summary', { from: now - 864e5, to: now });
  const c = { id: 'internet', severity: 'unknown', metric: L('ölçülmedi', 'not measured'), summary: '', recommendation: null };
  if (s.paused || !s.ts) return c;
  if (['internet_down', 'local_down', 'no_network'].includes(s.state)) return { ...c, severity: 'critical', metric: L('bağlantı yok', 'offline'), summary: L('Şu anda internete ulaşılamıyor.', 'The internet cannot be reached right now.') };
  const metric = latency(s) != null ? ms(latency(s)) : L('bağlı', 'connected');
  if (s.state === 'dns_down') return { ...c, severity: 'warning', metric, summary: L('Bağlantı var ama adres çözümleme (DNS) yanıt vermiyor.', 'Connected, but name lookup (DNS) does not answer.') };
  if (day.outageCount) return { ...c, severity: 'warning', metric, summary: L(`Son 24 saatte bağlantı ${day.outageCount} kez koptu.`, `The connection dropped ${day.outageCount} times in the last 24 hours.`), recommendation: L('Kesintiler bölümünden operatöre gösterebileceğin bir rapor alabilirsin.', 'Under Outages you can save a report to show your provider.') };
  if (s.state === 'degraded') return { ...c, severity: 'warning', metric, summary: L('Bazı ölçüm hedefleri yanıt vermiyor.', 'Some measurement targets do not answer.') };
  return { ...c, severity: 'healthy', metric };
}
function batteryCheck(b) {
  const a = b.assessment, c = { id: 'battery', severity: 'unknown', metric: L('pil yok', 'no battery'), summary: '', recommendation: null };
  if (!a.snapshot.isPresent) return c;
  if (a.healthPercent == null) return { ...c, metric: L('okunamadı', 'not readable') };
  const severity = { excellent: 'healthy', good: 'healthy', fair: 'warning', degraded: 'warning', critical: 'critical' }[a.grade] ?? 'unknown';
  return { ...c, severity, metric: L(`${pct(a.healthPercent)} sağlam`, `${pct(a.healthPercent)} health`), summary: a.summary, recommendation: a.insights[0] };
}
let running = null;
export const runChecks = () => running ??= (async () => {
  try {
    const [health, battery, internet] = await Promise.all([call('health.scan'), call('battery.read'), internetCheck()]);
    Object.assign(state, { health, battery, internet, checkedAt: Date.now() });
  } finally { running = null; }
})();

export function overview(root) {
  let alive = true, items = [];
  const names = NAMES();
  const redraw = () => items.forEach(i => { if (i.done) streak(i.canvas, i.severity, i.id); });
  const ro = new ResizeObserver(redraw);

  function show(fresh) {
    const byId = Object.fromEntries([state.internet, ...state.health.checks, batteryCheck(state.battery)].map(c => [c.id, c]));
    const checks = Object.keys(names).map(id => byId[id]).filter(Boolean);
    const issues = checks.filter(c => ['critical', 'warning'].includes(c.severity)).sort((a, b) => (a.severity === 'critical' ? 0 : 1) - (b.severity === 'critical' ? 0 : 1));
    const verified = checks.filter(c => c.severity !== 'unknown').length;
    const title = !issues.length ? L('Her şey yolunda', 'Everything looks fine') : L(`${issues.length} konu ilgini bekliyor`, issues.length === 1 ? '1 thing needs your attention' : `${issues.length} things need your attention`);
    const sub = L(`${time(state.checkedAt)} itibarıyla ${checks.length} kontrolden ${verified} tanesi ölçülebildi.`, `As of ${time(state.checkedAt)}, ${verified} of ${checks.length} checks could be measured.`);
    items = [];
    const word = { healthy: L('iyi', 'good'), warning: L('dikkat', 'attention'), critical: L('sorunlu', 'problem'), unknown: L('ölçülemedi', 'not measured') };
    const stone = el('div.stone', checks.map(c => {
      const canvas = el('canvas', { 'aria-hidden': 'true' });
      items.push({ id: c.id, severity: c.severity, canvas, done: !fresh });
      return el('a', { href: `#/${GO[c.id] ?? 'health/checks'}`, 'aria-label': `${names[c.id]}: ${word[c.severity]}, ${c.metric}` },
        el('span.name', names[c.id]), canvas, el('span.val' + (['critical', 'warning'].includes(c.severity) ? '.lit' : ''), c.metric));
    }));
    const labels = GO_LABEL();
    root.replaceChildren(head(title, sub, again()), stone, issues.length ? el('h2', L('Bulunanlar', 'Findings')) : '', ...issues.map(c =>
      el('div.finding', el('div', el('b', c.summary), c.recommendation ? el('p.quiet', c.recommendation) : ''),
        el('button', { onclick: () => location.hash = `#/${GO[c.id] ?? 'health/checks'}` }, labels[c.id] ?? L('Ayrıntıya bak', 'See details')))));
    ro.observe(stone);
    fresh ? rub(items) : redraw();
  }
  const again = () => btn(L('Yeniden kontrol et', 'Check again'), check, '.main');
  async function check() {
    if (!state.health) {
      items = [];
      root.replaceChildren(head(L('Bilgisayarın kontrol ediliyor', 'Checking your computer'), L('Bu yalnızca okur, hiçbir şeyi değiştirmez.', 'This only reads. Nothing is changed.')),
        el('div.stone', Object.values(names).map(n => el('a', el('span.name', n), el('span'), el('span.val', '')))));
    }
    await runChecks();
    if (alive) show(true);
  }
  if (state.health) show(false); else check().catch(e => root.append(el('p.note.bad', e.message), again()));
  return () => { alive = false; ro.disconnect(); };
}
