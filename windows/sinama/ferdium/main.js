// YALNIZ SINAMA: Ferdium'un çok hesaplı yapısının kopyası. Tek pencere; her WhatsApp hesabı ayrı <webview> (ayrı oturum);
// gizli hesaplar silinmez, Ferdium'daki gibi AYNI konumda z-index ile altta durur (ferdium-app services.scss).
// Gözcü'nün Windows okuyucusu bununla sınanır (Gozcu.exe --self-test, GOZCU_SINAMA_FERDIUM). Ağ yok, gerçek veri yok.
const { app, BrowserWindow } = require('electron');
const path = require('path');
const fs = require('fs');

const value = name => {
  const hit = process.argv.find(a => a.startsWith(`--${name}=`));
  return hit ? hit.slice(name.length + 3).replace(/^"|"$/g, '') : '';
};

// Telegram Web'in ADRESİ sınanır (açık kişi adresten okunuyor): web.telegram.org istekleri ağa çıkmaz, yerel sayfayla yanıtlanır.
app.on('session-created', s => s.protocol.handle('https', request => new URL(request.url).host === 'web.telegram.org'
  ? new Response(fs.readFileSync(path.join(__dirname, 'telegram.html')), { headers: { 'content-type': 'text/html; charset=utf-8' } })
  : new Response('', { status: 404 })));

app.whenReady().then(() => {
  // Gerçek Ferdium'da Windows, ekran okuyucu/UI Automation istemcisi görünce erişilebilirliği kendisi açar;
  // sınama makinesinde bu kendiliğinden olmayabilir.
  app.setAccessibilitySupportEnabled(true);
  const win = new BrowserWindow({
    x: 0, y: 0, width: 1280, height: 820, autoHideMenuBar: true, backgroundColor: '#1e1e1e',
    webPreferences: { webviewTag: true, nodeIntegration: true, contextIsolation: false },
  });
  win.removeMenu();
  win.loadFile(path.join(__dirname, 'index.html'), { query: { sayfa: value('sayfa'), komut: value('komut') } });
});
app.on('window-all-closed', () => app.quit());
