#!/bin/bash
# Gözcü — Mac kurulum ve güncelleme (Apple Silicon, macOS 14+). Terminal'e yapıştır:
#   curl -fsSL https://raw.githubusercontent.com/RelaxS1/gozcu-app/main/mac.sh | bash
# Son sürümü indirir, SHA-256 ve imzayı doğrular, /Applications/Gozcu.app olarak kurar ve açar.
set -euo pipefail

ana() {
  local repo="RelaxS1/gozcu-app" klasor="${GOZCU_HEDEF:-/Applications}" ac="${GOZCU_ACMA:-1}"
  if [ "$(uname -m)" != "arm64" ]; then echo "Gözcü Mac sürümü Apple Silicon (M1 ve sonrası) içindir."; exit 1; fi
  local os; os="$(sw_vers -productVersion)"
  if [ "${os%%.*}" -lt 14 ]; then echo "macOS 14 (Sonoma) ya da yenisi gerekir (bu Mac: $os)."; exit 1; fi

  GOZCU_TMP="$(mktemp -d)"
  trap 'rm -rf "${GOZCU_TMP:-}"' EXIT
  local tmp="$GOZCU_TMP"
  echo "Gözcü: son sürüm aranıyor…"
  curl -fsSL -H "Accept: application/vnd.github+json" -H "User-Agent: Gozcu-Kurulum" \
    "https://api.github.com/repos/$repo/releases/latest" -o "$tmp/surum.json"
  local surum adet i ad url="" ozet=""
  surum="$(plutil -extract tag_name raw -o - "$tmp/surum.json")"; surum="${surum#v}"
  adet="$(plutil -extract assets raw -o - "$tmp/surum.json")"
  for ((i = 0; i < adet; i++)); do
    ad="$(plutil -extract "assets.$i.name" raw -o - "$tmp/surum.json")"
    if [ "$ad" = "Gozcu-Mac-$surum.zip" ]; then
      url="$(plutil -extract "assets.$i.browser_download_url" raw -o - "$tmp/surum.json")"
      ozet="$(plutil -extract "assets.$i.digest" raw -o - "$tmp/surum.json" 2>/dev/null || true)"
    fi
  done
  if [ -z "$url" ]; then echo "Bu sürümde ($surum) Mac paketi henüz yok."; exit 1; fi
  if [[ ! "$ozet" =~ ^sha256:[[:xdigit:]]{64}$ ]]; then
    echo "Bu sürümde ($surum) Mac paketi için geçerli SHA-256 özeti yok."
    exit 1
  fi

  echo "Gözcü $surum indiriliyor…"
  curl -fL --progress-bar -H "User-Agent: Gozcu-Kurulum" -o "$tmp/gozcu.zip" "$url"
  local gercek; gercek="$(shasum -a 256 "$tmp/gozcu.zip" | cut -d' ' -f1)"
  if [ "$gercek" != "$(printf '%s' "${ozet#sha256:}" | tr 'A-F' 'a-f')" ]; then
    echo "İndirilen dosya bozuk (SHA-256 tutmadı); kurulmadı."
    exit 1
  fi
  ditto -x -k "$tmp/gozcu.zip" "$tmp/paket"
  codesign --verify --strict --deep "$tmp/paket/Gozcu.app" || { echo "Paket imzası geçersiz; kurulmadı."; exit 1; }

  # Yalnız bu klasördeki Gözcü kapatılır (başka yerden çalışan kopyaya dokunulmaz).
  pkill -f "$klasor/Gozcu.app/Contents/MacOS/Gozcu" 2>/dev/null && sleep 1 || true
  local sudo=""
  if [ ! -w "$klasor" ]; then sudo="sudo"; echo "$klasor klasörüne yazmak için Mac şifren istenecek."; fi
  $sudo rm -rf "$klasor/Gozcu.app"
  $sudo ditto "$tmp/paket/Gozcu.app" "$klasor/Gozcu.app"
  /System/Library/Frameworks/CoreServices.framework/Frameworks/LaunchServices.framework/Support/lsregister -f "$klasor/Gozcu.app" 2>/dev/null || true
  [ "$ac" = 1 ] && open "$klasor/Gozcu.app"
  echo "Gözcü $surum kuruldu: $klasor/Gozcu.app"
  echo "Menü çubuğunda simgesi var. Sohbet başlığını okuyabilmesi için: Gözcü → İzinler → Erişilebilirlik’i aç."
  echo "Yeni sürüm çıkınca Gözcü kendisi haber verir."
}

ana "$@"
