#!/usr/bin/env python3
"""v0.4.43 (G00-C01) - verifies a SOURCES package and prints its source hash.

What it checks (all of it, nothing is trusted from the zip's own say-so):
  1. the zip opens and EVERY entry passes its CRC-32 (the whole content is read, not only the directory);
  2. the package holds a manifest (MANIFEST_V*.txt, the shallowest one, and among those the highest version; lines «<sha256>  <path>», any other line is a comment);
  3. every file of the manifest is in the zip and its SHA-256 is the one written; no path twice; no unsafe path (absolute, «..»);
  4. no file in the zip is missing from the manifest: an older MANIFEST_V*.txt travels as an ordinary file and must be listed in the manifest in use with its SHA-256 (one with arbitrary content is refused);
  7. (v0.4.43.2 correction, G-10) nothing that the source hash leaves out: no *.pyc/*.pyo or __pycache__, nothing under bin, obj, node_modules, dist, .git, no database but the fixed fixture
     fixtures/management_synthetic_2025.sqlite (which is source and counts in the hash), neither as a file of the zip nor as a line of the manifest.
  5. (corrections after the audit, ST-1) no entry twice, no two names that differ only by case, no unsafe name (absolute, «..», «.», backslash, trailing space or dot, colon, control characters) in the zip or in the manifest,
     and the manifest of THE VERSION BEING VERIFIED must be present (MANIFEST_V<version>.txt): a package that carries only manifests of other versions is refused.
  6. (cycle 2, N-8) no entry that is not a regular file or a folder (a symbolic link in the zip becomes a link when it is extracted: zip-slip by another way, or a special file), no folder entry with data,
     no two names that are the same after Unicode normalisation (NFC/NFD: «caffè» written two ways collides on macOS) and case folding, no name that is a file in one entry and a folder in another («xx» and «xx/y»),
     no name that Windows reserves (CON, PRN, AUX, NUL, COM1-9, LPT1-9, with or without an extension) in the zip or in the manifest.
It then prints the SOURCE HASH = SHA-256 of the text made of the lines «<sha256>  <path>\\n» of the manifest, sorted by path (bytes order),
without the manifest itself: two packages with the same sources have the same hash whatever the zip's own compression, order or dates.
The hash is printed ONLY when the package passed every check.

v0.4.43.1 · the version string may have four parts: 0.4.43.1 -> MANIFEST_V04431.txt (the digits of the version, dots dropped, exactly as --crea writes it from the collector's .csproj). The digits-only name
is ambiguous in principle (0.4.43.1, 0.44.3.1 and 0.4.4.31 all give V04431): --versione is compared with the manifest NAME only, so keep versions distinct in their digits. --versione may come before or after the
package name. --crea and the manifest refuse symbolic links in the folder (a link would be followed and the file it points to, perhaps outside the folder, would travel in the package); an encrypted entry is a verdict, not a traceback.

v0.4.43.2 · ONE HASH DEFINITION. «hash sorgente» (the «evaluation hash» of tools/verifica_roadmap.py, tools/manifest_sorgente.py and this program) is ONE rule, defined here (hash_valutazione):
SHA-256 of the lines «<sha256>  <path>\\n», sorted by the UTF-8 bytes of the path, of the files that COUNT: not *.sqlite / *.sqlite-wal / *.sqlite-shm / *.pyc, not the folders in SKIP_DIRS, not the GENERATED
outputs (evidence/, docs/STATO_ROADMAP.md, docs/MATRICE_TRACCIABILITA.md, docs/GATE_<id>_DECISION.md, approvazioni_proprietario.json) and not the manifest of the version being built (a package never lists
its own). Applied to a package it is computed on the manifest lines that count, applied to a folder on the files that count: same sources, same value, whichever tool prints it. The older figure that
this program printed (the hash of ALL the manifest lines, generated files included) is printed too, with another name («impronta del manifesto»), only so that old documents can be compared: it is NOT the
source hash and nothing is tied to it.

Usage:
  python3 tools/verifica_pacchetto.py <package.zip> [--versione 0.4.43]   verify (exit 0 good, 1 not good, 2 usage); the version names the manifest that must be there
                                                                     (without it: from the file name «…_v0.4.42_…»; if the name says nothing, the package must hold exactly ONE manifest, else
                                                                     it is refused and --versione is asked for: no manifest is chosen in silence)
  python3 tools/verifica_pacchetto.py --crea <folder> <package.zip>  make a package of <folder> (no bin, obj, node_modules, .git, dist, *.sqlite) with its manifest
                                                                     (MANIFEST_V<version>.txt, version from the collector's .csproj, «0000» if none)
"""
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import hashlib, os, re, stat, sys, unicodedata, zipfile, zlib

