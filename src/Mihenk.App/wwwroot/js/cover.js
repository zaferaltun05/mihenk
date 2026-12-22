// A picture with black boxes drawn on it, and the page that covers personal data in a PDF or picture.
import { L, btn, call, cmd, el, fail, foot, num, on, pri, saved, toast } from './core.js';

/** Drag to add a box, click one to remove it. Boxes are {x,y,w,h} in parts of the picture. */
export function sheet(src, boxes, changed = () => {}) {
  const img = el('img', { src, alt: '', draggable: false }), area = el('div.sheet', img);
  const place = (d, b) => { d.style.left = `${b.x * 100}%`; d.style.top = `${b.y * 100}%`; d.style.width = `${b.w * 100}%`; d.style.height = `${b.h * 100}%`; };
  function draw() {
    area.replaceChildren(img, ...boxes.map(b => { const d = el('button', { type: 'button', title: L('Kaldırmak için tıkla', 'Click to remove'), 'aria-label': L('Karartılan yer, kaldırmak için tıkla', 'Covered part, click to remove'), onclick: () => { boxes.splice(boxes.indexOf(b), 1); draw(); changed(); } }); place(d, b); return d; }));
  }
  area.onpointerdown = e => {
    if (e.target !== img || e.button) return;
    const r = img.getBoundingClientRect(), at = p => [Math.min(1, Math.max(0, (p.clientX - r.left) / r.width)), Math.min(1, Math.max(0, (p.clientY - r.top) / r.height))], [x0, y0] = at(e), live = el('i');
    let b = { x: x0, y: y0, w: 0, h: 0 };
    area.append(live); area.setPointerCapture(e.pointerId);
    area.onpointermove = m => { const [x, y] = at(m); b = { x: Math.min(x, x0), y: Math.min(y, y0), w: Math.abs(x - x0), h: Math.abs(y - y0) }; place(live, b); };
    area.onpointerup = area.onpointercancel = () => { area.onpointermove = area.onpointerup = area.onpointercancel = null; if (b.w * r.width > 4 && b.h * r.height > 4) { boxes.push(b); changed(); } draw(); };
  };
  draw();
  return area;
}

const job = { doc: null, page: 0, boxes: {}, found: null };

