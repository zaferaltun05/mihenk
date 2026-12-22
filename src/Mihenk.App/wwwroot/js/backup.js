// Compares a folder with its backup. Only reads.
import { L, btn, bytes, call, el, fail, foot, line, num, on, pri, save } from './core.js';

const job = { source: '', backup: '', every: true, running: false, done: null, result: null };
let refresh = () => {};

const WORDS = () => ({
  missing: L('Yedekte yok', 'Not in the backup'), different: L('Farklı', 'Different'), unreadable: L('Okunamadı', 'Could not be read'), cloudOnly: L('Yalnızca internette', 'Online only'), linkSkipped: L('Bağlantı, atlandı', 'Link, skipped'),
  older: L('Yedekteki kopya daha eski', 'The copy in the backup is older'), size: L('Boyutları farklı', 'The sizes differ'), content: L('Aynı boyutta ama içeriği farklı', 'Same size, different content'), folder: L('Klasör açılamadı', 'The folder could not be opened'), backup: L('Yedekteki klasöre bakılamadı', 'The folder in the backup could not be checked'),
  colKind: L('Durum', 'State'), colFile: L('Dosya', 'File'), colBytes: L('Boyut (bayt)', 'Size (bytes)'), colDetail: L('Açıklama', 'Detail'),
});
const PROBLEM = () => ({ sourceMissing: L('Asıl klasör bulunamadı.', 'The original folder was not found.'), backupMissing: L('Yedek klasörü bulunamadı.', 'The backup folder was not found.'), sameFolder: L('İki kutuda da aynı klasör seçili.', 'Both boxes hold the same folder.'), nested: L('Klasörlerden biri diğerinin içinde. Ayrı iki klasör seç.', 'One folder is inside the other. Choose two separate folders.') });

async function run() {
  Object.assign(job, { running: true, done: null, result: null });
  refresh();
  const off = on('backup.progress', p => { job.done = p; refresh(); });
  try { job.result = await call('backup.run', { source: job.source, backup: job.backup, every: job.every }); }
  catch (e) { fail(e); }
  finally { off(); job.running = false; refresh(); }
}

export function backup(root, tools) {
  tools([]);
  const out = el('div.left'), form = el('div.pane.insp');
  const change = () => { job.result = null; result(); };
  const folder = (key, label) => {
    const input = el('input', { type: 'text', value: job[key], disabled: job.running, 'aria-label': label, placeholder: L('Klasör', 'Folder'), spellcheck: false, oninput: e => { job[key] = e.target.value; change(); } });
    const choose = btn(L('Seç', 'Choose'), async () => { const p = await call('dialog.folder'); if (p) { input.value = job[key] = p; change(); } });
    choose.disabled = job.running;
    return [el('h2', label), el('div.line', input, choose)];
  };
  function result() {
    const r = job.result, W = WORDS();
    if (job.running) {
      const p = job.done, bar = el('i');
      if (p) bar.style.width = `${100 * p.done / Math.max(1, p.total)}%`;
      return out.replaceChildren(el('div.empty', el('p.big', p ? L(`${num(p.done)} / ${num(p.total)} dosya`, `${num(p.done)} of ${num(p.total)} files`) : L('Dosyalar listeleniyor', 'Listing files')), el('div.prog', { style: 'margin:10px 0' }, bar), el('p', { style: 'overflow-wrap:anywhere' }, p?.relativePath ?? '')));
    }
    if (!r) return out.replaceChildren(el('p.empty', L('Yedeğinde eksik, eski ya da bozulmuş dosya var mı diye bakar. Dosyalar yalnızca okunur, hiçbir şey kopyalanmaz veya silinmez.', 'Looks for files that are missing, outdated or damaged in your backup. Files are only read; nothing is copied or deleted.')));
    if (r.problem) return out.replaceChildren(el('p.empty', PROBLEM()[r.problem]));
    const head = !r.finished ? L('Durduruldu, sonuç yarım', 'Stopped, the result is partial') : r.issueCount ? L(`${num(r.issueCount)} dosyaya bakmak gerekiyor`, `${num(r.issueCount)} files need a look`) : !r.same ? L('Asıl klasörde dosya yok', 'The original folder has no files') : r.sameByDate ? L('Yedekte eksik dosya yok', 'No file is missing from the backup') : L('Yedek eksiksiz', 'The backup is complete');
    const text = [r.same && (r.sameByDate ? L(`${num(r.same)} dosya aynı görünüyor (${bytes(r.sameBytes)}), ${num(r.sameByDate)} tanesinde yalnızca boyut ve tarihe bakıldı.`, `${num(r.same)} files look the same (${bytes(r.sameBytes)}); for ${num(r.sameByDate)} of them only size and date were compared.`) : L(`${num(r.same)} dosya birebir aynı (${bytes(r.sameBytes)}).`, `${num(r.same)} files are identical (${bytes(r.sameBytes)}).`)), r.onlyInBackup && L(`${num(r.onlyInBackup)} dosya yalnızca yedekte var.`, `${num(r.onlyInBackup)} files exist only in the backup.`)].filter(Boolean).join(' ');
    out.replaceChildren(el('div.empty', { style: 'padding-bottom:8px' }, el('p.big', { style: 'color:var(--ink)' }, head), el('p', text)),
      ...(r.issueCount ? [el('div.list.back', { tabIndex: 0, 'aria-label': L('Bakılması gereken dosyalar', 'Files that need a look') }, r.issues.map(i => el('div.li', el('span', { title: i.relativePath }, i.relativePath), el('span' + (i.kind === 'missing' || i.kind === 'different' ? '.bad' : '.q'), W[i.kind]), el('span.q', { title: W[i.detail] ?? i.detail }, W[i.detail] ?? i.detail), el('span.num.q', i.bytes ? bytes(i.bytes) : '')))),
        el('div.strip', el('span', r.issueCount > r.issues.length ? L(`İlk ${num(r.issues.length)} dosya gösteriliyor, listenin tamamı kaydedilen dosyada.`, `Showing the first ${num(r.issues.length)}; the saved file has the whole list.`) : ''), btn(L('Listeyi kaydet', 'Save list'), () => save('backup.export', { words: WORDS() })()))] : []));
  }
  let wasRunning = null;
  refresh = () => {
    if (!root.isConnected && wasRunning !== null) return;
    if (wasRunning !== job.running) {
      wasRunning = job.running;
      const stop = btn(L('Durdur', 'Stop'), () => call('backup.cancel')), every = line(L('Her dosyanın içeriğini karşılaştır', 'Compare the content of every file'), job.every, v => { job.every = v; change(); });
      every.firstChild.disabled = job.running;
      form.replaceChildren(...folder('source', L('Asıl klasör', 'Original folder')), ...folder('backup', L('Yedeği', 'Its backup')), every,
        el('p.q', L('Daha uzun sürer. Kapalıyken boyutu ve tarihi aynı olan dosyalar açılmaz, sonradan bozulan kopya fark edilmez.', 'Takes longer. When off, files with the same size and date are not opened, so a copy that was damaged later goes unnoticed.')),
        foot(job.running ? stop : pri(L('Karşılaştır', 'Compare'), () => { run(); })));
    }
    result();
  };
  root.replaceChildren(el('div.org', form, out));
  refresh();
}
