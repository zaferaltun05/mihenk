// The network section: test, devices, ports, saved settings and the written plan.
import { L, btn, call, cmd, confirm, el, facts, fail, foot, icon, line, num, pri, prompt, save, split, sw, toast } from './core.js';
import { test } from './internet.js';
import { devices, ports } from './network.js';
import { outcome } from './security.js';

export const views = () => [['test', L('Ağ testi', 'Network test')], ['devices', L('Cihazlar', 'Devices')], ['ports', L('Portlar', 'Ports')], ['settings', L('Ağ ayarı', 'IP settings')], ['plan', L('IP planı', 'IP plan')]];
export const mount = (root, view, tools) => ({ test, devices, ports, settings, plan })[view](root, tools);

const field = (label, value, placeholder, oninput) => el('label.fld', el('span', label), el('input', { type: 'text', value: value ?? '', placeholder: placeholder ?? '', spellcheck: false, oninput: e => oninput(e.target.value.trim()) }));
const MASKS = [8, 16, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30];
const mask = p => [0, 8, 16, 24].map(s => Math.max(0, Math.min(8, p - s))).map(b => 256 - 2 ** (8 - b)).join('.');

/** Shows the entry being edited as it now is in the list. */
const redraw = (list, row) => list.el.querySelector('[aria-selected=true]')?.replaceChildren(...row);

