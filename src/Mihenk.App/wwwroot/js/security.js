// Mail, certificates and the rules of the Windows firewall.
import { L, btn, call, cmd, confirm, day, el, facts, foot, icon, num, pri, prompt, save, split, toast, toggle } from './core.js';
import { mail } from './mail.js';

export const views = () => [['mail', L('E-posta', 'Mail')], ['certs', L('Sertifikalar', 'Certificates')], ['rules', L('Güvenlik duvarı', 'Firewall')]];
export const mount = (root, view, tools) => ({ mail, certs, rules })[view](root, tools);
const date = t => `${day(t)} ${new Date(t).getFullYear()}`;

/** Says how a change that needed permission went. Returns true when Windows took it. */
export function outcome(r, done) {
  const ok = r.outcome === 'completed';
  toast(ok ? done : r.outcome === 'refused' ? L('İzin verilmedi, hiçbir şey değişmedi.', 'Permission was refused, nothing changed.') : L(`Windows değişikliği kabul etmedi. ${r.text}`, `Windows did not accept the change. ${r.text}`));
  return ok;
}

let items = null;
async function certs(root, tools) {
  const W = { expired: L('Süresi dolmuş', 'Expired'), notYet: L('Henüz başlamamış', 'Not valid yet'), soon: L('Yakında bitiyor', 'Ends soon'), weakKey: L('Anahtarı zayıf', 'Weak key'), weakSignature: L('Eski imza yöntemi', 'Outdated signature'), otherName: L('Başka bir ad için verilmiş', 'Issued for another name'), notTrusted: L('Windows güvenmiyor', 'Windows does not trust it'), unreachable: L('Ulaşılamadı', 'Not reachable') };
  const WHY = { expired: L('Bunu kullanan site veya hizmet artık güvenlik uyarısı verir. Yenilemek gerekiyor.', 'A site or service using this now shows a security warning. It has to be renewed.'), soon: L('Bitmeden yenile. Takvime aktarırsan iki hafta önce hatırlatılır.', 'Renew it in time. The calendar file reminds you two weeks before.'), weakKey: L('2048 bitten kısa RSA anahtarı artık güvenli sayılmıyor.', 'RSA keys below 2048 bits are no longer considered safe.'), weakSignature: L('SHA-1 veya MD5 ile imzalanmış. Yeni programlar bunu reddeder.', 'Signed with SHA-1 or MD5, which newer programs refuse.'), otherName: L('Sunucunun adı sertifikadaki adlar arasında yok. Tarayıcı uyarı gösterir.', 'The name of the server is not in the certificate. Browsers show a warning.'), notTrusted: L('Kendi imzasını taşıyor ya da onu veren kurum bu bilgisayarda tanınmıyor. Şirket içi cihazlarda normaldir.', 'It is self-signed or its issuer is unknown here. That is normal for devices inside a company.'), notYet: L('Başlangıç tarihi gelecekte. Bilgisayarın saatini de kontrol et.', 'It starts in the future. Check the clock of the computer too.') };
  const FROM = { machine: L('Bu bilgisayar', 'This computer'), user: L('Senin hesabın', 'Your account'), file: L('Dosya', 'File'), server: L('Sunucu', 'Server') };
  const hard = c => c.problems.some(p => ['expired', 'unreachable'].includes(p));
  const list = split({
    label: L('Sertifikalar', 'Certificates'), empty: L('Bu bilgisayarda kişisel sertifika yok. Bir sunucu ekle ya da dosya aç; süresini ve sorunlarını gösterir.', 'This computer holds no certificates of its own. Add a server or open a file to see dates and problems.'),
    row: c => { const i = icon(c.problems.length ? '\uE7BA' : '\uE73E'); i.classList.add(hard(c) ? 'bad' : c.problems.length ? 'warn' : 'none'); return [i, el('span', { title: c.name }, c.name), el('span' + (c.problems.length ? '' : '.q'), c.problems.length && c.problems[0] !== 'soon' ? W[c.problems[0]] : L(`${num(c.daysLeft)} gün kaldı`, `${num(c.daysLeft)} days left`))]; },
    detail: c => !c ? [] : [el('h1', c.name), c.error ? el('p', c.error === 'timeout' ? L('Sunucu sekiz saniye içinde yanıt vermedi.', 'The server did not answer within eight seconds.') : c.error === 'noTls' ? L('Bu adres sertifika göstermiyor.', 'This address shows no certificate.') : c.error === 'closed' ? L('Sunucu bağlantıyı kesti, sertifikası okunamadı.', 'The server closed the connection, its certificate could not be read.') : c.error) : null, c.problems.filter(p => WHY[p]).map(p => el('p', el('b', `${W[p]}. `), WHY[p])),
      !c.error && facts([[L('Bitiş', 'Ends'), date(c.until)], [L('Başlangıç', 'Starts'), date(c.from)], [L('Yer', 'Place'), c.source === 'server' ? c.place : `${FROM[c.source]}, ${c.place}`], [L('Veren', 'Issuer'), c.issuer], c.names.length && [L('Geçerli adlar', 'Valid for'), c.names.slice(0, 12).join(', ') + (c.names.length > 12 ? ` +${c.names.length - 12}` : '')], [L('Anahtar', 'Key'), c.key], [L('İmza', 'Signature'), c.signature], c.source !== 'server' && [L('Gizli anahtar', 'Private key'), c.hasPrivateKey ? L('Var', 'Yes') : L('Yok', 'No')]]),
      c.source === 'server' && foot(btn(L('Yeniden bak', 'Check again'), () => run('cert.add', { address: c.place })), btn(L('Listeden sil', 'Remove from list'), () => run('cert.remove', { place: c.place })))].flat().filter(Boolean),
  });
  const show = r => { items = r.items; if (root.isConnected) list.set(items, Math.max(0, list.index)); };
  const run = async (m, p) => show(await call(m, p));
  async function file() {
    const [path] = await call('dialog.open', { kind: 'cert' });
    if (!path) return;
    let r = await call('cert.file', { path });
    while (r.locked) {
      const password = await prompt({ title: L('Dosyanın parolası', 'Password of the file'), text: L('Parola yalnızca dosyayı okumak için kullanılır, hiçbir yere yazılmaz.', 'It is used to read the file once and stored nowhere.'), secret: true, action: L('Aç', 'Open') });
      if (!password) return;
      r = await call('cert.file', { path, password });
      if (r.locked) toast(L('Dosya bu parolayla açılmadı.', 'The file did not open with this password.'));
    }
    show(r);
  }
  tools([cmd('\uE710', L('Sunucu ekle', 'Add server'), async () => {
    const address = await prompt({ title: L('Sunucu ekle', 'Add a server'), text: L('Site adı ya da adres:port yaz. Mihenk yalnızca sertifikasına bakar.', 'Enter a site name or address:port. Mihenk only looks at its certificate.'), placeholder: 'example.com', action: L('Ekle', 'Add') });
    if (address) await run('cert.add', { address });
  }), cmd('\uE8E5', L('Dosya aç', 'Open file'), file), cmd('\uE787', L('Takvime aktar', 'Calendar file'), save('cert.calendar'))]);
  root.replaceChildren(list.el);
  if (items) show({ items });
  await run('cert.list');
}

