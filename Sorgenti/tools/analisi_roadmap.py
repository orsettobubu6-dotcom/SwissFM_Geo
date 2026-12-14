#!/usr/bin/env python3
"""v0.4.43.2 (phases M and N) - the ANALYSES that tools/verifica_roadmap.py adds to its status: the state of every criterion, satisfied and missing dependencies, regressions against a previous status, non-conforming
requirements, stale evidence, premature activities, blocking risks, independent branches still developable, the decision for the next phase, the SIX DISTINCT FACTS of phase N and the traceability matrix. Pure
functions over the evaluation (out_gate) and over DATA (tools/roadmap/*.json): no file is read here, no probability is computed (the plausibility of the roadmap comes from consistent dependencies, available evidence,
identified risks and measured results, never from a percentage).
"""
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import re


def stati_criteri(rm, out_gate):
    """The state of EVERY original criterion (117 in the roadmap of 12 gates): [{id, gate, testo, stato, per_piattaforma, soddisfatto, note}] in roadmap order."""
    out = []
    for g in rm["gate"]:
        og = out_gate[g["id"]]
        for c in g["controlli"]:
            v = og["controlli"][c["id"]]
            out.append({"id": c["id"], "gate": g["id"], "testo": c["testo"], "stato": v["stato"], "per_piattaforma": v.get("per_piattaforma", {}), "soddisfatto": v["soddisfatto"], "note": v["note"][:3]})
    return out


def riepilogo_criteri(criteri):
    r = {}
    for c in criteri:
        r[c["stato"]] = r.get(c["stato"], 0) + 1
    return dict(sorted(r.items()))


def dipendenze_gate(out_gate):
    """For every gate: the dependencies satisfied (state PASS) and the missing ones (with their state)."""
    return {gid: {"soddisfatte": [d for d in g["dipendenze"] if out_gate[d]["stato"] == "PASS"],
                  "mancanti": [{"gate": d, "stato": out_gate[d]["stato"]} for d in g["dipendenze"] if out_gate[d]["stato"] != "PASS"]} for gid, g in out_gate.items()}


def regressioni_rilevate(out_gate, requisiti_ora, stato_precedente):
    """Regressions against a PREVIOUS status (the roadmap_status.json of an earlier run): a criterion that was PASS and is not any more, a requirement that was REQUIREMENT_PASS and is now REQUIREMENT_FAIL (RES-010).
    Without a previous status nothing can be said and the comparison is declared ABSENT (not «no regressions»). PASS -> FAIL is a regression; PASS -> INVALIDATED / NOT_RUN is a LOSS of evidence (reported as such).
    requisiti_ora: {id: requirement status}. Returns {confronto, elenco}."""
    if not isinstance(stato_precedente, dict) or not isinstance(stato_precedente.get("gate"), dict):
        return {"confronto": "nessuno stato precedente indicato (--stato-precedente): le regressioni non si possono rilevare; non sono «assenti»", "elenco": []}
    elenco = []
    for gid, g in out_gate.items():
        pg = stato_precedente["gate"].get(gid)
        if not isinstance(pg, dict):
            continue
        for sezione in ("controlli", "regressioni", "supplementari"):
            for cid, v in g[sezione].items():
                pv = (pg.get(sezione) or {}).get(cid)
                if isinstance(pv, dict) and pv.get("stato") == "PASS" and v["stato"] != "PASS":
                    elenco.append({"id": cid, "gate": gid, "prima": "PASS", "ora": v["stato"], "tipo": "regressione" if v["stato"] == "FAIL" else "evidenza persa o obsoleta"})
    elenco += regressioni_requisiti(requisiti_ora, stato_precedente.get("requisiti_stato") or {})
    return {"confronto": "stato precedente generato il %s (versione %s)" % (stato_precedente.get("generato", "?"), stato_precedente.get("versione_valutata", "?")), "elenco": elenco}


def regressioni_requisiti(requisiti_ora, requisiti_prima):
    """RES-010 · a requirement that WAS conforming (REQUIREMENT_PASS in the previous status) and is now REQUIREMENT_FAIL. Both are {id: status}."""
    return [{"id": i, "prima": "REQUIREMENT_PASS", "ora": s, "tipo": "regressione di requisito"} for i, s in sorted(requisiti_ora.items()) if s == "REQUIREMENT_FAIL" and requisiti_prima.get(i) == "REQUIREMENT_PASS"]


