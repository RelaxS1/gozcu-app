#!/usr/bin/env bash
# Payda yerel emülatörünü (auth + firestore + functions) arka planda başlatır.
#
# GÜVENLİK: proje kimliği bilerek `demo-payda`. Firebase, `demo-` önekli projelerde
# hiçbir üretim servisine (yönetim API'si dahil) bağlanmaz; yani bu betik canlı Payda'ya
# tek bir istek bile atamaz. Payda'nın kendi kodu proje kimliğine bağlı değil
# (functions/ içinde yalnız sosyal dönüş adresi geçiyor, emülatörde kullanılmıyor).
#
# Payda deposuna YAZMAZ: emülatör günlükleri Payda'nın .gitignore'undaki *-debug.log
# kalıbına düşer; kendi çıktımız bu klasördeki emu.log'a gider.
#
# Kullanım: scripts/payda-emu/baslat.sh      (hazır olunca portları yazar)
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
PAYDA="${PAYDA_DIR:-/Volumes/Depolama/Profiller/Claude/Payda}"
PROJE="${PAYDA_EMU_PROJE:-demo-payda}"
LOG="$HERE/emu.log"
PIDF="$HERE/emu.pid"

# Payda'nın test düzeniyle aynı araçlar (tests/run.sh): Homebrew OpenJDK, varsa Node 22.
export PATH="/opt/homebrew/opt/openjdk/bin:$PATH"
if [ -d /opt/homebrew/opt/node@22/bin ]; then export PATH="/opt/homebrew/opt/node@22/bin:$PATH"; fi
command -v java >/dev/null && java -version >/dev/null 2>&1 || { echo "HATA: Java yok (brew install openjdk)"; exit 1; }
command -v firebase >/dev/null || { echo "HATA: firebase-tools yok (npm i -g firebase-tools)"; exit 1; }
[ -f "$PAYDA/firebase.json" ] || { echo "HATA: Payda bulunamadı: $PAYDA"; exit 1; }

if [ -f "$PIDF" ] && kill -0 "$(cat "$PIDF")" 2>/dev/null; then
  echo "Emülatör zaten çalışıyor (pid $(cat "$PIDF"))."
else
  for p in 8080 5001 9099; do
    if lsof -nP -iTCP:"$p" -sTCP:LISTEN >/dev/null 2>&1; then
      echo "HATA: port $p dolu — başka bir emülatör açık (Payda testleri?). Kapatıp yeniden deneyin."
      lsof -nP -iTCP:"$p" -sTCP:LISTEN | head -3
      exit 1
    fi
  done
  : > "$LOG"
  # `exec`: alt kabuk firebase sürecine dönüşür, kaydedilen pid gerçek emülatör sürecidir
  # (durdur.sh ona SIGINT gönderir; firebase kendi Java/Node alt süreçlerini kapatır).
  ( cd "$PAYDA" && exec nohup firebase emulators:start --only auth,firestore,functions --project "$PROJE" >> "$LOG" 2>&1 ) &
  echo $! > "$PIDF"
fi

# Hazır olana kadar bekle (en çok 150 sn).
for _ in $(seq 1 150); do
  if grep -q "All emulators ready" "$LOG" 2>/dev/null; then break; fi
  if ! kill -0 "$(cat "$PIDF")" 2>/dev/null; then echo "HATA: emülatör kapandı:"; tail -20 "$LOG"; exit 1; fi
  sleep 1
done
grep -q "All emulators ready" "$LOG" || { echo "HATA: 150 sn içinde hazır olmadı:"; tail -20 "$LOG"; exit 1; }
# Fonksiyonların yüklendiğini de bekle (addTxn uç adresi günlükte görünür).
for _ in $(seq 1 60); do grep -q "europe-west1-addTxn\|europe-west1/addTxn" "$LOG" && break; sleep 1; done

cat <<OUT
Payda emülatörü hazır (proje: $PROJE)
  auth      http://127.0.0.1:9099
  firestore http://127.0.0.1:8080
  functions http://127.0.0.1:5001/$PROJE/europe-west1/<uç>
  pid $(cat "$PIDF") · günlük: $LOG
OUT
