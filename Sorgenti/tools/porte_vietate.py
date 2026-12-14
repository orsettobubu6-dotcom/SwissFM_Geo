#!/usr/bin/env python3
"""v0.4.43.2 correction cycle 1 - the forbidden-port watch of tools/baseline_g00.sh (the audit could not watch the ports because `ss` is missing on the machine).

  python3 tools/porte_vietate.py [--proc <folder with tcp and tcp6, default /proc/net>]
  python3 tools/porte_vietate.py --campiona <stop file> <hits file> [--intervallo 2] [--proc <folder>]      (the sampler of tools/baseline_g00.sh, v0.4.43.2 correction cycle 2, H-8)

Reads the LISTENING sockets of the network namespace it runs in from /proc/net/tcp and /proc/net/tcp6 (no `ss`, no `netstat`, no network) and says whether any of the FORBIDDEN ports is among them:
18767 (the dossier of the user), 8765 and 8766 (the real Geo and the real Collector of the person who owns the machine). The baseline runs this in the HOST namespace at the start and at the end of EVERY step:
a forbidden port in listening state there is a FAIL of the step (the suites that need Geo run it in a private namespace, which this watch does not see by design). Output: one line,
«PORTE_VIETATE nessun socket in ascolto su 18767, 8765, 8766» or «PORTE_VIETATE IN ASCOLTO: <port> (<address>) ...», or «PORTE_VIETATE sorveglianza non eseguita: <reason>».
Exit: 0 none listening (or the watch could not run: it says so, it never invents a clean result), 1 at least one forbidden port is listening.
Correction cycle 2 (H-8): the start/end reading cannot see a socket that is opened and closed INSIDE a step. `--campiona` is a background sampler: every ~2 seconds it reads /proc/net/tcp and tcp6 and appends
«HH:MM:SS porta <n> (<address>)» to the hits file for every forbidden port it finds listening (one line per port and address at each sample); it stops when the stop file exists (or on SIGTERM) and exits 1
if it recorded any hit, 0 if none. baseline_g00.sh starts it before every step and stops it after: any hit makes the step FAIL, with the time and the port. A socket that lives less than the interval can still be missed:
this is a sampling, stated as such (docs/RAPPORTO_EVIDENZE.md).
"""
import sys
sys.dont_write_bytecode = True
import os
import signal
import time

PORTE_VIETATE = (18767, 8765, 8766)
STATO_ASCOLTO = "0A"   # TCP_LISTEN in /proc/net/tcp


def _indirizzo(hexip):
    """«0100007F» (little-endian IPv4) or the 32 hex digits of an IPv6 address -> text."""
    if len(hexip) == 8:
        b = bytes.fromhex(hexip)[::-1]
        return ".".join(str(x) for x in b)
    b = bytes.fromhex(hexip)
    # four little-endian 32-bit words
    g = b"".join(b[i:i + 4][::-1] for i in range(0, 16, 4))
    return ":".join("%x" % int.from_bytes(g[i:i + 2], "big") for i in range(0, 16, 2))


def in_ascolto(testo):
    """[(port, address)] of the LISTEN sockets in the text of /proc/net/tcp or /proc/net/tcp6. A line that is not a socket line (the header, an empty line, garbage) is ignored."""
    out = []
    for riga in testo.split("\n"):
        c = riga.split()
        if len(c) < 4 or ":" not in c[1] or c[0].endswith(":") is False:
            continue
        ip, _, porta = c[1].rpartition(":")
        try:
            p = int(porta, 16)
            ind = _indirizzo(ip)
        except ValueError:
            continue
        if c[3].upper() == STATO_ASCOLTO:
            out.append((p, ind))
    return out


def vietate_in_ascolto(testi, vietate=PORTE_VIETATE):
    """[(port, address)] among the listening sockets of the given /proc texts whose port is forbidden, sorted and without repeats."""
    trovate = set()
    for t in testi:
        for p, ind in in_ascolto(t):
            if p in vietate:
                trovate.add((p, ind))
    return sorted(trovate)