LINE = re.compile(r"^([0-9a-f]{64})  (.+)$")
MANIFEST = re.compile(r"^MANIFEST_V[0-9A-Za-z._-]*\.txt$")
SKIP_DIRS = {"bin", "obj", "node_modules", ".git", "dist", "__pycache__"}
RESERVED = {"CON", "PRN", "AUX", "NUL"} | {"COM%s" % c for c in "123456789\u00b9\u00b2\u00b3"} | {"LPT%s" % c for c in "123456789\u00b9\u00b2\u00b3"}


class ErroreAlbero(Exception):
    """A folder that cannot be packaged or hashed as it is (symbolic link, unreadable entry). The message is a sentence for the person."""


def cammina(folder, escludi_file=lambda f: False):
    """v0.4.43.1 · (relative path, full path) of every file of the folder that belongs to a package, in a stable order. The folders in SKIP_DIRS are not entered. A symbolic link (to a file or to a folder) is REFUSED:
    it would be followed and the content it points to, maybe outside the folder, would be packaged (or silently left out). A broken or unreadable entry is refused with its name."""
    folder = os.path.abspath(folder)
    for root, dirs, files in os.walk(folder):
        dirs[:] = sorted(d for d in dirs if d not in SKIP_DIRS)
        for d in dirs:
            if os.path.islink(os.path.join(root, d)):
                raise ErroreAlbero("collegamento simbolico a una cartella (non ammesso, il suo contenuto non verrebbe preso): %s" % os.path.relpath(os.path.join(root, d), folder).replace(os.sep, "/"))
        for f in sorted(files):
            full = os.path.join(root, f)
            rel = os.path.relpath(full, folder).replace(os.sep, "/")
            if escludi_file(f) and rel not in SORGENTI_BINARI:   # v0.4.43.2 correction (G-10): the fixture database is SOURCE and counts (see SORGENTI_BINARI)
                continue
            if os.path.islink(full):
                raise ErroreAlbero("collegamento simbolico a un file (non ammesso: verrebbe seguito e il file puntato, magari fuori dalla cartella, finirebbe nel pacchetto): %s" % rel)
            if not os.path.isfile(full) or not os.access(full, os.R_OK):
                raise ErroreAlbero("file illeggibile o non normale: %s" % rel)
            yield rel, full


def fold(name):
    """The key under which two names collide on a file system that normalises Unicode (macOS) or ignores case (Windows, macOS)."""
    return unicodedata.normalize("NFC", name).casefold()


def sha256(data):
    return hashlib.sha256(data).hexdigest()


def source_hash(entries):
    """entries: {path: sha256}. The text that is hashed is the manifest lines sorted by path (bytes order)."""
    text = "".join("%s  %s\n" % (entries[p], p) for p in sorted(entries, key=lambda x: x.encode("utf-8")))
    return sha256(text.encode("utf-8"))


# v0.4.43.2 · the single definition of the evaluation hash (see the head of this file). The generated outputs are what a program writes AFTER the tests and what follows from the hash itself: a file cannot contain its own hash.
GENERATI = ("evidence/", "docs/STATO_ROADMAP.md", "docs/GATE_G00_DECISION.md", "docs/MATRICE_TRACCIABILITA.md", "approvazioni_proprietario.json")
RE_DECISIONE_GENERATA = re.compile(r"^docs/GATE_[A-Za-z0-9_]+_DECISION\.md$")
ESTENSIONI_ESCLUSE = (".sqlite", ".sqlite-wal", ".sqlite-shm", ".pyc")
# v0.4.43.2 correction cycle 1 (G-10): data that an executed test READS is source. The synthetic database of the SQL regressions (G00-C03) is a FIXED fixture: it is in the tree, in the package and in the source hash (it is not
# regenerated or taken from a folder the hash does not cover). Every OTHER *.sqlite (a user's database, a work file) stays out, as before.
SORGENTI_BINARI = ("fixtures/management_synthetic_2025.sqlite",)


