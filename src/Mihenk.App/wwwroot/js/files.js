import { L, btn, bytes, call, check, confirm, dateTime, el, fail, head, num, on, pct, saved, table, toast } from './core.js';

let report = null, dup = false;
export async function space(root) {
  const drives = await call('disk.drives'), out = el('div'), progress = el('p.quiet.num');
  const stop = btn(L('Durdur', 'Stop'), () => call('disk.cancel')); stop.hidden = true;
  async function scan(path) {
    out.replaceChildren(); stop.hidden = false; progress.textContent = L('Taranıyor…', 'Scanning…');
    root.querySelectorAll('.scan').forEach(b => b.disabled = true);
    try { report = await call('disk.scan', { path, duplicates: dup }); show(); }
    finally { stop.hidden = true; progress.textContent = ''; root.querySelectorAll('.scan').forEach(b => b.disabled = false); }
  }
  const scanBtn = (t, f) => { const b = btn(t, f); b.classList.add('scan'); return b; };
  const fileRow = (path, name, size) => {
    const tr = el('tr', el('td', name, el('div.path', path)), el('td.num', bytes(size)), el('td.act',
      btn(L('Klasörde göster', 'Show in folder'), () => call('disk.reveal', { path }), '.text'), ' ',
      btn(L('Çöpe taşı', 'Move to bin'), async () => {
        if (!await confirm({ title: L('Geri Dönüşüm Kutusu\'na taşınsın mı?', 'Move to the Recycle Bin?'), text: L('Dosyayı Geri Dönüşüm Kutusu\'ndan geri alabilirsin.', 'You can restore the file from the Recycle Bin.'), command: path, action: L('Çöpe taşı', 'Move to bin') })) return;
        await call('disk.recycle', { path }); tr.remove(); toast(L('Geri Dönüşüm Kutusu\'na taşındı.', 'Moved to the Recycle Bin.'));
      }, '.text')));
    return tr;
  };
  function show() {
    const r = report, bars = (list, hot) => { const max = Math.max(1, ...list.map(x => x[1])); return el('div.bars', list.map(([n, v], i) => { const f = el('i'); f.style.width = `${v / max * 100}%`; return [el('div.n', { title: n }, n), el('div.b' + (hot && !i ? '.hot' : ''), f), el('div.v.num', bytes(v))]; })); };
    const cols = [[L('Dosya', 'File')], [L('Boyut', 'Size'), '100px'], ['', '230px']];
    out.replaceChildren(el('div.top.gap', el('div', el('h2', L(`${r.rootPath} içinde ${bytes(r.totalBytes)}`, `${bytes(r.totalBytes)} in ${r.rootPath}`)),
      el('p.quiet', L(`${num(r.totalFiles)} dosya, ${num(r.totalDirectories)} klasör.`, `${num(r.totalFiles)} files, ${num(r.totalDirectories)} folders.`) + (r.accessDeniedCount ? L(` ${num(r.accessDeniedCount)} yere izin olmadığı için bakılamadı.`, ` ${num(r.accessDeniedCount)} places could not be read without permission.`) : ''))),
      btn(L('CSV kaydet', 'Save CSV'), async () => saved(await call('disk.export')))),
      bars([...r.topChildren].sort((a, b) => b.sizeBytes - a.sizeBytes).slice(0, 14).map(c => [c.name, c.sizeBytes]), true),
      el('h2', L('Dosya türleri', 'File types')), bars(r.extensionBreakdown.slice(0, 8).map(e => [e.extension === '(none)' ? L('uzantısız', 'no extension') : e.extension, e.totalBytes])),
      el('h2', L('En büyük dosyalar', 'Largest files')), table(cols, r.largestFiles.slice(0, 25).map(f => fileRow(f.fullPath, f.name, f.sizeBytes))),
      ...(r.duplicateGroups.length ? [el('h2', L('Aynı dosyanın kopyaları', 'Copies of the same file')), el('p.quiet', L('En az bir kopyayı yerinde bırak.', 'Keep at least one copy.')),
        table(cols, r.duplicateGroups.slice(0, 40).flatMap(g => g.paths.map(p => fileRow(p, p.split('\\').pop(), g.fileSizeBytes))))] : []));
  }
  root.append(head(L('Yer analizi', 'Disk space'), L('Neyin yer kapladığını görmek için bir sürücü ya da klasör tara.', 'Scan a drive or folder to see what takes up space.')),
    ...drives.map(d => {
      const free = d.freeBytes / d.totalBytes * 100, f = el('i'); f.style.width = `${100 - free}%`;
      return el('div.drive', el('b', `${d.name} ${d.label}`), el('div.b' + (free < 10 ? '.low' : ''), f), el('span.num', L(`${bytes(d.freeBytes)} boş, toplam ${bytes(d.totalBytes)}`, `${bytes(d.freeBytes)} free of ${bytes(d.totalBytes)}`)), scanBtn(L('Tara', 'Scan'), () => scan(d.name)));
    }),
    el('div.row.gap', scanBtn(L('Klasör seçip tara', 'Choose a folder to scan'), async () => { const p = await call('dialog.folder'); if (p) await scan(p); }), check(L('Aynı dosyanın kopyalarını da bul (daha yavaş)', 'Also find copies of the same file (slower)'), dup, v => dup = v), stop), progress, out);
  if (report) show();
  const off = on('disk.progress', p => { if (!stop.hidden) progress.textContent = L(`${num(p.files)} dosya, ${bytes(p.bytes)} tarandı`, `${num(p.files)} files, ${bytes(p.bytes)} scanned`); });
  return () => { off(); if (!stop.hidden) call('disk.cancel').catch(() => {}); };
}

