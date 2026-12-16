#!/usr/bin/env bash
# Gözcü.app paketini üretir: swift build (release) → elle bundle + Info.plist + ad-hoc imza.
# Bu Mac'te tam Xcode yok; xcodebuild kullanılmaz.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
APP="$ROOT/build/Gozcu.app"
SURUM="${GOZCU_MAC_VERSION:-$(tr -d " \n" < "$ROOT/VERSION")}"

SHA="$(git rev-parse --short HEAD 2>/dev/null || echo yok)"
if [ -n "$(git status --porcelain 2>/dev/null)" ]; then SHA="${SHA}+kirli"; fi

echo "→ derleniyor (release)"
swift build -c release --product Gozcu
# GOZCU_YARDIMCI: hazır Engelsiz Erişim yardımcısı (ör. önceki sürümün aynısı); yoksa ../RobloxAc'tan derlenir.
if [ -z "${GOZCU_YARDIMCI:-}" ]; then
  swift build --package-path "$ROOT/../RobloxAc" -c release --product RobloxAccessCLI
fi
BIN="$(swift build -c release --show-bin-path)/Gozcu"
[ -x "$BIN" ] || { echo "HATA: ikili bulunamadı: $BIN" >&2; exit 1; }

rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources" "$APP/Contents/Helpers"
cp "$BIN" "$APP/Contents/MacOS/Gozcu"
ROBLOX_BIN="${GOZCU_YARDIMCI:-$(swift build --package-path "$ROOT/../RobloxAc" -c release --show-bin-path)/RobloxAccessCLI}"
[ -x "$ROBLOX_BIN" ] || { echo "HATA: yardımcı bulunamadı: $ROBLOX_BIN" >&2; exit 1; }
cp "$ROBLOX_BIN" "$APP/Contents/Helpers/RobloxAccessCLI"
mkdir -p "$APP/Contents/Resources/RobloxAccess"
cp "$ROOT/../RobloxAc/spoofdpi.toml" "$APP/Contents/Resources/RobloxAccess/spoofdpi.toml"
# SwiftPM resource lookup in embedded modules uses the app Resources directory.
for resource in "$(dirname "$BIN")"/*.bundle; do
  [ -d "$resource" ] || continue
  ditto "$resource" "$APP/Contents/Resources/$(basename "$resource")"
done

echo "→ simge"
TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT
swift "$ROOT/scripts/ikon.swift" "$TMP/ikon.png" >/dev/null
mkdir "$TMP/AppIcon.iconset"
for s in 16 32 128 256 512; do
  sips -z "$s" "$s" "$TMP/ikon.png" --out "$TMP/AppIcon.iconset/icon_${s}x${s}.png" >/dev/null
  d=$((s * 2))
  sips -z "$d" "$d" "$TMP/ikon.png" --out "$TMP/AppIcon.iconset/icon_${s}x${s}@2x.png" >/dev/null
done
iconutil -c icns "$TMP/AppIcon.iconset" -o "$APP/Contents/Resources/AppIcon.icns"

cat > "$APP/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleIdentifier</key><string>com.sami.gozcu</string>
  <key>CFBundleName</key><string>Gözcü</string>
  <key>CFBundleDisplayName</key><string>Gözcü</string>
  <key>CFBundleExecutable</key><string>Gozcu</string>
  <key>CFBundleIconFile</key><string>AppIcon</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>${SURUM}</string>
  <key>CFBundleVersion</key><string>1</string>
  <key>GozcuKaynakSurumu</key><string>${SHA}</string>
  <key>CFBundleDevelopmentRegion</key><string>tr</string>
  <key>LSMinimumSystemVersion</key><string>14.0</string>
  <key>LSUIElement</key><true/>
  <key>LSApplicationCategoryType</key><string>public.app-category.utilities</string>
  <key>NSCameraUsageDescription</key><string>Seçtiğin SplitCam sanal kamera çıkışını Gözcü’de önizlemek için kamera izni gerekir.</string>
  <key>NSAppleEventsUsageDescription</key><string>Seçtiğiniz PDF belgelerini iCloud Notlar hesabınızdaki Gözcü klasörüne eklemek için izin gerekir.</string>
  <key>NSDesktopFolderUsageDescription</key><string>Masaüstünüzdeki dosyaları önizlemek ve seçtiğiniz konuma taşımak için erişim gerekir.</string>
  <key>NSScreenCaptureUsageDescription</key><string>Seçtiğiniz ekran bölgesindeki metni okuyup çeviri katmanında göstermek için ekran kaydı erişimi gerekir.</string>
  <key>CFBundleDocumentTypes</key><array><dict>
    <key>CFBundleTypeName</key><string>Video</string>
    <key>CFBundleTypeRole</key><string>Viewer</string>
    <key>LSHandlerRank</key><string>Alternate</string>
    <key>LSItemContentTypes</key><array><string>public.movie</string></array>
  </dict></array>
  <key>NSServices</key>
  <array><dict>
    <key>NSMenuItem</key><dict><key>default</key><string>Gözcü Araması</string></dict>
    <key>NSMessage</key><string>openSearch</string>
    <key>NSPortName</key><string>Gözcü</string>
    <key>NSKeyEquivalent</key><dict><key>default</key><string> </string></dict>
    <key>NSRequiredContext</key><dict/>
  </dict></array>
  <key>NSPrincipalClass</key><string>NSApplication</string>
  <key>NSHighResolutionCapable</key><true/>
  <key>NSHumanReadableCopyright</key><string>Gözcü</string>
</dict>
</plist>
PLIST

# Sabit bir kimlik kullan: ad-hoc imzada gereksinim cdhash'tir ve her derlemede değişir,
# macOS Erişilebilirlik iznini her kurulumda geçersiz kılar. "Gozcu Yerel" yerel sertifikası
# varsa onunla imzala; yoksa ad-hoc'a düş (GOZCU_SIGN_ID ile başka bir kimlik verilebilir).
SIGN_ID="${GOZCU_SIGN_ID:-Gozcu Yerel}"
if security find-identity -v -p codesigning | grep -q "\"$SIGN_ID\""; then
  echo "→ imzalanıyor ($SIGN_ID)"
  codesign --force --deep --sign "$SIGN_ID" "$APP" 2>&1
else
  echo "→ imzalanıyor (ad-hoc; '$SIGN_ID' kimliği yok)"
  codesign --force --deep --sign - "$APP" 2>&1
fi
codesign --verify --strict "$APP"
echo "tamam: $APP  (sürüm ${SURUM}, kaynak ${SHA})"
