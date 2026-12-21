import { L, btn, bytes, call, cmd, confirm, day, el, facts, fail, foot, icon, line, num, on, pct, pri, save, split, state, toast } from './core.js';

export const views = () => [['map', L('Harita', 'Map')], ['large', L('Büyük dosyalar', 'Large files')], ['copies', L('Kopyalar', 'Copies')], ['types', L('Türler', 'Types')], ['programs', L('Programlar', 'Programs')]];
let report = null, copies = false, scanning = null, choosing = false, picked = null;
const reveal = path => call('disk.reveal', { path });

export async function mount(root, view, tools) {
  if (view === 'programs') return programs(root, tools);
  state.drives = await call('disk.drives');
  if (!root.isConnected) return;
  if (scanning) { tools([]); return void root.replaceChildren(scanning); }
  const again = () => mount(root, view, tools);
  tools([report && cmd('\uE72C', L('Yeniden tara', 'Scan again'), () => scan(root, report.rootPath)), report && cmd('\uE8B7', L('Başka yer seç', 'Choose another place'), () => { choosing = true; return again(); }), report && cmd('\uE74E', 'CSV', save('disk.export'))]);
  if (!report || choosing) return start(root, again);
  if (view === 'map') return map(root);
  if (view === 'large') return large(root);
  if (view === 'copies') return dupes(root);
  types(root);
}

/** Scans in the background of the page: leaving and coming back shows the same progress. */
async function scan(root, path) {
  if (scanning) return;
  const text = el('p.num', L('Taranıyor…', 'Scanning…')), off = on('disk.progress', p => { text.textContent = L(`${num(p.files)} dosya, ${bytes(p.bytes)} tarandı`, `${num(p.files)} files, ${bytes(p.bytes)} scanned`); });
  scanning = el('div.empty', el('p.big', path), text, el('p', { style: 'margin-top:14px' }, btn(L('Durdur', 'Stop'), () => call('disk.cancel'))));
  root.replaceChildren(scanning);
  try { report = await call('disk.scan', { path, duplicates: copies }); report.copies = copies; choosing = false; picked = null; }
  finally { off(); scanning = null; if (location.hash.startsWith('#/disk')) dispatchEvent(new Event('hashchange')); }
}

function start(root, again) {
  const list = split({
    label: L('Sürücüler', 'Drives'), items: [...state.drives, { folder: true }],
    row: d => d.folder ? [icon('\uE8B7'), el('span', L('Bir klasör', 'A folder')), el('span.q', L('Kendin seç', 'Choose one'))] : [icon('\uEDA2'), el('span', `${d.name.replace('\\', '')} ${d.label}`), el('span.num', L(`${bytes(d.freeBytes)} boş`, `${bytes(d.freeBytes)} free`))],
    detail: d => [el('h1', d.folder ? L('Bir klasör', 'A folder') : `${d.name.replace('\\', '')} ${d.label}`),
      el('p', L('Tarama yalnızca okur. Bittiğinde neyin ne kadar yer kapladığını haritada görürsün.', 'Scanning only reads. When it is done, a map shows what takes up how much space.')),
      !d.folder && facts([[L('Toplam', 'Total'), bytes(d.totalBytes)], [L('Dolu', 'Used'), bytes(d.totalBytes - d.freeBytes)], [L('Boş', 'Free'), `${bytes(d.freeBytes)}, ${pct(d.freeBytes / d.totalBytes * 100)}`]]),
      line(L('Aynı dosyanın kopyalarını da ara', 'Also look for copies of the same file'), copies, v => { copies = v; }), el('p.q', L('Kopya aramak taramayı uzatır.', 'Looking for copies makes the scan slower.')),
      foot(pri(d.folder ? L('Klasör seç ve tara', 'Choose and scan') : L('Tara', 'Scan'), async () => { const p = d.folder ? await call('dialog.folder') : d.name; if (p) await scan(root, p); }), report && btn(L('Son taramaya dön', 'Back to the last scan'), () => { choosing = false; return again(); }))],
  });
  root.replaceChildren(list.el);
}

