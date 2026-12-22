import { L, btn, bytes, call, cmd, confirm, day, el, facts, fail, foot, icon, line, num, pri, save, split, time, toast, toggle } from './core.js';

import { compare } from './compare.js';
import { steps } from './steps.js';

export const views = () => [['bundle', L('Destek paketi', 'Support bundle')], ['actions', L('İşlemler', 'Actions')], ['logs', L('Günlükler', 'Logs')], ['steps', L('Adım kaydı', 'Record steps')], ['compare', L('Karşılaştır', 'Compare')]];
export const mount = (root, view, tools) => ({ bundle, actions, logs, steps, compare })[view](root, tools);
const mask = { maskUser: true, maskHost: true, maskIp: true, maskMac: true }, outputs = {};

async function bundle(root, tools) {
  const text = el('pre'), files = el('div');
  async function load(refresh) {
    const r = await call('kit.read', { ...mask, refresh });
    text.textContent = r.summary;
    files.replaceChildren(facts(r.manifest.map(m => [m.fileName, bytes(m.estimatedBytes)])));
  }
  tools([cmd('\uE72C', L('Yenile', 'Refresh'), () => load(true))]);
  const m = (k, t) => line(t, mask[k], v => { mask[k] = v; load(false).catch(fail); });
  root.replaceChildren(el('div.split', el('div.left', { style: 'overflow:auto;padding:18px 26px' }, text), el('div.pane.insp', el('h1', L('Destek paketi', 'Support bundle')),
    el('p', L('Yardım isterken göndereceğin bilgiler. Paket bilgisayarında oluşur, hiçbir yere gönderilmez.', 'What to send when you ask for help. It is made on your computer and sent nowhere.')),
    el('h2', L('Gizle', 'Hide')), m('maskUser', L('Kullanıcı adı', 'User name')), m('maskHost', L('Bilgisayar adı', 'Computer name')), m('maskIp', L('Yerel IP adresleri', 'Local IP addresses')), m('maskMac', L('MAC adresleri', 'MAC addresses')),
    el('h2', L('Paketteki dosyalar', 'Files in the bundle')), files, foot(pri(L('Paketi kaydet', 'Save bundle'), () => save('kit.export', mask)()), btn(L('Özeti kopyala', 'Copy summary'), async () => { await call('kit.copy', mask); toast(L('Özet kopyalandı.', 'Summary copied.')); })))));
  await load(true);
}

async function actions(root, tools) {
  tools([]);
  const r = await call('kit.read', { ...mask, refresh: false });
  const list = split({
    label: L('İşlemler', 'Actions'), items: r.actions,
    row: a => { const i = icon('\uE756'); i.classList.add('none'); return [i, el('span', L(a.nameTr, a.nameEn)), el('span.q', L(a.descriptionTr, a.descriptionEn))]; },
    detail: a => { const name = L(a.nameTr, a.nameEn), desc = L(a.descriptionTr, a.descriptionEn); return [el('h1', name), el('p', desc), el('code', a.commandPreview), outputs[a.id] && el('h2', L('Çıktı', 'Output')), outputs[a.id] && el('pre', outputs[a.id]),
      foot(pri(L('Çalıştır', 'Run'), async () => {
        if (!await confirm({ title: name, text: a.requiresAdmin ? L('Bu işlem Windows ayarını değiştirir ve yönetici yetkisiyle çalışır. Windows ayrıca sormayabilir. Tamamlanması için bilgisayarı yeniden başlatman gerekir.', 'This changes a Windows setting and runs as administrator. Windows may not ask again. Restart the computer to finish it.') : L('Çıktısı destek paketine de eklenir.', 'Its output is added to the support bundle too.'), command: a.commandPreview, action: L('Çalıştır', 'Run') })) return;
        const x = await call('kit.action', { ...mask, actionId: a.id });
        outputs[a.id] = x.output || (a.requiresAdmin && x.ok ? L('Tamamlandı. Bilgisayarı yeniden başlat.', 'Done. Restart the computer.') : L('Çıktı yok.', 'No output.'));
        if (!x.ok) toast(L('Komut hata bildirdi, çıktıya bak.', 'The command reported an error. See the output.'));
        list.pick(list.index);
      }))]; },
  });
  root.replaceChildren(list.el);
}

