// Records registry settings and shows what changed later. Only reads.
import { L, btn, call, cmd, confirm, dateTime, el, facts, foot, icon, num, on, pri, prompt, save, saved, split } from './core.js';

let result = null, scope = 'policies';
export async function compare(root, tools) {
  const SCOPE = { policies: [L('İlkeler', 'Policies'), L('Şirket ilkeleri ve Windows kısıtlamaları. Birkaç saniye sürer.', 'Company policies and Windows restrictions. Takes seconds.')], services: [L('Hizmetler ve sürücüler', 'Services and drivers'), L('Yeni kurulan ya da değişen hizmetler.', 'Services that were added or changed.')], user: [L('Senin ayarların', 'Your settings'), L('Programların senin hesabına yazdıkları.', 'What programs store for your account.')], machine: [L('Bütün bilgisayar', 'The whole computer'), L('Bir kurulumun neyi değiştirdiğini görmek için. Bir dakika kadar sürebilir.', 'To see what an installer changed. Can take about a minute.')], gpresult: [L('İlke raporu', 'Policy report'), ''] };
  const KIND = { added: [L('Eklendi', 'Added'), '\uE710'], removed: [L('Silindi', 'Removed'), '\uE738'], changed: [L('Değişti', 'Changed'), '\uE70F'] };
  const status = el('span.q');
  let heads = [];
  const work = async f => { const off = on('snapshot.progress', p => { status.textContent = L(`${num(p.count)} ayar okundu`, `${num(p.count)} settings read`); }); try { return await f(); } finally { off(); status.textContent = ''; } };

  function home(index = 0) {
    result = null;
    const list = split({
      label: L('Kayıtlar', 'Snapshots'), above: el('div.bar', status), items: [{ fresh: true }, ...heads],
      row: h => { const i = icon(h.fresh ? '\uE710' : '\uE722'); i.classList.add(h.fresh ? 'q' : 'none'); return [i, el('span', h.fresh ? L('Yeni kayıt', 'New snapshot') : h.name), el('span.q', h.fresh ? '' : `${dateTime(h.taken)}, ${SCOPE[h.scope][0]}`)]; },
      detail: h => h.fresh ? [el('h1', L('Önce ve sonra', 'Before and after')), el('p', L('Bir program kurmadan ya da ayar değiştirmeden önce kayıt al. Sonra karşılaştır; Windows ayarlarında tam olarak neyin değiştiğini gör.', 'Take a snapshot before you install something or change a setting. Compare later to see exactly what changed in the Windows settings.')),
        ...Object.entries(SCOPE).filter(([k]) => k !== 'gpresult').map(([k, [t, d]]) => el('label.opt', el('input', { type: 'radio', name: 'scope', checked: k === scope, onchange: () => { scope = k; } }), el('span', t), el('span', d))),
        el('p.q', L('Kayıtlar bu bilgisayarda kalır. İçinde programların sakladığı kişisel bilgiler de olabilir, başkasına verirken dikkat et.', 'Snapshots stay on this computer. They can hold personal data that programs store, so be careful whom you give them to.')),
        foot(pri(L('Kaydı al', 'Take snapshot'), async () => { const name = await prompt({ title: L('Kaydın adı', 'Name of the snapshot'), text: L('Sonra neyi karşılaştırdığını bilmen için.', 'So you know later what you compare.'), placeholder: L('Kurulumdan önce', 'Before the installation'), action: L('Kaydet', 'Save') }); if (!name) return; await work(() => call('snapshot.take', { scope, name })); await load(1); }))]
        : [el('h1', h.name), facts([[L('Alındığı an', 'Taken'), dateTime(h.taken)], [L('Bilgisayar', 'Computer'), h.machine], [L('Kapsam', 'Scope'), SCOPE[h.scope][0]], [L('Ayar sayısı', 'Settings'), num(h.count)]]), !h.complete && el('p.warn', L('Çok fazla ayar vardı, kayıt yarım kaldı.', 'There were too many settings; the snapshot is partial.')),
          other(h), foot(pri(L('Şimdiyle karşılaştır', 'Compare with now'), () => differ({ before: h.id }, h.name, L('şimdi', 'now'))), btn(L('Dosyaya kaydet', 'Save as file'), save('snapshot.export', { id: h.id })), btn(L('Kaydı sil', 'Delete snapshot'), async () => { if (await confirm({ title: L('Kayıt silinsin mi?', 'Delete this snapshot?'), text: L(`"${h.name}" kalıcı olarak silinir. Windows ayarlarına dokunulmaz.`, `"${h.name}" is deleted for good. Windows settings are not touched.`), action: L('Sil', 'Delete') })) { heads = await call('snapshot.delete', { id: h.id }); home(); } }))],
    });
    function other(h) {
      const same = heads.filter(o => o.id !== h.id && o.scope === h.scope);
      if (!same.length) return null;
      const pick = el('select', { 'aria-label': L('Diğer kayıt', 'Other snapshot') }, same.map(o => el('option', { value: o.id }, `${o.name}, ${dateTime(o.taken)}`)));
      return el('div.line', pick, btn(L('Karşılaştır', 'Compare'), () => { const o = same.find(x => x.id === pick.value), [a, b] = new Date(o.taken) < new Date(h.taken) ? [o, h] : [h, o]; return differ({ before: a.id, after: b.id }, a.name, b.name); }));
    }
    root.replaceChildren(list.el);
    list.pick(index);
    tools([cmd('\uE8E5', L('Kayıt dosyası aç', 'Open snapshot file'), async () => { const [path] = await call('dialog.open', { kind: 'snapshot' }); if (path) { await call('snapshot.import', { path }); await load(1); } }), cmd('\uE9F9', L('İki ilke raporunu karşılaştır', 'Compare two policy reports'), async () => {
      if (!await confirm({ title: L('İki ilke raporu', 'Two policy reports'), text: L('İki bilgisayarın ilkeleri neden farklı diye bakmak için. İkisinde de yönetici olarak bu komutu çalıştır, sonra iki dosyayı sırayla seç.', 'To see why two computers have different policies. Run this command as administrator on both, then choose the two files one after the other.'), command: 'gpresult /x rapor.xml', action: L('Dosyaları seç', 'Choose files') })) return;
      const [before] = await call('dialog.open', { kind: 'xml' }), [after] = before ? await call('dialog.open', { kind: 'xml' }) : []; const file = p => p.split('\\').pop();
      if (after) { result = { ...await call('snapshot.reports', { before, after }), from: file(before), to: file(after) }; changes(); }
    })]);
  }
  async function differ(p, from, to) { result = { ...await work(() => call('snapshot.compare', p)), from, to }; if (root.isConnected) changes(); }

  function changes() {
    let words = '';
    const r = result, tail = p => p.split('\\').at(-1) || p.split('\\').at(-2);
    const q = el('input', { type: 'text', placeholder: L('Ara', 'Search'), 'aria-label': L('Ara', 'Search'), spellcheck: false, oninput: () => { words = q.value.toLocaleLowerCase(); fill(); } });
    const list = split({
      label: L('Farklar', 'Differences'), above: el('div.bar', q, el('span.q', L(`${r.from} ile ${r.to} arasında ${num(r.total)} fark`, `${num(r.total)} differences between ${r.from} and ${r.to}`) + (r.total > r.changes.length ? L(`, ilk ${num(r.changes.length)} tanesi`, `, the first ${num(r.changes.length)}`) : ''))), empty: r.total ? L('Aramana uyan fark yok.', 'No differences match.') : L('Hiçbir fark yok.', 'There are no differences.'),
      row: c => { const i = icon(KIND[c.kind][1]); i.classList.add('q'); return [i, el('span', { title: tail(c.path) }, tail(c.path)), el('span.q', { title: c.path }, c.path)]; },
      detail: c => !c ? [] : [el('h1', tail(c.path)), el('p', KIND[c.kind][0]), el('p.q.sel', c.path), c.before != null && [el('h2', L('Önce', 'Before')), el('pre', c.before || L('(boş)', '(empty)'))], c.after != null && [el('h2', L('Sonra', 'After')), el('pre', c.after || L('(boş)', '(empty)'))]].flat(),
    });
    const fill = () => list.set(r.changes.filter(c => !words || [c.path, c.before, c.after].some(v => v?.toLocaleLowerCase().includes(words))));
    root.replaceChildren(list.el); fill();
    tools([cmd('\uE72B', L('Kayıtlara dön', 'Back to snapshots'), () => home()), r.total > 0 && cmd('\uE74E', L('Farkları kaydet', 'Save differences'), async () => saved(await call('snapshot.csv')))]);
  }
  async function load(index = 0) { heads = await call('snapshot.list'); if (root.isConnected) home(index); }
  heads = await call('snapshot.list');
  if (result) changes(); else home();
  return () => call('snapshot.cancel').catch(() => {});
}
