// Devices on the local network, and the ports programs wait on. Both are views of the network section.
import { L, btn, call, cmd, confirm, dateTime, el, facts, fail, foot, icon, line, ms, num, on, pri, split, toast } from './core.js';

const KIND = () => ({ thisComputer: ['\uE7F8', L('Bu bilgisayar', 'This computer')], computer: ['\uE7F8', L('Bilgisayar', 'Computer')], router: ['\uE704', L('Modem', 'Router')], appleMobile: ['\uE8EA', L('iPhone veya iPad', 'iPhone or iPad')], tvOrCast: ['\uE7F4', L('Televizyon', 'TV or streaming device')], printer: ['\uE749', L('Yazıcı', 'Printer')], camera: ['\uE722', L('Kamera', 'Camera')], storage: ['\uEDA2', L('Ağ depolama', 'Network storage')], unknown: ['\uE9CE', L('Bilinmiyor', 'Unknown')] });
const SERVICE = { 22: 'SSH', 80: 'HTTP', 443: 'HTTPS', 445: 'SMB', 554: 'RTSP', 631: 'IPP', 3389: 'RDP', 8009: 'Cast', 9100: 'RAW 9100', 62078: 'iOS' };
const order = ip => ip.split('.').reduce((a, b) => a * 256 + +b, 0);
const title = d => d.label ?? d.name ?? d.vendor ?? L('Adsız cihaz', 'Unnamed device');
let lan = null, scanning = null, seen = new Map(), adapter = null;

/** Runs on when the page is left; coming back shows the same scan. */
function scan() {
  if (scanning) return scanning;
  seen = new Map();
  const off = on('lan.device', d => seen.set(d.mac, d));
  return scanning = call('lan.scan', { adapter }).then(r => { lan = r; adapter = r.adapter ?? null; }).finally(() => { off(); scanning = null; });
}

