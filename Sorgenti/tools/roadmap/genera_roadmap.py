#!/usr/bin/env python3
"""v0.4.43.1 - builds tools/roadmap/roadmap.json from the text of the roadmap (ROADMAP.md) and, for the supplementary checks of G00, from the owner's specification.

  python3 tools/roadmap/genera_roadmap.py <ROADMAP.md> <specifica.txt> <roadmap.json>

The roadmap is DATA: gates, dependencies and check ids are copied from the text as they are (nothing is renumbered, no dependency is changed). The specification is only read for the
supplementary lists of G00 (ENG-, DET-, MAT-, DB- and the REG scenarios); they never replace the eight official criteria G00-C01..C08 (specification, section 16).
Annotations that the text does not state as a table (and that this script adds, visibly) are limited to `piattaforme_richieste`, taken from the words «Windows e Linux» / «Windows» in the check text.
"""
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import hashlib, json, re, sys


def sha(path):
    return hashlib.sha256(open(path, "rb").read()).hexdigest()


def parse_roadmap(text):
    gates, cur, in_gate_section = [], None, False
    for line in text.split("\n"):
        m = re.match(r"^### (G\d\d) — (.+?)\s*$", line)
        if m:
            cur = {"id": m.group(1), "titolo": m.group(2), "dipendenze": [], "criterio": "", "controlli": []}
            gates.append(cur)
            continue
        if line.startswith("## "):
            cur = None
        if cur is None:
            continue
        m = re.match(r"^Dipendenze:\s*(.+?)\s*$", line)
        if m:
            cur["dipendenze"] = [] if m.group(1).lower() == "nessuna" else [x.strip() for x in m.group(1).split(",")]
            continue
        m = re.match(r"^Gate:\s*(.+?)\s*$", line)
        if m:
            cur["criterio"] = m.group(1)
            continue
        m = re.match(r"^- \[[ xX]\] `(G\d\d-C\d\d)` (.+?)\s*$", line)
        if m:
            testo = m.group(2)
            req = []
            if re.search(r"Windows e Linux|Windows/Linux", testo):
                req = ["linux", "windows"]
            elif re.search(r"\bWindows\b", testo):
                req = ["windows"]
            cur["controlli"].append({"id": m.group(1), "testo": testo, "obbligatorio": True, "piattaforme_richieste": req})
    regress = []
    for line in text.split("\n"):
        m = re.match(r"^\| (E\d\d) \| (.+?) \| (.+?) \| (.+?) \|\s*$", line)
        if m:
            regress.append({"id": m.group(1), "flusso": m.group(2), "oracolo": m.group(3), "gate": [g.strip() for g in m.group(4).split("/")], "obbligatorio": True})
    pol = re.search(r"## Politica dei gate\n\n(.+?)\n\n##", text, re.S)
    return gates, regress, pol.group(1).strip() if pol else ""


# v0.4.43.1 correction 1 (F-2a) · REGISTRY OF COMMANDS: for each check, the regular expressions (matched in FULL) of the commands whose execution may prove it. The verifier refuses an evidence whose step
# command is not one of them. The commands are the ones tools/evidenze_da_baseline.py writes (with «<copia pulita>» / «<cartella di lavoro>» as placeholders for the folders of the run).
_SUITE = r"python3 tools/test_[a-z0-9_]+\.py <copia pulita> <cartella di lavoro>"
_CONTRACT = r"dotnet run -c Release --no-build --project tests/SwissFm\.ContractChecks"
REGISTRO_COMANDI = {
    "G00-C01": [r"python3 tools/verifica_pacchetto\.py \S+ --versione \S+"],
    "G00-C02": [r"dotnet build SwissFm\.sln -c (Debug|Release) -warnaserror"],
    "G00-C03": [r"python3 tools/test_(fm_v030|telemetry_v031|alarm_energy_v033)_sql\.py"],
    "G00-C04": [_CONTRACT, r"python3 tools/inventario_skip\.py contract\.txt skip_inventario\.txt --solo-problemi"],
    "G00-C05": [r"python3 tools/test_(correzioni_v0443|analisi_v0439)\.py <copia pulita> <cartella di lavoro>"],
    "G00-C06": [r"bash tools/smoke_collector_linux\.sh <copia pulita> <cartella di lavoro>", r"pwsh tools/smoke_collector_windows\.ps1.*"],
    "G00-C07": [_SUITE, r"node tools/browser_[a-z0-9_]+\.mjs", r"python3 tools/test_geo_ripristino_v0443\.py <copia pulita> <cartella di lavoro>"],
    "G00-C08": [_SUITE, r"python3 tools/test_geo_ripristino_v0443\.py <copia pulita> <cartella di lavoro>", r"bash tools/smoke_collector_linux\.sh <copia pulita> <cartella di lavoro>"],
}
for _p in ("ENG-*", "DET-*", "MAT-*", "DB-*", "REG-*"):   # the mandatory supplementary checks are proved by the lines of the logs of these commands that name their id
    REGISTRO_COMANDI[_p] = [_CONTRACT, _SUITE, r"python3 tools/test_(verifica_roadmap|strumenti_v04431|strumenti_v04432|evidenze_v04432|ci_v04432)\.py"]
