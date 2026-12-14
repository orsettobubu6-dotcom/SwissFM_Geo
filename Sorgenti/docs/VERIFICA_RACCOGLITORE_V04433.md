# Verifica v0.4.43.3 - Raccoglitore dei sensori: qualificazione finale e sblocco dei gate (lato PRODOTTO)

Data: 08.12.2026. Base: 0.4.43.2. SwissFM Geo non cambia (`Directory.Build.props` resta 0.4.34). Disegno: `docs/designs/analisi-telemetria.md`, sezione 28. Elenco delle modifiche (diff reale contro le sorgenti consegnate della 0.4.43.2): `docs/CHANGELOG_V04433.md`. Questo file **continua** `docs/VERIFICA_RACCOGLITORE_V04432.md` (che resta com'e', con la sua storia); riguarda il prodotto e le sue prove, non gli strumenti di verifica del coordinatore.
**Mai avviato su Windows. Nessun Mosquitto, nessun sensore vero (solo amqtt). Nessun giudizio di prontezza Enterprise.** Dove le prove non coprono un requisito e' scritto qui.

## Fasi del lato prodotto
| Fase | Esito |
|---|---|
| G - RR-27, vista Impostazioni senza perdite di dati, **corretto alla radice** (macchina a stati, numeri di sequenza, AbortController, limite di 15 s, precondizione `X-Impronta-Configurazione`, conflitto, `beforeunload`) | fatta; UX-001 ... UX-012 PASS (85 controlli nel browser), PRE-000 ... PRE-014 PASS (18 sul programma vero). **RR-27 puo' essere marcato «corretto in 0.4.43.3, da ricontrollare dall'audit»** (`RISCHI_RESIDUI.md` non e' file di questo lato) |
| H - regola G-16 della qualificazione (gradino a 24 ore): analisi, `qualificazione v2` predefinita, `qualificazione=v1` = 0.4.43.2 | fatta; **DA CONFERMARE DAL PROPRIETARIO**, tabella prima/dopo in `RAPPORTO_MATEMATICO.md` e design 28.7; il verdetto (numeri e parole) non cambia |
| J - verifica finale del lato prodotto | fatta (vedi sotto) |
| non toccati, aperti: RR-01, RR-02, RR-03, RR-09, RR-10, RR-11 | invariati (G02/G09) |

## Esiti (Linux, un solo operatore, 08.12.2026; ogni prova nuova o cambiata due volte o piu')
| Prova | Esito |
|---|---|
| Compilazione Debug e Release `-warnaserror` (tutta la soluzione) | 0 avvisi, 0 errori |
| ContractChecks | **495** superati, 0 falliti, 21 saltati (di Geo: GeoPackage assente); prima 482/0/21: i 13 in piu' sono `G16-001 ... G16-011`, `PRE-L1`, `UX-T1` |
| `browser_impostazioni_v04433` (UX-001 ... UX-012) | 85/0, **cinque** corse consecutive |
| `test_precondizione_v04433` (PRE-0xx) | 18/0, due volte |
| `test_matematica_v04433` (G16-0xx, MAT-015, MAT-019) | 29/0, due volte |
| `test_compat_v04433` (REG-002 ... REG-006: 0.4.41, 0.4.42, 0.4.43, 0.4.43.1, 0.4.43.2 costruite da sorgenti) | 77/0, due volte |
| `test_matematica_v04432` | 59/0, due volte |
| `browser_uso_v0438` | cinque corse consecutive, 0 falliti (vedi `CHANGELOG`: tolta solo l'attesa di fine caricamento) |
| `browser_visiva_v04432` | 42/0, tre corse (4 immagini rigenerate: `RAPPORTO_REGRESSIONE_VISIVA.md`) |
| Suite Python del prodotto, una volta tutte, due volte quelle cambiate | tutte superate: `test_base_v0443`, `test_correzioni_v0443`, `test_verdetto_v04431`, `test_matematica_v04432`, `test_sqlite_v04431` (33 + 1 NOT_RUN), `test_riserve_v04431`, `test_cybersecurity_v04431`, `test_cybersecurity_v04432`, `test_regressioni_v04431`, `test_regressioni_v04432`, `test_verdetto_v0442`, `test_collegare_v0441`, `test_grafici_v0440`, `test_analisi_v0439`, `test_uso_v0438`, `test_correzioni_v0437`, `test_uso_v0436`, `test_uso_v0435`, `test_correzioni_v0434`, `test_analisi_v0433`, `test_analisi_v0432`, `test_raccoglitore_v0431`, `test_compat_v04432` |
| script nel browser (uno per uno) | tutti superati (elenco in fondo) |

Una corsa di `test_grafici_v0440` ha avuto 1 FAIL («i sensori finti hanno gia' un'ultima lettura e sono aggiornato»: PROVA-POTENZA risultava FERMO). Causa trovata (correzione 1): il sensore finto di potenza e' muto per costruzione tra le 02:00 e le 02:19 (ora solare, 01:00-01:19 UTC), e la prova a tempo cadeva in quella finestra; non e' un difetto del prodotto. La prova ora non giudica PROVA-POTENZA «fermo» tra le 02:00 e le 02:29 solari e lo scrive in una riga `info`; la seconda corsa era passata 165/0.

`browser_collegare_v0441` ha avuto, durante il lavoro, un fallimento intermittente (circa 1 corsa su 5-10): il ridisegno della lista dopo un salvataggio toglieva il fuoco al pulsante «Modifica» appena messo a fuoco dalla prova, e il tasto Invio andava nel vuoto. Corretto nel programma (la lista ridisegnata restituisce il fuoco allo stesso elemento): 9 corse consecutive 76/0. La 0.4.43.2 passava 14/14 perche' non ridisegnava la lista dopo il salvataggio.

## Matrice di plausibilita'
La plausibilita' di ogni affermazione deriva da dipendenze coerenti, risorse disponibili, rischi identificati e risultati misurabili. Nessuna percentuale di probabilita' e' attribuita.
| Affermazione | Dipendenze | Risorse | Rischio identificato | Risultato misurato | Stato |
|---|---|---|---|---|---|
| una risposta in ritardo non sovrascrive quanto si sta scrivendo | stato della vista, sequenza delle letture | browser reale (Chrome senza schermo), richieste ritardate dal copione | un'altra via di scrittura dei campi non vista | UX-001 ... UX-005; il vecchio codice (mutazione) fallisce UX-001 ... UX-005 | plausibile nei casi provati |
| nessun valore scritto va perso in silenzio | i tre destini: salvato, a schermo, scartato per scelta esplicita | 23 valori in tutti gli scenari | un campo non nominato | UX-012 (12 salvati, 9 a schermo, 2 scartati per scelta) | plausibile nei casi provati |
| un'altra pagina o il file che cambiano la configurazione non vengono sovrascritti per errore | impronta SHA-256 sul testo del file | un secondo client HTTP con il suo gettone | file cambiato fra la lettura e la scrittura senza intestazione | UX-007 ... UX-009, PRE-006 ... PRE-014 | plausibile; senza intestazione resta come prima (compatibilita') |
| le vecchie pagine e gli script che non mandano l'impronta funzionano | intestazione facoltativa | suite esistenti | uno script che manda l'intestazione vuota (e' un conflitto, PRE-010) | PRE-002, PRE-014 e tutte le suite esistenti | plausibile |
| il gradino a 24 ore e' tolto senza nuove soglie | 50 % e lunghezza vera del mese | 18 periodi sul programma vero | una scheggia grave non nominata | G16-002 ... G16-008; ricalcolo dalle letture grezze per entrambe le regole | plausibile; DA CONFERMARE DAL PROPRIETARIO |
| il verdetto non cambia con la regola | la qualificazione e' un campo in piu' | JSON intero confrontato | un v3 nascosto | G16-010, G16-011 | plausibile |
| il febbraio 2028 (bisestile) | il programma taglia i periodi a «adesso» | libreria e febbraio 2024 | la prova sul programma vero e' impossibile | G16-006 (libreria, 2028) e sul programma (2024) | provato in libreria; sul programma con l'anno bisestile 2024 |
| le immagini di riferimento dicono che il disegno e' giusto | | | i riferimenti nascono dal programma stesso | 42 controlli, 3 corse | NON plausibile: sono una base per le regressioni FUTURE |
| nessuna perdita di letture se il programma muore, modello mancante all'avvio, 2'000 sensori | | | RR-01, RR-09 e limiti noti | non toccati | NON provato: aperti |

## Righe diagnostiche
Invariate rispetto alla 0.4.43.2 (`REQUISITO_NON_SODDISFATTO REG-007 / REG-009b / REG-010 RR-01`, `... REG-019 RR-09`, `... GEO-x RR-03`; `LIMITE_NOTO DB-006 RR-05`, `MAT-020`, `STRESS-10000`, ...): nessun marcatore e' stato tolto o cambiato; nessun marcatore nuovo (la correzione di RR-27 non ne ha bisogno).

## Scelte da confermare dal proprietario
1. Regola v2 (predefinita) o v1 (0.4.43.2): basta il parametro. 2. La scheggia vuota di almeno 24 ore nominata nella frase (oggi si'). 3. Un mese del periodo «insufficiente» conta anche con meno di meta' delle ore nel periodo? (oggi no: e' marginale). 4. Il limite di 15 secondi delle richieste di Impostazioni. 5. Tutte le scelte della 0.4.43.2 (soglie 95/80/50, divisore dell'NMBE, soglia del 50 % di v2, ...).

## Che cosa NON e' stato fatto
Nessuna immagine del caricamento della vista Impostazioni (lo stato e' provato con gli attributi); nessuna prova su Windows; nessuna correzione di RR-01, RR-02, RR-03, RR-09, RR-10, RR-11; `tools/baseline_g00.sh` non e' stato eseguito (e' del coordinatore); nessuna suite di Geo in rete privata.

## Per la lista della baseline (lato coordinatore)
Aggiungere: `python3 -B tools/test_precondizione_v04433.py <radice> <cartella>` (porta 18766) e `python3 -B tools/test_compat_v04433.py <radice> <cartella>` (porta 18766, richiede `SWISSFM_REL_BASE` con `rel0441`, `rel0442`, `rel0443`, `rel04431/..._SORGENTI.zip` e `rel04432/..._SORGENTI.zip`). Gia' nella lista: `test_matematica_v04433`, `browser_impostazioni_v04433` (porte 18766 e 18885).

## Corsa finale del coordinatore
(da compilare dal coordinatore)