let folder = '', recipe = 'type', sub = false, own = { type: 'findReplace', param1: '', param2: '' };
export async function organize(root) {
  const R = { type: [L('Türüne göre klasörle', 'Sort into folders by type'), L('Resimler, belgeler, videolar gibi klasörlere ayırır.', 'Images, documents, videos and so on.'), [{ type: 'organizeByCategory' }]],
    date: [L('Tarihine göre klasörle', 'Sort into folders by date'), L('Yıl ve ay klasörlerine ayırır. Fotoğraflarda çekim tarihini kullanır.', 'Year and month folders. Photos use the date they were taken.'), [{ type: 'organizeByDate' }]],
    number: [L('Sırayla numaralandır', 'Number in order'), L('Adların başına 001, 002 gibi numara ekler.', 'Adds 001, 002 and so on before the names.'), [{ type: 'sequentialNumber', param1: '1', param2: '3' }]],
    own: [L('Adları kendin değiştir', 'Rename your own way'), L('Aşağıdaki kuralı bütün dosyalara uygular.', 'Applies the rule below to every file.'), null] };
  const path = el('input', { type: 'text', value: folder, placeholder: L('Klasör yolu', 'Folder path'), 'aria-label': L('Klasör yolu', 'Folder path'), spellcheck: false, oninput: e => { folder = e.target.value; plan.replaceChildren(); } });
  const plan = el('div'), rule = el('div.row.gap'), past = el('div');
  function rules() {
    const T = { findReplace: L('Bul ve değiştir', 'Find and replace'), addPrefix: L('Başa ekle', 'Add before'), addSuffix: L('Sona ekle', 'Add after'), changeExtension: L('Uzantıyı değiştir', 'Change extension') };
    const field = (k, ph) => el('input', { type: 'text', value: own[k], placeholder: ph, 'aria-label': ph, oninput: e => { own[k] = e.target.value; plan.replaceChildren(); } });
    rule.hidden = recipe !== 'own';
    rule.replaceChildren(el('select', { 'aria-label': L('Kural', 'Rule'), onchange: e => { own.type = e.target.value; plan.replaceChildren(); rules(); } }, Object.entries(T).map(([v, t]) => el('option', { value: v, selected: v === own.type }, t))),
      field('param1', own.type === 'findReplace' ? L('Aranan', 'Find') : own.type === 'changeExtension' ? 'jpg' : L('Metin', 'Text')), own.type === 'findReplace' ? field('param2', L('Yerine', 'Replace with')) : '');
  }
  async function preview() {
    if (!folder.trim()) return toast(L('Önce bir klasör seç.', 'Choose a folder first.'));
    const p = await call('files.preview', { folder: folder.trim(), rules: R[recipe][2] ?? [own], includeSubfolders: sub });
    const change = p.items.filter(i => i.status !== 'unchanged'), W = { ready: [L('hazır', 'ready'), 'ok'], conflict: [L('çakışıyor', 'conflict'), 'bad'], invalidName: [L('geçersiz ad', 'invalid name'), 'bad'] };
    if (!change.length) return plan.replaceChildren(el('p.note', L('Bu klasörde değişecek dosya yok.', 'Nothing in this folder would change.')));
    plan.replaceChildren(el('div.top.gap', el('div', el('h2', L(`${num(p.readyCount)} dosya değişecek`, `${num(p.readyCount)} files will change`)), el('p.quiet', p.conflictCount ? L(`${num(p.conflictCount)} dosyada sorun var. Bunlar çözülmeden uygulanamaz.`, `${num(p.conflictCount)} files have a problem. Solve these before applying.`) : L('Henüz hiçbir dosyaya dokunulmadı.', 'No file has been touched yet.'))),
      p.conflictCount || !p.readyCount ? '' : btn(L('Uygula', 'Apply'), async () => {
        if (!await confirm({ title: L(`${num(p.readyCount)} dosya değiştirilsin mi?`, `Change ${num(p.readyCount)} files?`), text: L('Sonradan tek tıkla geri alabilirsin.', 'You can undo this later with one click.'), command: p.rootFolder, action: L('Uygula', 'Apply') })) return;
        const j = await call('files.apply'), bad = j.moves.filter(m => m.status === 'failed').length;
        toast(bad ? L(`${num(bad)} dosya değiştirilemedi.`, `${num(bad)} files could not be changed.`) : L(`${num(j.moves.length)} dosya değiştirildi.`, `${num(j.moves.length)} files changed.`));
        plan.replaceChildren(); await history();
      }, '.main')),
      table([[L('Şimdi', 'Now')], [L('Sonra', 'After')], [L('Durum', 'Status'), '110px']], change.slice(0, 300).map(i => el('tr', el('td', i.sourceName), el('td', i.destinationRelative), el('td.' + W[i.status][1], W[i.status][0])))),
      change.length > 300 ? el('p.quiet', L(`ve ${num(change.length - 300)} dosya daha`, `and ${num(change.length - 300)} more`)) : '');
  }
  async function history() {
    const list = (await call('files.history')).slice(0, 10);
    past.replaceChildren(...(!list.length ? [] : [el('h2', L('Önceki işlemler', 'Earlier changes')), table([[L('Zaman', 'Time'), '170px'], [L('Klasör', 'Folder')], [L('Dosya', 'Files'), '80px'], ['', '110px']], list.map(j => el('tr', el('td.num', dateTime(j.executedAtUtc)), el('td', j.rootFolder), el('td.num', num(j.moves.length)), el('td.act', j.undone ? L('geri alındı', 'undone') : btn(L('Geri al', 'Undo'), async () => {
      const r = await call('files.undo', { batchId: j.batchId });
      toast(r.undone ? L('Dosyalar eski yerine döndü.', 'The files are back where they were.') : L(`Bir kısmı geri alınamadı: ${r.errors.join(' ')}`, `Some could not be undone: ${r.errors.join(' ')}`));
      await history();
    }, '.text')))))]));
  }
  rules();
  root.append(head(L('Düzenleyici', 'Organizer'), L('Önce ne değişeceğini gösterir. Sen onaylamadan dosyalara dokunmaz.', 'Shows what would change first. Files are not touched until you confirm.')),
    el('div.row.gap', path, btn(L('Klasör seç', 'Choose folder'), async () => { const p = await call('dialog.folder'); if (p) { path.value = folder = p; plan.replaceChildren(); } })),
    ...Object.entries(R).map(([k, [t, d]]) => el('label.opt', el('input', { type: 'radio', name: 'recipe', checked: k === recipe, onchange: () => { recipe = k; plan.replaceChildren(); rules(); } }), el('b', t), el('span', d))),
    rule, el('div.row.gap', btn(L('Önizle', 'Preview'), preview, '.main'), check(L('Alt klasörleri de kapsa', 'Include subfolders'), sub, v => { sub = v; plan.replaceChildren(); })), plan, past);
  await history();
}
