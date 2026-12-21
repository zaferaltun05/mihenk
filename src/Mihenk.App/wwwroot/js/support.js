import { L, btn, bytes, call, check, confirm, el, fail, facts, head, num, saved, table, toast } from './core.js';

const mask = { maskUser: true, maskHost: true, maskIp: true, maskMac: true };
export async function bundle(root) {
  const text = el('pre'), list = el('div'), acts = el('div'), out = el('div');
  async function load(refresh) {
    const r = await call('kit.read', { ...mask, refresh });
    text.textContent = r.summary;
    list.replaceChildren(table([[L('Dosya', 'File'), '200px'], [L('İçerik', 'Contents')], [L('Boyut', 'Size'), '90px']], r.manifest.map(m => el('tr', el('td', m.fileName), el('td', L(m.descriptionTr, m.descriptionEn)), el('td.num', bytes(m.estimatedBytes))))));
    if (!acts.childElementCount) acts.append(...r.actions.map(a => {
      const name = L(a.nameTr, a.nameEn), desc = L(a.descriptionTr, a.descriptionEn);
      return el('div.finding', el('div', el('b', name), el('p.quiet', desc)), btn(L('Çalıştır', 'Run'), async () => {
        if (!await confirm({ title: name, text: desc, command: a.commandPreview, action: L('Çalıştır', 'Run') })) return;
        const x = await call('kit.action', { ...mask, actionId: a.id });
        out.replaceChildren(el('h2', L(`Çıktı: ${name}`, `Output: ${name}`)), el('pre', x.output || L('Çıktı yok.', 'No output.')));
        out.scrollIntoView({ block: 'nearest' });
        if (!x.ok) toast(L('Komut hata bildirdi, çıktıya bak.', 'The command reported an error. See the output.'));
        await load(false);
      }));
    }));
  }
  const m = (k, t) => check(t, mask[k], v => { mask[k] = v; load(false).catch(fail); });
  root.append(head(L('Destek paketi', 'Support bundle'), L('Yardım isterken göndereceğin bilgiler. Paket bilgisayarında oluşur, hiçbir yere gönderilmez.', 'What to send when you ask for help. The bundle is made on your computer and sent nowhere.'),
    btn(L('Özeti kopyala', 'Copy summary'), async () => { await call('kit.copy', mask); toast(L('Özet kopyalandı.', 'Summary copied.')); }), btn(L('Paketi kaydet', 'Save bundle'), async () => saved(await call('kit.export', mask)), '.main')),
    el('div.row.gap', el('span', L('Gizle:', 'Hide:')), m('maskUser', L('kullanıcı adı', 'user name')), m('maskHost', L('bilgisayar adı', 'computer name')), m('maskIp', L('yerel IP adresleri', 'local IP addresses')), m('maskMac', L('MAC adresleri', 'MAC addresses'))),
    text, el('h2', L('Pakete girecek dosyalar', 'Files in the bundle')), list, el('h2', L('Hızlı işlemler', 'Quick actions')), el('p.quiet', L('Çalıştırdıklarının çıktısı da pakete eklenir.', 'The output of what you run is added to the bundle.')), acts, out);
  await load(true);
}

export async function logs(root) {
  let file = null, winLines = null, stack = [1], last = 0;
  const LV = { error: [L('hata', 'error'), 'bad'], warn: [L('uyarı', 'warning'), 'warn'], info: [L('bilgi', 'info'), 'quiet'], debug: [L('ayrıntı', 'debug'), 'quiet'], unknown: ['', 'quiet'] };
  const q = el('input', { type: 'text', placeholder: L('Ara', 'Search'), 'aria-label': L('Ara', 'Search'), spellcheck: false });
  const lvl = el('select', { 'aria-label': L('Düzey', 'Level') }, [['', L('Tüm düzeyler', 'All levels')], ['error', L('Hatalar', 'Errors')], ['warn', L('Uyarılar', 'Warnings')], ['info', L('Bilgiler', 'Info')]].map(([value, t]) => el('option', { value }, t)));
  const title = el('h2'), info = el('div'), body = el('div'), prev = btn(L('Önceki', 'Previous'), () => { stack.pop(); return page(); }), next = btn(L('Sonraki', 'Next'), () => { stack.push(last + 1); return page(); });
  const save = btn(L('Süzüleni kaydet', 'Save filtered'), async () => saved(await call('log.export', { query: q.value, level: lvl.value })));
  function rows(lines) {
    last = lines.at(-1)?.lineNumber ?? last;
    body.replaceChildren(lines.length ? table([[L('Zaman', 'Time'), '160px'], [L('Düzey', 'Level'), '70px'], [L('Kayıt', 'Entry')]], lines.map(l => el('tr', el('td', l.timestamp ?? num(l.lineNumber)), el('td.' + LV[l.level][1], LV[l.level][0]), el('td', l.text))), '.log') : el('p', L('Aramana uyan kayıt yok.', 'No entries match.')));
  }
  async function page() {
    if (winLines) { const s = q.value.toLocaleLowerCase(); rows(winLines.filter(l => (!lvl.value || l.level === lvl.value) && l.text.toLocaleLowerCase().includes(s))); }
    else if (file) { const r = await call('log.page', { startLine: stack.at(-1), query: q.value, level: lvl.value }); rows(r.lines); next.hidden = r.lines.length < 200; prev.hidden = stack.length < 2; }
  }
  async function windows(channel) {
    file = null; winLines = (await call('log.windows', { channel })).lines; info.replaceChildren(); save.hidden = prev.hidden = next.hidden = true;
    title.textContent = channel === 'System' ? L('Windows sistem kayıtları, son 200', 'Windows system log, latest 200') : L('Uygulama kayıtları, son 200', 'Application log, latest 200');
    await page();
  }
  async function open() {
    const p = await call('dialog.log'); if (!p) return;
    const r = await call('log.open', { path: p }), s = r.summary; file = p; winLines = null; stack = [1]; save.hidden = false;
    title.textContent = p; info.replaceChildren(facts([[L('Satır', 'Lines'), num(s.totalLines)], [L('Hata', 'Errors'), num(s.errorCount), s.errorCount ? 'bad' : ''], [L('Uyarı', 'Warnings'), num(s.warnCount)], [L('Boyut', 'Size'), bytes(s.fileSizeBytes)]]));
    await page();
  }
  let t; q.oninput = () => { clearTimeout(t); t = setTimeout(() => { stack = [1]; page().catch(fail); }, 250); };
  lvl.onchange = () => { stack = [1]; page().catch(fail); };
  root.append(head(L('Günlükler', 'Logs'), L('Windows kayıtlarını oku ya da bir günlük dosyası aç. Çok büyük dosyalar da açılır.', 'Read the Windows logs or open a log file. Very large files work too.')),
    el('div.row', btn(L('Sistem kayıtları', 'System log'), () => windows('System')), btn(L('Uygulama kayıtları', 'Application log'), () => windows('Application')), btn(L('Dosya aç', 'Open file'), open)), title, info, el('div.row.gap', q, lvl, save), body, el('div.row.gap', prev, next));
  await windows('System');
}
