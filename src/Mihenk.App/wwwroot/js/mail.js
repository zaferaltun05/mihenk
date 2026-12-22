// Explains where a message came from, what a domain publishes, and DMARC reports. One list for all three.
import { L, btn, call, cmd, dateTime, duration, el, facts, foot, icon, num, pri, prompt, split } from './core.js';

const MARK = { bad: ['\uE7BA', 'bad'], warn: ['\uE7BA', 'warn'], ok: ['\uE73E', 'none'], info: ['\uE946', 'none'] };
const METHOD = { spf: 'SPF', dkim: 'DKIM', dmarc: 'DMARC' };
let shown = null;

const RESULT = r => ({ pass: L('Geçti', 'Passed'), fail: L('Kaldı', 'Failed'), softfail: L('Kaldı', 'Failed'), none: L('Kayıt yok', 'No record'), neutral: L('Görüş bildirmiyor', 'Neutral'), temperror: L('Bakılamadı', 'Could not be checked'), permerror: L('Kayıt bozuk', 'The record is broken') }[r] ?? r);
const ABOUT = () => ({
  spf: L('SPF, iletiyi getiren sunucunun bu alan adı adına göndermeye yetkili olup olmadığına bakar.', 'SPF checks whether the server that delivered the message may send for this domain.'),
  dkim: L('DKIM, iletinin yolda değişmediğini ve imzalayan alan adından çıktığını gösteren imzadır.', 'DKIM is a signature showing that the message was not changed and came from the domain that signed it.'),
  dmarc: L('DMARC, ekranda gördüğün gönderen adresinin SPF veya DKIM ile doğrulanan adresle aynı olup olmadığına bakar.', 'DMARC checks that the sender you see is the one SPF or DKIM confirmed.'),
});

