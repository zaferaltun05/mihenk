import { L, btn, call, chart, dateTime, duration, el, facts, fail, head, ms, num, on, pct, saved, state, table } from './core.js';

const STATE = () => ({
  online: L('Bağlantı çalışıyor', 'The connection works'), degraded: L('Bağlantı var, bazı hedefler yanıt vermiyor', 'Connected, some targets do not answer'),
  dns_down: L('Bağlantı var, adres çözümleme çalışmıyor', 'Connected, name lookup does not work'), internet_down: L('Modem yanıt veriyor, internet yok', 'The router answers, the internet does not'),
  local_down: L('Modeme ulaşılamıyor', 'The router cannot be reached'), no_network: L('Ağ bağlantısı yok', 'No network connection'), unknown: L('İlk ölçüm yapılıyor', 'Taking the first measurement'),
});

export async function live(root) {
  const targets = await call('targets.list'), name = id => targets.find(t => t.id === id);
  const title = el('h1'), sub = el('p.quiet'), body = el('tbody'), pause = el('button');
  const tbl = table([[L('Hedef', 'Target')], [L('Şimdi', 'Now'), '110px'], [L('Son 1 dk ortalama', 'Last minute average'), '160px'], [L('Dalgalanma', 'Jitter'), '110px'], [L('Kayıp', 'Loss'), '90px']], []);
  tbl.tBodies[0].replaceWith(body);
  const plot = el('div');
  root.append(el('div.top', el('div', title, sub), pause), plot, el('h2', L('Ölçülen hedefler', 'Measured targets')), tbl);
  function show(s) {
    title.textContent = s.paused ? L('Ölçüm duraklatıldı', 'Measuring is paused') : STATE()[s.state];
    sub.textContent = s.currentOutage ? L(`Kesinti ${duration(s.currentOutage.durationMs)} sürüyor.`, `The outage has lasted ${duration(s.currentOutage.durationMs)}.`)
      : L(`Her ${s.intervalSec} saniyede bir ölçülüyor. Pencereyi kapatsan da ölçüm arka planda sürer.`, `Measured every ${s.intervalSec} seconds. Measuring goes on in the background when you close the window.`);
    pause.textContent = s.paused ? L('Ölçümü sürdür', 'Resume measuring') : L('Ölçümü duraklat', 'Pause measuring');
    pause.onclick = () => call('monitor.setPaused', { paused: !s.paused }).then(show, fail);
    body.replaceChildren(...s.targets.filter(t => name(t.targetId)).map(t => {
      const n = name(t.targetId);
      return el('tr', el('td', label(n), n.host || n.resolvedAddress ? el('div.path', n.host ?? n.resolvedAddress) : ''),
        el('td.num' + (t.ok ? '' : '.bad'), t.ok ? ms(t.rttMs) : L('yanıt yok', 'no answer')), el('td.num', ms(t.window.rttAvgMs)), el('td.num', ms(t.window.jitterMs)), el('td.num' + (t.window.lossPct ? '.warn' : ''), pct(t.window.lossPct)));
    }));
  }
  async function hour() {
    const to = Date.now(), from = to - 36e5, ids = targets.filter(t => t.kind === 'icmp' && t.enabled).map(t => t.id);
    if (!ids.length) return;
    const r = await call('stats.series', { from, to, bucketSec: 60, targetIds: ids }), at = new Map();
    for (const s of r.series) for (const p of s.points) if (p.rttAvgMs != null) at.set(p.t, [...at.get(p.t) ?? [], p.rttAvgMs]);
    const first = Math.min(...at.keys()), pts = [];
    if (!at.size) return plot.replaceChildren(el('p.quiet', L('Grafik birkaç dakikalık ölçümden sonra burada görünür.', 'The chart appears here after a few minutes of measuring.')));
    for (let t = first; t <= to; t += 6e4) { const v = at.get(t); pts.push({ x: t, y: v ? v.reduce((a, b) => a + b) / v.length : null }); }
    plot.replaceChildren(el('h2', L('Son bir saatte gecikme', 'Latency over the last hour')), chart(pts, { from, to, unit: ' ms', label: L('Son bir saatteki ortalama gecikme', 'Average latency over the last hour') }));
  }
  show(await call('monitor.getStatus'));
  await hour();
  const off = on('monitor.status', show), timer = setInterval(() => hour().catch(() => {}), 6e4);
  return () => { off(); clearInterval(timer); };
}
export const label = t => !t.builtin ? t.label : t.kind === 'gateway' ? L('Modem', 'Router') : t.kind === 'dns' && !t.host ? L('Sistem DNS', 'System DNS') : t.label;

