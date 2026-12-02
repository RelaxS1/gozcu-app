#!/usr/bin/env bash
# Gözcü'yü /Applications'a kurar ve başlatır. Kaldırmak için: scripts/kur.sh --kaldir
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
HEDEF="/Applications/Gozcu.app"
BASLAT=1
ARKA_PLAN=0
if [ "${1:-}" = "--baslatma" ]; then BASLAT=0; shift; fi
if [ "${1:-}" = "--arka-planda" ]; then ARKA_PLAN=1; shift; fi

if [ "${1:-}" = "--kaldir" ]; then
  pkill -x Gozcu 2>/dev/null || true
  /System/Library/Frameworks/CoreServices.framework/Frameworks/LaunchServices.framework/Support/lsregister -u "$HEDEF" 2>/dev/null || true
  rm -rf "$HEDEF"
  /System/Library/CoreServices/pbs -update
  echo "Gözcü kaldırıldı. Onay/geri alma kayıtları şurada durur (istersen sil):"
  echo "  ~/Library/Application Support/Gozcu"
  exit 0
fi

[ -d "$ROOT/build/Gozcu.app" ] || "$ROOT/scripts/build_app.sh"
pkill -x Gozcu 2>/dev/null || true
sleep 0.5
rm -rf "$HEDEF"
ditto "$ROOT/build/Gozcu.app" "$HEDEF"
codesign --verify --strict "$HEDEF"
# Ad-hoc imzada gereksinim cdhash'tir: her kurulumda değişir ve macOS Erişilebilirlik iznini sessizce
# geçersiz sayar (listede "açık" görünür ama OtoTıklayıcı, Hazır Yanıtlar ve ⌃V çalışmaz).
if codesign -d -r- "$HEDEF" 2>&1 | grep -q 'designated => cdhash'; then
  echo "UYARI: Gözcü ad-hoc imzalandı. Erişilebilirlik izni bu kurulumda geçersiz olacak."
  echo "       'Gozcu Yerel' kod imzalama sertifikası anahtarlıkta olmalı (scripts/build_app.sh onu kullanır)."
  echo "       Geçici çözüm: Sistem Ayarları → Erişilebilirlik'te Gözcü'yü kaldırıp yeniden ekle."
fi
/System/Library/Frameworks/CoreServices.framework/Frameworks/LaunchServices.framework/Support/lsregister -f "$HEDEF"
/System/Library/CoreServices/pbs -update
if [ "$BASLAT" = 1 ]; then
  if [ "$ARKA_PLAN" = 1 ]; then
    open -g "$HEDEF" --args --arka-planda "$@"
  else
    open "$HEDEF" --args "$@"
  fi
  echo "kuruldu ve başlatıldı: $HEDEF"
else
  echo "kuruldu: $HEDEF"
fi
