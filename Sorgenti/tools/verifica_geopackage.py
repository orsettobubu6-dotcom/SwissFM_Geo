#!/usr/bin/env python3
"""v0.4.43.3 (phase E) - the SIX-POINT CHECK of the trusted GeoPackage, to be run by the OWNER on the real file BEFORE the qualification (read-only: the file is opened with mode=ro and query_only; nothing is written, nothing is
repaired, no network, no port, no product). Pure Python (standard library: sqlite3, hashlib, pathlib).

The 21 contract checks that need the GeoPackage (G00-C04: 20 critical skips and 1 non-critical) stay SKIPPED while `data/gestionale_fm_ticino.gpkg` is absent: this program does NOT approve them and does NOT replace them. It tells the
owner, in six numbered points, whether the file they are about to supply is the file the checks expect, so that the run on GitHub does not fail for a wrong file. Every expected value below is copied from the source of the checks
(the citation is printed with each table and is kept honest by tools/test_verifica_geopackage.py, which opens the cited lines).

  python3 tools/verifica_geopackage.py <file.gpkg> [--sha256 <64 hex>] [--attesi nome=valore,...]

  point 1  the file: exists, is a regular file, is not empty, starts with the SQLite header                                        (src/SwissFm.Api/Program.cs:16, tests/SwissFm.ContractChecks/Program.cs:31-45)
  point 2  integrity: PRAGMA quick_check = ok                                                                                    (tools/test_filters_sql_v018.py:13)
  point 3  the tables and columns that the product reads (printed one by one with the line of the source that reads them)   (src/SwissFm.Geo/*.cs, listed below)
  point 4  the known counts: edificio = 197857; count(sup_m2) of sintesi_edificio = 97855; 85000 < count(anno_costruzione) < 100000  (tools/test_filters_sql_v018.py:15-18, ContractChecks Program.cs:229-234)
  point 5  the coordinates: the Swiss LV95 box used by the filters has buildings, and no building has a coordinate outside Swiss LV95 (E 2.4-2.9 million, N 1.0-1.4 million)  (tools/test_filters_sql_v018.py:19-20)
  point 6  the identity of THIS file: its SHA-256 (printed as a line to copy into the owner's own record; with --sha256 it is compared) and the two commands that make the 21 checks run for real

--attesi overrides the expected numbers (names: edificio, sup, anni_min, anni_max): ONLY for the tests of this program on a tiny synthetic file; with the real file never pass it.
Exit: 0 every point passed; 1 a point failed; 2 the file is absent or the use is wrong (NOT_RUN: nothing was checked, never a PASS).
What a pass proves and what it does not: that the structure and the known counts are the expected ones. It does not prove the data are right, nor where the file comes from, nor that the 21 checks pass (they are run by
`SWISSFM_REQUIRE_GPKG=1 dotnet run --project tests/SwissFm.ContractChecks -c Release`, point 6): they stay SKIPPED until they have run with the file."""
import sys as _sys
_sys.dont_write_bytecode = True
import hashlib
import os
import pathlib
import re
import sqlite3
import sys

ATTESI = {"edificio": 197857, "sup": 97855, "anni_min": 85000, "anni_max": 100000}
LV95_E, LV95_N = (2400000, 2900000), (1000000, 1400000)   # Swiss LV95 (E 2.4-2.9 million, N 1.0-1.4 million)
CASELLA = (2700000, 2750000, 1070000, 1130000)           # the box of tools/test_filters_sql_v018.py:20
SQLITE_MAGIC = b"SQLite format 3\x00"
# table -> (columns the product reads, [source lines that read the table]); the lines are checked against the source by the tests of this program
TABELLE = {
    "edificio": (("id", "egid", "id_territorio", "coord_e", "coord_n", "coord_origine", "categoria", "anno_costruzione", "data_rif", "id_fonte"),
                 ["src/SwissFm.Geo/CartographyService.cs:76", "src/SwissFm.Geo/BuildingDossierService.cs:42", "src/SwissFm.Geo/GeoCatalogue.cs:75"]),
    "sintesi_edificio": (("id", "sup_m2", "sup_origine"), ["src/SwissFm.Geo/CartographyService.cs:77", "src/SwissFm.Geo/GeoCatalogue.cs:166"]),
    "territorio": (("id", "codice", "nome", "tipo"), ["src/SwissFm.Geo/GeoCatalogue.cs:84", "src/SwissFm.Geo/BuildingDossierService.cs:42"]),
    "ingresso": (("id", "id_edificio", "edid", "egaid", "esid", "via", "numero", "npa", "localita", "ufficiale", "coord_e", "coord_n", "data_rif"),
                 ["src/SwissFm.Geo/GeoSearchService.cs:110", "src/SwissFm.Geo/BuildingDossierService.cs:82"]),
    "abitazione": (("id_edificio", "stato", "superficie_m2", "locali"), ["src/SwissFm.Geo/BuildingDossierService.cs:120"]),
    "tipo_superficie": (("id", "codice", "nome", "definizione", "norma"), ["src/SwissFm.Geo/GeoCatalogue.cs:135", "src/SwissFm.Geo/BuildingDossierService.cs:97"]),
    "superficie": (("id_edificio", "id_tipo_superficie", "id_fonte", "valore_m2", "origine", "metodo", "data_rif", "in_uso"), ["src/SwissFm.Geo/GeoCatalogue.cs:135", "src/SwissFm.Geo/BuildingDossierService.cs:98"]),
    "fonte": (("id", "codice", "nome", "ente", "url"), ["src/SwissFm.Geo/BuildingDossierService.cs:100", "src/SwissFm.Geo/BuildingDossierService.cs:150"]),
    "impronta": (("id_edificio",), ["src/SwissFm.Geo/BuildingDossierService.cs:149"]),
    "codice": (("lista", "codice", "etichetta_it"), ["src/SwissFm.Geo/BuildingDossierService.cs:47"]),
    "meta": (("key", "value"), ["src/SwissFm.Geo/GeoSearchService.cs:59"]),
}
COMANDI = ("SWISSFM_REQUIRE_GPKG=1 dotnet run --project tests/SwissFm.ContractChecks -c Release   # atteso: riga TOTAL ... SKIPPED=0 (senza il file i 21 controlli sono FAIL, non SKIP)",
           "SWISSFM_GPKG=<file> python3 tools/test_filters_sql_v018.py                                    # profilo indipendente, sola lettura")