REGISTRO_COMANDI["REG-020"] = REGISTRO_COMANDI["REG-*"] + [r"bash -c <controllo dei passi falliti della baseline>"]


def parse_spec(text):
    sup = []
    fase = {"ENG": "B", "DET": "C", "MAT": "D", "DB": "E"}
    for line in text.split("\n"):
        m = re.match(r"^- ((ENG|DET|MAT|DB)-\d{3}): (.+?)\s*$", line)
        if m:
            sup.append({"id": m.group(1), "gate": "G00", "fase": fase[m.group(2)], "testo": m.group(3).rstrip("."), "obbligatorio": False, "supplementare": True, "bloccante_se_fail": True})
        m = re.match(r"^(REG-\d{3})\| (.+?)\s*$", line)
        if m:
            sup.append({"id": m.group(1), "gate": "G00", "fase": "I", "testo": m.group(2), "obbligatorio": False, "supplementare": True, "bloccante_se_fail": True})
    return sup


def main(argv):
    if len(argv) != 4:
        print(__doc__)
        return 2
    rm, spec, out = argv[1], argv[2], argv[3]
    gates, regress, pol = parse_roadmap(open(rm, encoding="utf-8").read())
    sup = parse_spec(open(spec, encoding="utf-8").read())
    data = {
        "schema": "swissfm-roadmap/1",
        "titolo": "SwissFM Universal Telemetry — Roadmap di sviluppo e collaudo",
        "base": "Collector v0.4.41 / SwissFM Geo v0.4.34. Data: 05.12.2026.",
        "origine": {"roadmap_file": "tools/roadmap/ROADMAP.md", "roadmap_sha256": sha(rm), "specifica_sha256": sha(spec),
                    "nota": "Generato da tools/roadmap/genera_roadmap.py. Gate, dipendenze e id dei controlli sono quelli del testo; i controlli supplementari di G00 vengono dalla specifica del proprietario (sezione 16: non sostituiscono G00-C01..C08)."},
        "politica": {
            "testo_originale": pol,
            "regole": {
                "pass_richiede_evidenza_e_tutti_i_controlli": True,
                "fail_blocca_gate_e_successori": True,
                "not_run_o_skip_non_approvato_non_e_pass": True,
                "ogni_cambio_invalida_gate_e_discendenti": True,
                "skip_critico_non_chiude_mai_il_gate": True,
                "supplementari_fail_bloccano": True,
                "supplementari_non_eseguiti_bloccano_go": True,
                "pass_richiede_log_verificabile": True,
                "regressioni_end_to_end_obbligatorie_per_i_gate_indicati": True,
            },
            "nota_verificatore": "Il verificatore dimostra la coerenza strutturale e simula scenari; non esegue i controlli applicativi (testo della roadmap).",
        },
        "comandi_registrati": REGISTRO_COMANDI,
        "gate": gates,
        "supplementari": sup,
        "regressioni": regress,
    }
    with open(out, "w", encoding="utf-8", newline="\n") as f:
        json.dump(data, f, ensure_ascii=False, indent=1)
        f.write("\n")
    print("gate %d, controlli %d, supplementari %d, regressioni %d -> %s" % (len(gates), sum(len(g["controlli"]) for g in gates), len(sup), len(regress), out))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