function message(m) {
  const who = m.fromAddress || L('Gönderen yazmıyor', 'No sender given'), rows = [];
  const verdict = {
    verified: ['ok', L('Gönderen adresi doğrulanmış', 'The sender address is confirmed'), L(`Alıcı sunucu, iletinin gerçekten ${m.fromDomain} adına gönderildiğini doğrulamış. Bu, içeriğin güvenli olduğunu göstermez: dolandırıcılar da kendi adreslerini doğrulatabilir. Alan adının harflerine dikkat et.`, `The receiving server confirmed that the message really was sent for ${m.fromDomain}. That does not make the content safe: fraudsters can confirm their own domains too. Read the domain letter by letter.`)],
    failed: ['bad', L('Gönderen doğrulanamadı', 'The sender could not be confirmed'), L(`İleti ${m.fromDomain || 'bu adres'} adına gönderilmiş görünüyor ama denetimden kalmış. Sahte olabilir. Yönlendirilen iletilerde de bu sonuç çıkabilir. Bağlantılara tıklamadan önce göndereni başka yoldan ara.`, `The message claims to be from ${m.fromDomain || 'this address'} but failed the check. It may be fake, though forwarding can cause this too. Contact the sender another way before you click anything.`)],
    unknown: ['warn', L('Gönderen hakkında kesin sonuç yok', 'Nothing certain about the sender'), L('Başlıkta bu adresi doğrulayan bir denetim sonucu yok. Gönderilmiş iletilerde ve şirket içi postada bu normaldir.', 'The header holds no check that confirms this address. For sent messages and mail inside one company this is normal.')],
  }[m.verdict];
  rows.push({ mark: verdict[0], name: L('Sonuç', 'Result'), value: verdict[1], text: [verdict[2], m.checkedBy && L(`Denetimi yapan sunucu: ${m.checkedBy}. Kopyalanmış bir başlık değiştirilmiş olabilir, bu yüzden iletiyi kendi posta kutundan al.`, `Checked by: ${m.checkedBy}. A copied header can be edited, so take the message from your own mailbox.`)] });
  const WARN = {
    nameShowsOther: [L('Görünen ad başka adres gösteriyor', 'The name shows another address'), v => L(`Ad kısmında ${v} yazıyor ama ileti ${who} adresinden. Bu, sahte iletilerde sık görülür.`, `The name says ${v} but the message is from ${who}. Fake messages often do this.`)],
    replyElsewhere: [L('Yanıt başka adrese gidiyor', 'Replies go elsewhere'), v => L(`Yanıtlarsan ileti ${v} adresine gider, ${who} adresine değil. Bültenlerde normaldir; para veya parola isteyen iletide değildir.`, `A reply would go to ${v}, not to ${who}. Newsletters do this; a message asking for money or a password should not.`)],
    lookalikeLetters: [L('Alan adında özel harfler var', 'Special letters in the domain'), v => L(`Alan adı aslında ${v}. Başka alfabelerin harfleri tanıdık bir adrese benzetilmiş olabilir.`, `The domain really reads ${v}. Letters of other alphabets can imitate a familiar address.`)],
    severalFrom: [L('Birden fazla gönderen yazıyor', 'More than one sender'), () => L('Düzgün bir iletide tek gönderen satırı olur.', 'A proper message has one sender line.')],
  };
  for (const w of m.warnings) rows.push({ mark: 'warn', name: L('Dikkat', 'Look out'), value: WARN[w.code][0], text: [WARN[w.code][1](w.value)] });
  if (m.spamSign) rows.push({ mark: m.spamSign === 'spam' ? 'bad' : 'ok', name: L('Spam süzgeci', 'Spam filter'), value: m.spamSign === 'spam' ? L('Spam saymış', 'Marked as spam') : L('Spam saymamış', 'Not marked as spam'), text: [L('Bunu alıcı posta sunucusu kendi ölçütleriyle yazmış.', 'The receiving mail server wrote this by its own rules.')] });
  rows.push({ mark: 'info', name: L('Gönderen', 'Sender'), value: m.fromName ? `${m.fromName}, ${who}` : who, facts: [[L('Konu', 'Subject'), m.subject || '–'], [L('Ad', 'Name'), m.fromName || '–'], [L('Adres', 'Address'), who], [L('Kime', 'To'), m.to || '–'], m.replyTo && [L('Yanıt adresi', 'Reply address'), m.replyTo], m.returnPath && [L('Geri dönüş adresi', 'Return path'), m.returnPath], m.date && [L('Yazıldığı an', 'Written'), dateTime(m.date)], m.messageId && [L('İleti numarası', 'Message ID'), m.messageId]] });
  for (const r of m.results) rows.push({ mark: r.result === 'pass' ? 'ok' : ['fail', 'softfail', 'permerror'].includes(r.result) ? 'bad' : 'info', name: METHOD[r.method], value: [RESULT(r.result), r.domain].filter(Boolean).join(', '), text: [ABOUT()[r.method]], facts: [[L('Sonuç', 'Result'), r.result], r.domain && [L('Alan adı', 'Domain'), r.domain], r.method === 'dkim' && m.dkimSelector && [L('Anahtar adı', 'Selector'), m.dkimSelector]] });
  const slow = Math.max(0, ...m.hops.map(h => h.delaySeconds ?? 0)), whole = m.hops.length > 1 && m.hops[0].time && m.hops.at(-1).time ? new Date(m.hops.at(-1).time) - new Date(m.hops[0].time) : null;
  m.hops.forEach((h, i) => {
    const late = h.delaySeconds > 300 && h.delaySeconds === slow;
    rows.push({ mark: late ? 'warn' : 'info', name: L(`${i + 1}. durak`, `Stop ${i + 1}`), value: (h.by ?? h.from ?? '?') + (h.delaySeconds >= 1 ? `, ${duration(h.delaySeconds * 1000)}` : ''),
      text: [late && L('İletinin en uzun beklediği yer burası.', 'This is where the message waited longest.'), h.delaySeconds < -5 && L('Süre eksi çıkıyor; sunuculardan birinin saati yanlış.', 'The time is negative; the clock of one server is wrong.'), L('En üstteki duraktan önceki satırları gönderen taraf yazar, uydurulmuş olabilir.', 'The sending side writes the earlier lines, so those can be made up.')],
      facts: [h.from && [L('Nereden', 'From'), h.from], h.address && [L('IP adresi', 'IP address'), h.address], h.by && [L('Teslim alan', 'Received by'), h.by], h.protocol && [L('Yöntem', 'Method'), h.protocol], h.time && [L('Zaman', 'Time'), dateTime(h.time)], h.delaySeconds != null && [L('Bekleme', 'Wait'), h.delaySeconds < 1 ? L('1 saniyeden az', 'Under 1 second') : duration(h.delaySeconds * 1000)], i === m.hops.length - 1 && whole > 0 && [L('Toplam yol', 'Whole way'), duration(whole)]] });
  });
  return { title: m.subject || who, rows, domain: m.fromDomain, selector: m.dkimDomain === m.fromDomain ? m.dkimSelector : null };
}

