#!/usr/bin/env python3
"""Crea launcher-update.json per una release del launcher.

Uso: manifest.py <versione> <zip> <changelog> <out.json> [--repo owner/name] [--notes-out file]

Il manifest viene poi firmato (RSA-3072, SHA-256, PKCS#1 v1.5) sui suoi byte esatti:
il launcher verifica la firma prima di leggere qualunque campo.
"""
import argparse, datetime, hashlib, json, os, re, sys

def notes_for(changelog, version):
    text = open(changelog, encoding="utf-8").read()
    m = re.search(r"^## \[?" + re.escape(version) + r"\]?[^\n]*\n(.*?)(?=^## |\Z)", text, re.S | re.M)
    if not m:
        sys.exit(f"CHANGELOG.md non ha una sezione per la versione {version}")
    body = m.group(1).strip()
    if not body:
        sys.exit(f"La sezione {version} del CHANGELOG è vuota")
    return body

def main():
    p = argparse.ArgumentParser()
    p.add_argument("version"); p.add_argument("zip"); p.add_argument("changelog"); p.add_argument("out")
    p.add_argument("--repo", default="andrew14420100/Launcher")
    p.add_argument("--min-version", default=None)
    p.add_argument("--notes-out", default=None)
    a = p.parse_args()
    if not re.fullmatch(r"\d+\.\d+\.\d+", a.version):
        sys.exit("Il canale stabile accetta solo versioni X.Y.Z")
    data = open(a.zip, "rb").read()
    notes = notes_for(a.changelog, a.version)
    name = os.path.basename(a.zip)
    manifest = {
        "schema": 1,
        "product": "gimzzy-launcher",
        "channel": "stable",
        "version": a.version,
        "published": datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
        "notes": notes,
        "asset": {
            "name": name,
            "url": f"https://github.com/{a.repo}/releases/download/v{a.version}/{name}",
            "sha256": hashlib.sha256(data).hexdigest(),
            "size": len(data),
        },
    }
    if a.min_version:
        manifest["min_version"] = a.min_version
    with open(a.out, "w", encoding="utf-8", newline="\n") as f:
        json.dump(manifest, f, ensure_ascii=False, indent=2)
        f.write("\n")
    if a.notes_out:
        with open(a.notes_out, "w", encoding="utf-8") as f:
            f.write(notes + "\n")

if __name__ == "__main__":
    main()
