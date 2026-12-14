# Formato dei numeri: una primitiva sola, regole fisse

Stato: rivista dai revisori EGM (zoom out, dettagli del codice) il 29.11.2026; realizzazione richiesta dal responsabile del prodotto («fai quello che proponi», 29.11.2026) · Ticket: `.scratch/revisione-v0420/issues/11-formato-chf-unico.md` · Versione: v0.4.24 (realizzato) · Inventario: `.scratch/formato/formatters.md` · Rapporti: `.scratch/formato/egm/`

## Panoramica

La regola 13 di `CODING_STANDARDS.md` chiede numeri a schermo con il separatore svizzero (`1’493`), importi `CHF 1’000.00`, date `gg.mm.aaaa`. Oggi il web ha circa trenta punti che formattano numeri: sei implementazioni degli importi CHF, dieci copie della stessa espressione regolare delle migliaia, una decina di punti che delegano al browser (`toLocaleString('it-CH')`, `Intl.NumberFormat`), che sotto 10’000 non mette il separatore (`1493`). Il server (`SwissFormat` in `src/SwissFm.Domain/Core.cs`) usa `’` in `Integer` e l'apostrofo dritto `'` in `Chf`, `Amount`, `Measure`; il segno meno è `-` nel server e in parte del web, `−` (U+2212) in `count` e `num`.

## Problema

1. **Due unità per lo stesso nome**: `chf` riceve rappen in `invoice-model.ts` e `choice-model.ts`, franchi in `costs-model.ts`, `condition-model.ts`, `list-window.ts`, `maintenance-ui.ts` (`swissChf`). Uno scambio sbaglia di cento volte e nessuna prova lo vede.
2. **Separatori e segni diversi** a schermo: `1’493`, `1493`, `1'493`; `−` e `-`; distanze `3,2 km` (web) e `3.2 km` (server).
3. **Codice morto e copie**: `formatSwissChf` (nessun chiamante), `condition-model.chf` copia dichiarata di `costs-model.chf`.

## Obiettivi

- Nel web una sola **primitiva** di formato e una sola funzione per gli importi; nessun'altra espressione delle migliaia, nessun `toLocaleString`/`Intl.NumberFormat` per numeri a schermo.
- A schermo, nel web e nei testi del server: separatore `’`, segno meno `−` (U+2212), punto decimale.
- Gli importi in rappen si convertono **sempre** in modo esplicito con `fromRappen` prima di essere scritti: un solo `chf`, che riceve franchi.
- Una tabella di casi condivisa da web e server.

## Non obiettivi

- Esportazioni (CSV, GeoJSON, appunti) e campi di inserimento: numeri grezzi, punto, nessun separatore (li leggono Excel e QGIS o la persona li corregge). Una prova verifica che nei CSV non compaia `’`.
- Le regole di dominio restano dove sono e chiamano la primitiva: decimali adattivi dell'energia (`energy-model.formatNumber`), «due decimali solo se ci sono centesimi» (`condition-model`), distanze (`position-model.lengthText`, misura `cartography.readableLength`), soglia di `MapService.KmText`.
- Date (già uniformi), nome doppio `countLabel`.

## Architettura proposta

### `web/src/ui-format.ts`

| Funzione | Regola | Sostituisce |
|---|---|---|
| `swissNumber(n, decimals)` | arrotonda a `decimals` (0–3), `’` per le migliaia anche a quattro cifre, punto decimale, `−` per i negativi (mai `−0`), `—` per un valore non finito | ogni `toLocaleString`/`Intl.NumberFormat` numerico; le regex delle migliaia |
| `swissInt(n)` | `swissNumber(n, 0)` | `swissInt`, `count` (`list-model.ts`), `num` (`page-map-model.ts`), `n4` (`maintenance-model.ts`), `group` (`costs-model.ts`), `fmt` (`map-theme.ts`) |
| `swissMax(n, max)` | come `swissNumber` con al massimo `max` decimali, senza zeri finali (aggiunta in realizzazione) | energia, telemetria, soglie, dossier, superfici, diagnosi, misura |
| `fromRappen(rp)` | `rp / 100` | `fromRappen` di `invoice-model.ts`, che restituiva un testo per i campi e il payload: resta come `rappenText` |
| `chf(franchi, decimals = 0)` | `CHF ` + `swissNumber`; negativo `−CHF 12.50`; non finito `—` | tutti i `chf`, `swissChf` di `maintenance-ui.ts`, `formatCHF` di `main.ts` (che tiene il suo testo «Dato non disponibile» per `null`), `formatSwissChf` (tolta) |