let days = 7;
export async function outages(root) {
  const KIND = { internet: L('İnternet yok', 'No internet'), local: L('Modeme ulaşılamadı', 'Router unreachable'), no_network: L('Ağ yok', 'No network') };
  const out = el('div'), range = () => ({ from: Date.now() - days * 864e5, to: Date.now() });
  const pick = el('select', { 'aria-label': L('Dönem', 'Period'), onchange: e => { days = +e.target.value; load().catch(fail); } },
    [[1, L('Son 24 saat', 'Last 24 hours')], [7, L('Son 7 gün', 'Last 7 days')], [30, L('Son 30 gün', 'Last 30 days')], [365, L('Son 1 yıl', 'Last year')]].map(([v, t]) => el('option', { value: v, selected: v === days }, t)));
  root.append(head(L('Kesintiler', 'Outages'), L('Raporu internet sağlayıcına kanıt olarak gösterebilirsin.', 'You can show the report to your internet provider as evidence.'), pick,
    btn(L('CSV kaydet', 'Save CSV'), async () => saved(await call('reports.exportCsv', { ...range(), dataset: 'outages' }))),
    btn(L('PDF rapor kaydet', 'Save PDF report'), async () => saved(await call('reports.exportPdf', { ...range(), language: state.lang })), '.main')), out);
  async function load() {
    const r = range(), [s, o] = await Promise.all([call('stats.summary', r), call('outages.list', { ...r, limit: 200 })]);
    out.replaceChildren(facts([[L('Kesinti', 'Outages'), num(s.outageCount), s.outageCount ? 'bad' : ''], [L('Toplam süre', 'Total time'), duration(s.outageTotalMs)], [L('En uzunu', 'Longest'), duration(s.longestOutageMs)], [L('Çalışır durumda', 'Uptime'), pct(s.uptimePct, 2)], [L('Ölçülen süre', 'Time measured'), duration(s.measuredMs)]]),
      o.items.length ? table([[L('Başladı', 'Started'), '190px'], [L('Bitti', 'Ended'), '190px'], [L('Süre', 'Duration'), '140px'], [L('Ne oldu', 'What happened')]], o.items.map(x =>
        el('tr', el('td.num', dateTime(x.startTs)), el('td.num', x.ongoing ? L('sürüyor', 'ongoing') : dateTime(x.endTs)), el('td.num', duration(x.durationMs)), el('td', KIND[x.kind]))))
        : el('p', L('Bu dönemde kesinti kaydedilmedi. Mihenk açık olduğu sürece yeni kesintiler burada listelenir.', 'No outages were recorded in this period. New ones are listed here while Mihenk is running.')));
  }
  await load();
  const off = on('outage.ended', () => load().catch(() => {}));
  return off;
}

let lastTest = null;
const MARK = () => ({ pass: [L('iyi', 'good'), 'ok'], warn: [L('dikkat', 'attention'), 'warn'], fail: [L('sorunlu', 'problem'), 'bad'], skipped: [L('atlandı', 'skipped'), 'quiet'], unknown: [L('bilinmiyor', 'unknown'), 'quiet'] });
export function test(root) {
  const input = el('input', { type: 'text', value: lastTest?.targetHost ?? 'example.com', 'aria-label': L('Site adresi', 'Site address'), spellcheck: false });
  const verdict = el('div'), rows = el('tbody'), stop = btn(L('Durdur', 'Stop'), () => call('net.cancel')), save = btn(L('Raporu kaydet', 'Save report'), async () => saved(await call('net.export')));
  const tbl = table([[L('Kontrol', 'Check'), '220px'], [L('Sonuç', 'Result'), '90px'], [L('Açıklama', 'Explanation')], [L('Süre', 'Time'), '80px']], []);
  tbl.tBodies[0].replaceWith(rows);
  const row = c => { const [w, k] = MARK()[c.status]; return el('tr', el('td', c.name), el('td.' + k, w), el('td', c.summary, c.status !== 'pass' && c.suggestedAction ? el('div.path', c.suggestedAction) : ''), el('td.num', ms(c.durationMs))); };
  const finish = r => {
    rows.replaceChildren(...r.checks.map(row));
    verdict.replaceChildren(el('h2.' + MARK()[r.verdict.overallStatus][1], r.verdict.headline), el('p', r.verdict.explanation), el('ul', r.verdict.nextSteps.map(s => el('li', s))));
    save.hidden = false;
  };
  const start = btn(L('Testi başlat', 'Start test'), async () => {
    rows.replaceChildren(); verdict.replaceChildren(el('p.quiet', L('Test sürüyor, bir dakika kadar sürebilir.', 'The test is running and can take about a minute.'))); stop.hidden = false; save.hidden = true; tbl.hidden = false;
    try { finish(lastTest = await call('net.run', { target: input.value })); } catch (e) { verdict.replaceChildren(); throw e; } finally { stop.hidden = true; }
  }, '.main');
  input.onkeydown = e => e.key === 'Enter' && start.click();
  stop.hidden = save.hidden = tbl.hidden = true;
  root.append(head(L('Ağ testi', 'Network test'), L('Modemden siteye kadar yolu adım adım dener ve sorunun nerede olduğunu söyler.', 'Tries the path from your router to the site step by step and tells you where the problem is.')), el('div.row.gap', input, start, stop, save), verdict, tbl);
  if (lastTest) { tbl.hidden = false; finish(lastTest); }
  const off = on('net.progress', p => rows.append(row(p.check)));
  return () => { off(); if (!stop.hidden) call('net.cancel').catch(() => {}); };
}
