# Changelog dettagliato - v0.4.43.1 (confronto con la v0.4.43)

Base di confronto: `${HOME_SVILUPPO}/swissfm/rel0443/SwissFM_Geo_v0.4.43`. L'elenco dei file viene da un confronto vero:
```
diff -rq ${HOME_SVILUPPO}/swissfm/rel0443/SwissFM_Geo_v0.4.43 ${HOME_SVILUPPO}/swissfm/work35 -x bin -x obj -x node_modules -x .git -x __pycache__ -x '*.sqlite*' -x dist
```
Risultato (aggiornato dopo la correzione 1): 63 file modificati, 36 voci presenti solo nella 0.4.43.1 (file nuovi o cartelle nuove), 1 presente solo nella 0.4.43 (`MANIFEST_V0443.txt`, il manifest della versione che si costruisce non viene portato). Nessun file di Geo (`src/SwissFm.Geo`, `src/SwissFm.Api`, ...) e stato toccato.

## Cambiamenti
### Programma (Raccoglitore e Analisi)
- Rapporto con `istantanea.json` (archivio, taglio, scarti, minimo, configurazione, modelli, istante) e orologio iniettato `--prova-orologio` (solo con `--rapporto`, mai nel futuro); l'istantanea vecchia che non coincide piu da 409 (pagina) o uscita 2 (comando).
- Verdetto v2 (numeri non arrotondati, CV(RMSE) con n-1, copertura complessiva almeno 50 %, tabella di copertura); il v1 resta con `metodo=v1`; altro valore: 400.
- Archivio: `BloccoArchivio` con timeout di 1 s per comando e sonda `BEGIN EXCLUSIVE` (prima 30 s: il secondo programma sembrava avviato).
- Copia e ripristino: preimmagine byte per byte prima di aprire SQLite, ripristino con ritorno allo stato di prima in ogni punto di guasto, `.guasto-` con gli stessi byte, `foreign_key_check` oltre a `integrity_check`, modo 0600 su Linux, pulizia dei residui con `\z`.
- Pagina, Web, rotte e `verdetto.js`: istantanea e metodo; file nuovi `ImprontaDatiRapporto.cs`, `IdentitaIstantanea.cs`, `ProduzioneRapporto.cs`, `TempoEstensioni.cs`.
- Versione 0.4.43.1 in csproj, README, pacchetto (`packaging/raccoglitore/`) e nei test che la citano.
Peso del confronto (righe diverse, dal `diff`): `Copia.cs` 285, `Verdetto.cs` 144, `Program.cs` 82, `RotteAnalisi.cs` 52, `RispostaVerdetto.cs` 30, `BloccoArchivio.cs` 23, `Rapporto.cs` 20, `verdetto.js` 19, `Web.cs` 15, `Servizi.cs` 8, `ConfigurazioneViva.cs` 7, `StatoCollegamento.cs` 6, `Archivio.cs` 4, `RotteConfigurazione.cs` 4, `SensoriDiProva.cs` 4.