Le chiamate con rappen diventano `chf(fromRappen(rp), 2)`: l'unità si vede a ogni chiamata ed è verificabile con una ricerca (`chf(` senza `fromRappen` su un campo `_rappen` è un errore).

`swissText` (`map-theme-model.ts`) continua a trovare i numeri nelle frasi con la sua espressione, ma li scrive con `swissInt`.

### Cambi di comportamento, decisi

1. Valore non finito: `—` ovunque (oggi `swissInt` scriveva `0`).
2. Conteggi: arrotondati invece che troncati (`count(12.9)` dava `12`, ora `13`); i conteggi sono interi, a schermo non cambia nulla.
3. Segno meno `−` anche negli importi di `choice-model` e in `swissInt` (oggi `-`).
4. Punto decimale anche dove il web scriveva la virgola: distanze `3.2 km` (oggi `3,2 km`, come il server), percentuali del budget `76.5%`, asse dei grafici `2.5 mio`.
6. Arrotondamento con `toFixed` invece del browser: può differire di un'unità sull'ultima cifra in casi limite (`1.005`); un numero scritto con zeri iniziali dentro una frase (`0123`) diventa `123`.
5. Quattro cifre con separatore dove oggi decideva il browser: energia, telemetria, soglie degli allarmi, dossier, superfici, misura.

### Server: `SwissFormat`

`Integer`, `Chf`, `Measure` scrivono `’` e `−`; `Amount` accetta in ingresso sia `-CHF ` sia `−CHF `. `KmText` invariato (usa già il punto). Il controllo di contratto che si aspetta `CHF 1'234.50` (`tests/SwissFm.ContractChecks/Program.cs`, ~riga 1442) viene aggiornato; nessun altro testo del server con importi è asserito (`SwissFormat.Chf`/`Amount` non hanno chiamanti fuori dalle prove; `Measure` è usato da `EnergyOverviewService`).

### Tabella condivisa

`tools/format-cases.json`: righe `{kind: "int" | "chf", value, decimals?, expected}` (per `chf` il valore è in rappen e `decimals` è 2). La legge `tools/test_format_v0424.mjs` (`swissInt`, `chf(fromRappen(v), 2)`) e un controllo di contratto nuovo (`SwissFormat.Integer`, `SwissFormat.Chf`). Casi: 0, 999, 1’000, 1’493, 1’493’000, −1’493, −0.4, 12.5 → arrotondamento, rappen 149300, −1250, 5.

## Alternative considerate

1. **Due funzioni `chfFromRappen`/`chfFromFranchi`** (prima stesura). Respinta dallo zoom out: due funzioni parallele da tenere allineate; la conversione esplicita `fromRappen` dà la stessa visibilità con una funzione sola.
2. **Tipo marcato per i rappen.** Respinto: marcare i valori all'arrivo dal server in decine di punti, senza proteggere dalle conversioni a mano.
3. **`Intl.NumberFormat('de-CH')`.** Respinto: il risultato dipende dal browser (`'` o `’`).
4. **Apostrofo dritto ovunque.** Respinto: le prove del web vietano già il dritto e la regola 13 indica `’`; il server ha meno punti da cambiare.

## Rischi e mitigazioni

