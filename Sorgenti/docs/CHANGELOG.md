# Changelog

## v0.4.43.1 — Fondamenta, affidabilità e chiusura del G00

Rapporto con `istantanea.json` e orologio iniettato; verdetto v2 (numeri non arrotondati, CV(RMSE) con n−1, copertura complessiva ≥ 50 %, tabella di copertura; v1 invariato con `metodo=v1`); R-2 (timeout di 30 s della sonda), R-1 (`foreign_key_check`), R-4 (modo 0600); ripristino con preimmagine e ritorno allo stato di prima; nuove prove `V04431Checks1/2/3`, `test_verdetto_v04431`, `test_sqlite_v04431`, `test_compat_v04431`. Non eseguito: Windows (DB-019).

## v0.4.4.1 — Prove eseguibili da un checkout pulito

Nessuna modifica al programma. `tools/ensure_fixture.py` e `tools/requirements-fixture.txt`; i tre test SQL generano il fixture se manca; `test_map_cold_overview_v041.mjs` portabile; CI divisa in `autonomous`, `windows` (con `tools/smoke_package_windows.ps1`) e `geodata`.

## v0.4.4 — Dati che non spariscono

Data d'ingresso dell'edificio nel portafoglio chiesta all'aggiunta e modificabile dall'amministratore; budget e fatture rifiutati per esercizi fuori dal periodo di appartenenza (`AuthService.RequireMemberInYear`); registro a schermo limitato agli avvisi; mappa che inquadra gli edifici del portafoglio. Nuove route `GET /api/portfolio/{pid}/building/{bid}/membership` e `POST /api/buildings/membership-start`. Schema invariato.

## v0.4.3 — Una sola banca dati, registro edifici online

GeoPackage facoltativo: senza, ricerca e scheda dell'edificio arrivano dal registro federale (geo.admin.ch) e la mappa mostra solo gli edifici dei portafogli. Nuovi: «Crea portafoglio» e «Aggiungi a …» nell'interfaccia, `POST /api/buildings/add`, `GET /api/registry/mode`, `--help`. Correzioni dal beta test: quadro del portafoglio 15 volte più veloce a parità di risultato, regola sull'assegnatario, messaggi d'errore in parole, date dei controlli, tasto Tab, importi in «Oggi».

## v0.4.2 — Utenti e preparazione del database

Solo C#: `--add-user`, `--grant-portfolio`, `--list-users` (secondo utente e permessi sui portafogli, da riga di comando), `--status` e `--prepare` (aggiornamento di una copia del database in un solo comando), avvisi all'avvio. Nuovi test `tools/test_users_four_eyes_v0321.py` e `tools/test_functional_v042.py`. Interfaccia invariata rispetto alla v0.4.1. Limite noto: su un database nuovo non si possono creare portafogli dall'interfaccia né registrare edifici.

## v0.4.1 — Base v0.3.20 e capacità 0.4.0d

Nuova base: albero v0.3.20 (stato e investimenti, colori di stato sulla mappa, palette Ctrl/Cmd+K, bacheca Costi con ritiro budget, profilo Energia per edificio). Sopra, senza sostituire quelle API: striscia KPI, scheda account, stato di vista e «Torna a …» (un solo edificio e un solo esercizio tra mappa e gestionale), panoramica energetica di portafoglio `/energy/overview`, formattazione svizzera, G poi M, titolo Energia corretto. CSV fatture: quello della v0.3.20 (`;`, BOM, protezione da formule). Nessun endpoint `/invoices` o `/costs/export.csv` aggiuntivo.

Dopo il login, il gestionale nascosto non carica più overview, coda e inbox: quella corsa con la prima selezione del portafoglio sulla mappa poteva lasciare il riquadro su «Caricamento…» fino ad Aggiorna. Il riepilogo mappa ignora risposte obsolete e, se la richiesta fallisce, mostra un errore con «Riprova» invece di restare in caricamento.

## v0.3.20 — Un solo edificio e un solo esercizio

