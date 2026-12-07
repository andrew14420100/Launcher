#!/usr/bin/env python3
"""Crea lo ZIP di aggiornamento del launcher: file piatti nella radice, separatori '/', date fisse.

Uso: pack.py <out.zip> <file> [<file> ...]
"""
import os, sys, zipfile

def main():
    if len(sys.argv) < 3:
        sys.exit(__doc__)
    out, files = sys.argv[1], sys.argv[2:]
    with zipfile.ZipFile(out, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        for path in sorted(files, key=lambda p: os.path.basename(p).lower()):
            info = zipfile.ZipInfo(os.path.basename(path), date_time=(2020, 1, 1, 0, 0, 0))
            info.compress_type = zipfile.ZIP_DEFLATED
            info.external_attr = 0o644 << 16
            with open(path, "rb") as f:
                z.writestr(info, f.read())

if __name__ == "__main__":
    main()