- **Scambio di unità**: ogni chiamata ai vecchi `chf` si riscrive guardando il campo d'origine (`_rappen` → `chf(fromRappen(…), 2)`, `_chf` → `chf(…, d)`); per ogni file modello toccato una prova verifica un importo noto in entrambe le forme (149300 rappen e 1493 franchi danno `CHF 1’493.00`).
- **Prove con testi attesi** che cambiano (elenco verificato dai revisori): `test_lists_v0415.mjs` (65, 68–70), `test_choices_v0416.mjs:20`, `test_ui_format_v038b.mjs:57`, `test_position_v0420.mjs` (74–84), `test_invoice_model_v047.mjs:7` e `test_costs_model_v0315.mjs:4` (import), `tests/SwissFm.ContractChecks/Program.cs:~1442`. Si aggiornano solo separatore, segno e arrotondamento.
- **Import nei modelli**: i modelli provati da Node importano `./ui-format.ts` con l'estensione (come `position-model.ts` e `map-theme-model.ts`).
- **Prove del browser con testi esatti**: si rieseguono tutte.
- Sicurezza e scalabilità: non applicabili. Ritorno indietro: un commit per il server e uno per il web.

## Verifica

1. `tools/test_format_v0424.mjs` con `tools/format-cases.json` e i casi di `swissNumber` (decimali 0–3, `−0`, `NaN`, `Infinity`).
2. Ricerca in `web/src/*.ts`: nessun `toLocaleString(`/`Intl.NumberFormat(` applicato a numeri (restano `toLocaleUpperCase` e i formati di data `Intl.DateTimeFormat`, `toLocaleDateString`), nessuna espressione `\B(?=(\d{3})+(?!\d))` fuori da `ui-format.ts`, nessuna funzione `chf` fuori da `ui-format.ts`.
3. Prova: nei CSV di `invoicesCsv`, `planCsv` e delle posizioni nessun `’`.
4. Controllo di contratto con la tabella condivisa; nessun `'` dritto né `-` ASCII nelle uscite di `SwissFormat` per valori negativi.
5. Tutte le prove esistenti verdi (con le attese aggiornate dell'elenco sopra), prove funzionali e del browser della v0.4.23.

## Piano di realizzazione dettagliato

Server (un agente, solo `src/` e `tests/`):
1. Controllo di contratto rosso `V0424Checks1` che legge `tools/format-cases.json`.
2. `SwissFormat.Integer/Chf/Measure` con `’` e `−`; `Amount` accetta i due segni; attesa di `Program.cs:~1442` aggiornata.

Web (un agente, solo `web/` e `tools/test_*.mjs`):
3. Prova rossa `tools/test_format_v0424.mjs`.
4. `ui-format.ts`: `swissNumber`, `swissInt` (nuova regola), `fromRappen`, `chf`; via `formatSwissChf`.
5. Modelli: `invoice-model`, `choice-model`, `costs-model`, `condition-model`, `list-model`, `page-map-model`, `maintenance-model`, `energy-model`, `position-model`, `map-theme-model` (import con estensione; prove adeguate).
6. Interfacce: `main` (`formatCHF`, righe ~764, ~899), `list-window` (`chf`, `chfNumber`, `num`), `maintenance-ui` (`swissChf`, `count`, KiB → `swissNumber(x, 1)`), `operations-ui` (`chfRappen`), `costs-ui`, `condition-ui`, `energy-ui`, `map-theme` (`fmt`), `telemetry-ui` (`fmt`), `alarm-energy-ui` (`format`), `building-dossier` (`numeral`), `diagnostics-ui` (~113), `invoice-ui` (~137), `cartography` (`readableLength`).
7. Prova CSV senza `’`; regola 13 di `CODING_STANDARDS.md` (le funzioni ammesse; esportazioni e campi grezzi).

Il file `tools/format-cases.json` è scritto prima dall'orchestratore e non va modificato dagli agenti.