let guard = true, picked = null;
async function settings(root, tools) {
  let adapters = [], profiles = [];
  const PROBLEM = { badAddress: L('IP adresi geçerli değil.', 'The IP address is not valid.'), badMask: L('Ağ maskesi geçerli değil.', 'The mask is not valid.'), badGateway: L('Modem adresi aynı ağda olmalı ve IP adresinden farklı olmalı.', 'The router must be in the same network and differ from the IP address.'), badDns: L('DNS adreslerinden biri geçerli değil.', 'One of the DNS addresses is not valid.') };
  const say = s => [s.automaticAddress ? L('Otomatik', 'Automatic') : `${s.address}/${s.prefix}`, !s.automaticDns && s.dns.length && `DNS ${s.dns.join(', ')}`].filter(Boolean).join(', ');
  const pick = el('select', { 'aria-label': L('Ağ bağdaştırıcısı', 'Network adapter'), onchange: () => { picked = +pick.value; show(); } });
  const adapter = () => adapters.find(a => a.index === picked) ?? adapters[0];
  const list = split({
    label: L('Ağ ayarları', 'Network settings'), above: el('div.bar', pick), empty: L('Bu bilgisayarda ağ bağdaştırıcısı bulunamadı.', 'No network adapter was found.'),
    row: head,
    detail: p => !p ? [] : p.id ? edit(p) : [el('h1', p.name), facts(p.a.connected || !p.settings.automaticAddress ? [[L('IP adresi', 'IP address'), p.settings.address ?? '–'], [L('Ağ maskesi', 'Mask'), mask(p.settings.prefix)], [L('Modem', 'Router'), p.settings.gateway ?? '–'], ['DNS', p.settings.dns.join(', ') || '–'], [L('Nasıl alınıyor', 'How it is set'), p.settings.automaticAddress ? L('Otomatik (DHCP)', 'Automatic (DHCP)') : L('Elle yazılmış', 'Typed in')]] : []), !p.a.connected && el('p.q', L('Şu an bağlı değil.', 'Not connected right now.')),
      foot(pri(L('Bunu profil olarak sakla', 'Keep as a profile'), () => add({ ...p.settings, dns: [...p.settings.dns] })))],
  });
  function head(p) { const i = icon(p.id ? '\uE8D4' : '\uE839'); i.classList.add('q'); return [i, el('span', p.name), el('span.q.num', say(p.settings))]; }
  function edit(p) {
    const s = p.settings, wrong = el('p.bad'), box = el('div.form');
    const store = () => { redraw(list, head(p)); keep(profiles).catch(fail); };
    function form() {
      box.replaceChildren(field(L('Ad', 'Name'), p.name, '', v => { p.name = v || p.name; store(); }), line(L('IP adresini otomatik al', 'Get the IP address automatically'), s.automaticAddress, v => { s.automaticAddress = v; if (!v) { s.address ??= adapter()?.settings.address; s.gateway ??= adapter()?.settings.gateway; } store(); form(); }),
        ...(s.automaticAddress ? [] : [field(L('IP adresi', 'IP address'), s.address, '192.168.1.50', v => { s.address = v; store(); }), el('label.fld', el('span', L('Ağ maskesi', 'Mask')), el('select', { onchange: e => { s.prefix = +e.target.value; store(); } }, [...new Set([...MASKS, s.prefix])].sort((a, b) => a - b).map(m => el('option', { value: m, selected: m === s.prefix }, `${mask(m)} (/${m})`)))), field(L('Modem', 'Router'), s.gateway, '192.168.1.1', v => { s.gateway = v || null; store(); })]),
        line(L('DNS\'i otomatik al', 'Get DNS automatically'), s.automaticDns, v => { s.automaticDns = v; store(); form(); }), ...(s.automaticDns ? [] : [0, 1].map(k => field(k ? L('İkinci DNS', 'Second DNS') : 'DNS', s.dns[k], k ? '9.9.9.9' : '1.1.1.1', v => { s.dns[k] = v; s.dns = s.dns.filter(Boolean); store(); }))));
    }
    form();
    const a = adapter();
    return [el('h1', p.name), box, wrong, line(L('Modem yanıt vermezse eski ayara dön', 'Go back when the router does not answer'), guard, v => { guard = v; }), a?.several && el('p.q', L('Bu bağdaştırıcıda birden fazla IP adresi var. Diğerleri silinmesin diye profil uygulanamaz.', 'This adapter has several IP addresses. Profiles are not applied, so the others are not lost.')),
      foot(a && !a.several && pri(L('Uygula', 'Apply'), async () => {
        const { problem, commands } = await call('profile.check', { adapter: a.index, settings: s });
        wrong.textContent = PROBLEM[problem] ?? '';
        if (problem || !await confirm({ title: L(`${a.name} için uygulansın mı?`, `Apply to ${a.name}?`), text: L('Bağlantı birkaç saniye kesilir. Yönetici yetkisiyle yapılır, Windows izin isteyebilir.', 'The connection drops for a few seconds. It runs as administrator and Windows may ask for permission.'), command: commands.join('\n'), action: L('Uygula', 'Apply') })) return;
        const r = await call('profile.apply', { adapter: a.index, settings: s, guard });
        if (r.outcome === 'skipped') toast(L('Yeni ayarla modem yanıt vermedi, eski ayar geri yüklendi.', 'The router did not answer with the new settings, so the earlier ones are back.'));
        else outcome(r, L(`${p.name} uygulandı.`, `${p.name} is applied.`));
        await load();
      }), btn(L('Profili sil', 'Delete profile'), async () => { await keep(profiles.filter(x => x !== p)); show(0); }))].filter(Boolean);
  }
  async function keep(next) { profiles = next; await call('profile.save', { profiles }); }
  async function add(s) {
    const name = await prompt({ title: L('Profilin adı', 'Name of the profile'), text: L('Örneğin müşterinin ya da yerin adı.', 'For example the customer or the place.'), placeholder: L('Ofis', 'Office'), action: L('Sakla', 'Keep') });
    if (!name) return;
    await keep([...profiles, { id: crypto.randomUUID(), name, settings: s }]);
    show(profiles.length);
  }
  function show(index = list.index) {
    const a = adapter();
    pick.hidden = adapters.length < 2;
    pick.replaceChildren(...adapters.map(x => el('option', { value: x.index, selected: x === a }, x.name)));
    list.set(a ? [{ name: L('Şu anki ayar', 'Current settings'), settings: a.settings, a }, ...profiles] : [], Math.max(0, index));
  }
  async function load() { const r = await call('profile.load'); ({ adapters, profiles } = r); if (root.isConnected) show(); }
  tools([cmd('\uE710', L('Yeni profil', 'New profile'), () => add({ automaticAddress: true, address: null, prefix: 24, gateway: null, automaticDns: true, dns: [] })), cmd('\uE72C', L('Yenile', 'Refresh'), load)]);
  root.replaceChildren(list.el);
  await load();
}