def generato(rel):
    """True if the relative path is one of the generated outputs (GENERATI)."""
    return any(rel == g or (g.endswith("/") and rel.startswith(g)) for g in GENERATI) or bool(RE_DECISIONE_GENERATA.match(rel))


def conteggiato(rel):
    """True if a (package or folder) relative path counts in the source hash: not a database / bytecode file, not under a skipped folder, not a generated output."""
    parti = rel.split("/")
    if rel in SORGENTI_BINARI:
        return True
    return not (parti[-1].endswith(ESTENSIONI_ESCLUSE) or generato(rel) or any(x in SKIP_DIRS for x in parti[:-1]))


def escluso_dal_pacchetto(rel):
    """v0.4.43.2 correction (G-10) · the reason a path may NOT travel in a package, or None. What the source hash leaves out must not be in the package at all: bytecode (an «unchecked» .pyc runs without looking at its source),
    __pycache__, the build and tool folders of SKIP_DIRS (bin, obj, node_modules, dist, .git) and any database but the fixed fixture (SORGENTI_BINARI). The generated outputs (evidence/, generated documents) are data, not code, and may be there."""
    parti = rel.split("/")
    if "__pycache__" in parti or parti[-1].endswith((".pyc", ".pyo")):
        return "bytecode Python: codice che l'hash sorgente non copre e che Python esegue senza guardare il sorgente"
    if any(x in SKIP_DIRS for x in parti[:-1]):
        return "sta sotto una cartella esclusa dall'hash (%s)" % "/".join(x for x in parti[:-1] if x in SKIP_DIRS)
    if parti[-1].endswith(ESTENSIONI_ESCLUSE) and rel not in SORGENTI_BINARI:
        return "database o file di lavoro fuori dall'hash"
    return None


def bytecode_nell_albero(albero):
    """v0.4.43.2 correction (G-10) · the relative paths of every `__pycache__` folder and *.pyc / *.pyo file of a source TREE (the build and tool folders of SKIP_DIRS other than __pycache__ are not entered). The source hash leaves bytecode
    out, and Python runs an «unchecked» .pyc without looking at its source, so a tree that has any cannot be evaluated: the evaluation is refused (tools/verifica_roadmap.py --strict)."""
    albero = os.path.abspath(albero)
    trovati = []
    for root, dirs, files in os.walk(albero):
        for d in sorted(dirs):
            if d == "__pycache__":
                trovati.append(os.path.relpath(os.path.join(root, d), albero).replace(os.sep, "/") + "/")
        dirs[:] = sorted(d for d in dirs if d not in SKIP_DIRS)
        trovati += [os.path.relpath(os.path.join(root, f), albero).replace(os.sep, "/") for f in sorted(files) if f.endswith((".pyc", ".pyo"))]
    return trovati


def manifest_corrente_di(versione_cifre):
    return "MANIFEST_V%s.txt" % versione_cifre if versione_cifre else None


def hash_valutazione(entries, manifest_in_costruzione=None):
    """THE source hash. entries: {path: sha256} of a package manifest or of a folder; the paths that do not count (conteggiato) and the manifest of the version being built are dropped, then source_hash()."""
    return source_hash({p: d for p, d in entries.items() if conteggiato(p) and p != manifest_in_costruzione})