def rami_sviluppabili(out_gate):
    """The gates that can be worked on NOW by the dependency graph: not PASS, with every dependency PASS. A gate whose dependencies are not all PASS is blocked (the graph of the roadmap is not touched)."""
    return [gid for gid, g in out_gate.items() if g["stato"] != "PASS" and all(out_gate[d]["stato"] == "PASS" for d in g["dipendenze"])]


def rischi_bloccanti(rischi, richiesti):
    """The OPEN risks that hold one of the requested gates closed: [{id, titolo, gravita, gate, blocca}]."""
    out = []
    for r in rischi:
        if r.get("stato") == "aperto":
            b = [g for g in r.get("blocca_gate", []) if g in richiesti]
            if b:
                out.append({"id": r["id"], "titolo": r["titolo"], "gravita": r["gravita"], "gate": r["gate"], "blocca": b})
    return out


def attivita_premature(attivita, out_gate):
    """The premature activities of the data file, each with the state of the dependencies it was missing NOW."""
    return [dict(a, dipendenze_ora={d: out_gate[d]["stato"] for d in a.get("dipendenze_mancanti", []) if d in out_gate}, gate_stato=out_gate[a["gate"]]["stato"] if a["gate"] in out_gate else None) for a in attivita]


def requisiti_g02(dati_g02, nc_totale, diag_visti):
    """The supplementary requirements G02-P01..P15, each with the status the logs give it NOW: REQUIREMENT_FAIL when a non-conformity names it (requisiti_g02 of a failing diagnostic), else REQUIREMENT_UNKNOWN (never PASS:
    nothing here proves a G02 requirement). `atteso` is the status written in the data file."""
    out = []
    for r in (dati_g02 or {}).get("requisiti", []):
        evid = [x for x in nc_totale if r["id"] in (x.get("requisiti_g02") or [])]
        stato = "REQUIREMENT_FAIL" if evid else "REQUIREMENT_UNKNOWN"
        out.append({"id": r["id"], "testo": r["testo"], "rischio_origine": r["rischio_origine"], "stato": stato, "atteso_dai_dati": r["stato_attuale"], "da": sorted({"%s (%s)" % (x["id"], x["evidenza"]) for x in evid}),
                    "criteri_g02_collegati": r["criteri_g02_collegati"]})
    return out


def sei_fatti(gid, out_gate, struttura_valida, rapporto_evidenze, portabile_ok):
    """The six DISTINCT facts of phase N for ONE gate. None implies another: a formally coherent gate is not an approved one."""
    g = out_gate[gid]
    richiesti = list(g["controlli"].values()) + list(g["regressioni"].values()) + list(g["supplementari"].values())
    disponibili = [v for v in richiesti if v["stato"] not in ("NOT_RUN",)]
    non_valide = [n for n, v in rapporto_evidenze.items() if not v["valida"]]
    nc = g.get("requisiti", {}).get("non_conformi", [])
    sconosciuti = g.get("requisiti", {}).get("sconosciuti_eseguiti", [])
    return {
        "struttura_roadmap_valida": {"valore": bool(struttura_valida), "nota": "grafo, id, dipendenze della roadmap coerenti (non dice nulla del prodotto)"},
        "evidenze_formalmente_valide": {"valore": (not non_valide) and portabile_ok is not False, "file_non_validi": non_valide, "nota": "forma, hash, log, versione delle evidenze lette; NON e' la presenza delle prove"},
        "evidenze_effettivamente_disponibili": {"valore": len(disponibili) == len(richiesti) and bool(richiesti), "disponibili": len(disponibili), "richieste": len(richiesti),
                                                "mancanti": sorted(k for k, v in list(g["controlli"].items()) + list(g["regressioni"].items()) + list(g["supplementari"].items()) if v["stato"] == "NOT_RUN")[:60],
                                                "nota": "controlli, regressioni e supplementari obbligatori del gate con un'esecuzione valida (anche se fallita: disponibile non vuol dire superata)"},
        "requisiti_conformi": {"valore": not nc and not sconosciuti, "non_conformi": len(nc), "sconosciuti_eseguiti": len(sconosciuti), "nota": "nessun requisito non soddisfatto per questo gate e nessuna prova eseguita che non sappia dire se il requisito e' soddisfatto"},
        "gate_approvato": {"valore": g["stato"] == "PASS", "stato": g["stato"], "nota": "tutti i criteri del gate PASS e i predecessori PASS; l'approvazione FORMALE e' del proprietario (documento di decisione, firma)"},
        "autorizzazione_avanzamento": {"valore": g["autorizzazione"] == "GO", "autorizzazione": g["autorizzazione"], "nota": "GO ingegneristico calcolato: consente di cominciare il gate successivo; non e' l'approvazione formale"},
    }