Mappa e gestionale condividono edificio ed esercizio; la scheda dell'edificio è lo snodo.

## v0.3.18 – v0.3.19 — Stato e investimenti

Valutazioni di stato (scala 1–5), ciclo di vita, piano decennale a quattro occhi, realizzazione delle voci, fondo di rinnovamento per portafoglio. Schemi additivi `schema_condition_v0318.sql` e `schema_condition_v0319.sql`, aggiornati solo su copia con `--upgrade-condition-copy`.

## v0.3.15 – v0.3.17 — Costi

Bacheca budget e speso confermato, fatture, CSV, ritiro di un budget, collegamenti con il piano.

## v0.3.14 — Energia per edificio

Profilo di oggi, soglie e allarmi collegati agli interventi (`/energy/board`).

## v0.3.12 – v0.3.13 — Mappa operativa e ricerca

Stato operativo degli edifici, legenda, ricerca universale, codici REA in italiano.


## v0.4.0d — Azioni rapide, modelli, raggruppamento e foglio di lavoro

Passo successivo sulla riga e nel dettaglio (dialogo esistente, nota e prova; quattro
occhi invariati), duplica, modelli, raggruppamento bacheca, filtri salvati e foglio
di lavoro stampabile. Rifiniture visive. Nessuna nuova tabella né nuovo endpoint.


## v0.4.0c — Saluto, Annulla, scorciatoie e icone

Saluto e riepilogo su Oggi, scadenze in parole, barra Annulla di 5 s sulla bacheca
(dopo nota e prova; flush all’uscita), scorciatoie e dialogo accanto a Tema, icone
nella navigazione, scheletri, persistenza pillola/selezione, tema da
`prefers-color-scheme`. Nessuna nuova tabella né nuovo endpoint.


## v0.4.0b — Tema nella barra e striscia KPI

Tema scuro spostato nel piè di pagina della navigazione laterale; sul telefono resta
nel foglio Account. Striscia KPI di nuovo visibile (dati di `/queue` e `/inbox`,
toni operativi). Nascosta su Oggi. Nessuna nuova tabella né nuovo endpoint.

## v0.4.0 — Energia e collegamento con la mappa

Pagina Energia nel gestionale (consumi e scostamenti, poi telemetria), senza nuove
tabelle e senza numeri inventati. «Vedi su mappa» su piani, controlli, allarmi,
fatture e energia. Ritorno al punto esatto del gestionale (hash + history.state,
«← Torna a …», tasto Indietro). `GET /api/fm/{pid}/energy/overview`.


## v0.3.9 — Costi

Budget vs speso verificato, costi per edificio, elenco fatture con filtri, CSV
protetto, verifica/approvazione da Oggi sui comandi già esistenti. Nessuna nuova
tabella. Correzioni residue 0.3.8b: etichetta compatta del portafoglio sul telefono,
spazio tra stato e data in elenco, copy «intervento» anche nell’UI legacy nascosta.


## v0.3.8b — Secondo blocco grafico e correzione telefono

Solo frontend. Gestionale a schermo intero (mappa montata sotto); elenco con titolo
largo e riga secondaria (priorità, creatore); bacheca con avatar a iniziali e bordo
ops-tone; Oggi desktop con blocco critico più largo e «Vedi su mappa» nella riga;
toast in alto a destra e testi più corti; copy solo «Interventi», stati in italiano,
date dd.mm.yyyy. Su telefono barra senza scorrimento orizzontale (foglio Account),
chip a iniziali, titoli a due righe. Helper e test in `ui-format.ts` /
`test_ui_format_v038b.mjs`.


## v0.3.8 — Rifinitura grafica (primo blocco)

Solo frontend. Intestazione telefono su una riga e navigazione gestionale a
cinque voci in una tab bar inferiore; rimossi i riquadri KPI duplicati; barra
filtri compatta (ricerca + Lista/Bacheca, pillole a scorrimento); colori
operativi unificati (rosso = in ritardo o urgente, ambra = in scadenza, verde =
in tempo) con test Node su `ops-tone.ts`.