def unsafe(name):
    """The reason a path of a zip entry or of a manifest line is not acceptable, or None. Windows and the extractors differ in what they do with these, so none is allowed."""
    if name == "" or name.startswith("/") or name.startswith("\\") or re.match(r"^[A-Za-z]:", name):
        return "percorso assoluto o vuoto"
    if "\\" in name:
        return "barra rovesciata nel percorso"
    if any(ord(ch) < 32 or ch == "\x7f" for ch in name):
        return "caratteri di controllo nel percorso"
    for seg in name.split("/"):
        if seg in ("", ".", ".."):
            return "segmento vuoto, «.» o «..» (uscita dalla cartella o percorso non normale)"
        if seg != seg.rstrip(" .") or seg != seg.lstrip(" "):
            return "spazio o punto all'inizio o in fondo a un nome (Windows lo toglie)"
        if ":" in seg:
            return "due punti in un nome (Windows)"
        if any(ch in seg for ch in '"<>|?*'):
            return "carattere non ammesso in un nome di Windows (\" < > | ? *)"
        if seg.split(".")[0].rstrip(" ").upper() in RESERVED:
            return "nome riservato di Windows (CON, PRN, AUX, NUL, COM1-9, LPT1-9, con o senza estensione)"
    return None


def version_of(path, version):
    """The version of the package being verified, as the digits of the manifest name: given (--versione 0.4.43) or read from the file name (…_v0.4.42_…); None if neither."""
    if version:
        return re.sub(r"[^0-9]", "", version)
    m = re.search(r"[vV](\d+(?:\.\d+)+)", os.path.basename(path))
    return re.sub(r"[^0-9]", "", m.group(1)) if m else None