export function cover(root, tools) {
  const KIND = { email: L('e-posta', 'mail address'), iban: 'IBAN', card: L('kart numarası', 'card number'), id: L('kimlik numarası', 'ID number'), phone: L('telefon', 'phone number') };
  const view = el('div.desk'), pane = el('div.pane.insp'), status = el('p');
  let busy = false;
  const count = () => Object.values(job.boxes).reduce((a, b) => a + b.length, 0);
  function side() {
    const d = job.doc, n = count();
    pane.replaceChildren(...(d ? [el('h1', d.name), el('p', n ? L(`${num(n)} yer karartılacak.`, `${num(n)} parts will be covered.`) : L('Karartmak istediğin yerin üstünde fareyi sürükle. Kaldırmak için kutuya tıkla.', 'Drag over what you want to cover. Click a box to remove it.')), status,
      d.canFind && btn(L('Kişisel bilgileri bul', 'Find personal data'), search), job.found && el('p.q', L('Öneriler görüntüden okunur, eksik ya da fazla olabilir. Her sayfaya kendin de bak.', 'Suggestions are read from the picture and can miss things. Look at every page yourself.')),
      el('p.q', L('Kaydedilen kopya sayfaların görüntüsünden oluşur. Karartılan yazı, belgenin geçmişi, ekleri ve yazar bilgisi içinde kalmaz; yazılar da artık seçilip aranamaz.', 'The saved copy is made of pictures of the pages. Covered text, earlier versions, attachments and the author are not in it; text can no longer be selected or searched.')), foot(pri(L('Kopyayı kaydet', 'Save the copy'), keep))]
      : [el('h1', L('Paylaşmadan önce karart', 'Cover before you share')), el('p', L('PDF veya resimdeki kimlik, IBAN, adres gibi bilgileri kalıcı olarak kapatır. Üstüne siyah kutu çizilen belgelerde yazı altta kalır; burada kalmaz.', 'Covers IDs, bank details or addresses in a PDF or picture for good. In documents with a drawn black box the text stays underneath; here it does not.')), el('p.q', L('Asıl dosyaya dokunulmaz.', 'The original file is not touched.')), foot(pri(L('PDF veya resim aç', 'Open PDF or picture'), open), btn(L('Office dosyasının bilgilerini sil', 'Remove Office file details'), office))]));
  }
  async function turn(p) {
    if (busy || !job.doc) return;
    busy = true;
    try {
      const src = await call('cover.page', { index: p });
      job.page = p;
      if (!root.isConnected) return;
      view.replaceChildren(sheet(src, job.boxes[p] ??= [], side)); view.scrollTop = 0;
      bar();
    } finally { busy = false; }
  }
  async function open() {
    const [path] = await call('dialog.open', { kind: 'page' });
    if (!path) return;
    job.doc = await call('cover.open', { path }); job.boxes = {}; job.found = null; status.textContent = '';
    side(); await turn(0);
  }
  const progress = text => on('cover.progress', p => { status.textContent = text(p); });
  async function search() {
    const off = progress(p => L(`Okunuyor, sayfa ${num(p.page)} / ${num(p.pages)}`, `Reading page ${num(p.page)} of ${num(p.pages)}`));
    try {
      const r = await call('cover.find'), by = {};
      for (const f of r) { const b = job.boxes[f.page] ??= []; if (!b.some(x => Math.abs(x.x - f.box.x) < .004 && Math.abs(x.y - f.box.y) < .004)) b.push(f.box); by[f.kind] = (by[f.kind] ?? 0) + 1; }
      job.found = r;
      status.textContent = r.length ? L('Bulunan: ', 'Found: ') + Object.entries(by).map(([k, n]) => `${num(n)} ${KIND[k]}`).join(', ') + '.' : L('Bilinen türde kişisel bilgi bulunamadı.', 'No personal data of a known kind was found.');
      await turn(job.page); side();
    } finally { off(); }
  }
  async function keep() {
    if (!count()) toast(L('Hiçbir yer karartılmadı, kopya yine de belge bilgilerinden arındırılır.', 'Nothing is covered; the copy is still cleared of document details.'));
    const off = progress(p => L(`Kaydediliyor, sayfa ${num(p.page)} / ${num(p.pages)}`, `Saving page ${num(p.page)} of ${num(p.pages)}`));
    try { saved(await call('cover.save', { boxes: job.boxes })); } finally { off(); status.textContent = ''; }
  }
  async function office() {
    const [path] = await call('dialog.open', { kind: 'office' });
    if (!path) return;
    const { file, result } = await call('cover.office', { path });
    if (!file.saved) return;
    const LEFT = { comments: L('açıklamalar', 'comments'), changes: L('değişiklik geçmişi', 'tracked changes'), pictures: L('resimlerin kendi bilgileri', 'details inside pictures'), embedded: L('gömülü dosyalar', 'embedded files'), people: L('kişi listesi', 'the list of people'), preview: L('önizleme resmi', 'the preview picture'), unchecked: L('bulunamayan belge bilgileri', 'details that could not be found') };
    pane.replaceChildren(el('h1', L('Temiz kopya kaydedildi', 'The clean copy is saved')), el('p.q.sel', file.path), result.removed.length ? el('h2', L('Silinenler', 'Removed')) : el('p', L('Belgede zaten bilgi yoktu.', 'The document held no details.')), result.removed.length ? el('pre', result.removed.join('\n')) : '', result.left.length ? el('p', L(`İçinde kalanlar: ${result.left.map(x => LEFT[x]).join(', ')}. Bunları Office içinden sil.`, `Still inside: ${result.left.map(x => LEFT[x]).join(', ')}. Remove these in Office.`)) : '', foot(btn(L('Tamam', 'OK'), side)));
  }
  function bar() {
    const d = job.doc;
    const step = (g, t, by, ok) => { const b = cmd(g, t, () => turn(job.page + by)); b.disabled = !ok; return b; };
    tools([cmd('\uE8E5', L('Aç', 'Open'), open), d?.pages > 1 && [step('\uE76B', L('Önceki sayfa', 'Previous page'), -1, job.page > 0), step('\uE76C', L('Sonraki sayfa', 'Next page'), 1, job.page < d.pages - 1), el('span.q.num', `${num(job.page + 1)} / ${num(d.pages)}`)]].filter(Boolean).flat());
  }
  root.replaceChildren(el('div.split', el('div.left', view), pane));
  bar(); side();
  if (job.doc) turn(job.page).catch(fail);
}
