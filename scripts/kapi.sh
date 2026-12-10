#!/usr/bin/env bash
# Kalite kapısı: derleme + birim/canlı testler + gerçek launchd uçtan uca + arayüz akışı.
# Ağsız ve ücretsiz. Görünür pencere açmaz (kart ve masa sınamaları saydama yakın pencere kullanır), fare/klavye taklit etmez,
# parola penceresi çıkarmaz. Masa sınaması gerçek Ferdium'a/Safari'ye dokunmaz; kendi sahte Ferdium'unu yan ekranda dener.
set -euo pipefail
cd "$(cd "$(dirname "$0")/.." && pwd)"

echo "== 1/4 derleme =="
swift build 2>&1 | tail -3

echo "== 2/4 çekirdek testler + canlı launchd =="
swift run GozcuTests --canli 2>&1 | grep -vE '^\[|^Building|^Build '
../OtoTiklayici/Tests/repeater_regression.sh
../RobloxAc/.build/debug/RobloxAccessChecks 2>/dev/null || swift run --package-path ../RobloxAc RobloxAccessChecks

echo "== 3/4 arayüz akışı (gerçek süreçler) =="
"$(swift build --show-bin-path)/Gozcu" --akis-sinamasi | grep -E '✗|GEÇTİ|KALDI|^•'
echo "-- hata raporları (yerel sahte sunucu; gerçek sunucuya yazmaz) --"
GOZCU_RAPOR_ADRESI=kapali "$(swift build --show-bin-path)/Gozcu" --rapor-sinama
echo "-- müşteri kartı yeri (gerçek panel, görünmez) --"
"$(swift build --show-bin-path)/Gozcu" --kart-yeri-sinama
echo "-- Ferdium Masası (sahte Ferdium, gerçek pencereler) --"
"$(swift build --show-bin-path)/Gozcu" --masa-sinama | grep -E '✗|GEÇTİ|KALDI'

echo "== 4/4 temizlik denetimi =="
if launchctl list | grep -q 'com.sami.gozcu.sinama'; then
  echo "HATA: test ajanı launchd'de kaldı" >&2
  exit 1
fi
if pgrep -fl '/bin/sleep 600' >/dev/null 2>&1; then
  echo "HATA: test kurbanı süreç kaldı" >&2
  exit 1
fi
echo "temiz: test ajanı ve kurban süreç kalmadı"
echo "KAPI GEÇTİ"