/** Windows entries carry a sortable date; log files may use any format, which is shown as it is. */
const stamp = l => { const d = new Date((l.timestamp ?? '').replace(' ', 'T')); return !l.timestamp ? num(l.lineNumber) : isNaN(d) ? l.timestamp : `${day(d)} ${time(d)}`; };
let channel = 'System', file = null, query = '', level = '';
async function logs(root, tools) {
  let all = [], stack = [1], timer, live = null, lastLine = 0;
  const q = el('input', { type: 'text', value: query, placeholder: L('Ara', 'Search'), 'aria-label': L('Ara', 'Search'), spellcheck: false, oninput: () => { clearTimeout(timer); timer = setTimeout(() => { query = q.value; stack = [1]; show().catch(fail); }, 250); } });
  const lv = el('select', { 'aria-label': L('Düzey', 'Level'), onchange: e => { level = e.target.value; stack = [1]; show().catch(fail); } }, [['', L('Hepsi', 'All')], ['error', L('Hatalar', 'Errors')], ['warn', L('Uyarılar', 'Warnings')], ['info', L('Bilgiler', 'Info')]].map(([value, t]) => el('option', { value, selected: value === level }, t)));
  const prev = btn(L('Önceki', 'Previous'), () => { stack.pop(); return show(); }), next = btn(L('Sonraki', 'Next'), () => { stack.push(all.at(-1).lineNumber + 1); return show(); });
  const WORD = { error: L('Hata', 'Error'), warn: L('Uyarı', 'Warning'), info: L('Bilgi', 'Info'), debug: L('Ayrıntı', 'Debug'), unknown: L('Kayıt', 'Entry') };
  const list = split({
    label: L('Kayıtlar', 'Entries'), cls: '.logs', above: el('div.bar', q, lv, prev, next), empty: L('Aramana uyan kayıt yok.', 'No entries match.'),
    row: l => { const i = icon(l.level === 'error' || l.level === 'warn' ? '\uE7BA' : ''); i.style.fontSize = '12px'; i.classList.add(l.level === 'error' ? 'bad' : 'warn'); return [i, el('span.num.q', stamp(l)), el('span', l.text.replace(/^Microsoft-Windows-/, ''))]; },
    detail: l => !l ? [] : [el('h1', WORD[l.level]), facts([l.timestamp && [L('Zaman', 'Time'), l.timestamp], file && [L('Satır', 'Line'), num(l.lineNumber)]]), el('pre', l.text)],
  });
  async function show() {
    if (live) { const seen = all.filter(fits); return list.set(seen, seen.length - 1); }
    if (file) { all = (await call('log.page', { startLine: stack.at(-1), query, level })).lines; next.hidden = all.length < 200; prev.hidden = stack.length < 2; return list.set(all); }
    prev.hidden = next.hidden = true;
    const s = query.toLocaleLowerCase();
    list.set(all.filter(l => (!level || l.level === level) && l.text.toLocaleLowerCase().includes(s)));
  }
  const fits = l => (!level || l.level === level) && l.text.toLocaleLowerCase().includes(query.toLocaleLowerCase());
  /** Follows a log file while a program writes to it. */
  async function follow(start) {
    clearInterval(live); live = null;
    const { summary } = await call('log.open', { path: file });
    stack = [1];
    if (!start) { bar(); return show(); }
    lastLine = summary.totalLines;
    all = (await call('log.page', { startLine: Math.max(1, lastLine - 199) })).lines;
    let busy = false;
    const draw = () => { const seen = all.filter(fits); prev.hidden = next.hidden = true; list.set(seen, seen.length - 1); };
    live = setInterval(async () => {
      if (!root.isConnected) return clearInterval(live);
      if (busy) return;
      busy = true;
      try { const { lines } = await call('log.tail', { lastLine }); if (lines.length && live) { lastLine = lines.at(-1).lineNumber; all = [...all, ...lines].slice(-1000); draw(); } } catch (e) { clearInterval(live); live = null; bar(); fail(e); } finally { busy = false; }
    }, 1000);
    bar(); draw();
  }
  async function windows(c) { clearInterval(live); live = null; file = null; channel = c; bar(); all = (await call('log.windows', { channel })).lines; if (root.isConnected) await show(); }
  async function open() { const p = await call('dialog.log'); if (!p) return; clearInterval(live); live = null; const r = await call('log.open', { path: p }); file = p; stack = [1]; bar(); await show(); toast(L(`${num(r.summary.totalLines)} satır, ${num(r.summary.errorCount)} hata, ${num(r.summary.warnCount)} uyarı`, `${num(r.summary.totalLines)} lines, ${num(r.summary.errorCount)} errors, ${num(r.summary.warnCount)} warnings`)); }
  const bar = () => tools([toggle(L('Sistem', 'System'), !file && channel === 'System', () => windows('System').catch(fail)), toggle(L('Uygulama', 'Application'), !file && channel === 'Application', () => windows('Application').catch(fail)), cmd('\uE8E5', L('Dosya aç', 'Open file'), open), file && toggle(L('Canlı izle', 'Follow'), live, () => follow(!live).catch(fail)), file && cmd('\uE74E', L('Süzüleni kaydet', 'Save filtered'), () => save('log.export', { query, level })())]);
  root.replaceChildren(list.el);
  if (file) { bar(); await show(); } else await windows(channel);
  return () => clearInterval(live);
}