async function plan(root, tools) {
  let data = { networks: [], problems: [], facts: [] };
  const WHAT = { badNetwork: v => L(`"${v}" bir ağ adresi değil. Örnek: 192.168.10.0/24`, `"${v}" is not a network. Example: 192.168.10.0/24`), overlap: v => L(`${v} ile çakışıyor.`, `Overlaps with ${v}.`), sameVlan: v => L(`${v} ile aynı VLAN numarasını kullanıyor.`, `Uses the same VLAN number as ${v}.`), badVlan: () => L('VLAN numarası 1 ile 4094 arasında olmalı.', 'The VLAN number must be between 1 and 4094.'), gatewayOutside: v => L(`Ağ geçidi ${v} bu ağın içinde değil.`, `The gateway ${v} is not inside this network.`), addressOutside: v => L(`${v || 'Boş adres'} bu ağın içinde değil.`, `${v || 'An empty address'} is not inside this network.`), addressIsGateway: v => L(`${v} ağ geçidinin adresi.`, `${v} is the address of the gateway.`), addressTwice: v => L(`${v} iki kez verilmiş.`, `${v} is given twice.`) };
  const of = n => data.problems.filter(p => p.networkId === n.id);
  const list = split({
    label: L('Ağlar', 'Networks'), empty: L('Ağlarını, VLAN numaralarını ve sabit IP verdiğin cihazları burada tut. Çakışan ağları ve iki kez verilen adresleri gösterir. Plan yalnızca bir kayıttır, ağında hiçbir şeyi değiştirmez.', 'Keep your networks, VLAN numbers and fixed addresses here. Overlaps and addresses given twice are shown. The plan is only a record and changes nothing on your network.'),
    row: head, detail,
  });
  function head(n) { const bad = of(n).length, i = icon(bad ? '\uE7BA' : '\uEC27'); i.classList.add(bad ? 'warn' : 'none'); return [i, el('span', n.name), el('span.q.num', [n.cidr, n.vlan && `VLAN ${n.vlan}`, n.reservations.length && L(`${num(n.reservations.length)} cihaz`, `${num(n.reservations.length)} devices`)].filter(Boolean).join(', '))]; }
  function detail(n) {
    if (!n) return [];
    const info = el('div.form'), rows = el('div.form');
    let timer;
    const change = () => { clearTimeout(timer); timer = setTimeout(() => store().then(() => { paint(); redraw(list, head(n)); }).catch(fail), 350); };
    function paint() {
      const f = data.facts.find(x => x.id === n.id);
      info.replaceChildren(...of(n).map(p => el('p.warn', WHAT[p.code](p.value))), f ? facts([[L('Kullanılabilir adres', 'Usable addresses'), num(f.usable)], [L('İlk ve son', 'First and last'), `${f.first} – ${f.last}`], [L('Ağ maskesi', 'Mask'), f.mask], [L('Sıradaki boş adres', 'Next free address'), f.free ?? L('Kalmadı', 'None left')]]) : '');
    }
    function devices() {
      rows.replaceChildren(...n.reservations.map(r => el('div.line', el('input', { type: 'text', value: r.ip, 'aria-label': L('IP adresi', 'IP address'), spellcheck: false, oninput: e => { r.ip = e.target.value.trim(); change(); } }), el('input', { type: 'text', value: r.name, placeholder: L('Cihaz', 'Device'), 'aria-label': L('Cihaz', 'Device'), oninput: e => { r.name = e.target.value; change(); } }), el('button.btn.sm', { type: 'button', title: L('Sil', 'Remove'), 'aria-label': L('Sil', 'Remove'), onclick: () => { n.reservations.splice(n.reservations.indexOf(r), 1); devices(); change(); } }, '✕'))),
        btn(L('Cihaz ekle', 'Add device'), async () => { await store(); n.reservations.push({ ip: data.facts.find(x => x.id === n.id)?.free ?? '', name: '' }); devices(); await store(); paint(); rows.querySelector('.line:last-of-type input:last-of-type')?.focus(); }));
    }
    paint(); devices();
    return [el('h1', n.name), el('div.form', field(L('Ad', 'Name'), n.name, '', v => { n.name = v; change(); }), field(L('Ağ', 'Network'), n.cidr, '192.168.10.0/24', v => { n.cidr = v; change(); }), field('VLAN', n.vlan, '10', v => { n.vlan = /^\d+$/.test(v) ? +v : null; change(); }), field(L('Ağ geçidi', 'Gateway'), n.gateway, '192.168.10.1', v => { n.gateway = v || null; change(); }), field(L('Not', 'Note'), n.note, '', v => { n.note = v || null; change(); })), info, el('h2', L('Sabit adresler', 'Fixed addresses')), rows,
      foot(btn(L('Alt ağlara böl', 'Split into parts'), () => divide(n)), btn(L('Ağı sil', 'Delete network'), async () => { if (!await confirm({ title: L(`${n.name} plandan silinsin mi?`, `Delete ${n.name} from the plan?`), text: L('Adres listesi de silinir. Gerçek ağın değişmez.', 'Its address list goes too. Your real network does not change.'), action: L('Sil', 'Delete') })) return; data.networks = data.networks.filter(x => x !== n); await store(); show(0); }))];
  }
  async function divide(n) {
    const f = data.facts.find(x => x.id === n.id);
    if (!f || f.prefix > 29) return toast(L('Bu ağ bölünemez.', 'This network cannot be split.'));
    const v = await prompt({ title: L('Kaç parçaya bölünsün?', 'Into how many parts?'), text: L('2, 4, 8, 16… Yeni ağlar plana eklenir, bu ağ plandan çıkar.', '2, 4, 8, 16… The new networks join the plan and this one leaves it.'), placeholder: '4', action: L('Böl', 'Split') }), bits = Math.log2(+v);
    if (!v) return;
    if (!Number.isInteger(bits) || bits < 1 || bits > 8 || f.prefix + bits > 30) return toast(L('Bu sayıya bölünemiyor.', 'It cannot be split into that many.'));
    if (n.reservations.length) return toast(L('Önce bu ağdaki sabit adresleri taşı ya da sil.', 'Move or remove the fixed addresses of this network first.'));
    const parts = await call('plan.split', { cidr: n.cidr, prefix: f.prefix + bits });
    data.networks = [...data.networks.filter(x => x !== n), ...parts.map((cidr, i) => ({ id: crypto.randomUUID(), name: `${n.name} ${i + 1}`, cidr, vlan: null, gateway: null, note: null, reservations: [] }))];
    await store(); show(0);
  }
  /** Saves and refreshes what was worked out; the objects on screen stay the ones being edited. */
  async function store() { const r = await call('plan.save', { networks: data.networks }); data.problems = r.problems; data.facts = r.facts; const order = r.networks.map(n => n.id); data.networks.sort((a, b) => order.indexOf(a.id) - order.indexOf(b.id)); }
  const show = i => list.set(data.networks, i ?? Math.max(0, list.index));
  tools([cmd('\uE710', L('Ağ ekle', 'Add network'), async () => {
    const cidr = await prompt({ title: L('Ağ ekle', 'Add a network'), text: L('Ağın adresini ve boyutunu yaz.', 'Enter the address and size of the network.'), placeholder: '192.168.10.0/24', action: L('Ekle', 'Add') });
    if (!cidr) return;
    const n = { id: crypto.randomUUID(), name: L('Yeni ağ', 'New network'), cidr, vlan: null, gateway: null, note: null, reservations: [] };
    data.networks.push(n); await store(); show(data.networks.indexOf(n));
  }), cmd('\uE8E5', L('CSV aç', 'Open CSV'), async () => { const [path] = await call('dialog.open', { kind: 'csv' }); if (path) { data = await call('plan.import', { path }); show(0); } }), cmd('\uE74E', L('CSV kaydet', 'Save CSV'), save('plan.export'))]);
  root.replaceChildren(list.el);
  data = await call('plan.load');
  show();
}