def stato_del_motivo(m):
    """The state word of a reason of g["motivi"] («G00-C07: NOT_RUN - ...», «CI-006 (supplementare obbligatorio): PASS con REQUIREMENT_UNKNOWN (...)»): the first word after the first «: »; None when the reason has no such form."""
    parti = m.split(": ", 1)
    return parti[1].split(" ")[0] if len(parti) == 2 and parti[1] else None


def classifica_blocchi(rm, g):
    """v0.4.43.3 (K) · each reason that holds a gate back is attributed to the EXTERNAL prerequisite(s) that supply it (data `prerequisiti_esterni`), or declared NOT external. v0.4.43.3 (qualification tools): (1) a reason whose state is FAIL
    is NEVER external (a failing check is a defect to correct, whatever the prerequisite says); (2) an id is attributed to EVERY prerequisite whose pattern matches it (G00-C07 needs both the run environment and the earlier sources);
    (3) when the gate has no Linux evidence at all (every criterion NOT_RUN on Linux, the baseline never ran) every reason that no prerequisite names is attributed to the first prerequisite (the run itself: EXT-CORSA).
    Returns ({prerequisite id: [ids]}, [ids that no prerequisite explains])."""
    pre = rm.get("prerequisiti_esterni") or []
    ids, stati = [], {}
    for m in g["motivi"]:
        t = m.split(":")[0].split(" ")[0]
        if t and t not in ids:
            ids.append(t)
        if t and t not in stati:
            stati[t] = stato_del_motivo(m)
    senza_linux = all((c.get("per_piattaforma") or {}).get("linux", "NOT_RUN") == "NOT_RUN" for c in g["controlli"].values()) if g["controlli"] else True
    esterni, non_esterni = {}, []
    for i in ids:
        if stati.get(i) == "FAIL":
            non_esterni.append(i)
            continue
        trovato = False
        for p in pre:
            if any(re.fullmatch(rx, i) for rx in p["id_bloccati"]):
                esterni.setdefault(p["id"], []).append(i)
                trovato = True
        if not trovato:
            if senza_linux and pre:
                esterni.setdefault(pre[0]["id"], []).append(i)
            else:
                non_esterni.append(i)
    return esterni, non_esterni


ESITI_G00 = ("PASS", "FAIL", "BLOCKED", "NOT_RUN")


def esito_esplicito(g):
    """The explicit outcome of a gate, one of PASS | FAIL | BLOCKED | NOT_RUN. SKIP (skipped checks that nobody approved) and INVALIDATED (stale evidence) prove nothing: they are NOT_RUN here, with their own word in the detail."""
    return g["stato"] if g["stato"] in ESITI_G00 else "NOT_RUN"


def distinzione_a_quattro(rm, g, esterni, non_esterni):
    """The four things a decision must never confuse: implemented, verified by tests, qualified by real evidence, approved. Only the middle two can be read from an evaluation; the first is declared, the last is the owner's."""
    qua = [v["stato"] for k, v in g["supplementari"].items() if k.startswith("QUA-")]
    return {
        "implementato": {"valore": None, "nota": "il codice e gli strumenti sono nel pacchetto: e' una dichiarazione del rilascio, NON una prova (nessuna valutazione puo' dire che qualcosa e' 'fatto')"},
        "verificato_da_test": {"valore": (bool(qua) and all(s == "PASS" for s in qua)), "controlli_QUA": {s: qua.count(s) for s in sorted(set(qua))},
                               "nota": "i test puri (QUA-001...QUA-012) provano le REGOLE di valutazione con evidenza sintetica costruita solo nei test: non provano il prodotto ne' una corsa vera"},
        "qualificato_da_evidenza_reale": {"valore": g["stato"] == "PASS" and not g["motivi"], "stato_gate": g["stato"],
                                          "nota": "tutti i criteri del gate PASS da un albero di evidenze di una corsa vera (Linux e Windows; per i CI-nnn dinamici la provenienza CI); finche' manca, il gate NON e' qualificato"},
        "approvato": {"valore": False, "nota": "l'approvazione e' la firma del proprietario sul documento di decisione: nessuno strumento approva (sezione «Firma del proprietario» lasciata vuota)"},
    }