class Esito:
    def __init__(self):
        self.righe, self.falliti = [], 0

    def punto(self, n, ok, testo):
        self.righe.append("  %s punto %d: %s" % ("PASS" if ok else "FAIL", n, testo))
        self.falliti += 0 if ok else 1

    def info(self, testo):
        self.righe.append("       %s" % testo)


def sha256_file(p):
    h = hashlib.sha256()
    with open(p, "rb") as fh:
        for blocco in iter(lambda: fh.read(1 << 20), b""):
            h.update(blocco)
    return h.hexdigest()


def apri_sola_lettura(percorso):
    c = sqlite3.connect(pathlib.Path(percorso).resolve().as_uri() + "?mode=ro", uri=True, timeout=30)
    c.execute("PRAGMA query_only=ON")
    return c


def controlla(percorso, sha_atteso=None, attesi=None):
    """The six points on `percorso`. Returns (exit code, lines). 2 when the file is absent."""
    att = dict(ATTESI, **(attesi or {}))
    e = Esito()
    p = str(percorso)
    if not os.path.exists(p):
        return 2, ["NOT_RUN: il file %s non c'e': nessun punto e' stato controllato (non e' un PASS)" % p]
    if not os.path.isfile(p):
        return 2, ["NOT_RUN: %s non e' un file regolare" % p]
    dim = os.path.getsize(p)
    with open(p, "rb") as fh:
        testa = fh.read(16)
    e.punto(1, dim > 0 and testa == SQLITE_MAGIC, "il file %s (%d byte) %s" % (p, dim, "ha l'intestazione SQLite" if testa == SQLITE_MAGIC else "NON ha l'intestazione SQLite (non e' un database SQLite/GeoPackage)"))
    if testa != SQLITE_MAGIC:
        for n in (2, 3, 4, 5):
            e.righe.append("  FAIL punto %d: non controllabile: il file non e' un database SQLite" % n)
            e.falliti += 1
        e.punto(6, False, "SHA-256 %s  %s (di un file che non e' il database atteso)" % (sha256_file(p), p))
        return 1, e.righe
    try:
        c = apri_sola_lettura(p)
        qc = c.execute("PRAGMA quick_check").fetchone()[0]
    except sqlite3.DatabaseError as ex:
        e.righe.append("  FAIL punto 2: il file non si legge come database: %s" % ex)
        e.falliti += 1
        for n in (3, 4, 5):
            e.righe.append("  FAIL punto %d: non controllabile: il file non si legge" % n)
            e.falliti += 1
        e.punto(6, False, "SHA-256 %s  %s" % (sha256_file(p), p))
        return 1, e.righe
    e.punto(2, qc == "ok", "PRAGMA quick_check = %s" % qc)
    try:
        ap = c.execute("PRAGMA application_id").fetchone()[0]
        gp = c.execute("SELECT count(*) FROM sqlite_master WHERE name IN ('gpkg_contents','gpkg_spatial_ref_sys')").fetchone()[0]
        e.info("informazione: application_id=%d (0x%08X; un GeoPackage standard e' 0x47504B47), tabelle gpkg_* trovate: %d: il prodotto legge il file come SQLite semplice, queste non sono richieste" % (ap, ap & 0xFFFFFFFF, gp))
    except sqlite3.DatabaseError:
        pass
    # point 3: tables and columns
    esistenti = {r[0] for r in c.execute("SELECT name FROM sqlite_master WHERE type IN ('table','view')")}
    mancano = []
    for t, (colonne, righe_src) in TABELLE.items():
        if t not in esistenti:
            mancano.append("tabella %s (letta in %s)" % (t, ", ".join(righe_src)))
            continue
        presenti = {r[1] for r in c.execute("SELECT * FROM pragma_table_info(?)", (t,))}
        for col in colonne:
            if col not in presenti:
                mancano.append("colonna %s.%s (letta in %s)" % (t, col, ", ".join(righe_src)))
    e.punto(3, not mancano, "%d tabelle e le loro colonne lette dal prodotto%s" % (len(TABELLE), "" if not mancano else ": MANCANO " + "; ".join(mancano)))
    if mancano:
        for n in (4, 5):
            e.righe.append("  FAIL punto %d: non controllabile senza le tabelle edificio e sintesi_edificio" % n)
            e.falliti += 1
        e.punto(6, False, "SHA-256 %s  %s (il file non ha la struttura attesa)" % (sha256_file(p), p))
        return 1, e.righe
    # point 4: counts
    n_ed = c.execute("SELECT COUNT(*) FROM edificio").fetchone()[0]
    n_anni = c.execute("SELECT count(anno_costruzione) FROM edificio").fetchone()[0]
    n_sup = c.execute("SELECT count(sup_m2) FROM sintesi_edificio").fetchone()[0]
    e.punto(4, n_ed == att["edificio"] and n_sup == att["sup"] and att["anni_min"] < n_anni < att["anni_max"],
            "edificio=%d (atteso %d); count(sup_m2)=%d (atteso %d); count(anno_costruzione)=%d (atteso fra %d e %d, estremi esclusi)" % (n_ed, att["edificio"], n_sup, att["sup"], n_anni, att["anni_min"], att["anni_max"]))
    # point 5: coordinates
    e0, e1, n0, n1 = CASELLA
    nella = c.execute("SELECT COUNT(*) FROM edificio WHERE coord_e BETWEEN ? AND ? AND coord_n BETWEEN ? AND ?", (e0, e1, n0, n1)).fetchone()[0]
    fuori = c.execute("SELECT COUNT(*) FROM edificio WHERE coord_e IS NULL OR coord_n IS NULL OR coord_e NOT BETWEEN ? AND ? OR coord_n NOT BETWEEN ? AND ?", (LV95_E[0], LV95_E[1], LV95_N[0], LV95_N[1])).fetchone()[0]
    e.punto(5, nella > 0 and fuori == 0, "edifici nella casella LV95 dei filtri (E %d-%d, N %d-%d): %d; edifici senza coordinate o fuori da LV95: %d (atteso 0)" % (e0, e1, n0, n1, nella, fuori))
    # point 6: identity
    c.close()
    h = sha256_file(p)
    ok6 = sha_atteso is None or h == sha_atteso.lower()
    e.punto(6, ok6, "SHA-256 %s  %s%s" % (h, p, "" if sha_atteso is None else (" (uguale a quello atteso)" if ok6 else " (DIVERSO da quello atteso %s)" % sha_atteso)))
    if sha_atteso is None:
        e.info("nessun SHA-256 atteso e' stato indicato: questo e' l'hash DI QUESTO file, non la prova che sia quello giusto: il proprietario lo confronta con la propria registrazione (docs/INVENTARIO_SKIP_V04432.md, tabella «sha256»)")
    for cmd in COMANDI:
        e.info("poi: " + cmd)
    return (1 if e.falliti else 0), e.righe


