import { L, btn, call, confirm, dateTime, el, facts, foot, icon, line, num, pri, split, state, toast } from './core.js';
import { backup } from './backup.js';
import { cover } from './cover.js';

export const views = () => [['now', L('Düzenle', 'Organize')], ['past', L('Geçmiş', 'History')], ['backup', L('Yedek kontrolü', 'Backup check')], ['cover', L('Belge karart', 'Cover a document')]];
let folder = '', recipe = 'type', sub = false, own = { type: 'findReplace', param1: '', param2: '' };

export function mount(root, view, tools) {
  if (view === 'backup') return backup(root, tools);
  if (view === 'cover') return cover(root, tools);
  tools([]);
  return view === 'past' ? past(root) : now(root);
}

function now(root) {
  const R = {
    type: [L('Türüne göre klasörle', 'Sort into folders by type'), L('Görseller, belgeler, videolar…', 'Images, documents, video…'), () => [{ type: 'organizeByCategory', param1: state.lang }]],
    date: [L('Tarihine göre klasörle', 'Sort into folders by date'), L('Yıl ve ay. Fotoğraflarda çekim tarihi.', 'Year and month. Photos by date taken.'), () => [{ type: 'organizeByDate' }]],
    number: [L('Sırayla numaralandır', 'Number in order'), L('Adın başına 001, 002 ekler.', 'Adds 001, 002 before the name.'), () => [{ type: 'sequentialNumber', param1: '1', param2: '3' }]],
    own: [L('Adları değiştir', 'Change names'), L('Kuralı kendin yaz.', 'Write your own rule.'), () => [own]],
  };
  const path = el('input', { type: 'text', value: folder, placeholder: L('Klasör', 'Folder'), 'aria-label': L('Klasör yolu', 'Folder path'), spellcheck: false, oninput: e => { folder = e.target.value; clear(); } });
  const rule = el('div', { style: 'display:grid;gap:8px' }), out = el('div.left');
  const clear = text => out.replaceChildren(el('p.empty', text ?? L('Önizlemede her dosyanın yeni yerini görürsün. Sen uygulamadan hiçbir dosyaya dokunulmaz.', 'The preview shows where each file would go. No file is touched until you apply it.')));
  function rules() {
    const T = { findReplace: L('Bul ve değiştir', 'Find and replace'), addPrefix: L('Başa ekle', 'Add before'), addSuffix: L('Sona ekle', 'Add after'), changeExtension: L('Uzantıyı değiştir', 'Change extension'), changeCase: L('Harfleri düzelt', 'Change letters'), addDatePrefix: L('Başa tarih ekle', 'Add the date before'), regexReplace: L('Desenle değiştir (regex)', 'Replace by pattern (regex)') };
    const two = own.type === 'findReplace' || own.type === 'regexReplace', CASES = { lower: L('hepsi küçük harf', 'all lower case'), upper: L('HEPSİ BÜYÜK HARF', 'ALL UPPER CASE'), title: L('Her Kelime Büyük Harfle', 'Every Word Capitalized'), slug: L('sade-web-adi', 'plain-web-name') };
    const field = (k, ph) => el('input', { type: 'text', value: own[k], placeholder: ph, 'aria-label': ph, oninput: e => { own[k] = e.target.value; clear(); } });
    rule.hidden = recipe !== 'own';
    rule.replaceChildren(el('select', { 'aria-label': L('Kural', 'Rule'), onchange: e => { Object.assign(own, { type: e.target.value, param1: e.target.value === 'changeCase' ? 'lower' : e.target.value === 'addDatePrefix' ? 'yyyy-MM-dd' : '', param2: '' }); clear(); rules(); } }, Object.entries(T).map(([v, t]) => el('option', { value: v, selected: v === own.type }, t))),
      own.type === 'changeCase' ? el('select', { 'aria-label': L('Biçim', 'Style'), onchange: e => { own.param1 = e.target.value; clear(); } }, Object.entries(CASES).map(([v, t]) => el('option', { value: v, selected: v === own.param1 }, t)))
        : own.type === 'addDatePrefix' ? el('p.q', L('Örnek: 2026-12-22_foto.jpg. Fotoğraflarda çekim tarihi kullanılır.', 'Example: 2026-12-22_photo.jpg. Photos use the date taken.'))
          : field('param1', two ? L('Aranan', 'Find') : own.type === 'changeExtension' ? 'jpg' : L('Metin', 'Text')), two ? field('param2', L('Yerine', 'Replace with')) : '');
  }
  async function preview() {
    if (!folder.trim()) { path.focus(); return toast(L('Önce bir klasör seç.', 'Choose a folder first.')); }
    const p = await call('files.preview', { folder: folder.trim(), rules: R[recipe][2](), includeSubfolders: sub }), change = p.items.filter(i => i.status !== 'unchanged');
    if (!change.length) return clear(L('Bu klasörde değişecek dosya yok.', 'Nothing in this folder would change.'));
    const blocked = p.conflictCount > 0, W = { ready: '', conflict: L('çakışıyor', 'conflict'), invalidName: L('geçersiz ad', 'invalid name') };
    out.replaceChildren(el('div.list.plan', change.sort((a, b) => (a.status === 'ready') - (b.status === 'ready')).slice(0, 500).map(i => el('div.li', el('span', { title: i.sourceName }, i.sourceName), el('span.q', { title: i.destinationRelative }, i.destinationRelative), el('span.bad', W[i.status])))),
      el('div.strip', el('span', blocked ? L(`${num(p.conflictCount)} dosyada sorun var, önce bunları çöz.`, `${num(p.conflictCount)} files have a problem. Solve these first.`) : L(`${num(p.readyCount)} dosya değişecek`, `${num(p.readyCount)} files will change`)), blocked || !p.readyCount ? '' : pri(L('Uygula', 'Apply'), async () => {
        if (!await confirm({ title: L(`${num(p.readyCount)} dosya değiştirilsin mi?`, `Change ${num(p.readyCount)} files?`), text: L('Geçmiş bölümünden geri alabilirsin.', 'You can undo this under History.'), command: p.rootFolder, action: L('Uygula', 'Apply') })) return;
        const j = await call('files.apply'), bad = j.moves.filter(m => m.status === 'failed').length;
        clear(bad ? L(`${num(bad)} dosya değiştirilemedi.`, `${num(bad)} files could not be changed.`) : L(`${num(j.moves.length)} dosya değiştirildi. Geri almak için Geçmiş bölümünü aç.`, `${num(j.moves.length)} files changed. Open History to undo.`));
      })));
  }
  root.replaceChildren(el('div.org', el('div.pane.insp', el('div.line', path, btn(L('Seç', 'Choose'), async () => { const p = await call('dialog.folder'); if (p) { path.value = folder = p; clear(); } })),
    ...Object.entries(R).map(([k, [t, d]]) => el('label.opt', el('input', { type: 'radio', name: 'recipe', checked: k === recipe, onchange: () => { recipe = k; clear(); rules(); } }), el('span', t), el('span', d))),
    rule, line(L('Alt klasörleri de kapsa', 'Include subfolders'), sub, v => { sub = v; clear(); }), foot(pri(L('Önizle', 'Preview'), preview))), out));
  rules(); clear();
}

