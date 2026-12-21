import { L, btn, bytes, call, chart, confirm, dateTime, el, facts, head, num, pct, saved, state, table, toast } from './core.js';
import { runChecks } from './overview.js';

const WORD = () => ({ healthy: [L('iyi', 'good'), 'ok'], warning: [L('dikkat', 'attention'), 'warn'], critical: [L('sorunlu', 'problem'), 'bad'], unknown: [L('ölçülemedi', 'not measured'), 'quiet'] });
async function ensure(root) {
  if (state.health) return;
  const p = el('p.quiet', L('Kontrol ediliyor…', 'Checking…'));
  root.append(p); await runChecks(); p.remove();
}
export async function checks(root) {
  await ensure(root);
  const h = state.health;
  root.append(head(L('Kontroller', 'Checks'), h.osVersion, btn(L('Raporu kaydet', 'Save report'), async () => saved(await call('health.export')))),
    table([[L('Kontrol', 'Check'), '210px'], [L('Durum', 'Status'), '90px'], [L('Ölçülen', 'Measured'), '170px'], [L('Açıklama', 'Explanation')]], h.checks.map(c => {
      const [w, k] = WORD()[c.severity];
      return el('tr', el('td', c.category), el('td.' + k, w), el('td.num', c.metric), el('td', c.summary, c.recommendation ? el('div.path', c.recommendation) : ''));
    })));
}
export async function repair(root) {
  await ensure(root);
  root.append(head(L('Onarım', 'Repair'), L('Hiçbiri sen onaylamadan çalışmaz. Önce çalışacak komutu görürsün.', 'Nothing runs until you confirm. You see the exact command first.')),
    ...state.health.availableFixes.map(f => {
      const name = L(f.nameTr, f.nameEn), note = L(f.rollbackNoteTr, f.rollbackNoteEn);
      return el('div.finding', el('div', el('b', name), el('p.quiet', L(f.descriptionTr, f.descriptionEn)), f.requiresAdmin ? el('p.quiet', L('Yönetici izni ister.', 'Needs administrator permission.')) : ''),
        btn(L('Çalıştır', 'Run'), async () => {
          if (!await confirm({ title: name, text: note, command: f.commandPreview, action: L('Çalıştır', 'Run') })) return;
          const r = await call('health.fix', { fixId: f.id });
          if (r.freedBytes != null) { state.health = null; toast(L(`${num(r.deleted)} dosya silindi, ${bytes(r.freedBytes)} yer açıldı. Kullanımdaki ${num(r.skipped)} dosyaya dokunulmadı.`, `${num(r.deleted)} files deleted, ${bytes(r.freedBytes)} freed. ${num(r.skipped)} files in use were left alone.`)); }
          else toast(!r.ok ? L(`Çalıştırılamadı: ${r.message}`, `Could not run: ${r.message}`) : f.requiresAdmin ? L('Ayrı bir yönetici penceresinde başlatıldı.', 'Started in a separate administrator window.') : L('Tamamlandı.', 'Done.'));
        }));
    }));
}
export async function battery(root) {
  const b = state.battery = await call('battery.read'), a = b.assessment, s = a.snapshot;
  if (!s.isPresent) return void root.append(head(L('Bu bilgisayarda pil yok', 'This computer has no battery'), L('Masaüstü bilgisayarlarda bu bölüm boş kalır.', 'On desktop computers this section stays empty.')));
  const wh = v => v == null ? '–' : `${num(v / 1000, 1)} Wh`;
  root.append(head(a.healthPercent == null ? L('Pil sağlığı okunamadı', 'Battery health could not be read') : L(`Pil, ilk günkü kapasitesinin ${pct(a.healthPercent)} kadarını koruyor`, `The battery keeps ${pct(a.healthPercent)} of its original capacity`), a.summary, btn(L('Raporu kaydet', 'Save report'), async () => saved(await call('battery.export')))),
    facts([[L('Doluluk', 'Charge'), pct(s.chargePercent, 0)], [L('Durum', 'State'), a.powerStateLabel], [L('Bugünkü kapasite', 'Capacity now'), wh(s.fullChargeCapacityMwh)], [L('İlk günkü kapasite', 'Capacity when new'), wh(s.designCapacityMwh)], [L('Şarj döngüsü', 'Charge cycles'), num(s.cycleCount)]]));
  const pts = b.capacity.filter(c => c.fullChargeMwh > 0).map((c, x) => ({ x, y: c.fullChargeMwh / 1000 }));
  if (pts.length > 1) root.append(el('h2', L('Kapasitenin zaman içindeki değişimi', 'Capacity over time')), chart(pts, { unit: ' Wh', label: L('Pil kapasitesi geçmişi', 'Battery capacity history'), xlabel: x => b.capacity[x]?.periodLabel ?? '' }));
  if (a.insights.length) root.append(el('h2', L('Notlar', 'Notes')), el('ul', a.insights.map(i => el('li', i))));
}