### Strumenti e prove
Nuovi: `test_sqlite_v04431.py`, `test_compat_v04431.py`, `test_verdetto_v04431.py`, `test_strumenti_v04431.py`, `ricalcolo_verdetto.py`, `verifica_roadmap.py`, `test_verifica_roadmap.py`, `evidenze_da_baseline.py`, `tools/roadmap/`, `V04431Checks1/2/3.cs` (ContractChecks), e, di questo lavoro: `test_riserve_v04431.py`, `test_regressioni_v04431.py`, `test_cybersecurity_v04431.py`, `stress_v04431.py`.
Modificati: `baseline_g00.sh` (aggiunte le suite di questo lavoro; la prova di carico NON e nella baseline), `evidenze_da_baseline.py` (non sovrascrive con NOT_RUN una `stress_tests.json` vera), `manifest_sorgente.py`, `verifica_pacchetto.py`, e i test delle versioni precedenti: numero di versione (`V043xChecks1.cs`, `Avvia_Raccoglitore.cmd`) e verdetto (`test_verdetto_v0442.py`, `test_analisi_v0439.py`); `test_analisi_v0433.py` ora non parte nei 25 minuti prima della mezzanotte UTC (era la causa del FAIL intermittente a cavallo dell'ora).
Documenti nuovi: `BASELINE_V0443.md`, `INVENTARIO_SKIP_V04431.md`, `RAPPORTO_SQLITE.md`, `RAPPORTO_BACKUP_RESTORE.md`, `RAPPORTO_MATEMATICO.md`, `RAPPORTO_CYBERSECURITY.md`, `RAPPORTO_REGRESSIONI.md`, `RAPPORTO_STRESS_TEST.md`, `RISCHI_RESIDUI.md`, `VERIFICA_V04431.md`, questo file, `patch_ci_verifica_roadmap.yml.txt`, `STATO_ROADMAP.md` e `evidence/` (generati).

## Correzione 1 dopo l'audit (v0.4.43.1)
Lavoro fatto sull'albero della 0.4.43.1 prima della consegna, su otto rilievi dell'audit (F-1 ... F-8) e sulle prove deboli. Nessuna riga di Geo, nessun `Directory.Build.props`, `GET /api/letture` e i numeri di «verdetto v1» invariati. Il documento che spiega i comandi da eseguire e' `docs/VERIFICA_V04431.md`; il disegno e' la sezione 26.7 («Correzioni dopo l'audit») di `docs/designs/analisi-telemetria.md`.
| Rilievo | Che cosa e' cambiato | Prova |
|---|---|---|
| F-1 | la classificazione di ogni skip e' un DATO (`tools/roadmap/skip_classificati.json`): un skip ignoto e' «non classificato» e blocca; un critico non si approva mai e blocca G00-C04; le approvazioni sono per id di skip, mai per testo o jolly | `test_verifica_roadmap.py` (F1), `test_strumenti_v04431.py` (F1) |
| F-2 | ogni PASS ha log con sha256, ricalcolati dal verificatore (conteggi, righe di esito, codice di uscita); comando registrato; un log per piattaforma che mostra la piattaforma; hash dei sorgenti sempre ricalcolato; approvazioni del proprietario firmate HMAC-SHA256 | `test_verifica_roadmap.py` (F2a, F2b, F2c, F2d) |
| F-3 | `supplementari_non_eseguiti_bloccano_go` e' vero; ENG/DET/MAT/DB/REG NOT_RUN o FAIL bloccano il GO; le evidenze si generano dai log | `test_verifica_roadmap.py` (F3), `test_strumenti_v04431.py` |
| F-4 | l'evidenza di stress e' NOT_RUN se un profilo richiesto non e' stato eseguito, e punta ai suoi log | `test_strumenti_v04431.py` (TestStress) |
| F-5 | tolti gli output generati vecchi (STATO_ROADMAP, GATE_G00_DECISION, evidence/*.json); si rigenerano solo con gli strumenti; `GATE_G00_DECISION.md` lo scrive il verificatore con la sezione della firma vuota | `test_verifica_roadmap.py` (F5) |
| F-6 | frase di v2: decimali sufficienti quando la copertura arrotondata e' uguale alla soglia («49.95 %»); mai frammenti vuoti «Mesi:  Giorni: » | ContractChecks `F-6` (2 controlli) |
| F-7 | questo elenco; il testo di `--aiuto` sull'istantanea; i codici di uscita di `patch_ci_verifica_roadmap.yml.txt` | `test_strumenti_v04431.py` (TestTestiDiAiuto, F-7) |
| F-8 | `RAPPORTO_REGRESSIONI.md`: la perdita con kill -9 e' un intervallo su 5 esecuzioni (min, max, mediana), dichiarata non ripetibile; la proprieta' provata e' l'invariante di riconciliazione | `test_regressioni_v04431.py` (REG-007), `test_strumenti_v04431.py` |
Strumenti nuovi di questo ciclo: `tools/derivazione_log.py` (derivazione dai log), `tools/roadmap/skip_classificati.json` (registro degli skip), `tools/firma_approvazione.py` (strumento del proprietario), `tools/stress_evidenza.py` (evidenza di stress), `tools/ricalcolo_grezzo.py` (ricalcolo indipendente da letture grezze); riscritti `tools/verifica_roadmap.py`, `tools/evidenze_da_baseline.py`, `tools/inventario_skip.py`; `baseline_g00.sh` scrive `esiti.tsv`, la sezione «piattaforma» e i passi «Puro ...»; `smoke_collector_windows.ps1` ha `-LogDir` (mai eseguito: nessun pwsh). In piu', ogni prova che avvia il programma gli da' la sua porta con `RACCOGLITORE_PORTA` (`test_analisi_v0432`, `test_analisi_v0433`, `test_correzioni_v0434`, `test_raccoglitore_v0431`, `test_regressioni_v04431`, `browser_raccoglitore_v0434.mjs`), e `TestPorte` fallisce se una prova cita una porta vietata fuori dall'elenco motivato. `test_base_v0443.py` (Parte 6) usa i nomi interi del registro degli skip.\nProve deboli: MAT-015 non e' piu' una tautologia (ricalcolo da letture GREZZE, `tools/ricalcolo_grezzo.py`, per v1 e v2, con i casi esattamente al limite); R-2c e' un «LIMITE NOTO» contato a parte (`LIMITE_NOTO=1`), non un PASS; `test_analisi_v0439.py` ha di nuovo due rapporti indipendenti con l'orologio vero su un periodo chiuso; `test_analisi_v0433.py` dichiara le tre asserzioni piu' deboli e perche' la forma stretta non si puo' ripristinare (l'orologio iniettato esiste solo per `--rapporto`).

### Tutti i file di prova modificati rispetto alla 0.4.43 (dal confronto vero)
Elenco ricavato con il `diff -rq` indicato sopra, filtrato sui file di prova (`tests/`, `tools/test_*.py`, `tools/browser_*.mjs`, `tools/comune_v0443.py`). I file NUOVI sono nell'elenco «Nuovi» sopra e nella tabella in fondo. Per ogni file modificato il motivo:
| File | Motivo |
|---|---|
| `tests/SwissFm.ContractChecks/Program.cs` | versione 0.4.43.1; il controllo «Building dossier: bad and missing EGID rejected» e' diviso in due (salto parziale silenzioso, ora SKIP SK21); asserzioni invariate |
| `tests/SwissFm.ContractChecks/V0435Checks1.cs` | versione 0.4.43.1 (la biblioteca a tre numeri resta 0.4.43) |
| `tests/SwissFm.ContractChecks/V0436Checks1.cs` | versione 0.4.43.1 |
| `tests/SwissFm.ContractChecks/V0437Checks1.cs` | versione 0.4.43.1 |
| `tests/SwissFm.ContractChecks/V0438Checks1.cs` | versione 0.4.43.1 |
| `tests/SwissFm.ContractChecks/V0439Checks1.cs` | versione 0.4.43.1 |
| `tests/SwissFm.ContractChecks/V0440Checks1.cs` | versione 0.4.43.1 |
| `tests/SwissFm.ContractChecks/V0441Checks1.cs` | versione 0.4.43.1 |
| `tests/SwissFm.ContractChecks/V0442Checks1.cs` | versione 0.4.43.1 |
| `tests/SwissFm.ContractChecks/V0443Checks1.cs` | versione 0.4.43.1; `NoStamp` toglie anche la riga «Identita' dell'istantanea» (porta l'istante) |
| `tests/SwissFm.ContractChecks/V0443Checks2.cs` | alcuni helper da `private` a `internal` per riusarli in V04431Checks1/3; nessuna asserzione cambiata |
| `tools/browser_analisi_v0439.mjs` | solo il commento sulle porte: non nomina piu' le porte vietate |
| `tools/browser_collegare_v0441.mjs` | solo il commento sulle porte |
| `tools/browser_grafici_v0440.mjs` | solo il commento sulle porte |
| `tools/browser_raccoglitore_v0434.mjs` | commento sulle porte; il programma parte con `RACCOGLITORE_PORTA` (nessun ritorno alla porta usuale del prodotto) |
| `tools/browser_uso_v0435.mjs` | solo il commento sulle porte |
| `tools/browser_uso_v0436.mjs` | solo il commento sulle porte |
| `tools/browser_uso_v0438.mjs` | versione 0.4.43.1; commento sulle porte |
| `tools/browser_verdetto_v0442.mjs` | commento sulle porte; il verdetto predefinito e' v2 (CV(RMSE) 10.3 invece di 8.4 con v1, frase «non calcolabile» con la copertura); la nuova tabella «Copertura dei dati» sposta la tabella dei periodi di una posizione; nuova prova MAT-019 della tabella |
| `tools/comune_v0443.py` | nuova funzione `limite()` e riga `TOTALE ok=.. FAIL=.. LIMITE_NOTO=..` (R-2c e' un limite noto, non un PASS) |
| `tools/test_analisi_v0432.py` | versione 0.4.43.1; 7 righe `#` nei CSV (c'e' anche l'identita' dell'istantanea); `RACCOGLITORE_PORTA` nell'ambiente |
| `tools/test_analisi_v0433.py` | versione 0.4.43.1; `RACCOGLITORE_PORTA` nell'ambiente; attesa della mezzanotte UTC, «oggi» degli scarti preso dai dati, ore del periodo fra i valori possibili dell'orologio: tre asserzioni piu' deboli, DICHIARATE nel file con il motivo |
| `tools/test_analisi_v0439.py` | versione 0.4.43.1; lo zip ha anche `istantanea.json`; identita' byte per byte con `--prova-orologio`; RIPRISTINATO il confronto fra due rapporti indipendenti con l'orologio vero su un periodo chiuso (solo l'istante e, se il mese e' in corso, la copertura delle righe di quel mese, dichiarato) |
| `tools/test_base_v0443.py` | versione 0.4.43.1; Parte 6 (inventario degli skip) con i nomi interi del registro: SK12 e SK20 non critici, SK14 critico, un nome troncato e' non classificato e blocca; lo zip della pagina ha nove file (anche `istantanea.json`, ultimo); le righe «Prodotto il»/«Istantanea» si cercano nei soli CSV |
| `tools/test_collegare_v0441.py` | versione 0.4.43.1; lo zip ha anche `istantanea.json`; commento sulle porte |
| `tools/test_correzioni_v0434.py` | commento sulle porte; `RACCOGLITORE_PORTA` nell'ambiente |
| `tools/test_correzioni_v0437.py` | versione 0.4.43.1; commento sulle porte |
| `tools/test_correzioni_v0443.py` | la frase «non sono coperti» si cerca nei soli CSV (lo zip ha anche `istantanea.json`) |
| `tools/test_grafici_v0440.py` | versione 0.4.43.1; lo zip dei sensori finti ha anche `FINTO_istantanea.json` (con «sensori_finti»: vero); commento sulle porte |
| `tools/test_raccoglitore_v0431.py` | versione 0.4.43.1; `RACCOGLITORE_PORTA` nell'ambiente |
| `tools/test_uso_v0435.py` | solo il commento sulle porte |
| `tools/test_uso_v0436.py` | versione 0.4.43.1; commento sulle porte |
| `tools/test_uso_v0438.py` | versione 0.4.43.1; commento sulle porte |
| `tools/test_verdetto_v0442.py` | versione 0.4.43.1; chiede «metodo=v1» per nome (`qv`): questa suite prova i numeri di v1, il predefinito della rotta e' ora v2; commento sulle porte |
Nuovi file di prova: `tools/test_sqlite_v04431.py`, `tools/test_compat_v04431.py`, `tools/test_verdetto_v04431.py`, `tools/test_riserve_v04431.py`, `tools/test_cybersecurity_v04431.py`, `tools/test_regressioni_v04431.py`, `tools/test_strumenti_v04431.py`, `tools/test_verifica_roadmap.py`, `tests/SwissFm.ContractChecks/V04431Checks1.cs`, `V04431Checks2.cs`, `V04431Checks3.cs`.

## Difetti corretti rispetto alla 0.4.43
| Difetto | Correzione | Prova |
|---|---|---|
| R-1: archivio danneggiato con un `-wal` non messo da parte con gli stessi byte | preimmagine copiata prima di aprire SQLite | `test_riserve_v04431.py` (5 casi), `R-1` in ContractChecks |
| R-2: `.lock` cancellato e primo programma senza configurazione: un secondo partiva; processo esterno su archivio DELETE non visto | timeout di 1 s e `BEGIN EXCLUSIVE`; il secondo esce con 4. Resta solo il lettore fermo in DELETE (RR-05) | `test_riserve_v04431.py` (R-2a, R-2a', R-2b, R-2b'), DB-005, DB-006 |
| R-4: pulizia dei residui con `$` invece di `\z` | `\z` | `test_riserve_v04431.py` (R-4) |
| Ripristino non reversibile dopo un guasto | preimmagine e ritorno allo stato di prima | DB-013 (ogni punto) |
| Copie e riferimenti con il modo di base | 0600 su Linux | `RAPPORTO_BACKUP_RESTORE.md` |
| Controllo Geo «Building dossier: bad and missing EGID rejected» saltava la meta senza dirlo (salto parziale silenzioso) | diviso in due: `Check` per l'EGID errato, `GeoCheck` per quello mancante; ora la parte saltata stampa SKIP | ContractChecks: 455 superati, 0 falliti, 21 saltati (prima 404/0/20) |
| `manifest_sorgente.py` su una cartella inesistente dava l'impronta del nulla con uscita 0 | errore con frase, uscita 2 | `test_strumenti_v04431.py` (19 prove) |
Nota sulle etichette: il rapporto del lavoro sul prodotto usava «R-1/R-2/R-4» per altre cose; le riserve vere della 0.4.43 sono quelle della tabella, e sono quelle controllate dalla prova.

## Confronto con la v0.4.43
| Voce | 0.4.43 | 0.4.43.1 |
|---|---|---|
| ContractChecks | 404 superati, 0 falliti, 20 saltati | 455 / 0 / 21 |
| Controlli saltati stampati come SKIP | 20 (uno parziale silenzioso) | 21 |
| Secondo programma con `.lock` cancellato | parte (dopo 30 s di sonda) | esce con 4 entro 15 s |
| Ripristino interrotto | non provato in ogni punto | provato in ogni punto (DB-013) |
| API e rapporti precedenti | - | `/api/letture` identico byte per byte; nessuna rotta o campo perso; CSV con righe di dati uguali (REG-017, REG-018) |
| Perdita dei messaggi con kill -9 | non misurata | misurata: `docs/RAPPORTO_REGRESSIONI.md`; NON corretta (RR-01) |
| Carico | non misurato | 10 ... 2000 punti, riconciliazione senza differenze (`docs/RAPPORTO_STRESS_TEST.md`); 10000: NOT_RUN |

## Correzione 2 (ciclo 2, solo strumenti e documenti)
G-1 politica in-tree in strict (uscita 64 per alternative), G-2 hash nei log, G-3 piattaforma dalla stessa corsa, G-4 file di decisione coerenti, G-5 SK08-SK11 e SK20 critici (20 critici, 1 non critico, 0 dipendenti), G-6 test del mese chiuso con due istanti e limiti giornalieri MAT-015, G-7 HMAC sull'intera voce. File toccati: `tools/verifica_roadmap.py`, `derivazione_log.py`, `manifest_sorgente.py`, `firma_approvazione.py`, `baseline_g00.sh`, `evidenze_da_baseline.py`, `stress_evidenza.py`, `roadmap/skip_classificati.json`, `roadmap/SCHEMA_EVIDENZE.md` e le prove corrispondenti. `src/` invariato. Dettagli: design §26.7.1.

## Non cambiato di proposito
Codice di Geo; coda MQTT volatile; regola d'arrivo del contatore; limite di 2000 sensori; avvio con modello mancante. Vedi `docs/RISCHI_RESIDUI.md`.
