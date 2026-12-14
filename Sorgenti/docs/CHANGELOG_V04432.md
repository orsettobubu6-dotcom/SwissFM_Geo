# Changelog 0.4.43.2 - Qualificazione ingegneristica e portabilita' delle prove (lato PRODOTTO)

Base: 0.4.43.1 (sorgenti estratti da `SwissFM_Geo_v0.4.43.1_SORGENTI.zip` in una cartella a parte e confrontati con `diff -rq`; i conteggi di righe sotto sono `diff` reali). Non cambiano: SwissFM Geo (`Directory.Build.props` resta 0.4.34, nessun file di Geo), il limite di 2'000 sensori, i comandi verso gli impianti (non ce ne sono), le soglie, il testo dei limiti di «verdetto v1» e «v2» (sha256 uguale, MAT-017), `GET /api/letture`. **Nessuna prova e' stata tolta o indebolita**: i controlli rinominati lo sono con un sed inverso che riproduce il file di prima byte per byte. **Questo non e' un giudizio di prontezza Enterprise.**
Questo elenco riguarda i file del prodotto, delle prove del prodotto e dei documenti del prodotto. Gli strumenti di verifica (`verifica_roadmap.py`, `evidenze_da_baseline.py`, `stress_evidenza.py`, `firma_approvazione.py`, `verifica_pacchetto.py`, `manifest_sorgente.py`, `inventario_skip.py`, `tools/roadmap/**`, `baseline_g00.sh`, i workflow) e i rapporti degli strumenti sono di un altro lavoro e non sono elencati qui.

