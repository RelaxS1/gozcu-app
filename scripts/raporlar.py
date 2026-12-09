#!/usr/bin/env python3
"""Gözcü raporları: oku, özetle, tanı iste, temizle.

Okuma firebase CLI ile yapılır (geliştiricinin oturumu; istemciler raporları okuyamaz).
Protokol: raporlar/PROTOKOL.md

  scripts/raporlar.py                       son 24 saatin özeti (cihazlar, sorunlar)
  scripts/raporlar.py ozet --saat 72
  scripts/raporlar.py liste --saat 6 --tur hata --cihaz MASAUSTU --platform windows --surum 3.4
  scripts/raporlar.py goster <id>           tek raporun tamamı (iz ve ek dahil)
  scripts/raporlar.py cek --cihaz MASAUSTU  o cihazdan şimdi tam tanı iste ve bekle (--hepsi: tüm cihazlar)
  scripts/raporlar.py temizle --gun 60      eski raporları sil
"""
import argparse
import collections
import datetime as dt
import json
import secrets
import subprocess
import sys
import time

PROJE = "gozcu-raporlar"
CI_CIHAZ = ("runnervm", "fv-az")  # GitHub makineleri: özette ayrı tutulur


def firebase(*args, veri=None):
    komut = ["firebase", *args, "--project", PROJE]
    if veri is not None:
        komut += ["--data", json.dumps(veri, ensure_ascii=False), "--force"]
    sonuc = subprocess.run(komut, capture_output=True, text=True)
    if sonuc.returncode != 0:
        sys.exit(f"firebase hata verdi: {' '.join(args)}\n{sonuc.stderr.strip() or sonuc.stdout.strip()}")
    return sonuc.stdout


def raporlar(saat=None, baslangic_ms=None):
    if baslangic_ms is None:
        baslangic_ms = int((time.time() - (saat or 24) * 3600) * 1000)
    cikti = firebase("database:get", "/raporlar", "--order-by", "zaman", "--start-at", str(baslangic_ms))
    veri = json.loads(cikti or "null") or {}
    liste = [dict(r, id=k) for k, r in veri.items() if isinstance(r, dict)]
    liste.sort(key=lambda r: r.get("zaman", 0))
    return liste


def saat_yaz(ms):
    return dt.datetime.fromtimestamp(ms / 1000).strftime("%d.%m %H:%M:%S") if ms else "?"


def ci_mi(r):
    return str(r.get("cihaz", "")).startswith(CI_CIHAZ) or str(r.get("surum", "")).endswith("-sinama")


def suz(liste, a):
    sonuc = []
    for r in liste:
        if getattr(a, "tur", None) and r.get("tur") != a.tur:
            continue
        if getattr(a, "cihaz", None) and a.cihaz.lower() not in str(r.get("cihaz", "")).lower() and not str(r.get("kurulum", "")).startswith(a.cihaz):
            continue
        if getattr(a, "platform", None) and r.get("platform") != a.platform:
            continue
        if getattr(a, "surum", None) and not str(r.get("surum", "")).startswith(a.surum):
            continue
        if not getattr(a, "ci", False) and ci_mi(r):
            continue
        sonuc.append(r)
    return sonuc


def satir(r):
    sayi = f" ×{r['sayi']}" if r.get("sayi", 0) > 1 else ""
    return (f"{saat_yaz(r.get('zaman'))}  {r.get('tur', '?'):6} {r.get('platform', '?'):7} {r.get('surum', '?'):18} "
            f"{str(r.get('cihaz', '?'))[:18]:18} {r.get('ozet', '')[:110]}{sayi}   [{r['id']}]")


def ozet(a):
    liste = suz(raporlar(a.saat), a)
    print(f"Son {a.saat} saat: {len(liste)} rapor" + ("" if a.ci else " (CI makineleri hariç; --ci ile dahil)"))
    cihazlar = {}
    for r in liste:
        c = cihazlar.setdefault(r.get("kurulum", "?"), {"cihaz": r.get("cihaz", "?"), "platform": r.get("platform"), "sayac": collections.Counter()})
        c.update(surum=r.get("surum"), son=r.get("zaman"), os=r.get("os", c.get("os", "")))
        c["sayac"][r.get("tur")] += 1
    print("\nCihazlar:")
    for k, c in sorted(cihazlar.items(), key=lambda x: -(x[1].get("son") or 0)):
        sayac = ", ".join(f"{t} {n}" for t, n in c["sayac"].most_common())
        print(f"  {c['cihaz'][:22]:22} {c['platform'] or '?':7} {c.get('surum') or '?':18} son {saat_yaz(c.get('son'))}  ({sayac})  kurulum {k[:8]}")
    sorunlar = [r for r in liste if r.get("tur") in ("cokme", "hata", "eksik")]
    gruplar = collections.OrderedDict()
    for r in sorunlar:
        g = gruplar.setdefault((r.get("tur"), r.get("imza") or r.get("ozet")), {"adet": 0, "cihaz": set(), "son": r})
        g["adet"] += max(1, r.get("sayi", 1))
        g["cihaz"].add(r.get("cihaz", "?"))
        g["son"] = r
    print("\nSorunlar (imzaya göre, en çok görülen önce):" if gruplar else "\nSorun yok.")
    for (tur, imza), g in sorted(gruplar.items(), key=lambda x: -x[1]["adet"]):
        r = g["son"]
        print(f"  {tur:6} ×{g['adet']:<4} {', '.join(sorted(g['cihaz']))[:30]:30} {str(imza)[:90]}")
        print(f"         son: {saat_yaz(r.get('zaman'))} {r.get('surum')} → scripts/raporlar.py goster {r['id']}")


