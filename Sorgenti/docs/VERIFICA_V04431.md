# Verifica v0.4.43.1 - Raccoglitore dei sensori: fondamenta, affidabilita e chiusura del G00

Base: v0.4.43. SwissFM Geo non cambia. Disegno: `docs/designs/analisi-telemetria.md`, sezione 26. Elenco dei cambiamenti con confronto vero: `docs/CHANGELOG_V04431.md`. Rischi aperti: `docs/RISCHI_RESIDUI.md`.
(Questo file ha il nome `VERIFICA_V04431.md`: nessun altro documento lo usava.)

**Mai avviato su Windows. Nessun Mosquitto, nessun sensore vero, nessun GeoPackage ufficiale.**

Le valutazioni qui sotto sono PROPOSTE di chi ha scritto le prove, non approvazioni: nessuna e stata data dal proprietario. Nessuna percentuale di probabilita di successo.
**Correzione 1 (audit): in questo albero NON ci sono evidenze ne' stato generati.** `evidence/`, `docs/STATO_ROADMAP.md` e `docs/GATE_G00_DECISION.md` della prima stesura sono stati TOLTI: erano stati scritti per un albero che poi e' cambiato (hash vecchio, nessun log). Si rigenerano SOLO con gli strumenti, con i comandi esatti in fondo (sezione «Corsa finale del coordinatore»). Le valutazioni della matrice qui sotto sono quindi le proposte di chi ha scritto le prove, valide finche' il coordinatore non ha rifatto la baseline: i riferimenti a `evidence/*.json` e a `STATO_ROADMAP.md` indicano i file che quella corsa produce, non file presenti ora.