## 1. Prodotto (`src/`)
| File | Righe | Perche' |
|---|---|---|
| `src/SwissFm.Analisi/Qualificazione.cs` | nuovo, 109 | classi di copertura v1 (alta/buona/parziale/insufficiente), copertura per ora del giorno, giorno, mese, buchi per fascia, regola del mese scoperto (DA CONFERMARE DAL PROPRIETARIO); decisioni sui numeri interi |
| `src/SwissFm.Analisi/Verdetto.cs` | +30 -4 | indicatori solo riportati (RMSE, MAE, bias, gradi di liberta', parametri stimati); la qualificazione e' un campo in piu': le parole, le frasi e le soglie di v1 e v2 non cambiano |
| `src/SwissFm.Analisi/ConfrontoModello.cs` | +3 -1 | `OreMisuratePerSerie`: ore misurate per ogni serie del modello (copertura per coppia) |
| `src/SwissFm.Collector/Presentazione/RispostaVerdetto.cs` | +43 -3 | campi JSON in piu' (`qualificazione_copertura`, `copertura_per_coppia`, `convenzioni_statistiche`, e per risoluzione `rmse_kwh`, `mae_kwh`, `bias_kwh`, `gradi_liberta`, `parametri_stimati`); righe `#` nel CSV |
| `src/SwissFm.Collector/Presentazione/Pagina/verdetto.js` | +16 -2 | la tabella «Copertura dei dati» mostra classe, mesi sotto il 50 %, copertura per mese, fasce dei buchi, righe per coppia, versione del metodo, indicatori: solo testo e tabella (nessun grafico nuovo) |
| versione 0.4.43.2 | | `SwissFm.Analisi.csproj`, `SwissFm.Collector.csproj`, `Program.cs` (due righe), tre `.cmd` di `packaging/raccoglitore/`, `LEGGIMI.txt` (ASCII, CRLF) e `README.md` (nuova sezione in testa) |

## 2. Prove nuove
| File | Che cosa |
|---|---|
| `tests/SwissFm.ContractChecks/V04432Checks1.cs` (327 righe) | MAT-001 ... MAT-020 con la numerazione NUOVA, piu' `MAT431-REGRESSIONE` (le classi non cambiano nessun numero di v1 e v2 su 6 serie); registrato in `Program.cs` dopo `V04431Checks3` |
| `tools/test_matematica_v04432.py` (236 righe) | MAT sul programma vero (porta 18766) con ricalcolo indipendente dalle letture grezze: 59 controlli |
| `tools/test_cybersecurity_v04432.py` (310 righe) | SEC-001 ... SEC-020 (Geo vero in rete privata + Raccoglitore); `test_cybersecurity_v04431.py` resta |
| `tools/test_compat_v04432.py` (121 righe) | compatibilita' con archivi e configurazioni 0.4.41, 0.4.42, 0.4.43 e, nuova, 0.4.43.1 (REG-002 ... REG-005); `test_compat_v04431.py` resta |
| `tools/test_regressioni_v04432.py` (1020 righe) | REG-001 ... REG-019 con la numerazione NUOVA (REG-005 aggiornamento dalla 0.4.43.1, REG-010 disco pieno su tmpfs, REG-012 ripristino di una copia piu' vecchia, REG-018 riproduzione dei rapporti precedenti); REG-020 ... REG-025 non sono piu' scenari di questa suite: li prova la suite pura `tools/test_evidenze_v04432.py` (REG-021 ... REG-025 PASS; REG-020 «seconda macchina» e' `REQUIREMENT_UNKNOWN` sulla stessa macchina: `RAPPORTO_EVIDENZE.md`, sezione 9); `test_regressioni_v04431.py` resta, con la numerazione vecchia |
| `tools/browser_visiva_v04432.mjs` (279 righe) + `tests/riferimenti_visivi/` (24 file) | regressione visiva: 15 controlli funzionali, 12 immagini di riferimento, confronto PNG in puro JavaScript (vedi `RAPPORTO_REGRESSIONE_VISIVA.md`) |

## 3. Prove esistenti modificate (e perche')
| File | Modifica | Perche' |
|---|---|---|
| `tests/SwissFm.ContractChecks/V04431Checks2.cs` | +20 -20: `MAT-0xx` -> `MAT431-0xx` | i vecchi controlli lasciano il posto alla numerazione nuova MAT-001...020; restano tutti, con il prefisso `MAT431-` (sed inverso = file originale) |
| `tools/test_verdetto_v04431.py`, `tools/browser_verdetto_v0442.mjs` | stesso cambio di prefisso | idem (sed inverso = file originale) |
| `tests/SwissFm.ContractChecks/V0435...V0442Checks1.cs`, `Program.cs` | numero di versione | 0.4.43.1 -> 0.4.43.2; un controllo del `README.md` (`StartsWith`) aggiornato alla nuova prima riga |
| `tools/test_analisi_v0432.py`, `_v0433.py`, `_v0439.py`, `test_collegare_v0441.py`, `test_correzioni_v0437.py`, `test_grafici_v0440.py`, `test_raccoglitore_v0431.py`, `test_uso_v0436.py`, `test_uso_v0438.py`, `test_verdetto_v0442.py`, `browser_uso_v0438.mjs` | il numero di versione in 1-2 righe ciascuna, piu' la riga `sys.dont_write_bytecode` del ciclo 2 (H-7) | le prove asseriscono la versione del prodotto |
| `tools/test_api_security_v0443.py` | +35 -6 | la porta di Geo e' configurabile (`SWISSFM_PORTA_GEO`, predefinita 8765) e `--rete-privata` la esegue sotto `unshare -n` con il loopback acceso; nessuna asserzione indebolita: i numeri `8765` scritti nelle asserzioni seguono la variabile |
| `tools/browser_uso_v0438.mjs` | +7 -2 | STABILIZZATA: la prova ora attende la FINE del caricamento di «Impostazioni» (vedi 5); un controllo in piu' |
| `tools/ricalcolo_grezzo.py` | +41 -4 | il ricalcolo indipendente calcola anche n, gradi di liberta', RMSE, MAE, bias e la qualificazione di copertura |
| `tools/stress_v04431.py` | +7 -0 | (corsa finale del coordinatore) un rifiuto di `--controlla` sotto i 2'000 sensori e' un ERRORE con uscita 2, non piu' «limite del prodotto» (succedeva con il programma non compilato); riga `LIMITE_NOTO STRESS-10000 NESSUNO {json}` per il profilo da 10'000 (che resta NOT_RUN: il prodotto accetta 2'000 sensori); i log restano in `--cartella-log`, riferiti per nome di file |
| `tools/test_riserve_v04431.py` | +2 -0 | `LIMITE_NOTO DB-006 RR-05` dopo R-2c (il lettore fermo non e' rilevato) |
| `tools/test_sqlite_v04431.py` | +7 -0 | `REQUISITO_NON_SODDISFATTO GEO-x RR-03` dopo ognuno dei sei controlli di Geo dopo un ripristino |
| `docs/RAPPORTO_CYBERSECURITY.md`, `RAPPORTO_MATEMATICO.md`, `RAPPORTO_REGRESSIONI.md`, `docs/designs/analisi-telemetria.md` (sezione 27) | aggiornati | i testi della 0.4.43.1 restano in coda come storia |

## 4. Righe diagnostiche (formato comune con gli strumenti)
`REQUISITO_NON_SODDISFATTO <id> <rischio> <json>`: una prova che PASSA e documenta un requisito non soddisfatto (perdita con kill -9, REG-007 e REG-009b, REG-010 -> RR-01; modello mancante all'avvio, REG-019 -> RR-09; Geo dopo il ripristino -> RR-03). `LIMITE_NOTO <id> <rischio> <json>`: limite noto (lettore fermo -> RR-05; mesi/anno tipo MAT-020 e limiti di sicurezza con rischio `NESSUNO` dove la lista dei rischi non ha una voce: da assegnare). Nessuno di questi difetti e' stato corretto: sono documentati.

## 5. Prova instabile `browser_uso_v0438.mjs`: causa e correzione
Fallimenti osservati (3 su 7 corse prima della correzione, nei controlli «il punto di raccolta che non risponde», 20.H e 20.I). **Causa: un comportamento del PRODOTTO (RR-27, aperto, G08, non corretto), che la prova esponeva:** `apri()` di `impostazioni.js` rilegge la configurazione e riempie di nuovo i campi (`riempiPunto()`), in modo asincrono, ogni volta che si apre la vista. La prova aspettava solo che il modulo esistesse e avesse un indirizzo (vero fin dalla costruzione precedente) e poi scriveva la porta 18886. Se la risposta in ritardo arrivava dopo, rimetteva 18885 e nascondeva «Salva lo stesso»: nei registri, «Salva lo stesso» salvava «porta 18885» al posto di 18886, oppure la prova di una porta chiusa non mostrava nessun risultato. Correzione (della PROVA: il prodotto non e' stato modificato): attendere la FINE del caricamento (la riga di stato non dice piu' «Caricamento…») dopo ogni apertura. Prova: 10 corse consecutive, 10 superate (139 controlli ciascuna). Questo e' il difetto del prodotto che RR-27 registra (stessa formula, stessa gravita'): una persona che scrivesse in un campo mentre la vista sta ancora caricando vedrebbe il campo riscritto; il caricamento dura millisecondi.

## 6. Correzioni dopo l'audit (ciclo di correzione 1)
Ogni punto dell'audit e' stato prima **riprodotto sull'albero corrente** (dopo l'integrazione degli strumenti) e corretto solo se si riproduceva; ogni chiusura ha una prova. Il codice di prodotto di Geo, `Directory.Build.props`, `GET /api/letture` e i numeri di «verdetto v1» e «verdetto v2» non sono stati toccati.

| Punto | Che cosa e' cambiato | Prova |
|---|---|---|
| **G-8** (alta) un id non significa due cose | `registro_passi` nei dati (`tools/roadmap/supplementari_v04432.json`): quali passi provano ogni id e quali sono obbligatori; la stessa funzione nel convertitore, nel collettore e nel verificatore; la suite vecchia stampa `REG431-nnn` e l'ultimo passo della baseline si chiama «REG431-020 baseline completa»; `REG-020 ... REG-025` stampati da `test_evidenze_v04432.py`; il passo `Puro test_ci_v04432` entra nella baseline | `TestCorrezioniDopoAudit` in `test_strumenti_v04432.py` (riga della suite vecchia, G00 GO in linea di principio e NO-GO se si toglie un elemento, coerenza registro/baseline) e una corsa ridotta vera |
| **G-9** (alta) marcatori | `LIMITE_NOTO` e `REQUISITO_NON_SODDISFATTO` con e senza due punti, con JSON o testo libero, mai REQUIREMENT_PASS; senza gate nei dati: UNKNOWN | `test_G9_...` con le righe vere di MAT-020, DB-006, SEC-005, SEC-018 |
| **G-10** (alta) niente fuori dall'hash | pacchetto con bytecode o file esclusi rifiutato; i programmi di `tools/` non partono con bytecode sotto `tools/` e non ne scrivono; il database `fixtures/management_synthetic_2025.sqlite` e' sorgente (hash, pacchetto, `FIXTURE_SHA256` nel log) | `test_G10_...` (tre) e `test_verifica_roadmap.py` |
| **G-11** (alta) passi obbligatori nei dati | `obbligatori` per criterio e per id; baseline ridotta: NOT_RUN | `test_G11_...` e la corsa ridotta vera (G00-C08 NOT_RUN) |
| **G-12** (media) interruttori | tolti `SEC_GEO_REGISTRO`, `SWISSFM_OLD_CACHE`, `SWISSFM_BASELINE_OUT`; la baseline rifiuta di partire se uno degli altri (elenco nella testata dello script) e' impostato | `test_G12_...` |
| **G-13** (bassa) rischi residui | titolo e RR-27 erano gia' a posto; RR-08 aggiornato (la suite di Geo gira in rete privata) e RR-27 con la riproduzione | `test_i_nuovi_rischi_sono_nel_registro_dati_e_nel_documento` |
| **G-14** (bassa) maschere visive | tolte `#imp-corpo` e `#tabella`; un cambio di CSS in una copia temporanea fa FAIL (6 immagini su 12); nessun riferimento rigenerato | `test_G14_...` e tre corse pulite di `browser_visiva_v04432.mjs` |
| **G-15** (bassa) robustezza | `verifica_pacchetto.py --crea` con cartella inesistente: una frase e uscita 2; il collettore controlla gli ingressi prima di scrivere, scrive in una cartella temporanea e la rinomina alla fine: nessun albero a meta' | `test_G15_...` |
| **G-16** (bassa) mese senza misure | un mese senza nessuna misura limita la classe a «parziale, con riserva» (additivo, DA CONFERMARE DAL PROPRIETARIO); design 27.4 e `RAPPORTO_MATEMATICO.md` | quattro controlli `MAT-008` in `V04432Checks1.cs`, il ricalcolo indipendente |
| Prove deboli | `... or True` in `test_regressioni_v04432.py` (tre), controllo dell'ascolto in `test_api_security_v0443.py` (senza `ss` valeva `True`: ora legge `/proc/net/tcp`), righe morte `... if False else None` tolte, tranne una: `rc, o = old.run([...]) if False else (subprocess.run([...]))` in `test_regressioni_v04431.py` (riga 225) e in `test_regressioni_v04432.py` (riga 235) e' un'espressione con ramo fisso (il ramo `old.run` non si prende mai), innocua e **lasciata com'e'** per non cambiare codice gia' provato; ciclo 2: anche le due tautologie `... or True` di `test_regressioni_v04431.py` (righe 269 e 445) sono diventate asserzioni vere, nella stessa forma gia' provata in `test_regressioni_v04432.py` (non eseguite qui: servono il prodotto) | le suite stesse |
| Porte vietate | `tools/porte_vietate.py`: sorveglianza di `/proc/net/tcp(6)` all'inizio e alla fine di ogni passo della baseline | `test_la_sorveglianza_delle_porte_vietate_legge_solo_i_socket_in_ascolto` |

File di prova nuovi o cambiati in questo ciclo: `tools/test_strumenti_v04432.py`, `tools/test_evidenze_v04432.py`, `tools/test_verifica_roadmap.py`, `tools/test_ci_v04432.py`, `tools/test_regressioni_v04431.py`, `tools/test_regressioni_v04432.py`, `tools/test_cybersecurity_v04431.py`, `tools/test_cybersecurity_v04432.py`, `tools/test_api_security_v0443.py`, `tools/test_matematica_v04432.py`, `tools/browser_visiva_v04432.mjs`, `tests/SwissFm.ContractChecks/V04432Checks1.cs` (478 -> 482 controlli superati, 0 falliti, 21 saltati). Nel prodotto: `src/SwissFm.Analisi/Qualificazione.cs`, `src/SwissFm.Collector/Presentazione/RispostaVerdetto.cs` (`mesi_senza_misure`), `src/SwissFm.Collector/Presentazione/Pagina/verdetto.js` (una riga solo se non vuoto).

## 7. Correzioni dopo il secondo audit (ciclo di correzione 2, l'ultimo)
Solo `tools/`, `docs/` e il disegno, tranne una parola di prodotto (H-5). Ogni punto ha una prova pura in `tools/test_evidenze_v04432.py` o `tools/test_strumenti_v04432.py`.

| Punto | Che cosa e' cambiato | Prova |
|---|---|---|
| **H-1** (media) obblighi per criterio | gli obblighi di `registro_passi` si valutano sull'**unione** dei record di un criterio; i dati elencano i **record attesi** (`record_attesi`, 16 file) e il file `linux/log/esiti.tsv` della baseline (nel manifest); un record tolto con indice e manifest riscritti rende l'albero incompleto e i suoi criteri NOT_RUN; un passo obbligatorio assente da `esiti.tsv` lascia NOT_RUN i controlli che lo esigono | `TestH1UnioneEObblighi` (sonde s10 e s11, ogni record atteso tolto a turno, ogni passo obbligatorio tolto a turno) |
| **H-2** | `baseline_g00.sh --elenca-passi` stampa i 49 passi senza eseguire nulla; la prova di coerenza con il registro legge i nomi veri; il collettore rifiuta un registro che esige un passo che lo script non esegue; la testata non promette piu' «un test tiene i due uguali» senza dire come | `test_G8_...`, `TestCicloDue.test_H2_...` (rinominare un passo fa fallire) |
| **H-3** | CI-001 ... 020: 8 `REQUIREMENT_PASS` (provati dal testo) e 12 `REQUIREMENT_UNKNOWN` con «flusso mai eseguito su GitHub»; EVD-001 e REG-020 `UNKNOWN` sulla stessa macchina, `PASS` con un host diverso registrato (hash di nome host + machine-id in `provenance.json`, ricalcolato dal verificatore); questi id **bloccano il GO di G00** come un NOT_RUN obbligatorio (DA CONFERMARE DAL PROPRIETARIO) | `TestH3H6.test_H3_...` (sei), `docs/RAPPORTO_CI.md` sezione 6b |
| **H-4** | questo documento, `VERIFICA_RACCOGLITORE_V04432.md` (482 controlli, REG-020 ... 025, regola G-16, MAT-020 -> RR-22, matrice) e i conteggi di riga di §1-§3 ricalcolati dal diff reale contro le sorgenti 0.4.43.1; §5 allineato a RR-27; la riga `if False else` rimasta e' spiegata in §6 | `test_H4_...` |
| **H-5** | la frase di G-16 comincia con la maiuscola quando non declassa («Un mese del periodo non ha nessuna misura: ...»); esempio svolto del confine delle 24 ore (98.9 % «alta» -> «parziale, con riserva») nel disegno 27.4 e in `RAPPORTO_MATEMATICO.md`, scritto che e' **brusco** e che attende la decisione del proprietario | ContractChecks 482/0/21 (rieseguito), `test_H5_...` |
| **H-6** | un record NOT_RUN non ha risultato PASS ne' TEST_FAIL; `soddisfatto` e' falso per ogni `REQUIREMENT_FAIL` (MAT-020, SEC-018, ...) senza bloccare G00 come «non eseguito»; i controlli di contraddizione sono nel validatore dell'albero | `TestH3H6.test_H6_...` (quattro) |
| **H-7** | ogni programma sotto `tools/` imposta `sys.dont_write_bytecode = True` prima di importare un fratello; il rifiuto dice il percorso del bytecode; `-B` non e' piu' necessario | `test_H7_...` (tre) |
| **H-8** | un campionatore in secondo piano (`porte_vietate.py --campiona`, circa ogni 2 s) guarda `/proc/net/tcp(6)` durante ogni passo: una porta vietata vista = FAIL con ora e porta | `test_H8_...` (tre, una sul passo vero estratto dallo script) |
| **H-9** | `dotnet build-server shutdown` alla fine e nel trap; `processi_dotnet.txt` dice quali processi avviati dalla corsa restano | `test_H9_...` (due) |
| Tautologie | `... or True` di `test_regressioni_v04431.py` (due) sostituiti dalle forme gia' provate in `test_regressioni_v04432.py` | `test_nessuna_tautologia_or_True_...` (statica; la suite stessa gira nella baseline del coordinatore) |

**Totali del ciclo 2:** le quattro suite pure danno 54 / 105 (4 saltate senza SWISSFM_REL_BASE, 3 con) / 65 (1 saltata) / 25 prove, 0 fallite, due volte di seguito; ContractChecks 482/0/21. In `src/` e `tests/` e' cambiata una sola riga (`Qualificazione.cs`, H-5).


## 8. Correzioni del coordinatore durante la corsa finale (07.12.2026)

Trovate eseguendo davvero la procedura completa, dopo i due cicli di correzione; NON ricontrollate dall'auditor indipendente.

- `tools/raccogli_evidenze.py`: i diagnostici (difetti documentati) si dichiarano solo per i passi registrati per quell'id, con la stessa regola del verificatore. Prima il raccoglitore dichiarava REG-007, REG-009 e REG-019 anche per la suite vecchia `test_regressioni_v04431` (che stampa `REG431-…`): il verificatore rifiutava due schede come non valide (uscita 4) e G00-C05 e G00-C07 risultavano non provati.
- `tools/stress_v04431.py`: vedi la tabella (rifiuto sotto il limite = errore).
- Dopo queste due modifiche la baseline completa e la prova di carico sono state rifatte da capo (l'impronta dei sorgenti era cambiata).
