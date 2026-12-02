// Payda emülatörüne Gözcü için örnek veri kurar (bağımlılıksız: yalnız fetch).
//
// GÜVENLİK: Yalnız 127.0.0.1 emülatör uçlarına konuşur; proje kimliği `demo-payda`
// (Firebase demo- projeleri hiçbir üretim servisine bağlanmaz). Başlangıçta 127.0.0.1
// dışı bir adres görürse durur.
//
// TEKRAR ÇALIŞTIRILABİLİR: her koşuda emülatördeki auth + firestore verisini SİLER ve
// sıfırdan kurar (yalnız emülatör; deterministik sonuç). Çıktı: tohum.json
//
// Kullanım: node scripts/payda-emu/tohum.mjs   (önce scripts/payda-emu/baslat.sh)
import { writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const HERE = dirname(fileURLToPath(import.meta.url));
const PROJE = process.env.PAYDA_EMU_PROJE || "demo-payda";
const BOLGE = "europe-west1";
const AUTH = "http://127.0.0.1:9099";
const FS = "http://127.0.0.1:8080";
const FN = "http://127.0.0.1:5001";
const API_KEY = "gozcu-emulator-key"; // emülatör anahtarı denetlemez; herhangi bir değer
const EPOSTA = "demo@gozcu.test";
const SIFRE = "Gozcu-Demo-2026";

for (const u of [AUTH, FS, FN]) {
  if (!u.startsWith("http://127.0.0.1:")) throw new Error("Emülatör dışı adres reddedildi: " + u);
}

async function json(url, opt = {}) {
  const r = await fetch(url, opt);
  const t = await r.text();
  let b = null;
  try { b = t ? JSON.parse(t) : null; } catch { b = t; }
  if (!r.ok) throw new Error(`${opt.method || "GET"} ${url} → ${r.status} ${typeof b === "string" ? b : JSON.stringify(b)}`);
  return b;
}

// 1) Emülatör verisini temizle (yalnız emülatör uçları).
await json(`${FS}/emulator/v1/projects/${PROJE}/databases/(default)/documents`, { method: "DELETE" });
await json(`${AUTH}/emulator/v1/projects/${PROJE}/accounts`, { method: "DELETE" });

// 2) Kullanıcı: kayıt → e-postayı doğrulanmış yap → yeniden giriş (doğrulanmış token).
const kayit = await json(`${AUTH}/identitytoolkit.googleapis.com/v1/accounts:signUp?key=${API_KEY}`, {
  method: "POST", headers: { "content-type": "application/json" },
  body: JSON.stringify({ email: EPOSTA, password: SIFRE, returnSecureToken: true }),
});
await json(`${AUTH}/identitytoolkit.googleapis.com/v1/projects/${PROJE}/accounts:update`, {
  method: "POST", headers: { "content-type": "application/json", authorization: "Bearer owner" },
  body: JSON.stringify({ localId: kayit.localId, emailVerified: true }),
});
const giris = await json(`${AUTH}/identitytoolkit.googleapis.com/v1/accounts:signInWithPassword?key=${API_KEY}`, {
  method: "POST", headers: { "content-type": "application/json" },
  body: JSON.stringify({ email: EPOSTA, password: SIFRE, returnSecureToken: true }),
});
const token = giris.idToken;

async function cagir(ad, data) {
  const r = await fetch(`${FN}/${PROJE}/${BOLGE}/${ad}`, {
    method: "POST", headers: { "content-type": "application/json", authorization: `Bearer ${token}` },
    body: JSON.stringify({ data }),
  });
  const b = await r.json();
  if (b.error) throw new Error(`${ad}: ${b.error.status} ${b.error.message}`);
  return b.result;
}

// 3) Proje + hesaplar + bankalar + listeler.
const { pid } = await cagir("createProject", { name: "Gözcü Demo" });
await cagir("setShared", { pid, op: "addAccount", payload: { name: "Lara" } });
await cagir("setShared", { pid, op: "addAccount", payload: { name: "Mia" } });
await cagir("setShared", { pid, op: "delAccount", payload: { name: "#1 Hesap" } });
await cagir("setFinance", { pid, op: "bankerAdd", payload: { name: "Ziraat", pct: 5 } });
await cagir("setFinance", { pid, op: "bankerAdd", payload: { name: "Akbank", pct: 3 } });
await cagir("setShared", { pid, op: "setSaleCats", payload: { cats: ["Sohbet", "Video", "Resim"] } });
await cagir("setShared", { pid, op: "setTones", payload: { tones: ["Samimi", "Resmi", "Arkadaşça"] } });
await cagir("setShared", { pid, op: "setFiyatBasliklari", payload: { basliklar: ["Fiyat listesi 2026"] } });
await cagir("setShared", { pid, op: "setSnippets", payload: { snippets: {
  Fiyatlar: [{ title: "Fiyat listesi 2026", body: "6 videos und 10 bilder 50.-\n12 videos und 25 bilder 70.-\nSexchat 60min 85.-" }],
  Bankalar: [{ title: "Ziraat IBAN", body: "Ziraat Bankası · TR00 0000 0000 0000 0000 0000 00" },
             { title: "Akbank IBAN", body: "Akbank · TR11 1111 1111 1111 1111 1111 11" }],
} } });

// 4) Örnek müşteri: Lara hesabından satış + Mia hesabından görüşme.
const MUSTERI = "+41791234567";
const satis = await cagir("addTxn", { pid, type: "sale", clientTxnId: "tohum-satis-1", data: {
  amount: 55, cur: "CHF", rateTry: 46, acc: "Lara", cat: "Sohbet", tone: "Samimi",
  platform: "Ziraat", fiyatListesi: "Fiyat listesi 2026", customerPhone: MUSTERI, note: "tohum satışı",
} });
const gorusme = await cagir("logTouch", { pid, phone: MUSTERI, acc: "Mia", want: "video", bankSeen: true,
  bank: "Akbank", fiyatListesi: "Göstermedim", outcome: "refused" });

const cikti = {
  not: "YALNIZ EMÜLATÖR — demo-payda, gerçek Payda verisi değil",
  projectId: PROJE, region: BOLGE, apiKey: API_KEY, pid,
  email: EPOSTA, password: SIFRE, uid: kayit.localId,
  musteri: { phone: MUSTERI, docId: MUSTERI.replace(/\D/g, "") },
  endpoints: {
    signIn: `${AUTH}/identitytoolkit.googleapis.com/v1/accounts:signInWithPassword?key=${API_KEY}`,
    refresh: `${AUTH}/securetoken.googleapis.com/v1/token?key=${API_KEY}`,
    firestore: `${FS}/v1/projects/${PROJE}/databases/(default)/documents`,
    functions: `${FN}/${PROJE}/${BOLGE}`,
  },
  tohumSonuclari: { satis, gorusme },
};
writeFileSync(join(HERE, "tohum.json"), JSON.stringify(cikti, null, 2) + "\n");
console.log(JSON.stringify(cikti, null, 2));
