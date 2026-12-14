# Verifica v0.4.43.2 - Raccoglitore dei sensori: qualificazione ingegneristica e portabilita' delle prove (lato PRODOTTO)

Data: 07.12.2026. Base: 0.4.43.1. SwissFM Geo non cambia (`Directory.Build.props` resta 0.4.34). Disegno: `docs/designs/analisi-telemetria.md`, sezione 27. Elenco delle modifiche: `docs/CHANGELOG_V04432.md`. Questo file riguarda il prodotto e le sue prove; gli strumenti di verifica, le evidenze, la CI, Windows/Linux e i rischi residui hanno i loro rapporti (altro lavoro).
**Mai avviato su Windows. Nessun Mosquitto, nessun sensore vero. Nessun giudizio di prontezza Enterprise.** Quando le prove di una fase non coprono un requisito, e' scritto qui, non dedotto.

## Fasi del lato prodotto
| Fase | Esito |
|---|---|
| H - matematica del verdetto (classi di copertura, indicatori, MAT-001...020) | fatta; classi, regola del mese scoperto e **regola del mese senza nessuna misura (G-16, soglia di 24 ore, brusca: esempio in `RAPPORTO_MATEMATICO.md`)** sono una PROPOSTA da confermare |
| G - sicurezza delle API (SEC-001...020; suite di Geo eseguita davvero in rete privata) | fatta; SEC-015 non e' scritto qui; SEC-003/004/005 non applicabili al Raccoglitore |
| K - regressioni (REG-001...019 con la numerazione nuova) | fatta; **REG-021...025 sono PASS** (provati dalla suite pura `tools/test_evidenze_v04432.py`, non piu' «NOT_RUN coperti dagli strumenti»); **REG-020 («verifica da una seconda macchina») e' `REQUIREMENT_UNKNOWN`** finche' la provenienza non registra un host diverso da quello della baseline (ciclo 2, H-3: `docs/RAPPORTO_EVIDENZE.md`, sezione 9) e come tale blocca il GO di G00 (DA CONFERMARE DAL PROPRIETARIO) |
| L - regressione visiva (VIS-001...016, 12 immagini di riferimento) | fatta; i riferimenti sono una base per le regressioni FUTURE |
| prova instabile `browser_uso_v0438.mjs` | causa trovata: un comportamento del PRODOTTO (RR-27: «Impostazioni» rilegge la configurazione in modo asincrono) che la prova esponeva; il prodotto non e' stato modificato, la prova ora attende la fine del caricamento: 10 corse su 10 superate |
| stress: marcatore per i 10'000 sensori, log rilocabili | fatto; il profilo resta NOT_RUN |

## Esiti (Linux, un solo operatore, 07.12.2026; ogni prova nuova o cambiata di sostanza due volte)
| Prova | Esito |
|---|---|
| Compilazione Debug e Release `-warnaserror` | 0 avvisi, 0 errori |
| ContractChecks | **482** superati, 0 falliti, 21 saltati (di Geo: GeoPackage assente); prima 457/0/21 (478 prima del ciclo di correzione 1, che ha aggiunto i quattro controlli `MAT-008` della regola G-16); rieseguito dopo il ciclo 2 (la frase di G-16 comincia con la maiuscola): 482/0/21 |
| Suite Python del prodotto (20 serie della lista della 0.4.43.1, piu' le nuove) | tutte superate (`test_base_v0443`: 125/0 alla seconda corsa, dopo la correzione di una versione scritta nella prova) |
| `test_matematica_v04432` | 59/0, due volte |
| `test_cybersecurity_v04432` | 352 ok, 0 falliti, 3 NOT_APPLICABLE, 1 NOT_RUN, 5 LIMITE_NOTO; due volte; contiene la suite di Geo (239/0, rete privata) |
| `test_compat_v04432` | 60/0, due volte |
| `test_regressioni_v04432` | 350/0, due volte (le prime due corse ebbero un errore della prova in REG-018b, corretto: vedi `RAPPORTO_REGRESSIONI.md`) |
| `browser_visiva_v04432` | 42 ok, 0 falliti, due volte di confronto (0 pixel diversi) |
| `browser_uso_v0438` | 10 corse consecutive, 139-159 controlli ciascuna, 0 falliti |
| altri 8 script nel browser | tutti superati |
| SQL, Geo con archivio ripristinato (rete privata), avvio del file pubblicato | superati |
| `test_api_security_v0443` | ESEGUITA (239/0) sotto `unshare -n` con il loopback acceso: la 8765 del computer non e' stata toccata |

## Matrice di plausibilita'
La plausibilita' di ogni affermazione qui sotto deriva da dipendenze coerenti, risorse disponibili, rischi identificati e risultati misurabili. Nessuna percentuale di probabilita' e' attribuita.
| Affermazione | Dipendenze | Risorse | Rischio identificato | Risultato misurato | Stato |
|---|---|---|---|---|---|
| i numeri di v1 e v2 non sono cambiati | nessuna: la qualificazione e' un campo in piu' | sorgenti 0.4.43.1 a confronto | un v3 nascosto | sha256 dei testi `Limiti` uguale; `MAT431-REGRESSIONE` su 6 serie; `MAT431-001...020` | plausibile |
| le classi non si sovrappongono e non dipendono dall'arrotondamento | interi (`100*c >= limite*t`) | codice e prove | 49.99 % letto come 50 % | MAT-003, MAT-004, MAT-005, MAT-006 | plausibile |
| una buona media non nasconde un mese scoperto | il mese deve essere contato nel verdetto | archivio di tre mesi costruito | soglia proposta, non decisa | MAT-008 (80.4 % «buona» -> «parziale»; marzo nominato) | plausibile, soglia DA CONFERMARE |
| un mese senza nessuna misura non si nasconde dietro una buona media (G-16) | il mese deve avere almeno 24 ore nel periodo | anno con giugno vuoto; sonda del ciclo 1 con 23, 24 e 25 ore ai bordi | soglia di 24 ore scelta da chi ha realizzato; **brusca**: 23 ore «alta» (98.9 %), 24 ore «parziale, con riserva» | MAT-008 (quattro controlli) e `RAPPORTO_MATEMATICO.md` (esempio svolto) | plausibile come regola, la soglia NON e' decisa dal proprietario |
| i numeri mostrati si ricalcolano da fuori | `tools/ricalcolo_grezzo.py` indipendente | letture grezze del programma | stesso errore in entrambi | MAT-016 (40 serie), `test_matematica_v04432` 59/0 | plausibile |
| l'API di Geo e' sicura nei casi provati | rete privata (root, `unshare`) | la sola macchina di prova | 8765 dell'utente | 239/0 in isolamento | provato nei casi elencati, non una certificazione |
| il Raccoglitore rifiuta le richieste ostili | istanza locale, broker di prova | 350 controlli | 500, tracce, lettura di file | SEC-001...020 | provato nei casi elencati |
| le regressioni sono state riprodotte con la build vecchia | build 0.4.41...0.4.43.1 compilate da sorgenti | tempo (circa 8 minuti) | numeri attesi scritti a mano | REG-002...005 confronti con la build vecchia | plausibile |
| REG-020 («seconda macchina») e REG-021...025 | gli strumenti di verifica, senza il prodotto | una sola macchina | l'«altra macchina» e' una cartella diversa della stessa macchina | REG-021...025 PASS (`test_evidenze_v04432`); REG-020 `REQUIREMENT_UNKNOWN` senza un host diverso registrato | REG-021...025 provati; REG-020 NON provato |
| nessuna perdita di letture in tutti i casi | coda in memoria, `synchronous=FULL` | amqtt, non Mosquitto | RR-01 | NON provata: REG-007/009b/010 stampano `REQUISITO_NON_SODDISFATTO ... RR-01` (perdite con kill -9) | NON plausibile come requisito: documentato, non corretto |
| un anno piu' freddo dell'anno tipo non e' un difetto del modello | il modello e' un anno tipo | nessun anno climatico reale | RR-22 (G10) | MAT-020: stampa `LIMITE_NOTO MAT-020 NESSUNO`, i dati lo mappano su **RR-22** | NON plausibile come requisito: limite noto documentato, non corretto |
| le immagini di riferimento dicono che il disegno e' giusto | | | i riferimenti nascono dal programma stesso | 0 pixel diversi su due confronti | NON plausibile: sono una base per le regressioni FUTURE |
| il programma regge 10'000 sensori | | | limite di 2'000 del prodotto | `LIMITE_NOTO STRESS-10000`, NOT_RUN | non provato |

## Righe diagnostiche
`REQUISITO_NON_SODDISFATTO REG-007 / REG-009b / REG-010 RR-01` (perdita con kill -9, coda volatile, disco pieno), `... REG-019 RR-09` (modello mancante all'avvio), `... GEO-x RR-03` (Geo dopo un ripristino); `LIMITE_NOTO DB-006 RR-05` (lettore fermo), `LIMITE_NOTO MAT-020 NESSUNO`, `LIMITE_NOTO SEC-005/014/016/018/020`, `LIMITE_NOTO STRESS-10000 NESSUNO`. «NESSUNO» e' quello che la suite stampa quando non conosce il rischio: **i dati (`rischio_per_nessuno`) lo mappano**: MAT-020 -> **RR-22** (gate G10), SEC-005 -> RR-23, SEC-016 -> RR-24, SEC-020 -> RR-25, STRESS-10000 -> RR-26; SEC-014 ha RR-06 e SEC-018 RR-16. Oggi nessun limite resta senza una voce dei rischi residui.

## Scelte da confermare dal proprietario
1. Soglie 95/80/50 e nomi delle classi di copertura. 2. Regola del mese scoperto (una buona media non nasconde un mese contato sotto il 50 %). 3. Divisore dell'NMBE (n oggi; n-1 con OSTI e `logic.js`). 4. Soglia del 50 % di copertura oraria complessiva di v2 (invariata). 5. Se i file archivio/configurazione vivi vadano creati 0600 (RR-16). 6. Se il gettone di sicurezza della pagina debba scadere a tempo. 7. **Regola del mese senza nessuna misura (G-16):** un mese del periodo con almeno 24 ore e nessuna misurata limita la classe a «parziale, con riserva» anche con una buona media; la soglia di 24 ore e' brusca (23 ore: «alta»; 24 ore: «parziale»), tenerla o usare una frazione del mese. 8. **Prove limitate:** un id supplementare eseguito e superato ma con requisito `REQUIREMENT_UNKNOWN` per una limitazione dichiarata (le 12 regole CI che solo una corsa vera prova, EVD-001, REG-020) blocca il GO di G00 come un NOT_RUN obbligatorio.

## Corsa finale del coordinatore
(da compilare dal coordinatore)
