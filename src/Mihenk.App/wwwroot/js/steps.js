// Turns clicks into a guide: a picture and a sentence for every step.
import { L, btn, call, cmd, confirm, el, fail, foot, icon, num, on, pri, saved, split } from './core.js';
import { sheet } from './cover.js';

const guide = { title: '', texts: new Map(), boxes: new Map(), gone: new Set() };

/** "Click the Save button", from what Windows says about the element. */
function sentence(s) {
  const n = s.element, right = s.click === 'right', twice = s.click === 'double', where = s.window ? L(` (${s.window})`, ` (${s.window})`) : '';
  const TR = { 43: 'düğmesine', 30: 'bağlantısına', 12: 'menü seçeneğine', 44: 'kutusuna', 45: 'seçeneğine', 46: 'listesine', 37: 'sekmesine', 42: 'alanına', 34: 'öğesine', 36: 'öğesine' }, EN = { 43: ' button', 30: ' link', 12: ' menu item', 44: ' checkbox', 45: ' option', 46: ' list', 37: ' tab', 42: ' field' };
  const verb = right ? L('sağ tıkla', 'Right-click') : twice ? L('çift tıkla', 'Double-click') : L('tıkla', 'Click');
  return n && s.role !== 9 && s.role !== 10 ? L(`"${n}" ${TR[s.role] ?? 'üzerine'} ${verb}`, `${verb} ${EN[s.role] ? 'the ' : ''}"${n}"${EN[s.role] ?? ''}`) + where : L(`İşaretli yere ${verb}`, `${verb} the marked spot`) + where;
}

export async function steps(root, tools) {
  let all = [], recording = false;
  const text = s => guide.texts.get(s.id) ?? sentence(s);
  const list = split({
    label: L('Adımlar', 'Steps'), cls: '.steps', empty: '',
    row: s => [el('span.num.q', `${num(shown().indexOf(s) + 1)}.`), el('span', text(s))],
    detail: s => !s ? intro() : one(s),
  });
  const shown = () => all.filter(s => !guide.gone.has(s.id));
  async function start() {
    if (all.length && !await confirm({ title: L('Yeni kayıt başlasın mı?', 'Start a new recording?'), text: L('Şu anki adımlar silinir. Gerekliyse önce kılavuzu kaydet.', 'The current steps are lost. Save the guide first if you need it.'), action: L('Başlat', 'Start') })) return;
    Object.assign(guide, { title: '', texts: new Map(), boxes: new Map(), gone: new Set() });
    await call('steps.start');
    await load();
  }
  function intro() {
    return recording ? [el('h1', L('Kaydediliyor', 'Recording')), el('p', L('İşini yap. Bitince sağ alttaki küçük pencereden Bitir\'e bas.', 'Do your work. When you are done, press Finish in the small window at the lower right.')), foot(btn(L('Bitir', 'Finish'), () => call('steps.stop')))]
    : [el('h1', L('Yaptığını kılavuza çevir', 'Turn your work into a guide')), el('p', L('Kaydı başlat ve işi bir kez yap. Her tıklamada pencerenin resmi alınır, yanına ne yaptığın yazılır. Sonra düzeltip HTML, PDF veya Markdown olarak kaydedersin.', 'Start recording and do the task once. Every click takes a picture of the window with a sentence beside it. Then you edit and save it as HTML, PDF or Markdown.')),
      el('p.q', L('Klavyede yazdıkların kaydedilmez, ama ekranda görünen her şey resimde de görünür. Resimler bellekte durur; Mihenk kapanınca silinir.', 'What you type is not recorded, but everything visible on the screen is in the pictures. They are kept in memory and gone when Mihenk closes.')), foot(pri(L('Kaydı başlat', 'Start recording'), start))];
  }
  function one(s) {
    const area = el('textarea.short', { value: text(s), 'aria-label': L('Açıklama', 'Description'), oninput: () => { guide.texts.set(s.id, area.value); const row = list.el.querySelector('[aria-selected=true]>:last-child'); if (row) row.textContent = area.value; } }), holder = el('div.shot');
    if (!guide.boxes.has(s.id)) guide.boxes.set(s.id, []);
    call('steps.picture', { id: s.id }).then(src => { if (!src) return; const p = sheet(src, guide.boxes.get(s.id)), dot = el('u'); dot.style.left = `${s.x * 100}%`; dot.style.top = `${s.y * 100}%`; holder.replaceChildren(p, dot); }).catch(fail);
    return [area, holder, el('p.q', L('Gizlemek istediğin yerin üstünde fareyi sürükle.', 'Drag over anything you want to hide.')), foot(btn(L('Bu adımı çıkar', 'Remove this step'), () => { guide.gone.add(s.id); show(list.index); }))];
  }
  function show(index = 0) {
    const s = recording ? [] : shown();
    list.set(s, index);
    list.el.classList.toggle('wide', s.length > 0);
    tools([!recording && cmd('\uE7C8', L('Yeni kayıt', 'New recording'), start), s.length > 0 && cmd('\uE74E', L('Kılavuzu kaydet', 'Save guide'), keep)].filter(Boolean));
    title.hidden = !s.length;
  }
  const title = el('input', { type: 'text', value: guide.title, placeholder: L('Kılavuzun başlığı', 'Title of the guide'), 'aria-label': L('Kılavuzun başlığı', 'Title of the guide'), oninput: () => { guide.title = title.value; } });
  list.el.firstChild.prepend(el('div.bar', title));
  async function keep() { saved(await call('steps.export', { title: guide.title.trim() || L('Kılavuz', 'Guide'), steps: shown().map(s => ({ id: s.id, text: text(s), boxes: guide.boxes.get(s.id) ?? [] })) })); }
  async function load() { const r = await call('steps.list'); all = r.steps; recording = r.recording; title.value = guide.title; if (root.isConnected) show(); }
  root.replaceChildren(list.el);
  await load();
  return on('steps.done', () => load().catch(fail));
}
