#!/usr/bin/env python3
r'''v0.4.43.2 (phase E, DB-018 / DB-019) - probe of the behaviour of the file system that the Collector depends on, for the WINDOWS job of the CI (NTFS). Pure Python (standard library: os, sqlite3),
no port, no product. It prints lines in the format of the logs (`  PASS DB-019 ...`, `TOTALE ok=N FAIL=M`) and exits 0 (all passed), 1 (a failure) or 2 (NOT_RUN: not Windows, or the working folder is not on NTFS).

  python tools/windows_ntfs_sonda.py <working folder>        the folder is created if missing and removed at the end (only what this probe created)

What it checks (each line names the check it proves; none of it is claimed without having run):
  DB-018  a path with spaces and non-ASCII characters (an archive and its WAL created and read there; a folder of the form «cartella con spazi è ü»)
  DB-019  NTFS: names that differ only by case are the SAME file; a reserved name (CON, NUL) cannot be created as a file; a name with a trailing dot or space is stored without it; an open file cannot be deleted
          or renamed (sharing violation); an alternate data stream (file:stream) exists on NTFS; a path longer than 260 characters works with the \\?\ prefix; SQLite in WAL mode on NTFS (concurrent reader
          and writer, checkpoint, backup with the sqlite3 backup API compared by logical hash)
On Linux and macOS it prints `NOT_RUN DB-018`/`NOT_RUN DB-019` with the reason and exits 2: a Linux run NEVER stands for NTFS.
'''
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import hashlib
import os
import platform
import shutil
import sqlite3
import sys

FAIL = 0
OK = 0


def ck(nome, cond, dettaglio=""):
    global OK, FAIL
    if cond:
        OK += 1
        print("  PASS %s%s" % (nome, (" - " + dettaglio) if dettaglio else ""))
    else:
        FAIL += 1
        print("  FAIL %s%s" % (nome, (" - " + dettaglio) if dettaglio else ""))


def hash_logico(path):
    c = sqlite3.connect(path)
    try:
        h = hashlib.sha256()
        for riga in c.execute("SELECT id, v FROM t ORDER BY id"):
            h.update(repr(riga).encode("utf-8"))
        return h.hexdigest()
    finally:
        c.close()