def liste_komutu(a):
    for r in suz(raporlar(a.saat), a):
        print(satir(r))


def goster(a):
    r = json.loads(firebase("database:get", f"/raporlar/{a.id}") or "null")
    if not r:
        sys.exit("böyle bir rapor yok")
    for anahtar in ("tur", "platform", "surum", "cihaz", "os", "kurulum", "olay", "imza", "sayi", "istek", "ozet"):
        if anahtar in r:
            print(f"{anahtar:8}: {r[anahtar]}")
    print(f"{'zaman':8}: {saat_yaz(r.get('zaman'))}")
    if r.get("ek"):
        print("\n--- ek ---")
        try:
            print(json.dumps(json.loads(r["ek"]), ensure_ascii=False, indent=2))
        except ValueError:
            print(r["ek"])
    if r.get("iz"):
        print("\n--- iz ---")
        print(r["iz"])


def cek(a):
    hedefler = []
    if a.hepsi:
        hedefler = ["hepsi"]
    else:
        gorulen = {}
        for r in raporlar(24 * 14):
            if a.cihaz.lower() in str(r.get("cihaz", "")).lower() or str(r.get("kurulum", "")).startswith(a.cihaz):
                gorulen[r["kurulum"]] = r.get("cihaz", "?")
        if not gorulen:
            sys.exit(f"'{a.cihaz}' adlı cihazdan son 14 günde rapor yok (scripts/raporlar.py ozet --saat 336)")
        hedefler = list(gorulen)
        print("istenen: " + ", ".join(f"{c} ({k[:8]})" for k, c in gorulen.items()))
    istek = "c" + secrets.token_hex(6)
    baslangic = int(time.time() * 1000) - 5000
    for h in hedefler:
        firebase("database:set", f"/komutlar/{h}", veri={"id": istek, "istek": "tani", "zaman": {".sv": "timestamp"}})
    print(f"tanı istendi ({istek}); cihazlar 2 dakikada bir bakar, en çok {a.bekle} sn beklenir…")
    bitis = time.time() + a.bekle
    gelen = {}
    while time.time() < bitis:
        time.sleep(15)
        for r in raporlar(baslangic_ms=baslangic):
            if r.get("istek") == istek and r["id"] not in gelen:
                gelen[r["id"]] = r
                print("\n" + satir(r))
                print(f"  → scripts/raporlar.py goster {r['id']}")
        if not a.hepsi and len(gelen) >= len(hedefler):
            break
    if not gelen:
        print("yanıt gelmedi: cihaz kapalı, Gözcü çalışmıyor ya da ağ yok (Gözcü açılınca istek yine yanıtlanır).")


def temizle(a):
    sinir = int((time.time() - a.gun * 86400) * 1000)
    eski = json.loads(firebase("database:get", "/raporlar", "--order-by", "zaman", "--end-at", str(sinir), "--shallow") or "null") or {}
    if not eski:
        print(f"{a.gun} günden eski rapor yok")
        return
    anahtarlar = list(eski)
    for i in range(0, len(anahtarlar), 200):
        firebase("database:update", "/raporlar", veri={k: None for k in anahtarlar[i:i + 200]})
    print(f"{len(anahtarlar)} eski rapor silindi")


def main():
    p = argparse.ArgumentParser(description="Gözcü raporları")
    alt = p.add_subparsers(dest="komut")

    def suzgec(sp, saat):
        sp.add_argument("--saat", type=float, default=saat)
        sp.add_argument("--tur")
        sp.add_argument("--cihaz")
        sp.add_argument("--platform", choices=["windows", "mac"])
        sp.add_argument("--surum")
        sp.add_argument("--ci", action="store_true", help="GitHub makinelerinin raporlarını da göster")

    suzgec(alt.add_parser("ozet"), 24)
    suzgec(alt.add_parser("liste"), 24)
    g = alt.add_parser("goster")
    g.add_argument("id")
    c = alt.add_parser("cek")
    hedef = c.add_mutually_exclusive_group(required=True)
    hedef.add_argument("--cihaz")
    hedef.add_argument("--hepsi", action="store_true")
    c.add_argument("--bekle", type=int, default=300)
    t = alt.add_parser("temizle")
    t.add_argument("--gun", type=int, default=60)
    a = p.parse_args()
    if a.komut is None:
        a = p.parse_args(["ozet"])
    {"ozet": ozet, "liste": liste_komutu, "goster": goster, "cek": cek, "temizle": temizle}[a.komut](a)


if __name__ == "__main__":
    main()