## Matrice di plausibilita (sezione 15 della specifica)
| Criterio | Valutazione | Evidenze |
|---|---|---|
| Coerenza architetturale | PASS | Nessun file di Geo toccato (confronto in `CHANGELOG_V04431.md`); istantanea, blocco e copia seguono design 26; `tests/SwissFm.ContractChecks` (V04431Checks1/2/3), `evidence/contract_checks.json` |
| Coerenza matematica | PASS | `docs/RAPPORTO_MATEMATICO.md`; `tools/test_verdetto_v04431.py`, `tools/ricalcolo_verdetto.py` (ricalcolo indipendente), REG-015 (giorni di 23 e 25 ore), REG-016 (nessun valore inventato); `evidence/regression_checks.json` |
| Integrita dei dati (archivio) | PASS | `tools/test_sqlite_v04431.py`, `tools/test_riserve_v04431.py` (R-1, R-2, R-4), REG-008, REG-011, REG-012, DB-010...DB-018; `evidence/sql_checks.json`, `evidence/backup_restore.json` |
| Integrita dei dati (messaggi confermati dal broker e non ancora scritti) | FAIL, noto, NON corretto | coda volatile persa con kill -9: REG-007, REG-009b in `docs/RAPPORTO_REGRESSIONI.md`; `docs/RISCHI_RESIDUI.md` RR-01; decide G02 |
| Compatibilita retroattiva | PASS | `tools/test_compat_v04431.py` (43), REG-002/003/004/005, REG-017 (API), REG-018 (rapporti); `evidence/regression_checks.json` |
| Riproducibilita | PASS | baseline da copia pulita dell'albero (`tools/baseline_g00.sh`), istantanea e orologio iniettato (DET-002, DET-003, DET-013 dentro REG-006/008/010), `tools/manifest_sorgente.py`; `evidence/pacchetto.json`, `evidence/gate_g00.json` |
| Cybersicurezza | PASS sul perimetro locale; API Geo su 8765 NOT_RUN | `docs/RAPPORTO_CYBERSECURITY.md`, `tools/test_cybersecurity_v04431.py` (87), `dotnet list package --vulnerable --include-transitive` (nessuno); `RISCHI_RESIDUI.md` RR-06, RR-08, RR-15, RR-16 |
| Robustezza | PASS con limiti | REG-006 ... REG-014, REG-016, REG-019 (29 controlli); limiti RR-09 (modello mancante all'avvio), RR-05 (lettore fermo in DELETE) |
| Prestazioni | NOT_RUN come qualifica (misurate, non qualificate) | `docs/RAPPORTO_STRESS_TEST.md`, `evidence/stress_tests.json`: 10...2000 punti riconciliati, 10000 NOT_RUN; scalabilita e del gate G09 |
| Compatibilita multipiattaforma | NOT_RUN | Nessuna esecuzione su Windows; `evidence/build_windows.json`; RR-07 |
| Rispetto della roadmap | PASS per l'ordine dei gate; G00 NON chiuso | nessuna attivita di G01 o successivi; `docs/STATO_ROADMAP.md` (G00-C02 e C06 Windows NOT_RUN; G00-C04 i 21 skip in attesa del proprietario) |

## Altre verifiche richieste dalla sezione 15
- Dipendenze tra gate: G00 non e chiuso (Windows, skip non approvati), quindi G01 resta BLOCKED in `STATO_ROADMAP.md`; non e stata fatta nessuna attivita di G01.
- Attivita premature: nessuna trovata. Le decisioni su coda volatile, regola d'arrivo del contatore e Geo dopo ripristino sono rimandate a G02 e non sono state implementate.
- Prerequisiti mancanti: GeoPackage ufficiale (21 SKIP), computer Windows, Mosquitto, soglie del proprietario (`RISCHI_RESIDUI.md` RR-04, RR-07, RR-11, RR-14).
- Conseguenze sulle fasi future: la coda volatile e il limite di 2000 sensori condizionano G02 e G09; il formato dell'istantanea e dell'impronta logica e ora un contratto per le versioni successive.
- Sostenibilita per installazioni piccole e grandi: provata per 10...2000 punti su una macchina da 2 core con archivi da pochi MB; archivi grandi e carico lungo NON provati (RR-12, RR-13).
- Debito tecnico: broker di prova diverso da quello di produzione; prova di carico in Python sugli stessi core; la protezione dalla perdita dei messaggi non esiste ancora (RR-01).
- Nuove attivita correttive: le voci di `RISCHI_RESIDUI.md` (in particolare RR-01, RR-09, RR-10).

## Prove di questo lavoro (comandi)
```
python3 tools/test_riserve_v04431.py <radice> <cartella vuota>       # R-1, R-2, R-4: 28 controlli, 0 falliti
python3 tools/test_regressioni_v04431.py <radice> <cartella vuota>    # REG-001...REG-020: 290 controlli, 0 falliti, REG-020 NOT_RUN da solo
python3 tools/test_cybersecurity_v04431.py <radice> <cartella vuota>  # 87 controlli, 0 falliti
python3 tools/stress_v04431.py <radice> <cartella> --evidence evidence/stress_tests.json   # fuori dalla baseline
dotnet run -c Release --no-build --project tests/SwissFm.ContractChecks   # 455 superati, 0 falliti, 21 saltati
```

## Corsa finale del coordinatore
Comandi esatti, nell'ordine. Una suite alla volta (le suite condividono le porte 18766, 18885, 18886-18889: mai due insieme). Servono dotnet 10, python3 con amqtt e paho-mqtt, node con puppeteer-core (`SWISSFM_PUPPETEER` = la sua cartella), Chrome. `<radice>` e' la radice del repository; `<g00out>` una cartella FUORI dal repository.
```
export PATH=<dotnet>:$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 SWISSFM_PUPPETEER=<cartella di puppeteer-core>
cd <radice>

# 1. strumenti puri (nessuna porta, secondi)
python3 -I tools/test_verifica_roadmap.py
python3 -I tools/test_strumenti_v04431.py

# 2. la baseline completa (circa 110 minuti): scrive <g00out>/g00_<data>_XXXXXX con log.txt, esiti.tsv, contract.txt, tree.hash, ...
bash tools/baseline_g00.sh <radice> <g00out>
# su Windows (mai eseguito finora), per la piattaforma Windows (G00-C02/C06, DB-019): powershell -File tools\smoke_collector_windows.ps1 -LogDir <cartella log windows>
#   scrive log.txt ed esiti.tsv con la sezione «piattaforma» (ver, RID). LIMITE: evidenze_da_baseline.py NON legge ancora un log di Windows: build_windows.json resta NOT_RUN anche con questo log;
#   la conversione di un log Windows in evidenza e' da fare quando Windows girera' in CI (il verificatore sa gia' provare una piattaforma da un log: test_verifica_roadmap.py, F2b).

# 3. la prova di carico (SEPARATA dalla baseline, circa 20 minuti): scrive evidence/stress_tests.json e i suoi log in <stress_log> (cartella NUOVA)
python3 tools/stress_v04431.py <radice> <cartella di lavoro> --evidence evidence/stress_tests.json --cartella-log <stress_log>

# 4. il pacchetto dei sorgenti, e la sua verifica (G00-C01)
python3 tools/verifica_pacchetto.py --crea <radice> SwissFM_Geo_v0.4.43.1_SORGENTI.zip

# 5. le evidenze dai log della baseline (e la verifica del pacchetto, eseguita ORA e tenuta come log): scrive evidence/*.json
python3 -I tools/evidenze_da_baseline.py <g00out>/g00_* --versione 0.4.43.1 --pacchetto SwissFM_Geo_v0.4.43.1_SORGENTI.zip

# 6. lo stato: ricalcola l'hash dei sorgenti, rilegge i log, scrive docs/STATO_ROADMAP.md, evidence/roadmap_status.json, evidence/gate_g00.json e docs/GATE_G00_DECISION.md (sezione della firma VUOTA)
python3 -I tools/verifica_roadmap.py --strict --gate G00 --versione 0.4.43.1
```
Il passo 6 esce con 2 (NO-GO) finche' Windows non e' stato eseguito e i 20 skip critici non sono eseguiti con il GeoPackage: e' il comportamento voluto. Codici di uscita del verificatore: 0 ok, 2 NO-GO (con `--strict`), 3 roadmap non valida, 4 evidenza non valida, 5 hash dei sorgenti, 64 uso.
Se i passi 1-6 si rifanno dopo QUALSIASI modifica del sorgente, l'hash cambia e le evidenze vecchie diventano INVALIDATED: si rifa tutto.

**Approvazioni del proprietario (solo il proprietario, con la SUA chiave, mai in questo repository ne' in CI).** Solo gli skip non critici (oggi solo SK12) e, se il proprietario lo decide, quelli dipendenti dall'ambiente (oggi nessuno: SK08-SK11 e SK20 sono critici dalla correzione 2) si possono approvare, uno per uno e per l'hash dei sorgenti che sta approvando; i 20 critici mai.
```
SWISSFM_CHIAVE_PROPRIETARIO=<file della chiave, almeno 16 byte, fuori dal repository> python3 tools/firma_approvazione.py --id SK12 --hash <hash dei sorgenti> --da "<nome>" --riferimento "<decisione>"
# poi di nuovo il passo 6, con la stessa variabile SWISSFM_CHIAVE_PROPRIETARIO nell'ambiente: senza la chiave le approvazioni sono ASSENTI
```
L'hash dei sorgenti e' scritto in `evidence/gate_g00.json` (e in `docs/STATO_ROADMAP.md`) dopo il passo 6. Un'approvazione per un altro hash e' OBSOLETA. La firma HMAC distingue solo CHI POSSIEDE la chiave: non prova chi sia ne' che la decisione sia saggia.

**Che cosa e' provato e che cosa no.** Il verificatore dimostra che le evidenze sono COERENTI con i log a cui puntano (sha256, conteggi, righe di esito, codici di uscita, piattaforma, skip, comando registrato); NON dimostra che i log siano autentici: l'autorita' e' la corsa della CI che li ha prodotti. Un controllo che richiede una piattaforma e' provato per quella piattaforma solo da un log il cui contenuto la mostra (`uname`, `ver`, il RID di `dotnet --info`); una piattaforma solo dichiarata e' NOT_RUN.
