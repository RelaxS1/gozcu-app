/// Ferdium'un Telegram servisine konan `user.js`. Aynı dosya: windows/Gozcu.Core/ferdium-telegram.js (GozcuTests ikisini karşılaştırır).
public enum FerdiumTelegramScript {
    public static let text = #"""
// Gozcu: Ferdium Telegram bildirimi, surum 2. Bu dosyayi Gozcu yazar; elle degistirme, Gozcu geri yazar.
// Telegram Web'in A surumu bildirimi service worker'a gosterttiriyor; Ferdium orayi goremiyor (ferdium-app#2521).
// Istek sayfada yakalanir ve Ferdium'un calisan bildirim yoluna verilir. K surumu zaten o yolu kullanir, ona dokunulmaz.
// K surumunde ayrica sohbet listesindeki kisilerin kullanici adi satirin sinifina yazilir: Gozcu, Payda etiketini oradan bilir.
const fixNotifications = true;
module.exports = (config, Ferdium) => {
  const page = () => {
    if (window.ferdiumTelegramNotify || !window.ServiceWorker) return;
    window.ferdiumTelegramNotify = true;
    const send = ServiceWorker.prototype.postMessage;
    const reply = data => navigator.serviceWorker.dispatchEvent(new MessageEvent('message', { data }));
    ServiceWorker.prototype.postMessage = function (message, ...rest) {
      if (!message || message.type !== 'showMessageNotification' || !message.payload) return send.call(this, message, ...rest);
      const { payload } = message;
      const id = crypto.randomUUID();
      const notification = new Notification(payload.title, { body: payload.body, icon: payload.icon, silent: true });
      notification.onclick = () => reply({ type: 'openPushNotification', payload: { ...payload, id, clickedAt: Date.now() } });
      if (!payload.isSilent && payload.kind !== 'reaction') reply({ type: 'playNotificationSound', payload: { id } });
    };
  };
  const list = () => {
    if (window.gozcuTelegramList || !location.pathname.startsWith('/k')) return;
    window.gozcuTelegramList = true;
    const known = new Map();
    // '' = musteri olamaz (bot, Kayitli Mesajlar, silinmis hesap); undefined = henuz bilinmiyor, yeniden sorulur.
    const ask = async peer => {
      const { appUsersManager, appPeersManager } = window.rootScope.managers;
      const user = await appUsersManager.getUser(peer);
      if (!user || user._ !== 'user') return undefined;
      const flags = user.pFlags || {};
      if (flags.bot || flags.self || flags.support || flags.deleted) return '';
      const name = await appPeersManager.getPeerUsername(peer);
      if (!name && flags.min) return undefined;
      return `gozcu-tg-${peer}-${name ? '@' + name : 'yok'}`;
    };
    const mark = () => {
      if (document.hidden || !window.rootScope?.managers) return;
      for (const row of document.querySelectorAll('a.chatlist-chat[data-peer-id]')) {
        const peer = Number(row.dataset.peerId);
        const entry = known.get(peer);
        const wanted = entry?.value || '';
        for (const name of [...row.classList]) if (name.startsWith('gozcu-tg-') && name !== wanted) row.classList.remove(name);
        if (wanted && !row.classList.contains(wanted)) row.classList.add(wanted);
        if (!(peer > 0) || entry && (entry.asking || Date.now() < entry.until)) continue;
        const next = { value: entry?.value, asking: true, until: 0 };
        known.set(peer, next);
        ask(peer).catch(() => undefined).then(value => {
          known.set(peer, { value: value ?? next.value, until: Date.now() + (value === undefined ? 5000 : 600000) });
        });
      }
    };
    setInterval(mark, 1000);
  };
  const inject = part => require('electron').ipcRenderer.sendToHost('inject-js-unsafe', `(${part})();`);
  inject(list);
  if (!fixNotifications) return;
  inject(page);

  // A surumunde okunmamis sayisinin yeri degisti; Ferdium'un tarifi hep 0 sayiyor.
  const recipe = Ferdium.recipe;
  if (!recipe || !location.pathname.startsWith('/a')) return;
  const setBadge = recipe.setBadge.bind(recipe);
  recipe.setBadge = (direct = 0, indirect = 0) => {
    if (direct || indirect) return setBadge(direct, indirect);
    const counts = { private: 0, group: 0 };
    for (const chat of document.querySelectorAll('.chat-list .ListItem.private, .chat-list .ListItem.group')) {
      const badge = chat.querySelector('.subtitle .chat-badge-transition');
      if (!badge || chat.querySelector('.info-row .icon-muted')) continue;
      counts[chat.classList.contains('private') ? 'private' : 'group'] += recipe.safeParseInt(badge.textContent);
    }
    return setBadge(counts.private, counts.group);
  };
};

"""#
}