function domain(d) {
  const has = p => d.problems.includes(p), rows = [];
  rows.push(has('spfMissing') ? { mark: 'bad', name: 'SPF', value: L('Kayıt yok', 'No record'), text: [L('Bu alan adı, kendi adına kimin e-posta gönderebileceğini söylemiyor. İletileri spama düşebilir ve adı kolayca taklit edilir.', 'The domain does not say who may send mail for it. Its mail may land in spam and its name is easy to fake.')] }
    : { mark: has('spfTooMany') || has('spfTwice') || has('spfOpen') ? 'bad' : 'ok', name: 'SPF', value: has('spfTwice') ? L('Birden fazla kayıt var', 'More than one record') : has('spfTooMany') ? L(`${num(d.spfLookups)} sorgu gerekiyor, sınır 10`, `Needs ${num(d.spfLookups)} lookups, the limit is 10`) : has('spfOpen') ? L('Herkese izin veriyor', 'Allows everyone') : L('Kayıt düzgün', 'The record is fine'),
      text: [has('spfTwice') && L('Alıcılar iki SPF kaydı görünce ikisini de geçersiz sayar. Tek kayıtta birleştir.', 'Receivers treat two SPF records as an error. Merge them into one.'), has('spfTooMany') && L('10 sorguyu aşan kayıt bozuk sayılır, denetim kalır. Kullanılmayan include satırlarını çıkar.', 'A record above 10 lookups counts as broken and the check fails. Remove includes nobody uses.'), has('spfOpen') && L('"+all" herkesin bu alan adıyla göndermesine izin verir. "-all" veya "~all" olmalı.', '"+all" lets anyone send for this domain. It should be "-all" or "~all".'), ABOUT().spf], facts: [[L('Sorgu sayısı', 'Lookups'), `${num(d.spfLookups)} / 10`]], code: d.spf });
  const POLICY = { none: L('Yalnızca izleniyor', 'Watching only'), quarantine: L('Şüpheliler spama gidiyor', 'Suspicious mail goes to spam'), reject: L('Sahteler reddediliyor', 'Fakes are rejected') };
  rows.push(has('dmarcMissing') ? { mark: 'bad', name: 'DMARC', value: L('Kayıt yok', 'No record'), text: [L('Alıcılar bu alan adından gelen sahte iletilere ne yapacağını bilmiyor. Gmail ve Outlook çok ileti gönderenlerden bu kaydı istiyor.', 'Receivers do not know what to do with fakes of this domain. Gmail and Outlook require this record from large senders.')] }
    : { mark: has('dmarcBroken') ? 'bad' : has('dmarcWatching') ? 'warn' : 'ok', name: 'DMARC', value: POLICY[d.policy] ?? L('Kayıt bozuk', 'The record is broken'), text: [has('dmarcWatching') && L('p=none yalnızca rapor ister, sahte iletileri durdurmaz. Raporlar temizse quarantine veya reject yap.', 'p=none only asks for reports and stops nothing. Once the reports look clean, use quarantine or reject.'), ABOUT().dmarc], code: d.dmarc });
  rows.push(!d.selector ? { mark: 'info', name: 'DKIM', value: L('Anahtar adı gerekiyor', 'Needs a selector'), text: [L('DKIM anahtarı, adı bilinmeden bulunamaz. Bu alan adından gelen bir iletiyi açıp oradan "Alan adını denetle" dersen ad kendiliğinden kullanılır.', 'A DKIM key cannot be found without its name. Open a message from this domain and choose "Check the domain" there; the name is then used for you.')] }
    : { mark: d.dkim && !has('dkimRevoked') ? 'ok' : 'bad', name: 'DKIM', value: has('dkimMissing') ? L('Anahtar bulunamadı', 'No key found') : has('dkimRevoked') ? L('Anahtar iptal edilmiş', 'The key was revoked') : L('Anahtar yayında', 'The key is published'), text: [ABOUT().dkim], facts: [[L('Anahtar adı', 'Selector'), d.selector]], code: d.dkim });
  rows.push({ mark: 'info', name: L('Posta sunucusu', 'Mail server'), value: d.receivesMail ? L('E-posta alıyor', 'Receives mail') : L('E-posta almıyor', 'Does not receive mail'), text: [!d.receivesMail && L('MX kaydı yok. Bu adrese yanıt yazılamayabilir.', 'There is no MX record. Replies to this domain may not arrive.')] });
  return { title: d.domain, rows };
}

