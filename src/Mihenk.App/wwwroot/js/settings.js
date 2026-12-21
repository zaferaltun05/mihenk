import { L, btn, bytes, call, check, confirm, el, fail, head, num, state, table, toast } from './core.js';
import { label } from './internet.js';

export async function settings(root) {
  const [info, usage] = await Promise.all([call('app.getInfo'), call('history.getUsage')]), s = state.settings;
  const save = async patch => { try { state.settings = await call('settings.update', { patch }); } catch (e) { fail(e); } };
  const row = (t, d, control) => el('div.set', el('div', el('div', t), d ? el('div.d', d) : ''), control);
  const pick = (key, t, opts) => el('select', { 'aria-label': t, onchange: e => save({ [key]: e.target.value }) }, opts.map(([v, n]) => el('option', { value: v, selected: s[key] === v }, n)));
  const number = (key, t, min, max) => el('input', { type: 'number', min, max, value: s[key], 'aria-label': t, onchange: e => save({ [key]: +e.target.value }) });
  const flag = (key, t) => el('input', { type: 'checkbox', checked: s[key], 'aria-label': t, onchange: e => save({ [key]: e.target.checked }) });
  const list = el('div');
  async function targets() {
    const ts = await call('targets.list');
    list.replaceChildren(table([[L('Hedef', 'Target')], [L('Adres', 'Address')], [L('Ölç', 'Measure'), '80px'], ['', '90px']], ts.map(t => el('tr', el('td', label(t)), el('td', t.host ?? t.resolvedAddress ?? L('otomatik', 'automatic')),
      el('td', el('input', { type: 'checkbox', checked: t.enabled, 'aria-label': label(t), onchange: e => call('targets.update', { id: t.id, patch: { enabled: e.target.checked } }).catch(x => { fail(x); targets(); }) })),
      el('td.act', t.builtin ? '' : btn(L('Kaldır', 'Remove'), async () => { await call('targets.remove', { id: t.id }); await targets(); }, '.text'))))));
  }
  const add = el('input', { type: 'text', placeholder: L('Site adı ya da IP adresi', 'Site name or IP address'), 'aria-label': L('Yeni hedef', 'New target'), spellcheck: false });
  root.append(head(L('Ayarlar', 'Settings')),
    row(L('Dil', 'Language'), '', pick('language', L('Dil', 'Language'), [['system', L('Windows ile aynı', 'Same as Windows')], ['tr', 'Türkçe'], ['en', 'English']])),
    row(L('Görünüm', 'Appearance'), '', pick('theme', L('Görünüm', 'Appearance'), [['system', L('Windows ile aynı', 'Same as Windows')], ['light', L('Açık', 'Light')], ['dark', L('Koyu', 'Dark')]])),
    row(L('Windows açılınca başlat', 'Start with Windows'), L('İnternet ölçümünün kesintisiz sürmesi için.', 'So that internet measuring never stops.'), flag('startWithWindows', L('Windows açılınca başlat', 'Start with Windows'))),
    row(L('Pencere kapanınca arka planda kal', 'Stay in the background when the window closes'), L('Saatin yanındaki simgeden tamamen kapatabilirsin.', 'You can exit from the icon next to the clock.'), flag('closeToTray', L('Arka planda kal', 'Stay in the background'))),
    row(L('Kesinti olunca bildir', 'Notify me about outages'), '', flag('notifyOutages', L('Kesinti olunca bildir', 'Notify me about outages'))),
    el('h2', L('İnternet ölçümü', 'Internet measuring')),
    row(L('Ölçüm aralığı (saniye)', 'Interval (seconds)'), '', number('intervalSec', L('Ölçüm aralığı', 'Interval'), 1, 300)),
    row(L('Geçmişi sakla (gün)', 'Keep history (days)'), '', number('retentionDays', L('Geçmişi sakla', 'Keep history'), 7, 3650)),
    el('h2', L('Ölçülen hedefler', 'Measured targets')), list,
    el('div.row.gap', add, btn(L('Hedef ekle', 'Add target'), async () => { const h = add.value.trim(); if (!h) return; await call('targets.add', { kind: 'icmp', label: h, host: h }); add.value = ''; await targets(); })),
    el('h2', L('Veriler', 'Data')), row(L(`${num(usage.sampleCount)} ölçüm, ${bytes(usage.dbSizeBytes)}`, `${num(usage.sampleCount)} measurements, ${bytes(usage.dbSizeBytes)}`), info.dataDir, el('div.row', btn(L('Klasörü aç', 'Open folder'), () => call('app.openDataFolder')),
      btn(L('Geçmişi sil', 'Delete history'), async () => { if (await confirm({ title: L('Ölçüm geçmişi silinsin mi?', 'Delete the measurement history?'), text: L('Bütün ölçümler ve kesinti kayıtları silinir. Bu geri alınamaz.', 'All measurements and outage records are deleted. This cannot be undone.'), action: L('Geçmişi sil', 'Delete history') })) { await call('history.delete', { before: null }); toast(L('Geçmiş silindi.', 'History deleted.')); } }))),
    el('p.quiet.gap', `Mihenk ${info.version}`));
  await targets();
}