async function past(root) {
  const list = split({
    label: L('Önceki işlemler', 'Earlier changes'), items: await call('files.history'), empty: L('Henüz bir düzenleme yapılmadı.', 'Nothing has been organized yet.'),
    row: j => { const i = icon(j.undone ? '\uE7A7' : '\uE8B7'); i.classList.add('none'); return [i, el('span.num', dateTime(j.executedAtUtc)), el('span.q', j.rootFolder)]; },
    detail: j => !j ? [] : [el('h1', L(`${num(j.moves.length)} dosya`, `${num(j.moves.length)} files`)), el('p.q.sel', { style: 'overflow-wrap:anywhere' }, j.rootFolder), facts([[L('Tarih', 'Date'), dateTime(j.executedAtUtc)], [L('Durum', 'State'), j.undone ? L('Geri alındı', 'Undone') : L('Uygulandı', 'Applied')]]),
      !j.undone && foot(pri(L('Geri al', 'Undo'), async () => {
        const r = await call('files.undo', { batchId: j.batchId });
        toast(r.undone ? L('Dosyalar eski yerine döndü.', 'The files are back where they were.') : L(`Bir kısmı geri alınamadı: ${r.errors.join(' ')}`, `Some could not be undone: ${r.errors.join(' ')}`));
        list.set(await call('files.history'), list.index);
      }))],
  });
  root.replaceChildren(list.el);
}