function reports(r) {
  const failed = r.messages - r.passed;
  const rows = [{ mark: failed ? 'warn' : 'ok', name: L('Özet', 'Summary'), value: failed ? L(`${num(r.messages)} iletiden ${num(failed)} tanesi kaldı`, `${num(failed)} of ${num(r.messages)} messages failed`) : L(`${num(r.messages)} iletinin hepsi geçti`, `All ${num(r.messages)} messages passed`),
    text: [failed > 0 && L('Aşağıda önce sorunlu sunucular var. Tanıdığın bir sunucuysa SPF veya DKIM ayarını düzelt. Tanımıyorsan birisi adını kullanıyor olabilir.', 'Servers with problems come first. If you know the server, correct its SPF or DKIM. If not, someone may be using your name.')],
    facts: [[L('Raporu gönderenler', 'Reported by'), r.reporters.join(', ')], r.from && [L('Dönem', 'Period'), `${dateTime(r.from)} – ${dateTime(r.to)}`], r.unreadable.length && [L('Okunamayan dosyalar', 'Files that could not be read'), r.unreadable.join(', ')]] }];
  for (const s of r.sources) { const bad = s.messages - s.passed; rows.push({ mark: bad ? s.passed ? 'warn' : 'bad' : 'ok', name: s.address, value: bad ? L(`${num(s.messages)} ileti, ${num(bad)} tanesi kaldı`, `${num(s.messages)} messages, ${num(bad)} failed`) : L(`${num(s.messages)} ileti`, `${num(s.messages)} messages`), facts: [[L('Görünen gönderen', 'Shown sender'), s.domain], [L('İleti', 'Messages'), num(s.messages)], [L('Geçen', 'Passed'), num(s.passed)], [L('Durdurulan', 'Stopped'), num(s.stopped)], ['SPF', s.spfDomains.join(', ') || '–'], ['DKIM', s.dkimDomains.join(', ') || '–']] }); }
  return { title: L('DMARC raporları', 'DMARC reports'), rows };
}

export function mail(root, tools) {
  const text = el('textarea', { spellcheck: false, 'aria-label': L('E-posta başlığı', 'Mail header'), placeholder: 'Received: from …\nAuthentication-Results: …\nFrom: …' });
  const list = split({
    label: L('Sonuçlar', 'Results'), empty: '',
    row: r => { const [g, c] = MARK[r.mark], i = icon(g); i.classList.add(c); return [i, el('span', r.name), el('span' + (r.mark === 'ok' || r.mark === 'info' ? '.q' : ''), { title: r.value }, r.value)]; },
    detail: r => !r ? [] : [el('h1', r.value), (r.text ?? []).filter(Boolean).map(t => el('p', t)), r.facts && facts(r.facts), r.code && el('code', r.code), shown.domain && foot(btn(L(`${shown.domain} adresini denetle`, `Check ${shown.domain}`), () => check(shown.domain, shown.selector)))].flat(),
  });
  const start = el('div.start', el('h1', L('Bu e-posta gerçekten ondan mı?', 'Did they really send this?')), el('p.q', L('E-postayı dosya olarak aç ya da başlığını yapıştır. Nereden geldiğini, nerede beklediğini ve gönderenin doğrulanıp doğrulanmadığını gösterir. İleti bilgisayarından çıkmaz.', 'Open the message as a file or paste its header. You see where it came from, where it waited and whether the sender was confirmed. The message stays on your computer.')), text,
    el('div.line', pri(L('İncele', 'Examine'), () => read({ text: text.value })), btn(L('Dosya aç', 'Open file'), open)), el('p.q', L('Gmail\'de: ileti menüsü, "Orijinali göster". Outlook\'ta: iletiyi sürükleyip masaüstüne bırak, çıkan dosyayı aç.', 'In Gmail: message menu, "Show original". In Outlook: drag the message to the desktop and open that file.')));
  const show = r => { shown = r; root.replaceChildren(r ? list.el : start); if (r) list.set(r.rows); };
  async function read(p) {
    const m = await call('mail.read', p);
    if (!m) throw new Error(L('Burada e-posta başlığı yok.', 'There is no mail header here.'));
    show(message(m));
  }
  async function open() { const [path] = await call('dialog.open', { kind: 'mail' }); if (path) await read({ path }); }
  const check = async (d, selector) => show(domain(await call('mail.domain', { domain: d, selector })));
  tools([cmd('\uE8E5', L('Dosya aç', 'Open file'), open), cmd('\uE77F', L('Başlık yapıştır', 'Paste header'), () => { show(null); text.focus(); }), cmd('\uE774', L('Alan adı denetle', 'Check a domain'), async () => {
    const d = await prompt({ title: L('Alan adı denetle', 'Check a domain'), text: L('E-postaların spama düşmemesi için gereken SPF ve DMARC kayıtlarına bakar.', 'Looks at the SPF and DMARC records that keep mail out of spam.'), placeholder: 'example.com', action: L('Denetle', 'Check') });
    if (d) await check(d);
  }), cmd('\uE9F9', L('DMARC raporu', 'DMARC report'), async () => { const paths = await call('dialog.open', { kind: 'dmarc', many: true }); if (paths.length) show(reports(await call('mail.dmarc', { paths }))); })]);
  show(shown);
}