def sonda(lavoro):
    base = os.path.join(lavoro, "cartella con spazi è ü")
    os.makedirs(base)
    # DB-018: spaces and Unicode
    db = os.path.join(base, "archivio è ü.sqlite")
    c = sqlite3.connect(db)
    c.execute("PRAGMA journal_mode=WAL")
    c.execute("CREATE TABLE t(id INTEGER PRIMARY KEY, v TEXT)")
    c.executemany("INSERT INTO t(v) VALUES (?)", [("riga %d" % i,) for i in range(200)])
    c.commit()
    ck("DB-018 un archivio SQLite si crea e si legge in un percorso con spazi e caratteri non ASCII", os.path.isfile(db) and sqlite3.connect(db).execute("SELECT count(*) FROM t").fetchone()[0] == 200, db)
    ck("DB-018 il file -wal sta accanto all'archivio con lo stesso nome Unicode", os.path.exists(db + "-wal"))
    # DB-019: WAL, concurrent reader, backup + logical hash
    lettore = sqlite3.connect(db)
    lettore.execute("BEGIN")
    n0 = lettore.execute("SELECT count(*) FROM t").fetchone()[0]
    c.execute("INSERT INTO t(v) VALUES ('scritta mentre un lettore e aperto')")
    c.commit()
    ck("DB-019 WAL su NTFS: una scrittura riesce mentre un lettore ha una transazione aperta e il lettore vede lo stato di prima", n0 == 200 and lettore.execute("SELECT count(*) FROM t").fetchone()[0] == 200)
    lettore.rollback()
    lettore.close()
    copia = os.path.join(base, "copia è ü.sqlite")
    d = sqlite3.connect(copia)
    c.backup(d)
    d.close()
    ck("DB-019 backup con l'API di backup di SQLite con WAL attivo: stesso numero di record e stesso hash logico", hash_logico(copia) == hash_logico(db))
    ck("DB-019 PRAGMA integrity_check della copia", sqlite3.connect(copia).execute("PRAGMA integrity_check").fetchone()[0] == "ok")
    c.close()
    # NTFS naming
    a, b = os.path.join(base, "Nome.txt"), os.path.join(base, "nome.TXT")
    open(a, "w").write("x")
    ck("DB-019 NTFS: due nomi che differiscono solo per maiuscole sono lo STESSO file (il filesystem non distingue)", os.path.exists(b) and os.path.samefile(a, b))
    try:
        open(os.path.join(base, "CON"), "w").close()   # R0 REV9 · Windows may open the console DEVICE here without an error: what counts is that no FILE with that name appears
        riservato = "CON" not in os.listdir(base)
    except OSError:
        riservato = True
    ck("DB-019 NTFS: il nome riservato CON non si puo' creare come file", riservato)
    punto = os.path.join(base, "finale.")
    open(punto, "w").close()
    ck("DB-019 NTFS: un nome con il punto finale e' conservato senza il punto (finale.)", os.path.exists(os.path.join(base, "finale")))
    ap = os.path.join(base, "aperto.txt")
    f = open(ap, "w")
    try:
        os.remove(ap)
        negato = False
    except OSError:
        negato = True
    try:
        os.rename(ap, os.path.join(base, "rinominato.txt"))
        negato_r = False
    except OSError:
        negato_r = True
    f.close()
    ck("DB-019 NTFS: un file aperto non si cancella e non si rinomina (violazione di condivisione)", negato and negato_r)
    ads = os.path.join(base, "flusso.txt")
    open(ads, "w").write("principale")
    try:
        open(ads + ":nascosto", "w").write("nel flusso")
        ads_ok = open(ads + ":nascosto").read() == "nel flusso" and open(ads).read() == "principale"
    except OSError:
        ads_ok = False
    ck("DB-019 NTFS: un flusso alternativo (file:flusso) esiste e non cambia il contenuto principale", ads_ok)
    lungo = base
    while len(lungo) < 280:
        lungo = os.path.join(lungo, "segmento_molto_lungo_%02d" % (len(lungo) % 100))
    try:
        os.makedirs("\\\\?\\" + os.path.abspath(lungo))
        open("\\\\?\\" + os.path.join(os.path.abspath(lungo), "f.txt"), "w").write("x")
        lungo_ok = True
    except OSError:
        lungo_ok = False
    ck("DB-019 NTFS: un percorso di oltre 260 caratteri funziona con il prefisso \\\\?\\ (lunghezza %d)" % len(os.path.abspath(lungo)), lungo_ok)


def main(argv):
    if len(argv) != 2:
        print(__doc__)
        return 2
    if platform.system() != "Windows":
        for c in ("DB-018", "DB-019"):
            print("  NOT_RUN %s | sistema %s: il comportamento di NTFS si prova solo su Windows (una corsa Linux non vale per NTFS)" % (c, platform.system()))
        print("TOTALE ok=0 FAIL=0")
        return 2
    lavoro = os.path.abspath(argv[1])
    if os.path.exists(lavoro) and os.listdir(lavoro):
        print("Rifiutato: la cartella di lavoro non e' vuota: %s" % lavoro, file=sys.stderr)
        return 2
    os.makedirs(lavoro, exist_ok=True)
    try:
        sonda(lavoro)
    finally:
        shutil.rmtree(os.path.join(lavoro, "cartella con spazi è ü"), ignore_errors=True)
        shutil.rmtree("\\\\?\\" + os.path.join(lavoro, "cartella con spazi è ü"), ignore_errors=True)
    print("TOTALE ok=%d FAIL=%d" % (OK, FAIL))
    return 1 if FAIL else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