def quattro_voci(rm, g, esterni, non_esterni):
    """v0.4.43.3 (qualification tools) · the four statements the text of a decision keeps APART, each derived from the evaluation (never declared): software development / technical qualification / missing external prerequisites /
    actions required of the owner. Returns {sviluppo_software, qualificazione_tecnica, prerequisiti_esterni_mancanti, azioni_proprietario} (each {testo, ...})."""
    pre = {p["id"]: p for p in (rm.get("prerequisiti_esterni") or [])}
    nc = (g.get("requisiti") or {}).get("non_conformi", [])
    ufficiali = g["controlli"]
    non_pass = sorted(k for k, v in ufficiali.items() if v["stato"] != "PASS")
    n_pass = len(ufficiali) - len(non_pass)
    difetti = list(non_esterni) + [x["id"] for x in nc]
    if difetti or g["stato"] == "FAIL":
        sw = {"completato": False, "testo": "NON completato: restano motivi che nessun prerequisito esterno spiega o che sono FAIL, da correggere nel codice o negli strumenti: %s." % (", ".join(sorted(set(difetti))) or "un criterio in FAIL")}
    else:
        sw = {"completato": True, "testo": "completato: nessun motivo del NO-GO e' un difetto del codice o degli strumenti (nessun FAIL, nessun requisito non soddisfatto, nessun motivo senza un prerequisito esterno). E' una conseguenza delle valutazioni, NON una prova del prodotto"}
    if g["stato"] == "PASS" and not g["motivi"]:
        q = {"completa": True, "testo": "completa: tutti i %d criteri ufficiali del gate sono PASS e nessun motivo resta" % len(ufficiali)}
    else:
        q = {"completa": False, "testo": "INCOMPLETA: %d criteri ufficiali su %d sono PASS; non PASS: %s; %d motivi aperti" % (n_pass, len(ufficiali), ", ".join("%s=%s" % (k, ufficiali[k]["stato"]) for k in non_pass) or "nessuno", len(g["motivi"]))}
    mancanti = [{"id": k, "titolo": pre[k]["titolo"], "blocca": sorted(set(v))} for k, v in sorted(esterni.items()) if k in pre]
    pm = {"elenco": mancanti, "testo": ("; ".join("%s (%s)" % (m["id"], ", ".join(m["blocca"][:8]) + ("..." if len(m["blocca"]) > 8 else "")) for m in mancanti)) or "nessuno"}
    az = ["%s: %s" % (m["id"], pre[m["id"]]["come_si_risolve"]) for m in mancanti]
    az.append("firmare la decisione formale (approvato / non approvato): nessuno strumento approva, la sezione «Firma del proprietario» e' del proprietario")
    return {"sviluppo_software": sw, "qualificazione_tecnica": q, "prerequisiti_esterni_mancanti": pm, "azioni_proprietario": {"elenco": az, "testo": " | ".join(az)}}


