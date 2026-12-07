#!/usr/bin/env python3
"""Rigenera bin/manifest.sha256 nel formato del launcher: "<sha256>  <percorso\\relativo>", CRLF."""
import hashlib, os, sys

def main():
    b = sys.argv[1] if len(sys.argv) > 1 else "distribution/bin"
    rows = []
    for root, _, files in os.walk(b):
        for f in files:
            if f.lower() == "manifest.sha256":
                continue
            p = os.path.join(root, f)
            rel = os.path.relpath(p, b).replace("/", "\\")
            with open(p, "rb") as fh:
                rows.append((rel, hashlib.sha256(fh.read()).hexdigest()))
    rows.sort(key=lambda r: r[0].lower())
    with open(os.path.join(b, "manifest.sha256"), "w", newline="") as fh:
        fh.writelines(f"{h}  {r}\r\n" for r, h in rows)
    print(f"{len(rows)} file")

if __name__ == "__main__":
    main()
