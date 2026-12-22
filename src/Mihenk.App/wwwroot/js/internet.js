import { L, btn, call, cmd, confirm, dateTime, day, duration, el, facts, fail, foot, icon, latency, ms, num, on, pct, pri, prompt, save, saved, sep, split, state, svg, sw, time, toggle } from './core.js';
import { devices, ports } from './network.js';

export const views = () => [['line', L('Bağlantı', 'Connection')], ['targets', L('Adresler', 'Addresses')], ['test', L('Ağ testi', 'Network test')], ['devices', L('Cihazlar', 'Devices')], ['ports', L('Portlar', 'Ports')]];
export const mount = (root, view, tools) => ({ line, targets, test, devices, ports })[view](root, tools);

const STATE = () => ({ online: L('Bağlantı çalışıyor', 'Connection works'), degraded: L('Bazı adresler yanıt vermiyor', 'Some addresses do not answer'), dns_down: L('Adres çözümleme çalışmıyor', 'Name lookup does not work'), internet_down: L('İnternet yok, modem yanıt veriyor', 'No internet, the router answers'), local_down: L('Modeme ulaşılamıyor', 'The router cannot be reached'), no_network: L('Ağ bağlantısı yok', 'No network connection'), unknown: L('İlk ölçüm yapılıyor', 'Taking the first measurement') });
const DOWN = ['internet_down', 'local_down', 'no_network'];
const MIN = 6e4, HOUR = 36e5, DAY = 864e5;
const STEPS = [MIN, 2 * MIN, 5 * MIN, 10 * MIN, 15 * MIN, 30 * MIN, HOUR, 2 * HOUR, 3 * HOUR, 6 * HOUR, 12 * HOUR, DAY, 2 * DAY, 5 * DAY, 10 * DAY];
let period = 1;

