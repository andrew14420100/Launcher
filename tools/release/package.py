#!/usr/bin/env python3
"""Crea i due pacchetti di una release del launcher.

  GIMZZY-Launcher-X.Y.Z-win-x64.zip       solo i programmi: lo scarica l'aggiornamento automatico
  GIMZZY-Launcher-X.Y.Z-FULL-win-x64.zip  installazione completa: programmi, motore, testi, sorgente GPL

Uso: package.py <versione> <cartella con i tre .exe> <cartella di uscita>

Il pacchetto completo nasce solo da file del repository (distribution/, package/, LICENSE) e dagli
eseguibili appena compilati; qualunque file che somigli a dati dell'utente, chiavi o file di gioco
ferma la creazione.
"""
import os, re, sys, zipfile

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
PROGRAMS = ["GIMZZY Launcher.exe", "GIMZZY Updater.exe", "APPLICA-FIX.exe"]
CONTAINER = "GIMZZY Launcher/"
TEXTS = {  # file del repository -> posizione nel pacchetto completo
    "package/LEGGIMI.txt": "LEGGIMI.txt",
    "package/LEGGIMI-LAUNCHER.txt": "LEGGIMI-LAUNCHER.txt",
    "package/COPYRIGHT-GIMZZY.txt": "COPYRIGHT-GIMZZY.txt",
    "package/CREDITS.txt": "CREDITS.txt",
    "package/KEYBOARD.txt": "KEYBOARD.txt",
    "package/THIRD-PARTY-NOTICES.txt": "THIRD-PARTY-NOTICES.txt",
    "package/UPDATES-FORMAT.txt": "UPDATES-FORMAT.txt",
    "package/SOURCE-LEGGIMI.txt": "source/LEGGIMI.txt",
    "LICENSE": "LICENSE.txt",
}
FORBIDDEN_DIRS = re.compile(r"(^|/)(UserData|cache|Salvataggi|saves|\.git)(/|$)", re.I)
FORBIDDEN_EXT = re.compile(r"\.(pem|key|pfx|p12|snk|sav|rpf|xvd|xvc|msixvc|ttpf)$", re.I)
FORBIDDEN_NAMES = {"game_scarlett_master.exe", "microsoftgame.config", "launcher.ini", "game-dir.txt", "cache-dir.txt"}
SECRET_TEXT = re.compile(rb"-----BEGIN [A-Z ]*PRIVATE KEY-----")
FIXED_TIME = (2020, 1, 1, 0, 0, 0)


def check(rel, data):
    low = rel.lower()
    if FORBIDDEN_DIRS.search(rel) or FORBIDDEN_EXT.search(rel) or os.path.basename(low) in FORBIDDEN_NAMES:
        sys.exit(f"Il pacchetto completo non può contenere {rel}")
    if rel.startswith("Game/") and rel != "Game/LEGGIMI.txt":
        sys.exit(f"La cartella Game del pacchetto deve restare vuota: {rel}")
    if SECRET_TEXT.search(data):
        sys.exit(f"{rel} contiene una chiave privata")


def add(z, name, data, seen):
    if name.lower() in seen:
        sys.exit(f"File duplicato nel pacchetto: {name}")
    seen.add(name.lower())
    info = zipfile.ZipInfo(name, date_time=FIXED_TIME)
    info.compress_type = zipfile.ZIP_DEFLATED
    info.external_attr = 0o644 << 16
    z.writestr(info, data)


def light(version, exe_dir, out_dir):
    path = os.path.join(out_dir, f"GIMZZY-Launcher-{version}-win-x64.zip")
    seen = set()
    with zipfile.ZipFile(path, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        for name in PROGRAMS:
            add(z, name, open(os.path.join(exe_dir, name), "rb").read(), seen)
        add(z, "LEGGIMI-LAUNCHER.txt", open(os.path.join(ROOT, "package", "LEGGIMI-LAUNCHER.txt"), "rb").read(), seen)
    return path


def full(version, exe_dir, out_dir):
    path = os.path.join(out_dir, f"GIMZZY-Launcher-{version}-FULL-win-x64.zip")
    files = []
    for name in PROGRAMS:
        files.append((name, os.path.join(exe_dir, name)))
    for src, rel in TEXTS.items():
        files.append((rel, os.path.join(ROOT, src)))
    dist = os.path.join(ROOT, "distribution")
    for base, dirs, names in os.walk(dist):
        dirs.sort()
        for n in sorted(names):
            p = os.path.join(base, n)
            rel = os.path.relpath(p, dist).replace(os.sep, "/")
            if rel == "README.md":
                continue
            files.append((rel, p))
    if not any(rel == "bin/larp.exe" for rel, _ in files):
        sys.exit("distribution/bin/larp.exe mancante")
    seen = set()
    with zipfile.ZipFile(path, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        for rel, p in sorted(files, key=lambda f: f[0].lower()):
            data = open(p, "rb").read()
            check(rel, data)
            add(z, CONTAINER + rel, data, seen)
    return path


def main():
    if len(sys.argv) != 4:
        sys.exit(__doc__)
    version, exe_dir, out_dir = sys.argv[1:]
    if not re.fullmatch(r"\d+\.\d+\.\d+", version):
        sys.exit("Versione non valida: serve X.Y.Z")
    os.makedirs(out_dir, exist_ok=True)
    for p in (light(version, exe_dir, out_dir), full(version, exe_dir, out_dir)):
        print(f"{os.path.basename(p)}  {os.path.getsize(p):,} byte")


if __name__ == "__main__":
    main()