def main(argv):
    a = list(argv[1:])
    sha, att, pos = None, {}, []
    i = 0
    while i < len(a):
        if a[i] == "--sha256" and i + 1 < len(a):
            sha = a[i + 1]
            if not re.fullmatch(r"[0-9a-fA-F]{64}", sha):
                print("--sha256 vuole 64 cifre esadecimali", file=sys.stderr)
                return 2
            i += 2
        elif a[i] == "--attesi" and i + 1 < len(a):
            try:
                for kv in a[i + 1].split(","):
                    k, _, v = kv.partition("=")
                    if k not in ATTESI:
                        raise ValueError(k)
                    att[k] = int(v)
            except ValueError as ex:
                print("--attesi: nome o valore non valido (%s); nomi: %s" % (ex, ", ".join(ATTESI)), file=sys.stderr)
                return 2
            i += 2
        elif a[i].startswith("--"):
            print("argomento sconosciuto: %s" % a[i], file=sys.stderr)
            return 2
        else:
            pos.append(a[i])
            i += 1
    if len(pos) != 1:
        print(__doc__)
        return 2
    rc, righe = controlla(pos[0], sha, att)
    print("\n".join(righe))
    if rc == 0:
        print("TOTALE: i sei punti sono passati (la struttura e i conteggi noti sono quelli attesi; i 21 controlli restano SKIPPED finche' non girano con il file: punto 6)")
    elif rc == 1:
        print("TOTALE: almeno un punto e' fallito: non fornire questo file alla qualificazione")
    return rc


if __name__ == "__main__":
    sys.exit(main(sys.argv))
