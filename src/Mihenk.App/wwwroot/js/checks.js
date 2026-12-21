import { L, btn, bytes, call, cmd, confirm, el, facts, foot, icon, num, pct, pri, save, split, state, svg, toast } from './core.js';

export const views = () => [['list', L('Kontroller', 'Checks')], ['repair', L('Onarım', 'Repair')]];
const RANK = { critical: 0, warning: 1, unknown: 2, healthy: 3 };
const gb = v => bytes(v * 1073741824);

let running = null;
/** All checks once; callers that arrive meanwhile share the run. */
export const runChecks = () => running ??= (async () => {
  try {
    const [health, battery] = await Promise.all([call('health.scan'), call('battery.read')]);
    Object.assign(state, { health, battery });
    state.issues = rows().filter(r => ['critical', 'warning'].includes(r.severity)).length;
  } finally { running = null; }
})();

const NAME = () => ({ disk: L('Disk alanı', 'Disk space'), temp: L('Geçici dosyalar', 'Temporary files'), update: L('Windows güncellemeleri', 'Windows updates'), drivers: L('Sürücüler', 'Drivers'), startup: L('Başlangıç programları', 'Startup programs'), services: L('Windows hizmetleri', 'Windows services'), eventlog: L('Hata kayıtları', 'Error log'), battery: L('Pil sağlığı', 'Battery health') });