/** Squarified treemap: items carry s (size); returns rectangles. */
function squarify(items, x, y, w, h) {
  const out = [], q = items.filter(i => i.s > 0).sort((a, b) => b.s - a.s);
  let total = q.reduce((a, i) => a + i.s, 0);
  while (q.length && w > 0 && h > 0) {
    const k = w * h / total, side = Math.min(w, h), row = [];
    let sum = 0, best = Infinity;
    while (q.length) {
      const s = sum + q[0].s, len = s * k / side, worst = Math.max(...[...row, q[0]].map(i => { const m = i.s * k / len; return Math.max(len / m, m / len); }));
      if (worst > best) break;
      best = worst; sum = s; row.push(q.shift());
    }
    const len = sum * k / side; let o = 0;
    for (const i of row) { const m = i.s * k / len; out.push(w >= h ? { i, x, y: y + o, w: len, h: m } : { i, x: x + o, y, w: m, h: len }); o += m; }
    if (w >= h) { x += len; w -= len; } else { y += len; h -= len; }
    total -= sum;
  }
  return out;
}

function map(root) {
  const box = el('div', { id: 'map', tabIndex: 0, role: 'group', 'aria-label': L('Disk haritası', 'Disk map') }), path = el('span.num'), acts = el('div.line'), strip = el('div.strip', path, acts);
  root.replaceChildren(el('div.left', { style: 'height:100%' }, box, strip));
  let order = [];
  function choose(c) {
    picked = c;
    path.textContent = path.title = `${c.fullPath}${c.name ? '' : L(' içindeki dosyalar', ', files inside')}, ${bytes(c.sizeBytes)}`;
    acts.replaceChildren(btn(L('Klasörde göster', 'Show in folder'), () => reveal(c.fullPath)), c.isDirectory && c.name ? btn(L('İçini tara', 'Scan inside'), () => scan(root, c.fullPath)) : '');
    order.forEach(([d, n]) => d.classList.toggle('sel', n === c));
  }
  function draw() {
    const W = box.clientWidth, H = box.clientHeight;
    if (!W || !H) return;
    order = [];
    const place = (e, r) => { Object.assign(e.style, { left: `${r.x}px`, top: `${r.y}px`, width: `${Math.max(0, r.w - 2)}px`, height: `${Math.max(0, r.h - 2)}px` }); return e; };
    const out = [];
    for (const g of squarify(report.map.map(m => ({ m, s: m.sizeBytes })), 0, 0, W, H)) {
      const m = g.i.m, titled = g.h > 48 && g.w > 60;
      if (titled) out.push(place(el('div.grp.num', { title: m.fullPath }, `${m.name || report.rootPath} ${bytes(m.sizeBytes)}`), g));
      for (const c of squarify(m.children.map(n => ({ n, s: n.sizeBytes })), g.x, g.y + (titled ? 22 : 0), g.w - 4, g.h - (titled ? 26 : 4))) {
        const n = c.i.n, name = n.name || L('Dosyalar', 'Files'), roomy = c.w > 64 && c.h > 28, d = place(el('div.c.num', { title: `${name}, ${bytes(n.sizeBytes)}` }, roomy && el('span', name), roomy && c.h > 46 && el('span', bytes(n.sizeBytes))), c);
        d.onmousedown = () => choose(n);
        d.ondblclick = () => n.isDirectory && n.name && scan(root, n.fullPath).catch(fail);
        order.push([d, n]); out.push(d);
      }
    }
    box.replaceChildren(...out);
    if (order.length) choose(order.find(([, n]) => n === picked)?.[1] ?? order.reduce((a, b) => b[1].sizeBytes > a[1].sizeBytes ? b : a)[1]);
    else path.textContent = L('Burada yer kaplayan bir şey yok.', 'Nothing here takes up space.');
  }
  box.onkeydown = e => { const i = order.findIndex(([, n]) => n === picked), to = { ArrowRight: i + 1, ArrowDown: i + 1, ArrowLeft: i - 1, ArrowUp: i - 1 }[e.key]; if (order[to]) { choose(order[to][1]); e.preventDefault(); } };
  const ro = new ResizeObserver(draw);
  ro.observe(box);
  return () => ro.disconnect();
}