async function line(root, tools) {
  const range = () => ({ from: Date.now() - period * DAY, to: Date.now() });
  const pause = cmd('\uE769', L('Duraklat', 'Pause'), async () => status(await call('monitor.setPaused', { paused: !state.status.paused })));
  const setTools = () => tools([[1, L('24 saat', '24 hours')], [7, L('7 gün', '7 days')], [30, L('30 gün', '30 days')]].map(([d, t]) => toggle(t, d === period, () => { period = d; setTools(); load().catch(fail); }))
    .concat(sep(), cmd('\uE749', L('PDF rapor', 'PDF report'), async () => saved(await call('reports.exportPdf', { ...range(), language: state.lang }))), cmd('\uE74E', 'CSV', async () => saved(await call('reports.exportCsv', { ...range(), dataset: 'outages' }))), pause));
  const g = svg('svg', { role: 'img', 'aria-label': L('Gecikme grafiği', 'Latency chart') }), big = el('span.big.num'), at = el('span.q.num'), plot = el('div.plot', g, el('div.read', big, at)), outs = el('div.outs');
  root.replaceChildren(el('div.net', plot, outs));
  let pts = [], outages = [], x0 = 0, x1 = 1, hover = null;

  function status(s) {
    state.status = s;
    pause.querySelector('.ic').textContent = s.paused ? '\uE768' : '\uE769';
    pause.title = pause.ariaLabel = pause.querySelector('.tl').textContent = s.paused ? L('Sürdür', 'Resume') : L('Duraklat', 'Pause');
    if (hover == null) readout();
  }
  function readout() {
    const s = state.status, p = hover, down = DOWN.includes(s.state);
    big.className = 'big num' + (!p && down ? ' bad' : '');
    if (p) { big.textContent = p.y == null ? (outages.some(o => o.startTs <= p.x && (o.endTs ?? Infinity) >= p.x) ? L('Kesinti', 'Outage') : L('Ölçüm yok', 'Not measured')) : ms(p.y); at.textContent = period === 1 ? time(p.x) : `${day(p.x)} ${time(p.x)}`; return; }
    big.textContent = s.paused ? L('Duraklatıldı', 'Paused') : down ? L('Bağlantı yok', 'Offline') : ms(latency(s));
    at.textContent = s.paused ? '' : STATE()[s.state];
  }
  function draw() {
    const W = plot.clientWidth, H = plot.clientHeight;
    if (!W || !H) return;
    const left = 46, bottom = H - 26, high = Math.max(20, ...pts.map(p => p.y ?? 0)), top = [30, 60, 100, 150, 200, 300, 500, 1000, 2000, 5000].find(v => v >= high) ?? high;
    const X = t => left + (t - x0) / (x1 - x0) * (W - left), Y = v => bottom - v / top * (bottom - 52), out = [];
    for (const v of [0, top / 2, top]) out.push(svg('line', { x1: left, x2: W, y1: Y(v), y2: Y(v), stroke: 'var(--line)' }), svg('text', { x: left - 8, y: Y(v) + 4, 'text-anchor': 'end' }, num(v)));
    const step = STEPS.find(s => (x1 - x0) / s <= W / 96) ?? STEPS.at(-1), zone = new Date(x1).getTimezoneOffset() * MIN;
    for (let t = Math.ceil((x0 - zone) / step) * step + zone; t < x1; t += step) if (X(t) < W - 40) out.push(svg('line', { x1: X(t), x2: X(t), y1: bottom, y2: bottom + 5, stroke: 'var(--line)' }), svg('text', { x: X(t) + 4, y: H - 9 }, step >= DAY || (x1 - x0 > 1.5 * DAY && (t - zone) % DAY === 0) ? day(t) : time(t)));
    for (const o of outages) { const a = Math.max(x0, o.startTs), b = Math.min(x1, o.endTs ?? x1); if (b > a) out.push(svg('rect', { x: X(a), y: Y(top), width: Math.max(2, X(b) - X(a)), height: bottom - Y(top), fill: 'var(--bad)', opacity: .8 })); }
    let d = '', open = false;
    for (const p of pts) { if (p.y == null) { open = false; continue; } d += `${open ? 'L' : 'M'}${X(p.x).toFixed(1)} ${Y(p.y).toFixed(1)}`; if (!open) d += 'h.01'; open = true; }
    out.push(svg('path', { d, fill: 'none', stroke: 'var(--trace)', 'stroke-width': 1.4, 'stroke-linejoin': 'round', 'stroke-linecap': 'round' }));
    if (hover) out.push(svg('line', { x1: X(hover.x), x2: X(hover.x), y1: Y(top), y2: bottom, stroke: 'var(--brass)' }));
    g.replaceChildren(...out);
  }
  async function load() {
    const r = range(), ids = state.targets.filter(t => t.kind === 'icmp' && t.enabled).map(t => t.id);
    const series = async (from, sec) => {
      const at = new Map();
      if (ids.length) for (const s of (await call('stats.series', { from, to: r.to, bucketSec: sec, targetIds: ids })).series) for (const p of s.points) { const v = at.get(p.t) ?? []; if (p.rttAvgMs != null) v.push(p.rttAvgMs); at.set(p.t, v); }
      return at;
    };
    let sec = { 1: 300, 7: 3600, 30: 21600 }[period], from = r.from, map = await series(from, sec);
    // With little history, show the measured part large instead of an almost empty axis.
    const first = map.size ? Math.min(...map.keys()) : r.to;
    if (first - from > (r.to - from) * .4) {
      from = Math.max(from, Math.min(first, r.to - 15 * MIN)); const span = r.to - from;
      sec = span < 6 * HOUR ? 60 : span < 2 * DAY ? 300 : 3600; map = await series(from, sec);
    }
    const [sum, list] = await Promise.all([call('stats.summary', r), call('outages.list', { ...r, limit: 200 })]);
    if (!root.isConnected) return;
    pts = []; outages = list.items; x0 = from; x1 = r.to;
    const b = sec * 1000;
    for (let t = Math.floor(from / b) * b; t <= r.to; t += b) { const v = map.get(t); if (t >= from) pts.push({ x: t, y: v?.length ? v.reduce((a, c) => a + c) / v.length : null }); }
    const KIND = { internet: L('Sağlayıcı kaynaklı', 'Provider side'), local: L('Modeme ulaşılamadı', 'Router unreachable'), no_network: L('Ağ bağlantısı yoktu', 'No network') };
    outs.replaceChildren(...(outages.length ? outages.map(o => el('div.o.num', el('span', dateTime(o.startTs)), el('span', o.ongoing ? L('sürüyor', 'ongoing') : duration(o.durationMs)), el('span.q', KIND[o.kind])))
      : [el('div.o', { style: 'display:block;line-height:36px' }, sum.measuredMs ? L(`Bu dönemde kesinti yok. Ölçülen süre ${duration(sum.measuredMs)}.`, `No outages in this period. Measured for ${duration(sum.measuredMs)}.`) : L('Bu dönemde ölçüm yok.', 'Nothing was measured in this period.'))]));
    draw(); readout();
  }
  plot.onmousemove = e => { const r = plot.getBoundingClientRect(), t = x0 + (e.clientX - r.left - 46) / (r.width - 46) * (x1 - x0); hover = t < x0 || !pts.length ? null : pts.reduce((a, p) => Math.abs(p.x - t) < Math.abs(a.x - t) ? p : a); draw(); readout(); };
  plot.onmouseleave = () => { hover = null; draw(); readout(); };
  setTools();
  status(await call('monitor.getStatus'));
  await load();
  const ro = new ResizeObserver(draw), timer = setInterval(() => load().catch(() => {}), MIN), offs = [on('monitor.status', status), on('outage.started', () => load().catch(() => {})), on('outage.ended', () => load().catch(() => {}))];
  ro.observe(plot);
  return () => { ro.disconnect(); clearInterval(timer); offs.forEach(f => f()); };
}

export const label = t => !t.builtin ? t.label : t.kind === 'gateway' ? L('Modem', 'Router') : t.kind === 'dns' && !t.host ? L('Sistem DNS', 'System DNS') : t.label;