function rows() {
  const { report, observed: o } = state.health, by = Object.fromEntries(report.checks.map(c => [c.id, c])), names = NAME();
  const make = (id, value, text, table, action) => {
    const c = by[id];
    if (c.severity === 'unknown') return { id, name: names[id], severity: 'unknown', value: L('Okunamadı', 'Not readable'), text: c.summary, table: [] };
    return { id, name: names[id], severity: c.severity, value, text, table, action };
  };
  const bad = id => by[id].severity !== 'healthy';
  const disk = [...o.disks].sort((a, b) => a.freeGb / a.totalGb - b.freeGb / b.totalGb)[0], letter = disk?.name.replace('\\', '');
  const smart = o.disks.some(d => d.smartStatus && d.smartStatus.toUpperCase() !== 'OK'), t = o.tempFiles;
  const failed = o.coreServices.filter(s => s.needsAttention).map(s => s.displayName).join(', '), waiting = o.coreServices.filter(s => !s.running && !s.needsAttention && !s.disabled).map(s => s.displayName).join(', ');
  const list = [
    make('disk', disk ? L(`${letter} ${gb(disk.freeGb)} boş`, `${letter} ${gb(disk.freeGb)} free`) : '', smart ? by.disk.summary
      : bad('disk') ? L(`${letter} sürücüsünün ${pct(disk.freeGb / disk.totalGb * 100, 0)} kadarı boş. Yer biterse Windows güncellemeleri kurulamaz ve programlar yavaşlar.`, `${pct(disk.freeGb / disk.totalGb * 100, 0)} of ${letter} is free. When it runs out, Windows updates fail and programs slow down.`)
      : L('Bütün sürücülerde yeterli boş yer var.', 'Every drive has enough free space.'),
      o.disks.map(d => [d.name.replace('\\', ''), L(`${gb(d.freeGb)} boş, toplam ${gb(d.totalGb)}`, `${gb(d.freeGb)} free of ${gb(d.totalGb)}`)]), [L('Diskte ne var, göster', 'Show what is on the disk'), () => { location.hash = '#/disk/map'; }]),
    make('temp', bad('temp') ? L(`${bytes(t.reclaimableBytes)} birikmiş`, `${bytes(t.reclaimableBytes)} piled up`) : bytes(t.reclaimableBytes),
      L('Programların geride bıraktığı dosyalar. Son 24 saatte değişenlere ve kullanımda olanlara dokunulmaz.', 'Files that programs left behind. Anything changed in the last 24 hours or in use is left alone.'),
      [[L('Silinebilecek dosya', 'Files that can go'), num(t.oldFileCount)], [L('Klasördeki bütün dosyalar', 'All files in the folder'), `${num(t.fileCount)}, ${bytes(t.totalBytes)}`]], t.oldFileCount ? [L(`${bytes(t.reclaimableBytes)} temizle`, `Clean ${bytes(t.reclaimableBytes)}`), () => fix('clean-temp')] : null),
    make('update', bad('update') ? L('Yeniden başlatma bekliyor', 'Restart pending') : L('Bekleyen işlem yok', 'Nothing pending'), bad('update') ? L('Güncellemelerin tamamlanması için bilgisayarı uygun bir zamanda yeniden başlat.', 'Restart the computer when convenient to finish the updates.') : L('Yeniden başlatma bekleyen bir güncelleme yok.', 'No update is waiting for a restart.'), []),
    make('drivers', bad('drivers') ? L(`${o.driverIssues.length} aygıtta hata`, `${o.driverIssues.length} with errors`) : L('Hatalı aygıt yok', 'No device errors'), bad('drivers') ? L('Aygıt Yöneticisi\'nde bu aygıtların sürücüsünü güncelle ya da yeniden yükle.', 'Update or reinstall the driver of these devices in Device Manager.') : L('Aygıt Yöneticisi\'nde hata veren aygıt bulunmuyor.', 'No device reports an error in Device Manager.'), o.driverIssues.map(d => [d.deviceName, L(`Kod ${d.errorCode}`, `Code ${d.errorCode}`)])),
    make('startup', L(`${o.startup.length} program`, `${o.startup.length} programs`), bad('startup') ? L('Windows ile birlikte çok sayıda program açılıyor, açılış yavaşlayabilir. Gereksizleri Görev Yöneticisi\'ndeki Başlangıç uygulamaları bölümünden kapatabilirsin.', 'Many programs open with Windows, which can slow down startup. Turn off the ones you do not need under Startup apps in Task Manager.') : L('Windows ile birlikte açılan program sayısı normal.', 'The number of programs that open with Windows is normal.'), o.startup.map(n => [n, ''])),
    make('services', failed ? L(`${failed} durmuş`, `${failed} stopped`) : L('Sorun yok', 'No problems'), failed ? L(`Çalışması gereken hizmet durmuş: ${failed}. Windows\'un Hizmetler penceresinden başlatabilirsin.`, `Should be running but is stopped: ${failed}. You can start it in the Services window of Windows.`)
      : waiting ? L(`${waiting} şu an çalışmıyor. Bu normal, Windows gerektiğinde başlatır.`, `${waiting} is not running now. This is normal, Windows starts it when needed.`) : L('Temel hizmetlerin hepsi çalışıyor.', 'All core services are running.'), o.coreServices.map(s => [s.displayName, s.running ? L('Çalışıyor', 'Running') : s.disabled ? L('Kapatılmış', 'Turned off') : s.needsAttention ? L('Durmuş', 'Stopped') : L('Gerekince başlar', 'Starts when needed')])),
    make('eventlog', L(`Son 72 saatte ${o.criticalEvents72h} kayıt`, `${o.criticalEvents72h} in the last 72 hours`), bad('eventlog') ? L('Windows normalden çok hata kaydetmiş. Tekrar eden kayıtlar sorunun kaynağını gösterir.', 'Windows recorded more errors than usual. Entries that repeat point to the cause.') : L('Hata sayısı normal sınırda.', 'The number of errors is within the normal range.'), [], [L('Kayıtları aç', 'Open the logs'), () => { location.hash = '#/support/logs'; }]),
  ];
  const a = state.battery.assessment, s = a.snapshot, wh = v => `${num(v / 1000, 1)} Wh`;
  if (s.isPresent) {
    const severity = a.healthPercent == null ? 'unknown' : { excellent: 'healthy', good: 'healthy', fair: 'warning', degraded: 'warning', critical: 'critical' }[a.grade] ?? 'unknown';
    list.push({ id: 'battery', name: names.battery, severity, value: a.healthPercent == null ? L('Okunamadı', 'Not readable') : pct(a.healthPercent, 0),
      text: a.healthPercent == null ? L('Pil, kapasitesini Windows\'a bildirmiyor.', 'The battery does not report its capacity to Windows.') : L(`Pil, ilk günkü kapasitesinin ${pct(a.healthPercent)} kadarını tutuyor.`, `The battery holds ${pct(a.healthPercent)} of its original capacity.`),
      table: [s.designCapacityMwh && [L('Fabrika', 'When new'), wh(s.designCapacityMwh)], s.fullChargeCapacityMwh && [L('Şimdi', 'Now'), wh(s.fullChargeCapacityMwh)], [L('Doluluk', 'Charge'), pct(s.chargePercent, 0)], [L('Durum', 'State'), a.powerStateLabel], s.cycleCount && [L('Şarj döngüsü', 'Charge cycles'), num(s.cycleCount)]] });
  }
  return list.sort((x, y) => RANK[x.severity] - RANK[y.severity]);
}

/** Capacity over time, small, inside the details pane. */
function capacityLine() {
  const p = state.battery.capacity.filter(c => c.fullChargeMwh > 0);
  if (p.length < 3) return null;
  const W = 380, H = 90, max = Math.max(...p.map(c => Math.max(c.fullChargeMwh, c.designCapacityMwh ?? 0)));
  const g = svg('svg', { viewBox: `0 0 ${W} ${H}`, width: '100%', role: 'img', 'aria-label': L('Pil kapasitesi geçmişi', 'Battery capacity history') });
  g.append(svg('line', { x1: 0, x2: W, y1: H - .5, y2: H - .5, stroke: 'var(--line)' }), svg('path', { fill: 'none', stroke: 'var(--trace)', 'stroke-width': 1.4, d: p.map((c, i) => `${i ? 'L' : 'M'}${(i / (p.length - 1) * W).toFixed(1)} ${(4 + (1 - c.fullChargeMwh / max) * (H - 8)).toFixed(1)}`).join('') }));
  const when = l => { const d = new Date(l.split(' ')[0]); return isNaN(d) ? l : d.toLocaleDateString(L('tr-TR', 'en-GB'), { day: 'numeric', month: 'short', year: 'numeric' }); };
  return [el('h2', L('Kapasite geçmişi', 'Capacity over time')), g, el('p.q', L(`${when(p[0].periodLabel)} ile ${when(p.at(-1).periodLabel)} arası`, `${when(p[0].periodLabel)} to ${when(p.at(-1).periodLabel)}`))];
}

