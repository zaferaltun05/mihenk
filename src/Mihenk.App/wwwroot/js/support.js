import { L, btn, bytes, call, cmd, el, facts, fail, foot, line, pri, save, toast } from './core.js';

export const views = () => [];
const mask = { maskUser: true, maskHost: true, maskIp: true, maskMac: true };

export async function mount(root, view, tools) {
  const text = el('pre'), files = el('div');
  async function load(refresh) {
    const r = await call('kit.read', { ...mask, refresh });
    text.textContent = r.summary;
    files.replaceChildren(facts(r.manifest.map(m => [m.fileName, bytes(m.estimatedBytes)])));
  }
  tools([cmd('\uE72C', L('Yenile', 'Refresh'), () => load(true))]);
  const m = (k, t) => line(t, mask[k], v => { mask[k] = v; load(false).catch(fail); });
  root.replaceChildren(el('div.split', el('div.left', { style: 'overflow:auto;padding:18px 26px' }, text), el('div.pane.insp', el('h1', L('Destek paketi', 'Support bundle')),
    el('p', L('Yardım isterken göndereceğin bilgiler. Paket bilgisayarında oluşur, hiçbir yere gönderilmez.', 'What to send when you ask for help. It is made on your computer and sent nowhere.')),
    el('h2', L('Gizle', 'Hide')), m('maskUser', L('Kullanıcı adı', 'User name')), m('maskHost', L('Bilgisayar adı', 'Computer name')), m('maskIp', L('Yerel IP adresleri', 'Local IP addresses')), m('maskMac', L('MAC adresleri', 'MAC addresses')),
    el('h2', L('Paketteki dosyalar', 'Files in the bundle')), files, foot(pri(L('Paketi kaydet', 'Save bundle'), () => save('kit.export', mask)()), btn(L('Özeti kopyala', 'Copy summary'), async () => { await call('kit.copy', mask); toast(L('Özet kopyalandı.', 'Summary copied.')); })))));
  await load(true);
}