export async function devices(root, tools) {
  const status = el('span'), pick = el('select', { 'aria-label': L('Ağ', 'Network'), onchange: () => { adapter = pick.value; run(); } }), again = cmd('\uE72C', L('Yeniden tara', 'Scan again'), () => run());
  const list = split({
    label: L('Ağdaki cihazlar', 'Devices on the network'), cls: '.lan', above: el('div.bar', status, pick), empty: '',
    row: d => { const [g, kind] = KIND()[d.kind], i = icon(g); i.classList.add('q'); return [i, el('span' + (d.live ? '' : '.q'), title(d)), el('span.q', d.kind !== 'unknown' ? kind : d.vendor && d.vendor !== title(d) ? d.vendor : d.random ? L('Gizli adres kullanıyor', 'Uses a private address') : kind), el('span.num.q', d.address), el('span' + (d.isNew ? '.warn' : '.q'), !d.live ? L('Şu an yok', 'Away') : d.isNew ? L('Yeni', 'New') : '')]; },
    detail,
  });
  function detail(d) {
    if (!d) return [];
    const kind = KIND()[d.kind][1], certain = ['thisComputer', 'router', 'unknown'].includes(d.kind);
    const name = el('input', { type: 'text', value: d.label ?? '', maxLength: 60, placeholder: L('Ona bir ad ver', 'Give it a name'), 'aria-label': L('Senin verdiğin ad', 'Your name for it'), spellcheck: false, onkeydown: e => e.key === 'Enter' && keep.click() });
    const keep = btn(L('Kaydet', 'Save'), async () => { lan = { ...lan, ...known(await call('lan.label', { mac: d.mac, label: name.value })) }; show(d.mac); });
    return [el('h1', title(d)), !scanning && el('div.line', name, keep),
      facts([[L('Tür', 'Type'), certain ? kind : L(`${kind} (tahmin)`, `${kind} (a guess)`)], d.name && [L('Kendi adı', 'Its own name'), d.name], d.model && [L('Model', 'Model'), d.model],
        [L('Üretici', 'Maker'), d.vendor ?? (d.random ? L('Gizli adres kullandığı için bilinmiyor', 'Unknown, it uses a private address') : L('Bilinmiyor', 'Unknown'))], [L('IP adresi', 'IP address'), d.address], [L('Donanım adresi', 'Hardware address'), d.mac],
        d.live && !scanning && [L('Yanıt süresi', 'Response time'), d.pingMs == null ? L('Ping\'e yanıt vermiyor', 'Does not answer ping') : d.pingMs < 1 ? '< 1 ms' : ms(d.pingMs)], d.ports.length && [L('Açık hizmetler', 'Open services'), d.ports.map(p => SERVICE[p] ?? p).join(', ')],
        d.first && [L('İlk görülme', 'First seen'), dateTime(d.first)], !d.live && d.last && [L('Son görülme', 'Last seen'), dateTime(d.last)]]),
      d.random && el('p.q', L('Telefonlar ve tabletler gizlilik için rastgele adres kullanır. Adresini değiştirirse yeniden "Yeni" görünebilir.', 'Phones and tablets use a random address for privacy. After changing it, one can show up as new again.')),
      foot(d.web && btn(L('Web sayfasını aç', 'Open its web page'), () => call('lan.open', { mac: d.mac })), !d.live && btn(L('Listeden sil', 'Remove from list'), async () => { lan = { ...lan, ...known(await call('lan.forget', { mac: d.mac })) }; show(); }))];
  }
  const known = r => ({ devices: r.devices });
  function show(mac) {
    const all = scanning ? [...seen.values()] : lan?.devices ?? [], before = mac ?? shown[list.index]?.mac;
    shown = [...all].sort((a, b) => b.live - a.live || b.isNew - a.isNew || order(a.address) - order(b.address));
    if (!list.el.querySelector('.pane input:focus')) list.set(shown, Math.max(0, shown.findIndex(d => d.mac === before)));
    const live = all.filter(d => d.live).length, fresh = all.filter(d => d.isNew).length;
    status.textContent = scanning ? L(`Taranıyor, şimdiye kadar ${num(live)} cihaz`, `Scanning, ${num(live)} devices so far`)
      : !lan ? '' : !lan.adapter ? L('Bağlı bir ev veya iş yeri ağı yok. Wi-Fi\'ye ya da kabloya bağlanıp yeniden tara.', 'Not connected to a home or office network. Connect, then scan again.')
        : L(`${num(live)} cihaz bağlı`, `${num(live)} devices connected`) + (fresh ? L(`, ${num(fresh)} tanesi yeni`, `, ${num(fresh)} new`) : '') + (lan.shortened ? L(`. Ağ çok büyük, yalnızca ${lan.range} tarandı`, `. The network is very large, only ${lan.range} was searched`) : '');
    again.disabled = !!scanning;
    pick.hidden = scanning || (lan?.networks?.length ?? 0) < 2;
    if (!pick.hidden) pick.replaceChildren(...lan.networks.map(n => el('option', { value: n, selected: n === lan.adapter }, n)));
  }
  let shown = [];
  async function run() {
    const work = scan();
    show();
    const tick = setInterval(() => { if (root.isConnected) show(); }, 400);
    try { await work; } catch (e) { if (root.isConnected) fail(e); } finally { clearInterval(tick); }
    if (root.isConnected) show();
  }
  tools([again]);
  root.replaceChildren(list.el);
  if (lan && !scanning) show(); else run();
}

