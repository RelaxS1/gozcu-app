/// Ferdium'un Telegram servisine konan `user.js`. Aynı dosya: windows/Gozcu.Core/ferdium-telegram.js (GozcuTests ikisini karşılaştırır).
public enum FerdiumTelegramScript {
    public static let text = #"""
// Gozcu: Ferdium Telegram bildirimi, surum 1. Bu dosyayi Gozcu yazar; elle degistirme, Gozcu geri yazar.
// Telegram Web'in A surumu bildirimi service worker'a gosterttiriyor; Ferdium orayi goremiyor (ferdium-app#2521).
// Istek sayfada yakalanir ve Ferdium'un calisan bildirim yoluna verilir. K surumu zaten o yolu kullanir, ona dokunulmaz.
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
  require('electron').ipcRenderer.sendToHost('inject-js-unsafe', `(${page})();`);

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