def verify(path, version=None):
    """Returns (ok, lines, source_hash or None). «version» is the version of the package (digits or dotted); without it the file name is tried, and if that says nothing the highest manifest is used (said in the output)."""
    out = []
    try:
        z = zipfile.ZipFile(path)
    except (zipfile.BadZipFile, OSError) as e:
        return False, ["Il file non e' uno zip leggibile: %s" % e], None
    with z:
        infos = z.infolist()
        names = [i.filename for i in infos]
        problems = []
        # 0 · the names of the zip itself: no entry twice (an extractor keeps the first, zipfile the last), no two that differ only by case (Windows would overwrite one with the other), no unsafe path
        seen = {}
        for n in names:
            if n in seen:
                problems.append("voce ripetuta nello zip: %s" % n)
            seen[n] = True
        folded = {}
        for n in sorted(set(names)):
            k = fold(n.rstrip("/"))
            if k in folded and folded[k] != n:
                problems.append("due nomi che differiscono solo per maiuscole e minuscole o per la forma Unicode (NFC/NFD): %s e %s (su Windows e su macOS uno sovrascrive l'altro)" % (folded[k], n))
            folded.setdefault(k, n)
        # 0b · what each entry IS: only regular files and folders (a symbolic link or a special file is refused), a folder holds no data, and a name is never a file and a folder at once
        parents, filenames = set(), {}
        for i in infos:
            kind = stat.S_IFMT((i.external_attr >> 16) & 0xFFFF)
            if kind not in (0, stat.S_IFREG, stat.S_IFDIR):
                problems.append("voce che non e' un file normale ne' una cartella (collegamento simbolico o file speciale): %s" % i.filename)
            if i.filename.endswith("/") and i.file_size > 0:
                problems.append("voce di cartella che contiene dati: %s" % i.filename)
            parts = i.filename.rstrip("/").split("/")
            for j in range(1, len(parts)):
                parents.add(fold("/".join(parts[:j])))
            if i.filename.endswith("/"):
                parents.add(fold(i.filename.rstrip("/")))
            else:
                filenames[fold(i.filename)] = i.filename
        for k, n in sorted(filenames.items()):
            if k in parents:
                problems.append("un nome e' un file e anche una cartella (l'estrazione fallirebbe o sceglierebbe a caso): %s" % n)
        for n in names:
            reason = unsafe(n.rstrip("/")) if n.rstrip("/") else "nome vuoto"
            if reason:
                problems.append("nome non sicuro nello zip (%s): %r" % (reason, n))
        # 1 · CRC of every entry: testzip() reads all of them and returns the first bad name
        try:
            bad = z.testzip()
        except RuntimeError as e:   # v0.4.43.1: an encrypted entry (flag bit 0) cannot be read: a verdict, not a traceback
            return False, ["Una voce dello zip e' cifrata o non si puo' leggere (%s): il pacchetto non e' verificabile." % e], None
        except (zlib.error, EOFError, zipfile.BadZipFile, NotImplementedError) as e:   # a damaged compressed stream fails before its CRC can be compared
            return False, ["Dati compressi danneggiati nello zip (%s): il pacchetto e' danneggiato; CRC non valido." % e], None
        if bad is not None:
            return False, ["CRC non valido nel file «%s» dello zip: il pacchetto e' danneggiato." % bad], None
        files = [n for n in names if not n.endswith("/")]
        out.append("CRC-32 di tutti i %d file dello zip: validi" % len(files))
        if problems:
            return False, out + problems[:50] + ["hash sorgente non calcolato: i nomi dello zip non sono sicuri"], None
        # 2 · the manifest OF THE VERSION BEING VERIFIED: the shallowest MANIFEST_V<version>.txt (any other manifest is an ordinary file and must be in this one with its SHA-256)
        want = version_of(path, version)
        def newest(n):   # shallowest first, then the highest version number (V0443 before V0434; numbers, not letters)
            v = re.sub(r"^MANIFEST_V|\.txt$", "", os.path.basename(n))
            return (n.count("/"), [-int(x) for x in re.findall(r"[0-9]+", v)] or [0], n)
        manifests = sorted((n for n in files if MANIFEST.match(os.path.basename(n))), key=newest)
        if want is not None:
            mine = [n for n in manifests if re.sub(r"[^0-9]", "", os.path.basename(n)[len("MANIFEST_V"):-len(".txt")]) == want]
            if not mine:
                return False, out + ["Nel pacchetto non c'e' il manifest della versione che si verifica (MANIFEST_V%s.txt): i manifest che ci sono sono di altre versioni e non provano questo pacchetto." % want], None
            manifests = sorted(mine, key=newest)
        elif not manifests:
            return False, out + ["Nel pacchetto non c'e' nessun MANIFEST_V*.txt: non si puo' verificare."], None
        elif len(manifests) > 1:
            return False, out + ["Versione non indicata e non ricavabile dal nome del file, e nel pacchetto ci sono %d manifest (%s): non se ne sceglie uno in silenzio. Indicare --versione." % (len(manifests), ", ".join(manifests[:6]))], None
        else:
            out.append("versione non indicata, ma nel pacchetto c'e' un solo manifest: si usa quello (meglio indicare --versione)")
        top = manifests[0]
        prefix = top[: len(top) - len(os.path.basename(top))]
        out.append("manifest usato: %s" % top)
        try:
            text = z.read(top).decode("utf-8")
        except UnicodeDecodeError:
            return False, out + ["Il manifest non e' UTF-8."], None
        listed = {}
        foldlisted = {}
        for raw in text.splitlines():
            m = LINE.match(raw.rstrip("\r"))
            if not m:
                continue
            digest, rel = m.group(1), m.group(2)
            reason = unsafe(rel)
            if reason:
                problems.append("percorso non sicuro nel manifest (%s): %r" % (reason, rel))
                continue
            if rel in listed:
                problems.append("percorso scritto due volte nel manifest: %s" % rel)
                continue
            if fold(rel) in foldlisted:
                problems.append("nel manifest due nomi che differiscono solo per maiuscole o per la forma Unicode: %s e %s" % (foldlisted[fold(rel)], rel))
                continue
            listed[rel] = digest
            foldlisted[fold(rel)] = rel
        if not listed:
            return False, out + ["Il manifest non contiene nessuna riga «sha256  percorso»."], None
        # 3 · every listed file is there with the right SHA-256
        inzip = set(files)
        for rel, digest in listed.items():
            name = prefix + rel
            if name not in inzip:
                problems.append("manca nello zip: %s" % rel)
                continue
            if sha256(z.read(name)) != digest:
                problems.append("SHA-256 diverso da quello del manifest: %s" % rel)
        # 4 · nothing in the zip that the manifest does not know (an old manifest too: it travels as a file with its SHA-256 like any other)
        for n in sorted(inzip):
            if n == top:
                continue
            if not n.startswith(prefix):
                problems.append("file fuori dalla cartella del manifest: %s" % n)
                continue
            rel = n[len(prefix):]
            if rel not in listed:
                problems.append("nello zip ma non nel manifest: %s" % rel)
        # 5 · v0.4.43.2 correction (G-10): nothing the source hash leaves out may be in the package (a path in the manifest too: the manifest lists it and its SHA-256 is then checked, but the hash would not cover it)
        for rel in sorted(set(listed) | {n[len(prefix):] for n in inzip if n.startswith(prefix)}):
            why = escluso_dal_pacchetto(rel)
            if why:
                problems.append("non ammesso nel pacchetto (%s): %s" % (why, rel))
        out.append("file nel manifest: %d" % len(listed))
        if problems:
            out.extend(problems[:50])
            if len(problems) > 50:
                out.append("... e altri %d problemi" % (len(problems) - 50))
            out.append("hash sorgente non calcolato: il pacchetto non e' quello del manifest")
            return False, out, None
        h = hash_valutazione(listed)
        out.append("SHA-256 di tutti i file: uguali a quelli del manifest")
        out.append("hash sorgente (definizione unica: file che contano, senza evidence/, documenti generati, *.sqlite e il manifest della versione): %s" % h)
        out.append("impronta del manifesto (TUTTE le righe, compresi i file generati; solo per confrontare i documenti vecchi, NON e' l'hash sorgente): %s" % source_hash(listed))
        return True, out, h