let find = '', udp = false;
export async function ports(root, tools) {
  const WHY = { system: L('Windows\'un kendisi kullanıyor, kapatılamaz.', 'Windows itself uses it, so it cannot be closed.'), service: L('Bu bir Windows hizmeti. Gerekirse Hizmetler ekranından durdur.', 'This is a Windows service. If needed, stop it in the Services window.'), windowsProgram: L('Windows\'un parçası olduğu için kapatılamaz.', 'It is part of Windows, so it cannot be closed.'), unknown: L('Windows bu programın bilgilerini göstermiyor, buradan kapatılamaz.', 'Windows does not show details of this program, so it cannot be closed here.'), own: L('Bu, Mihenk\'in de kullandığı pencere bileşeni, buradan kapatılamaz.', 'This is the window component that Mihenk uses too, so it cannot be closed here.') };
  let data = { ports: [], reserved: [] };
  const wanted = () => find.trim().replace(/^:/, '');
  const q = el('input', { type: 'text', value: find, placeholder: L('Port numarası veya program adı', 'Port number or program name'), 'aria-label': L('Ara', 'Search'), spellcheck: false, oninput: () => { find = q.value; show(0); } });
  const name = p => p.services.length ? `${p.name} (${p.services[0]}${p.services.length > 1 ? ` +${p.services.length - 1}` : ''})` : p.name;
  const scope = p => (p.protocol === 'udp' ? 'UDP, ' : '') + (p.local ? L('yalnızca bu bilgisayar', 'this computer only') : L('ağa açık', 'open to the network'));
  const list = split({
    label: L('Portlar', 'Ports'), cls: '.files', above: el('div.bar', q, line(L('UDP', 'UDP'), udp, v => { udp = v; show(0); })), empty: '',
    row: p => [el('span.num', String(p.port)), el('span', name(p)), el('span.q', scope(p))],
    detail: p => p ? [el('h1', p.name), facts([['Port', `${p.port} ${p.protocol.toUpperCase()}`], [L('Kim ulaşabilir', 'Who can reach it'), p.local ? L('Yalnızca bu bilgisayar', 'This computer only') : L('Ağdaki cihazlar', 'Devices on the network')], [L('Adres', 'Address'), p.addresses.join(', ')], [L('İşlem numarası', 'Process number'), String(p.pid)], p.services.length && [L('Windows hizmeti', 'Windows service'), p.services.join(', ')], p.started && [L('Başlangıç', 'Started'), dateTime(p.started)]]), p.path && el('p.q.sel', p.path),
      !p.local && el('p.q', L('Güvenlik duvarı bu portu yine de engelliyor olabilir.', 'The firewall may still block this port.')), p.block !== 'none' && el('p.q', WHY[p.block]),
      foot(p.block === 'none' && btn(L('Programı kapat', 'Close program'), () => close(p)), p.path && btn(L('Dosyayı göster', 'Show file'), () => call('disk.reveal', { path: p.path })))] : nothing(),
  });
  function nothing() {
    const t = wanted(), port = /^\d+$/.test(t) ? +t : 0;
    if (!(port > 0 && port < 65536)) return t ? [el('h1', L('Eşleşen port yok', 'No matching port'))] : [];
    const r = data.reserved.find(x => port >= x.from && port <= x.to);
    return r ? [el('h1', L(`${port} Windows tarafından ayrılmış`, `${port} is reserved by Windows`)), el('p', L(`${r.from} ile ${r.to} arası Hyper-V veya WSL gibi bir bileşen için ayrılmış. Hiçbir program görünmese de bu port kullanılamaz.`, `Windows keeps ${r.from} to ${r.to} for a component such as Hyper-V or WSL. The port cannot be used although no program shows up.`))]
      : [el('h1', L(`${port} boş`, `${port} is free`)), el('p', L('Bu portu bekleyen bir program yok.', 'No program is waiting on this port.'))];
  }
  function show(index) {
    const t = wanted(), low = t.toLocaleLowerCase(), digits = /^\d+$/.test(t);
    list.set(data.ports.filter(p => (udp || p.protocol === 'tcp') && (!t || (digits ? String(p.port).startsWith(t) : name(p).toLocaleLowerCase().includes(low)))).sort((a, b) => digits ? (String(b.port) === t) - (String(a.port) === t) : 0), index);
  }
  async function close(p) {
    if (!await confirm({ title: L(`${p.name} kapatılsın mı?`, `Close ${p.name}?`), text: L('Program hemen kapanır, kaydedilmemiş işler kaybolur.', 'The program ends at once and unsaved work is lost.'), command: p.path, action: L('Kapat', 'Close') })) return;
    let { outcome } = await call('port.close', { pid: p.pid });
    if (outcome === 'denied') {
      if (!await confirm({ title: L('Yönetici yetkisiyle kapatılsın mı?', 'Close it as administrator?'), text: L(`${p.name} yönetici yetkisiyle çalışıyor, bu yüzden Windows kapatmaya izin vermedi.`, `${p.name} runs as administrator, so Windows did not allow closing it.`), command: p.path, action: L('Yönetici olarak kapat', 'Close as administrator') })) return;
      ({ outcome } = await call('port.close', { pid: p.pid, admin: true }));
    }
    toast({ closed: L(`${p.name} kapatıldı.`, `${p.name} was closed.`), alreadyGone: L(`${p.name} zaten kapanmış.`, `${p.name} had already ended.`), denied: L(`${p.name} kapatılamadı, Windows izin vermedi.`, `${p.name} was not closed, Windows refused.`), refused: L('İzin verilmedi, program açık kaldı.', 'Permission was refused, the program is still open.'), stillRunning: L(`${p.name} henüz kapanmadı.`, `${p.name} has not ended yet.`) }[outcome]);
    await load();
  }
  async function load() { data = await call('port.list'); if (root.isConnected) show(Math.max(0, list.index)); }
  tools([cmd('\uE72C', L('Yenile', 'Refresh'), load)]);
  root.replaceChildren(list.el);
  await load();
}
