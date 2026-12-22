// The rules of the Windows firewall.
import { L, btn, call, cmd, confirm, el, facts, foot, icon, num, split, toast, toggle } from './core.js';

export const views = () => [];

/** Says how a change that needed permission went. Returns true when Windows took it. */
function outcome(r, done) {
  const ok = r.outcome === 'completed';
  toast(ok ? done : r.outcome === 'refused' ? L('İzin verilmedi, hiçbir şey değişmedi.', 'Permission was refused, nothing changed.') : L(`Windows değişikliği kabul etmedi. ${r.text}`, `Windows did not accept the change. ${r.text}`));
  return ok;
}

let find = '', only = 'all';
/** Rules that can go: they let in or out a program that is gone. A block still protects if its program comes back. */
const gone = r => r.dead && r.enabled && r.allow;
export async function mount(root, view, tools) {
  let all = [], off = [];
  const warning = el('div.strip', { hidden: true });
  const q = el('input', { type: 'text', value: find, placeholder: L('Program, kural veya port ara', 'Search program, rule or port'), 'aria-label': L('Ara', 'Search'), spellcheck: false, oninput: () => { find = q.value; show(0); } });
  const what = r => `${r.allow ? L('İzin', 'Allow') : L('Engel', 'Block')}, ${r.inbound ? L('gelen', 'incoming') : L('giden', 'outgoing')}`;
  const PROFILE = { Private: L('Özel ağ', 'Private network'), Public: L('Ortak ağ', 'Public network'), Domain: L('Şirket ağı', 'Company network'), '*': L('Bütün ağlar', 'All networks') };
  const list = split({
    label: L('Kurallar', 'Rules'), above: el('div', warning, el('div.bar', q)), empty: L('Aramana uyan kural yok.', 'No rules match.'),
    row: r => { const i = icon(r.dead ? '\uE7BA' : r.allow ? '\uE73E' : '\uE733'); i.classList.add(r.dead ? 'warn' : r.enabled ? 'q' : 'none'); return [i, el('span' + (r.enabled ? '' : '.none'), { title: r.name }, r.name), el('span.q', r.enabled ? what(r) : `${what(r)}, ${L('kapalı', 'off')}`)]; },
    detail: r => !r ? [] : [el('h1', r.name), r.dead && el('p', r.allow ? L('Bu kuralın programı artık bilgisayarda yok. Kapatmak bir şeyi bozmaz.', 'The program of this rule is no longer on the computer. Turning it off breaks nothing.') : L('Engellenen program artık bilgisayarda yok. Kural açık kalırsa program geri gelince yine engellenir.', 'The blocked program is no longer on the computer. While the rule is on, it is blocked again if it comes back.')), r.locked && el('p.q', L('Windows\'un ağa bağlanması için gerekiyor, buradan kapatılamaz.', 'Windows needs it to connect to networks, so it cannot be turned off here.')),
      facts([[L('Durum', 'State'), r.enabled ? L('Açık', 'On') : L('Kapalı', 'Off')], [L('Ne yapar', 'What it does'), what(r)], [L('Bağlantı türü', 'Protocol'), r.protocol === '*' ? L('Hepsi', 'All') : r.protocol], r.ports && ['Port', r.ports], r.remote && [L('Karşı adres', 'Remote address'), [...new Set(r.remote.split(', '))].map(a => a === 'LocalSubnet' ? L('Yerel ağ', 'Local network') : a).join(', ')], r.service && [L('Windows hizmeti', 'Windows service'), r.service], r.package && [L('Mağaza uygulaması', 'Store app'), r.package], [L('Geçerli olduğu yer', 'Applies to'), r.profiles.split(', ').map(p => PROFILE[p] ?? p).join(', ')]]), r.program && el('p.q.sel', r.program),
      foot(!(r.locked && r.enabled) && btn(r.enabled ? L('Kuralı kapat', 'Turn off') : L('Kuralı aç', 'Turn on'), () => turn([r], !r.enabled)), r.own && btn(L('Engeli kaldır', 'Remove block'), async () => { if (outcome(await call('firewall.remove', { ids: [r.id] }), L('Engel kaldırıldı.', 'The block was removed.'))) await load(); }), r.program && !r.dead && btn(L('Dosyayı göster', 'Show file'), () => call('disk.reveal', { path: r.program })))],
  });
  function show(index) {
    const t = find.trim().toLocaleLowerCase();
    list.set(all.filter(r => (only === 'all' || (only === 'dead' ? gone(r) : !r.allow)) && (!t || [r.name, r.program, r.ports, r.service].some(v => v?.toLocaleLowerCase().includes(t)))), index);
  }
  async function turn(some, on) {
    if (!await confirm({ title: some.length > 1 ? L(`${num(some.length)} kural kapatılsın mı?`, `Turn off ${num(some.length)} rules?`) : on ? L('Kural açılsın mı?', 'Turn this rule on?') : L('Kural kapatılsın mı?', 'Turn this rule off?'), text: L('Kural silinmez, istediğinde yine açabilirsin. Yönetici yetkisiyle yapılır, Windows izin isteyebilir.', 'The rule is not deleted and you can turn it on again. It runs as administrator and Windows may ask for permission.'), command: some.map(r => r.name).slice(0, 30).join('\n') + (some.length > 30 ? `\n+${some.length - 30}` : ''), action: on ? L('Aç', 'Turn on') : L('Kapat', 'Turn off') })) return;
    if (outcome(await call('firewall.switch', { ids: some.map(r => r.id), on }), on ? L('Kural açıldı.', 'The rule is on.') : some.length > 1 ? L(`${num(some.length)} kural kapatıldı.`, `${num(some.length)} rules are off.`) : L('Kural kapatıldı.', 'The rule is off.'))) await load();
  }
  async function block() {
    const [path] = await call('dialog.open', { kind: 'program' });
    if (!path || !await confirm({ title: L('İnternete çıkışı engellensin mi?', 'Block its way out?'), text: L('Bu program ağa ve internete bağlanamaz. Güncellemeleri de durur. Engeli buradan kaldırabilirsin.', 'The program can no longer connect to the network or internet, and its updates stop too. You can remove the block here.'), command: path, action: L('Engelle', 'Block') })) return;
    if (outcome(await call('firewall.block', { path }), off.length ? L('Kural eklendi ama güvenlik duvarı kapalı olduğu için program engellenmiyor.', 'The rule was added, but the firewall is off, so the program is not blocked.') : L('Program engellendi.', 'The program is blocked.'))) { only = 'all'; find = q.value = 'Mihenk:'; await load(); }
  }
  function bar() {
    const dead = all.filter(gone);
    tools([[['all', L('Hepsi', 'All')], ['block', L('Engeller', 'Blocks')], ['dead', L(`Programı silinmiş (${num(dead.length)})`, `Program gone (${num(dead.length)})`)]].map(([k, t]) => toggle(t, only === k, () => { only = k; bar(); show(0); })), cmd('\uE733', L('Program engelle', 'Block a program'), block), only === 'dead' && dead.length > 1 && cmd('\uE711', L('Hepsini kapat', 'Turn all off'), () => turn(dead.slice(0, 200), false))]);
  }
  const load = async () => {
    [all, off] = await Promise.all([call('firewall.list'), call('firewall.off')]);
    warning.hidden = !off.length;
    warning.replaceChildren(el('span.bad', { style: 'white-space:normal' }, L(`Windows Güvenlik Duvarı şu an kapalı (${off.map(k => PROFILE[k]).join(', ')}). Buradaki kurallar ve engeller işlemiyor.`, `Windows Firewall is off right now (${off.map(k => PROFILE[k]).join(', ')}). The rules and blocks here have no effect.`)), btn(L('Windows ayarını aç', 'Open Windows settings'), () => call('health.open', { page: 'firewall' })));
    if (root.isConnected) { bar(); show(Math.max(0, list.index)); }
  };
  bar();
  root.replaceChildren(list.el);
  await load();
}