def controlla(cartella="/proc/net"):
    """(exit code, line). 1 + the line with the ports when any forbidden port listens; 0 + «nessun socket» when none does; 0 + «sorveglianza non eseguita» when /proc/net/tcp cannot be read."""
    testi = []
    try:
        with open(os.path.join(cartella, "tcp"), encoding="utf-8", errors="replace") as fh:
            testi.append(fh.read())
    except OSError as e:
        return 0, "PORTE_VIETATE sorveglianza non eseguita: %s non si legge (%s)" % (os.path.join(cartella, "tcp"), e.strerror or e)
    try:
        with open(os.path.join(cartella, "tcp6"), encoding="utf-8", errors="replace") as fh:
            testi.append(fh.read())
    except OSError:
        pass   # IPv6 may be disabled: the IPv4 table is enough to say something
    trovate = vietate_in_ascolto(testi)
    if trovate:
        return 1, "PORTE_VIETATE IN ASCOLTO: " + ", ".join("%d (%s)" % (p, a) for p, a in trovate)
    return 0, "PORTE_VIETATE nessun socket in ascolto su " + ", ".join(str(p) for p in PORTE_VIETATE)


def leggi_testi(cartella="/proc/net"):
    """[text of tcp, text of tcp6] (the tables that can be read; [] if tcp cannot be read)."""
    testi = []
    for n in ("tcp", "tcp6"):
        try:
            with open(os.path.join(cartella, n), encoding="utf-8", errors="replace") as fh:
                testi.append(fh.read())
        except OSError:
            if n == "tcp":
                return []
    return testi


def campiona(fermo, leggi=leggi_testi, attendi=time.sleep, adesso=time.time, intervallo=2.0, vietate=PORTE_VIETATE, su_colpo=None):
    """The sampler logic, pure: calls `leggi()` (the /proc texts), then `attendi(intervallo)`, until `fermo()` is true; `fermo` is asked BEFORE every sample and a last sample is taken after it says stop
    (so a step that ends at once is still read once). Returns [(time, port, address)] for every forbidden port found listening in a sample (the same socket in two samples is two hits: the time says when)."""
    colpi = []
    while True:
        finito = bool(fermo())
        for p, a in vietate_in_ascolto(leggi(), vietate):
            colpi.append((adesso(), p, a))
            if su_colpo:
                su_colpo(colpi[-1])
        if finito:
            return colpi
        attendi(intervallo)


def riga_colpo(colpo):
    t, p, a = colpo
    return "%s porta %d (%s)" % (time.strftime("%H:%M:%S", time.localtime(t)), p, a)


def main_campiona(argv):
    a = list(argv[2:])
    intervallo, cartella = 2.0, "/proc/net"
    for opz in ("--intervallo", "--proc"):
        if opz in a:
            i = a.index(opz)
            if i + 1 >= len(a):
                print(__doc__)
                return 64
            if opz == "--intervallo":
                try:
                    intervallo = float(a[i + 1])
                except ValueError:
                    print(__doc__)
                    return 64
            else:
                cartella = a[i + 1]
            del a[i:i + 2]
    if len(a) != 2:
        print(__doc__)
        return 64
    stop, hits = a
    terminato = []
    signal.signal(signal.SIGTERM, lambda *_: terminato.append(1))
    signal.signal(signal.SIGINT, lambda *_: terminato.append(1))
    def scrivi(c):   # every hit is written at once: a sampler that is killed keeps what it saw
        with open(hits, "a", encoding="utf-8") as f:
            f.write(riga_colpo(c) + "\n")
    colpi = campiona(lambda: bool(terminato) or os.path.exists(stop), lambda: leggi_testi(cartella), lambda s: time.sleep(s), time.time, intervallo, PORTE_VIETATE, scrivi)
    return 1 if colpi else 0


def main(argv):
    cartella = "/proc/net"
    if len(argv) >= 2 and argv[1] == "--campiona":
        return main_campiona(argv)
    if len(argv) == 3 and argv[1] == "--proc":
        cartella = argv[2]
    elif len(argv) != 1:
        print(__doc__)
        return 64
    codice, riga = controlla(cartella)
    print(riga)
    return codice


if __name__ == "__main__":
    sys.exit(main(sys.argv))