async function fix(id) {
  const f = state.health.report.availableFixes.find(x => x.id === id), name = L(f.nameTr, f.nameEn);
  const command = id === 'clean-temp' ? L('%TEMP% klasöründeki 24 saatten eski dosyalar kalıcı olarak silinir', 'Files older than 24 hours in %TEMP% are deleted permanently') : f.commandPreview;
  if (!await confirm({ title: name, text: id === 'clean-temp' ? L('Bu dosyalar Geri Dönüşüm Kutusu\'na gitmez. Kullanımda olanlar atlanır.', 'These files do not go to the Recycle Bin. Files in use are skipped.') : L(f.rollbackNoteTr, f.rollbackNoteEn), command, action: id === 'clean-temp' ? L('Temizle', 'Clean') : L('Çalıştır', 'Run') })) return;
  const r = await call('health.fix', { fixId: id });
  if (r.freedBytes != null) {
    toast(L(`${num(r.deleted)} dosya silindi, ${bytes(r.freedBytes)} yer açıldı. ${num(r.skipped)} dosya kullanımda olduğu için atlandı.`, `${num(r.deleted)} files deleted, ${bytes(r.freedBytes)} freed. ${num(r.skipped)} files in use were skipped.`));
    await runChecks();
    dispatchEvent(new Event('hashchange'));
  } else toast(!r.ok ? L(`Çalıştırılamadı: ${r.message}`, `Could not run: ${r.message}`) : f.requiresAdmin ? L('Ayrı bir yönetici penceresinde başladı.', 'Started in a separate administrator window.') : L('Tamamlandı.', 'Done.'));
}

export async function mount(root, view, tools) {
  const again = cmd('\uE72C', L('Yeniden kontrol et', 'Check again'), async () => { await runChecks(); if (root.isConnected) await mount(root, view, tools); });
  tools([again, cmd('\uE74E', L('Rapor kaydet', 'Save report'), save('health.export')), state.battery?.assessment.snapshot.isPresent && cmd('\uE83F', L('Pil raporu', 'Battery report'), save('battery.export'))]);
  if (!state.health) {
    root.replaceChildren(el('p.empty', L('Kontrol ediliyor…', 'Checking…')));
    await runChecks();
    if (!root.isConnected) return;
    return mount(root, view, tools);
  }
  const page = view === 'repair' ? split({
    label: L('Onarımlar', 'Repairs'), items: state.health.report.availableFixes,
    row: f => [icon({ 'clean-temp': '\uE74D', 'flush-dns': '\uE774', 'restore-point': '\uE81C' }[f.id] ?? '\uE90F'), el('span', SHORT()[f.id] ?? L(f.nameTr, f.nameEn)), el('span.q', f.requiresAdmin ? L('Yönetici izni ister', 'Needs administrator permission') : '')],
    detail: f => [el('h1', SHORT()[f.id] ?? L(f.nameTr, f.nameEn)), el('p', L(f.descriptionTr, f.descriptionEn)), f.id !== 'clean-temp' && el('code', f.commandPreview), foot(pri(L('Çalıştır', 'Run'), () => fix(f.id)))],
  }) : split({
    label: L('Kontroller', 'Checks'), items: rows(),
    row: r => { const attention = r.severity === 'critical' || r.severity === 'warning', i = icon(attention ? '\uE7BA' : r.severity === 'unknown' ? '\uE9CE' : '\uE73E'); i.classList.add({ critical: 'bad', warning: 'warn' }[r.severity] ?? 'none'); return [i, el('span', r.name), el('span.num' + (attention ? '' : '.q'), r.value)]; },
    detail: r => [el('h1', r.name), el('p', r.text), r.table.length && facts(r.table), r.id === 'battery' && capacityLine(), r.action && foot((['critical', 'warning'].includes(r.severity) ? pri : btn)(r.action[0], r.action[1]))].flat(),
  });
  root.replaceChildren(page.el);
}
const SHORT = () => ({ 'clean-temp': L('Geçici dosyaları temizle', 'Clean temporary files'), 'flush-dns': L('DNS önbelleğini temizle', 'Clear the DNS cache'), 'restore-point': L('Geri yükleme noktası oluştur', 'Create a restore point'), 'sfc-scan': L('Sistem dosyalarını onar', 'Repair system files'), 'dism-health': L('Windows bileşenlerini onar', 'Repair Windows components') });