def make(folder, dest):
    folder = os.path.abspath(folder)
    if not os.path.isdir(folder):   # v0.4.43.2 correction cycle 1 (G-15): an empty package of a folder that does not exist is a lie
        raise ErroreAlbero("la cartella da impacchettare non esiste o non e' una cartella: %s" % folder)
    version = "0000"
    cs = os.path.join(folder, "src", "SwissFm.Collector", "SwissFm.Collector.csproj")
    if os.path.exists(cs):
        m = re.search(r"<VersionPrefix>([0-9.]+)</VersionPrefix>", open(cs, encoding="utf-8").read())
        if m:
            version = m.group(1).replace(".", "")
    name = "MANIFEST_V%s.txt" % version
    entries = {}
    for rel, full in cammina(folder, escludi_file=lambda f: f.endswith((".sqlite", ".sqlite-wal", ".sqlite-shm", ".pyc"))):
        if os.path.abspath(full) == os.path.abspath(dest):
            continue
        if rel == name:
            continue   # the manifest of THIS package is written below; the older ones of the tree travel as ordinary files
        with open(full, "rb") as fh:
            entries[rel] = sha256(fh.read())
    lines = ["SWISSFM - FILE MANIFEST (source-only, sha256)", ""] + ["%s  %s" % (entries[p], p) for p in sorted(entries, key=lambda x: x.encode("utf-8"))]
    with zipfile.ZipFile(dest, "w", zipfile.ZIP_DEFLATED) as z:
        z.writestr(name, "\n".join(lines) + "\n")
        for rel in sorted(entries):
            z.write(os.path.join(folder, rel), rel)
    return name, len(entries)


def main(argv):
    if len(argv) == 4 and argv[1] == "--crea":
        try:
            name, n = make(argv[2], argv[3])
        except ErroreAlbero as e:
            print("Pacchetto NON scritto: %s" % e)
            return 1
        except OSError as e:   # v0.4.43.2 correction cycle 1 (G-15): a sentence and exit 2, never a traceback; a half-written zip is removed
            print("Pacchetto NON scritto: %s%s" % ((e.filename + ": ") if getattr(e, "filename", None) else "", e.strerror or e))
            try:
                if os.path.isfile(argv[3]):
                    os.remove(argv[3])
            except OSError:
                pass
            return 2
        print("Pacchetto scritto: %s (%d file piu' %s)" % (argv[3], n, name))
        return 0
    a = list(argv[1:])
    version = None
    if "--versione" in a:   # v0.4.43.1: before or after the package name
        i = a.index("--versione")
        if i + 1 >= len(a) or a[i + 1].startswith("-"):
            print(__doc__)
            return 2
        version = a[i + 1]
        del a[i:i + 2]
    if len(a) == 1 and not a[0].startswith("-"):
        ok, lines, _ = verify(a[0], version)
        for l in lines:
            print(l)
        print("ESITO: " + ("pacchetto verificato" if ok else "PACCHETTO NON VALIDO"))
        return 0 if ok else 1
    print(__doc__)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv))