def decisione_fase_successiva(rm, out_gate, richiesti, rami):
    """The decision for the next phase, per requested gate: advance only with GO; otherwise say what is still allowed by the dependency graph. v0.4.43.3 (K): also the four-part distinction
    (implemented / verified by tests / qualified by real evidence / approved), the EXPLICIT state of the gate and, for a NO-GO, which blockers are external prerequisites and which are not.
    v0.4.43.3 (qualification tools): the explicit outcome G00 PASS | FAIL | BLOCKED | NOT_RUN (`esito`) and the four statements kept apart (`quattro_voci`): software development completed / technical qualification
    incomplete / external prerequisites missing / actions required of the owner; `stato_esplicito` says them all in one text."""
    dec = []
    for gid in richiesti:
        g = out_gate[gid]
        succ = [x["id"] for x in rm["gate"] if gid in x.get("dipendenze", [])]
        if g["autorizzazione"] == "GO":
            testo = "GO ingegneristico: si puo' cominciare %s. Resta la firma del proprietario." % (", ".join(succ) or "(nessun gate successivo)")
        else:
            testo = "NO-GO: NON si comincia %s (%s). Sviluppabile ora per il grafo della roadmap: %s." % (", ".join(succ) or "nessun gate successivo", "; ".join(g["motivi"][:3]) or "requisiti non soddisfatti", ", ".join(rami) or "nessun gate")
        esterni, non_esterni = classifica_blocchi(rm, g)
        esito = esito_esplicito(g)
        stato_g = "%s: %s (stato del gate %s, esito tecnico %s). Esito %s: %s." % (gid, g["autorizzazione"], g["stato"], g["esito_tecnico"], gid, esito)
        if esito != g["stato"]:
            stato_g += " (lo stato %s non prova il gate: vale NOT_RUN)" % g["stato"]
        voci = quattro_voci(rm, g, esterni, non_esterni)
        if g["autorizzazione"] != "GO":
            stato_g += " Bloccano %d motivi: %s; NON esterni (da correggere nel codice o negli strumenti): %s." % (
                len({i for v in esterni.values() for i in v}) + len(non_esterni), "; ".join("%s %d" % (k, len(v)) for k, v in sorted(esterni.items())) or "nessun prerequisito esterno", ", ".join(non_esterni) or "nessuno")
        stato_g += " SVILUPPO SOFTWARE: %s. QUALIFICAZIONE TECNICA: %s. PREREQUISITI ESTERNI MANCANTI: %s. AZIONI RICHIESTE AL PROPRIETARIO: %s." % (
            voci["sviluppo_software"]["testo"], voci["qualificazione_tecnica"]["testo"], voci["prerequisiti_esterni_mancanti"]["testo"], voci["azioni_proprietario"]["testo"])
        dec.append({"gate": gid, "autorizzazione": g["autorizzazione"], "esito": esito, "successori": succ, "decisione": testo, "motivi": g["motivi"][:12],
                    "stato_esplicito": stato_g, "quattro_voci": voci, "distinzione": distinzione_a_quattro(rm, g, esterni, non_esterni),
                    "blocchi_esterni": {k: v for k, v in sorted(esterni.items())}, "blocchi_non_esterni": non_esterni,
                    "prerequisiti_esterni": [{"id": p["id"], "titolo": p["titolo"], "perche_esterno": p["perche_esterno"], "come_si_risolve": p["come_si_risolve"]} for p in (rm.get("prerequisiti_esterni") or []) if p["id"] in esterni]})
    return dec


def righe_matrice(rm, evidenze, dati_g02, mappa, richiesti_gate=("G00",)):
    """The rows of the traceability matrix requirement - test - evidence for the requested gates (original criteria with the supplementary checks mapped to each one, and the supplementary G02 requirements).
    evidenze: the normalised valid evidence (verifica_roadmap.valida_evidenza). Returns [{requisito, testo, provato_da: [{controllo, tipo, piattaforma, passi:[{nome, comando}], evidenza, id_evidenza, log, hash_log,
    execution_status, test_status, requirement_status}]}]."""
    per_id = {}
    for ev in evidenze:
        for c in ev["controlli"]:
            d = c.get("dimensioni") or {}
            per_id.setdefault(c["id"], []).append({"controllo": c["id"], "piattaforma": c["piattaforma"], "passi": [{"nome": n, "comando": (ev.get("passi_info", {}).get(n) or {}).get("comando")} for n in c["passi"]],
                                                   "evidenza": ev["file"], "id_evidenza": ev.get("id"), "log": ev.get("percorso_log"), "hash_log": ev.get("hash_log"),
                                                   "execution_status": d.get("execution_status", "NOT_RUN"), "test_status": d.get("test_status", "NOT_EVALUATED"), "requirement_status": d.get("requirement_status", "REQUIREMENT_UNKNOWN")})
    righe = []
    for g in rm["gate"]:
        if g["id"] not in richiesti_gate:
            continue
        for c in g["controlli"]:
            prove = list(per_id.get(c["id"], []))
            supp = sorted(sid for sid, m in mappa.items() if c["id"] in m.get("criteri", []))
            for sid in supp:
                for p in per_id.get(sid, []):
                    prove.append(dict(p, tipo="supplementare"))
            for p in prove:
                p.setdefault("tipo", "ufficiale")
            righe.append({"requisito": c["id"], "testo": c["testo"], "supplementari_mappati": supp, "provato_da": prove})
    for r in (dati_g02 or {}).get("requisiti", []):
        righe.append({"requisito": r["id"], "testo": r["testo"], "supplementari_mappati": [], "provato_da": [], "g02": {"rischio": r["rischio_origine"], "prove_esistenti": r["prove_esistenti"]}})
    return righe