let find = '', only = 'all';
async function rules(root, tools) {
  let all = [], off = [];
  const warning = el('div.strip', { hidden: true });
  const q = el('input', { type: 'text', value: find, placeholder: L('Program, kural veya port ara', 'Search program, rule or port'), 'aria-label': L('Ara', 'Search'), spellcheck: false, oninput: () => { find = q.value; show(0); } });
  const what = r => `${r.allow ? L('İzin', 'Allow') : L('Engel', 'Block')}, ${r.inbound ? L('gelen', 'incoming') : L('giden', 'outgoing')}`;
  const PROFILE = { Private: L('Özel ağ', 'Private network'), Public: L('Ortak ağ', 'Public network'), Domain: L('Şirket ağı', 'Company network'), '*': L('Bütün ağlar', 'All networks') };
  const list = split({
    label: L('Kurallar', 'Rules'), above: el('div', warning, el('div.bar', q)), empty: L('Aramana uyan kural yok.', 'No rules match.'),
    row: r => { const i = icon(r.dead ? '\uE7BA' : r.allow ? '\uE73E' : '\uE733'); i.classList.add(r.dead ? 'warn' : r.enabled ? 'q' : 'none'); return [i, el('span' + (r.enabled ? '' : '.none'), { title: r.name }, r.name), el('span.q', r.enabled ? what(r) : `${what(r)}, ${L('kapalı', 'off')}`)]; },
    detail: r => !r ? [] : [el('h1', r.name), r.dead && el('p', L('Bu kuralın programı artık bilgisayarda yok. Kapatmak bir şeyi bozmaz.', 'The program of this rule is no longer on the computer. Turning it off breaks nothing.')), r.locked && el('p.q', L('Windows\'un ağa bağlanması için gerekiyor, buradan kapatılamaz.', 'Windows needs it to connect to networks, so it cannot be turned off here.')),
      facts([[L('Durum', 'State'), r.enabled ? L('Açık', 'On') : L('Kapalı', 'Off')], [L('Ne yapar', 'What it does'), what(r)], [L('Bağlantı türü', 'Protocol'), r.protocol === '*' ? L('Hepsi', 'All') : r.protocol], r.ports && ['Port', r.ports], r.remote && [L('Karşı adres', 'Remote address'), [...new Set(r.remote.split(', '))].map(a => a === 'LocalSubnet' ? L('Yerel ağ', 'Local network') : a).join(', ')], r.service && [L('Windows hizmeti', 'Windows service'), r.service], r.package && [L('Mağaza uygulaması', 'Store app'), r.package], [L('Geçerli olduğu yer', 'Applies to'), r.profiles.split(', ').map(p => PROFILE[p] ?? p).join(', ')]]), r.program && el('p.q.sel', r.program),
      foot(!(r.locked && r.enabled) && btn(r.enabled ? L('Kuralı kapat', 'Turn off') : L('Kuralı aç', 'Turn on'), () => turn([r], !r.enabled)), r.own && btn(L('Engeli kaldır', 'Remove block'), async () => { if (outcome(await call('firewall.remove', { ids: [r.id] }), L('Engel kaldırıldı.', 'The block was removed.'))) await load(); }), r.program && !r.dead && btn(L('Dosyayı göster', 'Show file'), () => call('disk.reveal', { path: r.program })))],
  });
  function show(index) {
    const t = find.trim().toLocaleLowerCase();
    list.set(all.filter(r => (only === 'all' || (only === 'dead' ? r.dead && r.enabled : !r.allow)) && (!t || [r.name, r.program, r.ports, r.service].some(v => v?.toLocaleLowerCase().includes(t)))), index);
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
    const dead = all.filter(r => r.dead && r.enabled);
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
