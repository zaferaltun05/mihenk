import { L, btn, bytes, call, confirm, dateTime, el, fail, num, state, sw, toast } from './core.js';

export const views = () => [];
export async function mount(root, _view, tools) {
  tools([]);
  const [info, usage, crash] = await Promise.all([call('app.getInfo'), call('history.getUsage'), call('log.crash')]), s = state.settings;
  const store = async patch => { try { state.settings = await call('settings.update', { patch }); } catch (e) { fail(e); } };
  const row = (t, control) => el('label.set', el('span', t), control);
  const pick = (key, t, opts) => row(t, el('select', { style: 'width:170px', onchange: e => store({ [key]: e.target.value }) }, opts.map(([v, n]) => el('option', { value: v, selected: s[key] === v }, n))));
  const number = (key, t, min, max, unit) => row(t, el('span.line', el('input', { type: 'number', min, max, value: s[key], onchange: e => store({ [key]: +e.target.value }) }), el('span.q', unit)));
  const flag = (key, t) => row(t, sw(t, s[key], v => store({ [key]: v })));
  root.replaceChildren(el('div.settings',
    el('h2', L('Genel', 'General')),
    pick('theme', L('Görünüm', 'Appearance'), [['system', L('Windows ile aynı', 'Same as Windows')], ['light', L('Açık', 'Light')], ['dark', L('Koyu', 'Dark')]]),
    pick('language', L('Dil', 'Language'), [['system', L('Windows ile aynı', 'Same as Windows')], ['tr', 'Türkçe'], ['en', 'English']]),
    flag('startWithWindows', L('Windows ile birlikte başlat', 'Start with Windows')), flag('closeToTray', L('Pencere kapanınca arka planda kal', 'Stay in the background when closed')), flag('notifyOutages', L('İnternet kesilince bildir', 'Notify me when the internet drops')),
    el('h2', L('İnternet ölçümü', 'Internet measuring')),
    number('intervalSec', L('Ölçüm aralığı', 'Measure every'), 1, 300, L('saniye', 'seconds')), number('retentionDays', L('Geçmişi sakla', 'Keep history for'), 7, 3650, L('gün', 'days')),
    el('h2', L('Veriler', 'Data')),
    el('div.set', el('span', L(`${num(usage.sampleCount)} ölçüm, ${bytes(usage.dbSizeBytes)}`, `${num(usage.sampleCount)} measurements, ${bytes(usage.dbSizeBytes)}`)), el('span.line', btn(L('Klasörü aç', 'Open folder'), () => call('app.openDataFolder')), btn(L('Ölçüm geçmişini sil', 'Delete history'), async () => {
      if (!await confirm({ title: L('Ölçüm geçmişi silinsin mi?', 'Delete the measurement history?'), text: L('Bütün ölçümler ve kesinti kayıtları silinir. Bu geri alınamaz.', 'All measurements and outage records are deleted. This cannot be undone.'), action: L('Sil', 'Delete') })) return;
      await call('history.delete', { before: null }); toast(L('Geçmiş silindi.', 'History deleted.')); await mount(root, _view, tools);
    }))),
    el('div.set', el('span', L('Çökme kaydı', 'Crash log')), crash.last ? el('span.line', el('span.q.num', dateTime(crash.last)), btn(L('Kaydı aç', 'Open log'), () => call('log.crashOpen'))) : el('span.q', L('Kayıt yok. Olursa yalnız bu bilgisayarda tutulur.', 'Empty. If something is recorded, it stays on this computer.'))),
    el('div.set', el('span', L('Sürüm', 'Version')), el('span.q.num', info.version))));
}