def markdown_matrice(righe, stato, nc_per_id):
    """docs/MATRICE_TRACCIABILITA.md: GENERATED (left out of the source hash like the other generated files)."""
    L = ["# Matrice di tracciabilita' requisito - prova - evidenza", "",
         "**Documento GENERATO** da `tools/verifica_roadmap.py` (non si scrive a mano; escluso dall'hash dei sorgenti come gli altri file generati). Versione valutata: **%s**. Hash sorgente valutato: `%s`. Generato il %s."
         % (stato["versione_valutata"] or "non indicata", stato["hash_sorgente_valutato"], stato["generato"]), "",
         "Ogni riga collega un requisito (criterio originale della roadmap o requisito supplementare G02) alle prove che lo provano (controllo, passo, comando) e all'evidenza (record, log con sha256), con le TRE dimensioni distinte: "
         "esecuzione (EXECUTED, NOT_RUN, SKIPPED, BLOCKED, ERROR), esito della prova (TEST_PASS, TEST_FAIL, NOT_EVALUATED), conformita' del requisito (REQUIREMENT_PASS, REQUIREMENT_FAIL, REQUIREMENT_UNKNOWN, NOT_APPLICABLE). "
         "Una prova che passa NON dice che il requisito sia soddisfatto.", ""]
    for r in righe:
        L.append("## %s - %s" % (r["requisito"], r["testo"].replace("|", "/")))
        L.append("")
        if r.get("g02"):
            L.append("Requisito SUPPLEMENTARE del futuro G02 (rischio %s). Prove esistenti: %s." % (r["g02"]["rischio"], "; ".join(r["g02"]["prove_esistenti"]) or "nessuna"))
            L.append("")
            nc = nc_per_id.get(r["requisito"], [])
            L.append("Stato dai log: **%s**%s" % ("REQUIREMENT_FAIL" if nc else "REQUIREMENT_UNKNOWN", (" (" + "; ".join(nc) + ")") if nc else " (nessuna prova lo dichiara soddisfatto)"))
            L.append("")
            continue
        if not r["provato_da"]:
            L.append("Nessuna evidenza valida: NOT_RUN / REQUIREMENT_UNKNOWN.")
            L.append("")
            continue
        L += ["| Controllo | Tipo | Piattaforma | Passi (comando) | Evidenza | Log (sha256) | Esecuzione | Esito prova | Requisito |", "|---|---|---|---|---|---|---|---|---|"]
        for p in sorted(r["provato_da"], key=lambda p: (p["tipo"] != "ufficiale", p["controllo"], p["piattaforma"])):
            passi = "; ".join("%s (`%s`)" % (x["nome"], (x["comando"] or "-").replace("|", "/")) for x in p["passi"][:3]) + ("..." if len(p["passi"]) > 3 else "")
            L.append("| %s | %s | %s | %s | %s | %s | %s | %s | %s |" % (p["controllo"], p["tipo"], p["piattaforma"] or "-", passi, p["evidenza"], ("`%s` `%s...`" % (p["log"], p["hash_log"][:12])) if p["log"] and p["hash_log"] else "-",
                                                                         p["execution_status"], p["test_status"], p["requirement_status"]))
        L.append("")
    return "\n".join(L) + "\n"
