# Regole del codice — SwissFM Geo

Regole che valgono per ogni modifica. Le hanno seguite gli agenti dalla v0.4.19 in poi; qui sono scritte una volta sola.

## Forma del codice
1. **Logica senza DOM nei file «modello»** (`web/src/*-model.ts`), provata da `tools/test_<argomento>_v0xxx.mjs`. I file `*-ui.ts` e `*.ts` con il DOM restano sottili.
2. **Ogni comportamento nuovo ha una prova**: controllo di contratto (`tests/SwissFm.ContractChecks/V0xxxChecksN.cs`, registrato con una riga in `Program.cs`), prova del modello, oppure script del browser che stampa `ok`/`FAIL`.
3. **Modifiche mirate nei file condivisi**: niente rinomine né riformattazioni di contorno. Codice nuovo preferibilmente in file nuovi.
4. **CSS**: non aggiungere blocchi in fondo a `style.css`, `workspace.css`, `shell.css`; un foglio proprio `web/src/<nome>.css` importato dove serve, oppure accanto alle regole che riguarda.
5. **Mappa e pagine** si parlano solo attraverso `web/src/map-link.ts` (vedi ADR 0003). Un lato non importa mai i file dell'altro. Eccezione: `split-layout.ts` è il module di servizio della disposizione (v0.4.23): entrambi i lati possono importarne `splitState`, `onSplitChange`, `showMapThen`, `showListView`.
6. **Una regola di dominio vive in un solo posto, sul server.** La mappa, le pagine e le esportazioni la chiamano; non la ricalcolano (vedi ADR 0002).
7. Compilazione con `-warnaserror`: nessun avviso. `tsc --noEmit` pulito.
8. Commenti nel codice in inglese, con il segno della versione (`v0.4.20`).

## Sicurezza
9. Il programma ascolta solo su `localhost` (ADR 0001). Ogni rotta nuova va aggiunta in `tools/test_api_security_v0443.py` (`Q` per le letture, `EXTRA_POST` per le scritture).
10. Query SQL sempre parametrizzate; importi in rappen (interi); scritture contabili in transazioni immediate.
11. Ogni scrittura su un dato curato (posizione, fattura, contratto…) lascia una riga nel giornale con chi, quando e la nota.

## Testi e numeri a schermo
12. Italiano semplice, frasi complete, nessun nome tecnico di campo, nessun codice interno.
13. Numeri con il separatore svizzero (`1’493`), importi `CHF 1’000.00`, date `gg.mm.aaaa`, coordinate LV95 `2’720’183`.
    Nel web i numeri a schermo passano solo da `web/src/ui-format.ts`: `swissNumber(n, decimali)` (e `swissMax` per «al più N decimali»), `swissInt(n)`, `chf(franchi, decimali)`; separatore `’` anche a quattro cifre, punto decimale, segno `−` (U+2212), `—` se il valore non è finito. `chf` riceve franchi: un importo in rappen si scrive `chf(fromRappen(rp), 2)`. Vietati `toLocaleString`/`Intl.NumberFormat` per i numeri, nuove espressioni regolari delle migliaia e altre funzioni `chf`. Le regole di dominio (decimali dell'energia, distanze) restano nelle loro funzioni e chiamano `swissNumber`/`swissMax`. Esportazioni (CSV, appunti) e campi di inserimento restano grezzi: punto, nessun separatore, nessun `’`.

## Accessibilità
14. Tutto da tastiera; ciò che si fa con un clic sulla mappa si fa anche da un elenco o da un comando.
15. Fuoco visibile (`var(--focus-ring)`), nomi accessibili, contrasto ≥ 4,5:1 nel tema chiaro e nel tema scuro, bersagli di tocco 44 px.
16. Classi sulla mappa con **forma e colore**, mai solo colore: `CRIT` rombo rosso `#c5372c`, `WARN` triangolo ambra `#b86e00`, `OK` cerchio verde `#1f7a48`, `NONE` quadrato grigio `#6b7a80`.
