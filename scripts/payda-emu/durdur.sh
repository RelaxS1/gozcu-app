#!/usr/bin/env bash
# baslat.sh'ın açtığı Payda emülatörünü kapatır (yalnız kendi başlattığımız süreç ağacı).
set -uo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
PIDF="$HERE/emu.pid"
if [ ! -f "$PIDF" ]; then echo "Kayıtlı emülatör yok."; exit 0; fi
PID="$(cat "$PIDF")"
if kill -0 "$PID" 2>/dev/null; then
  kill -INT "$PID" 2>/dev/null
  for _ in $(seq 1 30); do kill -0 "$PID" 2>/dev/null || break; sleep 1; done
  kill -0 "$PID" 2>/dev/null && { kill -TERM "$PID" 2>/dev/null; sleep 2; }
fi
rm -f "$PIDF"
# Yedek: kayıtlı pid tutmadıysa, YALNIZ bizim komut satırımızla (`emulators:start … demo-payda`)
# çalışan firebase süreçlerini kapat. Başka emülatörlere (ör. Payda testleri) dokunulmaz.
for kalan in $(pgrep -f "firebase emulators:start --only auth,firestore,functions --project ${PAYDA_EMU_PROJE:-demo-payda}" || true); do
  kill -INT "$kalan" 2>/dev/null
  for _ in $(seq 1 30); do kill -0 "$kalan" 2>/dev/null || break; sleep 1; done
done
# Emülatörün Java/Node alt süreçleri portları tutuyorsa raporla (öldürmeden önce sahibini göster).
for p in 8080 5001 9099; do
  if lsof -nP -iTCP:"$p" -sTCP:LISTEN >/dev/null 2>&1; then
    echo "UYARI: port $p hâlâ dolu:"; lsof -nP -iTCP:"$p" -sTCP:LISTEN | head -2
  fi
done
echo "Payda emülatörü kapatıldı."