async function recycle(path) {
  if (!await confirm({ title: L('Geri Dönüşüm Kutusu\'na taşınsın mı?', 'Move to the Recycle Bin?'), text: L('Gerekirse oradan geri alabilirsin.', 'You can restore it from there.'), command: path, action: L('Taşı', 'Move') })) return false;
  await call('disk.recycle', { path });
  toast(L('Geri Dönüşüm Kutusu\'na taşındı.', 'Moved to the Recycle Bin.'));
  return true;
}
/** Windows' own files: shown, but never offered for removal. */
const system = p => /^[a-z]:\\(windows\\|[^\\]+\.sys$)/i.test(p);
const folderOf = p => p.slice(0, p.lastIndexOf('\\')) || p;

function large(root) {
  const list = split({
    label: L('Büyük dosyalar', 'Large files'), cls: '.files', items: report.largestFiles, empty: L('Dosya bulunamadı.', 'No files found.'),
    row: f => [el('span.num', bytes(f.sizeBytes)), el('span', f.name), el('span.q', folderOf(f.fullPath))],
    detail: f => !f ? [] : [el('h1', f.name), facts([[L('Boyut', 'Size'), bytes(f.sizeBytes)], [L('Son değişiklik', 'Last changed'), `${day(f.lastWriteUtc)} ${new Date(f.lastWriteUtc).getFullYear()}`]]), el('p.q.sel', folderOf(f.fullPath)),
      foot(pri(L('Klasörde göster', 'Show in folder'), () => reveal(f.fullPath)), system(f.fullPath) ? el('p.q', L('Bu dosyayı Windows kullanır, silinmemeli.', 'Windows uses this file. It should not be removed.')) : btn(L('Çöpe taşı', 'Move to bin'), async () => { if (await recycle(f.fullPath)) { report.largestFiles = report.largestFiles.filter(x => x !== f); list.set(report.largestFiles, list.index); } }))],
  });
  root.replaceChildren(list.el);
}

function dupes(root) {
  const list = split({
    label: L('Aynı dosyanın kopyaları', 'Copies of the same file'), cls: '.files', items: report.duplicateGroups,
    empty: report.copies ? L('Aynı dosyanın kopyası bulunamadı.', 'No copies were found.') : L('Bu taramada kopyalar aranmadı.', 'This scan did not look for copies.'),
    row: g => [el('span.num', bytes(g.reclaimableBytes)), el('span', g.paths[0].split('\\').pop()), el('span.q', L(`${g.paths.length} kopya`, `${g.paths.length} copies`))],
    detail: g => !g ? (report.copies ? [] : [el('h1', L('Kopyaları bul', 'Find copies')), el('p', L('Aynı içeriğe sahip dosyaları bulmak için yeniden taramak gerekir.', 'Finding files with the same content needs another scan.')), foot(pri(L('Kopyaları ara', 'Look for copies'), () => { copies = true; return scan(root, report.rootPath); }))])
      : [el('h1', g.paths[0].split('\\').pop()), el('p', L(`Her biri ${bytes(g.fileSizeBytes)}. Bir kopya kalınca silme kapanır.`, `${bytes(g.fileSizeBytes)} each. The last copy cannot be removed here.`)),
        ...g.paths.map(p => { const bin = btn(L('Çöpe taşı', 'Move to bin'), async () => { if (!await recycle(p)) return; g.paths = g.paths.filter(x => x !== p); g.reclaimableBytes = g.fileSizeBytes * (g.paths.length - 1); list.set(report.duplicateGroups, list.index); }, '.sm'), only = g.paths.length < 2 || system(p); return el('div', el('p.q.sel', p), el('div.line', btn(L('Göster', 'Show'), () => reveal(p), '.sm'), only ? '' : bin)); })],
  });
  root.replaceChildren(list.el);
}