async function targets(root, tools) {
  const live = id => state.status?.targets.find(x => x.targetId === id);
  const list = split({
    label: L('Ölçülen adresler', 'Measured addresses'),
    row: t => { const s = live(t.id), i = icon({ gateway: '\uE839', dns: '\uE8D2' }[t.kind] ?? '\uE774'), lost = t.enabled && s && !s.ok; i.classList.add('none'); return [i, el('span', label(t)), el('span.num' + (lost ? '.bad' : '.q'), !t.enabled ? L('Ölçülmüyor', 'Not measured') : !s ? '–' : lost ? L('Yanıt yok', 'No answer') : ms(s.rttMs))]; },
    detail: t => {
      if (!t) return [];
      const w = live(t.id)?.window;
      return [el('h1', label(t)), el('label.line', sw(L('Ölç', 'Measure'), t.enabled, async v => { try { await call('targets.update', { id: t.id, patch: { enabled: v } }); await reload(); } catch (e) { fail(e); } }), el('span', L('Bu adresi ölç', 'Measure this address'))),
        facts([[L('Adres', 'Address'), t.host ?? t.resolvedAddress ?? L('otomatik', 'automatic')], w && [L('Son 1 dakika ortalaması', 'Last minute average'), ms(w.rttAvgMs)], w && [L('Dalgalanma', 'Jitter'), ms(w.jitterMs)], w && [L('Kayıp', 'Loss'), pct(w.lossPct)]]),
        !t.builtin && foot(btn(L('Adresi kaldır', 'Remove address'), async () => { if (!await confirm({ title: L('Adres kaldırılsın mı?', 'Remove this address?'), text: L(`${label(t)} artık ölçülmez.`, `${label(t)} will no longer be measured.`), action: L('Kaldır', 'Remove') })) return; await call('targets.remove', { id: t.id }); await reload(); }))];
    },
  });
  const refresh = () => list.set(state.targets, Math.max(0, list.index));
  const reload = async () => { state.targets = await call('targets.list'); state.status = await call('monitor.getStatus'); refresh(); };
  tools([cmd('\uE710', L('Adres ekle', 'Add address'), async () => {
    const h = await prompt({ title: L('Adres ekle', 'Add an address'), text: L('Site adı ya da IP adresi yaz. Mihenk onu da düzenli olarak ölçer.', 'Enter a site name or IP address. Mihenk will measure it regularly too.'), placeholder: 'example.com', action: L('Ekle', 'Add') });
    if (h) { await call('targets.add', { kind: 'icmp', label: h, host: h }); await reload(); }
  })]);
  root.replaceChildren(list.el);
  await reload();
  return on('monitor.status', s => { state.status = s; if (!list.el.querySelector('.pane :focus')) refresh(); });
}

let last = null, target = 'example.com';
function test(root, tools) {
  const MARK = { pass: ['\uE73E', 'none'], warn: ['\uE7BA', 'warn'], fail: ['\uE7BA', 'bad'], skipped: ['\uE711', 'none'], unknown: ['\uE9CE', 'none'] };
  const input = el('input', { type: 'text', value: target, 'aria-label': L('Site adresi', 'Site address'), spellcheck: false, oninput: e => { target = e.target.value; } });
  const report = cmd('\uE74E', L('Rapor kaydet', 'Save report'), save('net.export')), stop = btn(L('Durdur', 'Stop'), () => call('net.cancel'));
  const start = btn(L('Testi başlat', 'Start test'), async () => {
    report.disabled = true; stop.hidden = false; start.hidden = true; let got = [];
    const off = on('net.progress', p => { got.push(p.check); list.set(got, got.length - 1); });
    list.set([]);
    try { last = await call('net.run', { target }); report.disabled = false; } finally { off(); stop.hidden = true; start.hidden = false; if (root.isConnected) show(); }
  });
  input.onkeydown = e => e.key === 'Enter' && start.click();
  const list = split({
    label: L('Ağ testi sonuçları', 'Network test results'), above: el('div.bar', input, start, stop),
    empty: L('Modemden siteye kadar yolu adım adım dener ve sorunun nerede olduğunu söyler. Yarım dakika kadar sürer.', 'Tries the path from your router to the site step by step and says where the problem is. Takes about half a minute.'),
    row: c => { const [g, k] = MARK[c.verdict?.overallStatus ?? c.status], i = icon(g); i.classList.add(k); return [i, el('span', c.verdict ? L('Sonuç', 'Result') : c.name), el('span.q', c.verdict ? c.verdict.headline : c.summary)]; },
    detail: c => !c ? [] : c.verdict ? [el('h1', c.verdict.headline), el('p', c.verdict.explanation), c.verdict.nextSteps.map(s => el('p.q', s))].flat()
      : [el('h1', c.name), el('p', c.summary), c.probableCause && el('p', c.probableCause), c.status !== 'pass' && c.suggestedAction && el('p.q', c.suggestedAction), facts([...c.details.map(d => [d.key, d.value]), [L('Süre', 'Time'), ms(c.durationMs)]])],
  });
  const show = () => last ? list.set([{ verdict: last.verdict }, ...last.checks]) : list.set([]);
  stop.hidden = true; report.disabled = !last;
  tools([report]);
  root.replaceChildren(list.el);
  show();
  return () => { if (!stop.hidden) call('net.cancel').catch(() => {}); };
}
