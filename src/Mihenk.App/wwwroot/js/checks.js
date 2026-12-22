import { L, btn, bytes, call, cmd, confirm, dateTime, el, facts, foot, icon, num, on, pct, pri, save, split, state, svg, sw, toast } from './core.js';

export const views = () => [['list', L('Kontroller', 'Checks')], ['startup', L('Başlangıç', 'Startup')], ['errors', L('Hatalar', 'Errors')], ['repair', L('Onarım', 'Repair')]];
const RANK = { critical: 0, warning: 1, unknown: 2, healthy: 3 };
const gb = v => bytes(v * 1073741824);
const short = provider => provider.replace(/^Microsoft-Windows-/, '');
const HEALTH = () => ({ healthy: L('Sağlıklı', 'Healthy'), warning: L('Arıza belirtisi', 'Signs of failure'), unhealthy: L('Arızalı', 'Failing'), unknown: L('Okunamadı', 'Not readable') });
const times = n => L(`${num(n)} kez`, n === 1 ? 'once' : `${num(n)} times`);
const attentionIcon = (on, bad) => { const i = icon(on ? '\uE7BA' : '\uE946'); i.classList.add(on ? bad ? 'bad' : 'warn' : 'none'); return i; };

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
    if (c.severity === 'unknown') return { id, name: names[id], severity: 'unknown', value: L('Okunamadı', 'Not readable'), text: c.summary, table: [], actions: [] };
    return { id, name: names[id], severity: c.severity, value, text, table, actions: (Array.isArray(action?.[0]) || action?.[0] === null ? action : [action]).filter(Boolean) };
  };
  const bad = id => by[id].severity !== 'healthy';
  const disk = [...o.disks].sort((a, b) => a.freeGb / a.totalGb - b.freeGb / b.totalGb)[0], letter = disk?.name.replace('\\', '');
  const smart = o.drives.some(d => d.health === 'warning' || d.health === 'unhealthy'), t = o.tempFiles;
  const failed = o.coreServices.filter(s => s.needsAttention).map(s => s.displayName).join(', '), waiting = o.coreServices.filter(s => !s.running && !s.needsAttention && !s.disabled).map(s => s.displayName).join(', ');
  const failures = o.updateFailures, inUse = failures.some(f => f.inUse), attention = o.eventGroups.filter(g => g.needsAttention).length;
  const list = [
    make('disk', smart ? L('Disk arızası belirtisi', 'Drive failure warning') : disk ? L(`${letter} ${gb(disk.freeGb)} boş`, `${letter} ${gb(disk.freeGb)} free`) : '', smart ? L('Bir disk arıza belirtisi bildiriyor. Önemli dosyalarını hemen yedekle.', 'A drive reports signs of failure. Back up your important files now.')
      : bad('disk') ? L(`${letter} sürücüsünün ${pct(disk.freeGb / disk.totalGb * 100, 0)} kadarı boş. Yer biterse Windows güncellemeleri kurulamaz ve programlar yavaşlar.`, `${pct(disk.freeGb / disk.totalGb * 100, 0)} of ${letter} is free. When it runs out, Windows updates fail and programs slow down.`)
      : L('Bütün sürücülerde yeterli boş yer var.', 'Every drive has enough free space.'),
      o.disks.map(d => [d.name.replace('\\', ''), L(`${gb(d.freeGb)} boş, toplam ${gb(d.totalGb)}`, `${gb(d.freeGb)} free of ${gb(d.totalGb)}`)]).concat(o.drives.length ? o.drives.map(d => [d.name, HEALTH()[d.health]]) : [[L('Disk sağlığı', 'Drive health'), L('Okunamadı', 'Not readable')]]), [L('Diskte ne var, göster', 'Show what is on the disk'), () => { location.hash = '#/disk/map'; }]),
    make('temp', bad('temp') ? L(`${bytes(t.reclaimableBytes)} birikmiş`, `${bytes(t.reclaimableBytes)} piled up`) : bytes(t.reclaimableBytes),
      L('Programların geride bıraktığı dosyalar. Son 24 saatte değişenlere ve kullanımda olanlara dokunulmaz.', 'Files that programs left behind. Anything changed in the last 24 hours or in use is left alone.'),
      [[L('Silinebilecek dosya', 'Files that can go'), num(t.oldFileCount)], [L('Klasördeki bütün dosyalar', 'All files in the folder'), `${num(t.fileCount)}, ${bytes(t.totalBytes)}`]], t.oldFileCount ? [L(`${bytes(t.reclaimableBytes)} temizle`, `Clean ${bytes(t.reclaimableBytes)}`), () => fix(report.availableFixes.find(f => f.id === 'clean-temp'))] : null),
    make('update', o.pendingReboot ? L('Yeniden başlatma bekliyor', 'Restart pending') : failures.length ? L(`${failures.length} güncelleme yüklenemedi`, `${failures.length} could not be installed`) : L('Sorun kaydı yok', 'No problem recorded'),
      [o.pendingReboot && L('Güncellemelerin tamamlanması için bilgisayarı uygun bir zamanda yeniden başlat.', 'Restart the computer when convenient to finish the updates.'),
        failures.length && L('Aşağıdakiler yüklenemedi ve sonradan da yüklenmedi.', 'The items below failed and have not been installed since.'),
        inUse && L('0x80073D02, uygulama o sırada açık olduğu için güncellenemedi demektir. Uygulamayı kapatıp Microsoft Store\'dan yeniden dene.', '0x80073D02 means the app was open at the time. Close it and try again in Microsoft Store.'),
        !o.pendingReboot && !failures.length && L('Bekleyen yeniden başlatma ya da son 14 günden kalan yükleme hatası yok. Yeni güncelleme olup olmadığına bakılmadı.', 'No pending restart and no unresolved install failure from the last 14 days. Whether new updates exist was not checked.')].filter(Boolean).join(' '),
      failures.map(f => [f.fromStore ? f.title.replace(/^[^.]+\./, '') : f.title, `${f.errorCode}, ${dateTime(f.when)}`]),
      [failures.some(f => !f.fromStore) || !failures.length ? [L('Windows Update\'i aç', 'Open Windows Update'), () => call('health.open', { page: 'update' })] : null, failures.some(f => f.fromStore) ? [L('Microsoft Store\'u aç', 'Open Microsoft Store'), () => call('health.open', { page: 'store' })] : null]),
    make('drivers', bad('drivers') ? L(`${o.driverIssues.length} aygıtta hata`, `${o.driverIssues.length} with errors`) : L('Hatalı aygıt yok', 'No device errors'), bad('drivers') ? L('Aygıt Yöneticisi\'nde bu aygıtların sürücüsünü güncelle ya da yeniden yükle.', 'Update or reinstall the driver of these devices in Device Manager.') : L('Aygıt Yöneticisi\'nde hata veren aygıt bulunmuyor.', 'No device reports an error in Device Manager.'), o.driverIssues.map(d => [d.deviceName, L(`Kod ${d.errorCode}`, `Code ${d.errorCode}`)])),
    make('startup', L(`${o.startup.length} program`, `${o.startup.length} programs`), (bad('startup') ? L('Windows ile birlikte çok sayıda program açılıyor, açılış yavaşlayabilir. Gerekmeyenleri kapatabilirsin.', 'Many programs open with Windows, which can slow down startup. You can turn off the ones you do not need.') : L('Windows ile birlikte açılan program sayısı normal.', 'The number of programs that open with Windows is normal.')) + (o.startupOff ? L(` ${o.startupOff} program zaten kapalı.`, ` ${o.startupOff} are already off.`) : ''), o.startup.map(n => [n, '']), [L('Başlangıcı yönet', 'Manage startup'), () => { location.hash = '#/checks/startup'; }]),
    make('services', failed ? L(`${failed} durmuş`, `${failed} stopped`) : L('Sorun yok', 'No problems'), failed ? L(`Çalışması gereken hizmet durmuş: ${failed}. Windows\'un Hizmetler penceresinden başlatabilirsin.`, `Should be running but is stopped: ${failed}. You can start it in the Services window of Windows.`)
      : waiting ? L(`${waiting} şu an çalışmıyor. Bu normal, Windows gerektiğinde başlatır.`, `${waiting} is not running now. This is normal, Windows starts it when needed.`) : L('Temel hizmetlerin hepsi çalışıyor.', 'All core services are running.'), o.coreServices.map(s => [s.displayName, s.running ? L('Çalışıyor', 'Running') : s.disabled ? L('Kapatılmış', 'Turned off') : s.needsAttention ? L('Durmuş', 'Stopped') : L('Gerekince başlar', 'Starts when needed')])),
    make('eventlog', !o.eventGroups.length ? L('Kayıt yok', 'None') : attention ? L(`${attention} hataya bakmalısın`, `${attention} to look at`) : L('Önemli bir hata yok', 'Nothing serious'),
      L(`Son 72 saatte ${o.criticalEvents72h} kayıt var, ${o.eventGroups.length} çeşit hatadan geliyor. `, `${o.criticalEvents72h} entries in the last 72 hours come from ${o.eventGroups.length} kinds of error. `) + (attention ? L('Önemli ya da sık tekrar edenler var.', 'Some are serious or keep repeating.') : L('Önemli ya da sık tekrar eden yok.', 'None is serious or keeps repeating.')),
      o.eventGroups.map(g => [`${short(g.provider)} ${g.eventId}`, num(g.count)]), o.eventGroups.length ? [L('Hataları göster', 'Show the errors'), () => { location.hash = '#/checks/errors'; }] : null),
  ];
  const a = state.battery.assessment, s = a.snapshot, wh = v => `${num(v / 1000, 1)} Wh`;
  if (s.isPresent) {
    const severity = a.healthPercent == null ? 'unknown' : { excellent: 'healthy', good: 'healthy', fair: 'warning', degraded: 'warning', critical: 'critical' }[a.grade] ?? 'unknown';
    list.push({ id: 'battery', actions: [], name: names.battery, severity, value: a.healthPercent == null ? L('Okunamadı', 'Not readable') : pct(a.healthPercent, 0),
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

/** The repair that runs or ran last; it survives leaving the page. */
let repair = null, redraw = null;
on('health.repair', p => { if (repair?.id === p.id && !repair.result) { repair.percent = p.percent; redraw?.(); } });

async function fix(f) {
  const clean = f.id === 'clean-temp', name = SHORT()[f.id], ask = f.requiresAdmin ? L(' Yönetici yetkisiyle çalışır. Windows izin isterse pencerede Windows PowerShell yazar, komutu o çalıştırır.', ' It runs as administrator. If Windows asks for permission, the prompt names Windows PowerShell, which runs the command.') : '';
  const command = clean ? L('%TEMP% klasöründeki 24 saatten eski dosyalar kalıcı olarak silinir', 'Files older than 24 hours in %TEMP% are deleted permanently') : f.commandPreview;
  if (!await confirm({ title: name, text: clean ? L('Bu dosyalar Geri Dönüşüm Kutusu\'na gitmez. Kullanımda olanlar atlanır.', 'These files do not go to the Recycle Bin. Files in use are skipped.') : L(f.rollbackNoteTr, f.rollbackNoteEn) + ask, command, action: clean ? L('Temizle', 'Clean') : L('Çalıştır', 'Run') })) return;
  if (f.requiresAdmin) {
    repair = { id: f.id, percent: null, result: null };
    redraw?.();
    try { repair.result = await call('health.fix', { fixId: f.id }); }
    catch (e) { repair = null; throw e; }
    finally { redraw?.(); }
    if (!location.hash.startsWith('#/checks/repair')) toast(`${name}: ${OUTCOME()[repair.result.outcome][0]}`);
    return;
  }
  const r = await call('health.fix', { fixId: f.id });
  if (r.freedBytes == null) return toast(r.ok ? L('Tamamlandı.', 'Done.') : L(`Çalıştırılamadı: ${r.message}`, `Could not run: ${r.message}`));
  toast(L(`${num(r.deleted)} dosya silindi, ${bytes(r.freedBytes)} yer açıldı. ${num(r.skipped)} dosya kullanımda olduğu için atlandı.`, `${num(r.deleted)} files deleted, ${bytes(r.freedBytes)} freed. ${num(r.skipped)} files in use were skipped.`));
  await runChecks();
  dispatchEvent(new Event('hashchange'));
}

const OUTCOME = () => ({
  completed: [L('Tamamlandı', 'Finished'), ''],
  restartNeeded: [L('Yeniden başlatma gerekiyor', 'Restart needed'), L('Onarım bitti. Tamamlanması için bilgisayarı yeniden başlat.', 'The repair is done. Restart the computer to complete it.')],
  skipped: [L('Yeni nokta oluşturulmadı', 'No new point was made'), L('Windows, kısa süre önce bir geri yükleme noktası oluşturulduğu için bunu atladı. Var olan nokta duruyor.', 'Windows skipped this because a restore point was made recently. The existing one is still there.')],
  refused: [L('İzin verilmedi', 'Permission refused'), L('Windows\'un izin penceresi reddedildi. Hiçbir şey çalışmadı.', 'The Windows permission prompt was refused. Nothing ran.')],
  failed: [L('Başarısız oldu', 'It failed'), L('Windows onarımı tamamlayamadı.', 'Windows could not complete the repair.')],
  lost: [L('Sonuç alınamadı', 'No result'), L('Onarım yarıda kesildi ya da sonucu bildirmedi. Yeniden çalıştırabilirsin.', 'The repair ended early or did not report. You can run it again.')],
});

function repairState(f) {
  if (repair?.id !== f.id) return [];
  if (!repair.result) {
    const p = repair.percent, bar = el('div.prog', { role: 'progressbar', 'aria-valuenow': p, 'aria-label': SHORT()[f.id] }, el('i'));
    if (p != null) bar.firstChild.style.width = `${p}%`;
    return [el('h2', p == null ? L('Çalışıyor…', 'Running…') : L(`Çalışıyor, ${pct(p, 0)}`, `Running, ${pct(p, 0)}`)), bar, el('p.q', L('Uzun sürebilir. Başka bölümlere geçebilirsin, Mihenk\'i kapatma.', 'This can take a while. You can use other sections, but keep Mihenk open.'))];
  }
  const { outcome, exitCode, text } = repair.result, [title, note] = OUTCOME()[outcome];
  return [el('h2' + (outcome === 'failed' || outcome === 'lost' ? '.bad' : ''), title), note && el('p', note), exitCode ? el('p.q.num', L(`Çıkış kodu ${exitCode}`, `Exit code ${exitCode}`)) : '', text && el('p.q', L('Windows\'un yazdığı:', 'What Windows wrote:')), text && el('pre', text)];
}

function repairs() {
  const list = split({
    label: L('Onarımlar', 'Repairs'), items: state.health.report.availableFixes,
    row: f => [icon({ 'clean-temp': '\uE74D', 'flush-dns': '\uE774', 'restore-point': '\uE81C' }[f.id] ?? '\uE90F'), el('span', SHORT()[f.id]), el('span.q', f.requiresAdmin ? L('Yönetici yetkisi', 'Administrator') : '')],
    detail: f => {
      const run = pri(L('Çalıştır', 'Run'), () => fix(f));
      run.disabled = f.requiresAdmin && repair && !repair.result;
      return [el('h1', SHORT()[f.id]), el('p', L(f.descriptionTr, f.descriptionEn)), f.id !== 'clean-temp' && el('code', f.commandPreview), ...repairState(f), foot(run)];
    },
  });
  redraw = () => { if (list.el.isConnected) list.pick(list.index); };
  if (repair) list.pick(state.health.report.availableFixes.findIndex(f => f.id === repair.id));
  return list;
}

async function startup(root) {
  const items = await call('health.startup');
  if (!root.isConnected) return;
  const where = i => i.machineWide ? L('Bütün kullanıcılar', 'All users') : L('Yalnız sen', 'Only you');
  const list = split({
    label: L('Windows ile açılan programlar', 'Programs that open with Windows'), cls: '.sup', items, empty: L('Windows ile birlikte açılan program yok.', 'No program opens with Windows.'),
    row: i => {
      const s = sw(L(`${i.name} Windows ile açılsın`, `Open ${i.name} with Windows`), i.enabled, async v => {
        s.disabled = true;
        try {
          const r = await call('health.startupSet', { id: i.id, enabled: v });
          i.enabled = r.enabled;
          if (r.refused) toast(L('İzin verilmedi, bir şey değişmedi.', 'Permission was refused. Nothing changed.'));
          else if (r.enabled !== v) toast(L('Windows değişikliği kaydetmedi.', 'Windows did not store the change.'));
          state.health = null;
        } finally { s.checked = i.enabled; s.disabled = false; s.previousSibling.textContent = word(i); list.pick(list.index); }
      });
      return [el('span', i.name), el('span.q', i.publisher ?? L('Yayımcı bilinmiyor', 'Unknown publisher')), el('span.q', word(i)), s];
    },
    detail: i => !i ? [] : [el('h1', i.name), facts([[L('Yayımcı', 'Publisher'), i.publisher ?? L('Bilinmiyor', 'Unknown')], [L('Durum', 'State'), word(i)], [L('Kimin için', 'For'), where(i)]]), el('code', i.command),
      i.machineWide && el('p.q', L('Bunu değiştirmek yönetici yetkisi ister.', 'Changing this one needs administrator rights.')),
      el('p.q', L('Kapatmak programı silmez, yalnızca Windows ile birlikte açılmasını durdurur. Bazı Microsoft Store uygulamaları burada görünmez.', 'Turning one off does not remove the program, it only stops it from opening with Windows. Some Microsoft Store apps are not listed here.'))],
  });
  root.replaceChildren(list.el);
}
const word = i => i.enabled ? L('Açık', 'On') : L('Kapalı', 'Off');

const errors = () => split({
  label: L('Hatalar', 'Errors'), items: state.health.observed.eventGroups, cls: '.errs', empty: L('Son 72 saatte hata kaydı yok.', 'No errors in the last 72 hours.'),
  row: g => [attentionIcon(g.needsAttention, g.weight === 'serious'), el('span', `${short(g.provider)} ${g.eventId}`), el('span.num.q', times(g.count)), el('span.num.q', dateTime(g.last))],
  detail: g => !g ? [] : [el('h1', `${short(g.provider)} ${g.eventId}`), el('p', g.tr ? L(g.tr, g.en) : L('Bu, Mihenk\'in tanıdığı bir hata değil. Aşağıda Windows\'un kendi metni var.', 'This is not an error Mihenk knows. Below is the text from Windows itself.')),
    facts([[L('Son 72 saatte', 'In the last 72 hours'), times(g.count)], [L('En son', 'Last'), dateTime(g.last)]]), el('h2', L('Son ileti', 'Latest message')), el('pre', g.message || L('Windows bu kayıt için metin vermiyor.', 'Windows has no text for this entry.'))],
});

export async function mount(root, view, tools) {
  const again = cmd('\uE72C', L('Yeniden kontrol et', 'Check again'), async () => { if (view !== 'startup') await runChecks(); if (root.isConnected) await mount(root, view, tools); });
  tools([view !== 'repair' && again, view === 'list' && cmd('\uE74E', L('Rapor kaydet', 'Save report'), save('health.export')), view === 'list' && state.battery?.assessment.snapshot.isPresent && cmd('\uE83F', L('Pil raporu', 'Battery report'), save('battery.export'))]);
  redraw = null;
  if (view === 'startup') return startup(root);
  if (!state.health) {
    root.replaceChildren(el('p.empty', L('Kontrol ediliyor…', 'Checking…')));
    await runChecks();
    if (!root.isConnected) return;
    return mount(root, view, tools);
  }
  const page = view === 'repair' ? repairs() : view === 'errors' ? errors() : split({
    label: L('Kontroller', 'Checks'), items: rows(),
    row: r => { const attention = r.severity === 'critical' || r.severity === 'warning', i = icon(attention ? '\uE7BA' : r.severity === 'unknown' ? '\uE9CE' : '\uE73E'); i.classList.add({ critical: 'bad', warning: 'warn' }[r.severity] ?? 'none'); return [i, el('span', r.name), el('span.num' + (attention ? '' : '.q'), r.value)]; },
    detail: r => [el('h1', r.name), el('p', r.text), r.table.length && facts(r.table), r.id === 'battery' && capacityLine(), r.actions.length && foot(r.actions.map((a, i) => (!i && ['critical', 'warning'].includes(r.severity) ? pri : btn)(a[0], a[1])))].flat(),
  });
  root.replaceChildren(page.el);
}
const SHORT = () => ({ 'clean-temp': L('Geçici dosyaları temizle', 'Clean temporary files'), 'flush-dns': L('DNS önbelleğini temizle', 'Clear the DNS cache'), 'restore-point': L('Geri yükleme noktası oluştur', 'Create a restore point'), 'sfc-scan': L('Sistem dosyalarını onar', 'Repair system files'), 'dism-health': L('Windows bileşenlerini onar', 'Repair Windows components') });