let search = '';
async function programs(root, tools) {
  let all = await call('disk.programs');
  if (!root.isConnected) return;
  const q = el('input', { type: 'text', value: search, placeholder: L('Program ara', 'Search programs'), 'aria-label': L('Program ara', 'Search programs'), spellcheck: false, oninput: () => { search = q.value; show(0); } }), size = p => p.sizeBytes == null ? L('bilinmiyor', 'unknown') : bytes(p.sizeBytes);
  const list = split({
    label: L('Yüklü programlar', 'Installed programs'), cls: '.files', above: el('div.bar', q), empty: L('Aramana uyan program yok.', 'No programs match.'),
    row: p => [el('span.num' + (p.sizeBytes == null ? '.q' : ''), size(p)), el('span', p.name), el('span.q', p.publisher ?? '')],
    detail: p => [...(p ? [el('h1', p.name), facts([[L('Boyut', 'Size'), size(p)], p.version && [L('Sürüm', 'Version'), p.version], p.publisher && [L('Yayımcı', 'Publisher'), p.publisher], p.installedOn && [L('Yüklenme', 'Installed'), `${day(p.installedOn)} ${p.installedOn.slice(0, 4)}`]]), p.command ? el('code', p.command) : el('p.q', L('Bu program kendi kaldırıcısını sunmuyor.', 'This program offers no uninstaller.'))] : []),
      el('p.q', L('Boyutlar programların kendi bildirdiğidir. Microsoft Store uygulamaları burada listelenmez, onlar Windows Ayarları\'nda.', 'Sizes are what the programs report. Microsoft Store apps are not listed here, they are in Windows Settings.')),
      foot(p?.command && pri(L('Kaldır', 'Uninstall'), () => remove(p)), btn(L('Windows uygulama listesini aç', 'Open the Windows app list'), () => call('health.open', { page: 'apps' })))],
  });
  const show = index => { const s = search.toLocaleLowerCase(); list.set(all.filter(p => `${p.name} ${p.publisher ?? ''}`.toLocaleLowerCase().includes(s)), index); };
  async function remove(p) {
    if (!await confirm({ title: L(`${p.name} kaldırılsın mı?`, `Uninstall ${p.name}?`), text: L('Programın kendi kaldırıcısı açılır, adımları orada sürdürürsün. Mihenk hiçbir şey silmez.', 'The program\'s own uninstaller opens and you continue there. Mihenk deletes nothing itself.'), command: p.command, action: L('Kaldırıcıyı aç', 'Open uninstaller') })) return;
    const r = await call('disk.uninstall', { id: p.id });
    toast(r.refused ? L('İzin verilmedi, kaldırıcı açılmadı.', 'Permission was refused. The uninstaller did not open.') : L('Kaldırıcı açıldı. Bitince liste kendiliğinden yenilenir.', 'The uninstaller is open. The list refreshes when it is done.'));
  }
  tools([cmd('\uE72C', L('Yenile', 'Refresh'), async () => { all = await call('disk.programs'); show(list.index); })]);
  root.replaceChildren(list.el);
  show(0);
  return on('disk.programs', now => { all = now; show(list.index); });
}

function types(root) {
  const top = report.extensionBreakdown[0]?.totalBytes || 1;
  root.replaceChildren(el('div.list.types', { style: 'height:100%' }, report.extensionBreakdown.map(x => { const b = el('i'); b.style.width = `${x.totalBytes / top * 100}%`; return el('div.li', { title: L(`${num(x.fileCount)} dosya`, `${num(x.fileCount)} files`) }, el('span', x.extension === '(none)' ? L('uzantısız', 'no extension') : x.extension), el('span.num.q', bytes(x.totalBytes)), el('span', b)); })));
}
