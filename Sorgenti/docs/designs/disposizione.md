# Disposizione: lo stato della mappa accanto al lavoro in un solo posto

Stato: approvato dal responsabile del prodotto (29.11.2026), realizzato nella v0.4.23 · Ticket: `.scratch/revisione-v0420/issues/09-disposizione-un-solo-module.md` · Versione prevista: v0.4.23 · Rapporti: `.scratch/disposizione/egm/`

## Panoramica

SwissFM Geo mostra una mappa degli edifici e, accanto, lo **spazio di lavoro**: il pannello con le pagine (Oggi, Interventi, Costi…), fatte di elenchi in cui ogni **riga** riguarda un edificio. Dalla v0.4.20 lo spazio di lavoro ha tre larghezze, scelte dalla persona: «Mappa grande» (il lavoro occupa un terzo), «Metà», «Solo elenco» (il lavoro copre la mappa). Quando la finestra è più stretta di 1’100 px (tablet, telefono) si vede una parte alla volta e un interruttore «Mappa | Elenco» passa dall'una all'altra; da 1’280 px in su la larghezza predefinita è «Metà», sotto è «Solo elenco». La mappa occupa sempre tutta la finestra (`#map-wrap` è `position:fixed; inset:0`): cambiano solo i **margini** che le dicono quanta parte è coperta.

Questa **disposizione** decide quattro comportamenti:

- il **segnaposto** di una riga (il pulsante «Mostra sulla mappa»): con la mappa accanto la mappa vola sull'edificio e la pagina resta; sul telefono si passa alla vista «Mappa» e poi si vola; altrimenti si apre la scheda dell'edificio, come prima della v0.4.20;
- il **clic su un edificio della mappa**: con il lavoro aperto e la mappa usabile, la pagina si filtra su quell'edificio; altrimenti si apre la scheda dell'edificio;
- l'interruttore **«Solo edifici nella mappa»**: possibile solo se la mappa si vede;
- se la mappa si può **toccare** mentre il lavoro è aperto (altrimenti è inerte).

Lo stato della disposizione è già posseduto da `split-layout.ts`, che lo calcola con le funzioni pure di `split-model.ts` e lo scrive come attributi `data-split*` sul `<body>` per il foglio di stile. Questa proposta non crea nuovi file: fa sì che **chi deve decidere chieda a `split-layout.ts`, invece di rileggere gli attributi del `<body>`**.

## Problema

1. **Due file rileggono lo stato dal DOM.**
   - `page-map.ts` (lato pagine): `showOnMap` legge `split`, `splitOpen`, `splitNarrow`, `splitView`; `mapShown()` passa `document.body.dataset` a `mapShownFor`; un `MutationObserver` osserva gli attributi del `<body>`; dopo il passaggio alla vista «Mappa» rifà il volo dopo 350 e 900 ms.
   - `map-theme.ts` (lato mappa): `pickBuilding` legge `#maint-view.hidden` (il contenitore delle pagine) e `split`/`splitView`; `pickPoint` legge `splitOpen`/`splitNarrow`/`splitView`.
   - `main.ts` non legge il DOM: usa già `splitMapLive()`, esportata da `split-layout.ts`.
2. **Regole affini in tre file.** `mapBeside` (`page-map-model.ts`), `workspaceBeside` (`map-theme-model.ts`), `mapShownFor` (`page-map-model.ts`) ricevono argomenti scelti dal chiamante fra gli attributi; sono espressioni della geometria di `split-model.ts`, scritte di nuovo altrove.
3. **Il difetto della v0.4.20 nasce qui.** Su schermo grande il segnaposto apriva la scheda dell'edificio, uscendo dalla pagina, invece di far volare la mappa accanto: `showOnMap` passava a `mapBeside` l'attributo `data-split-view`, che su schermo grande vale sempre `list`. La regola aveva le sue prove; l'argomento passato no. È corretto dalla v0.4.20, ma la causa (ogni chiamante sceglie gli attributi) resta.
4. **Tempi fissi nel volo sul telefono** (350 e 900 ms), che nessuna prova raggiunge.
5. **Lo spirito dell'ADR 0003 è aggirato.** L'ADR dice che mappa e pagine comunicano solo tramite `map-link.ts`; nessun file importa l'altro lato, ma `map-theme.ts` legge `#maint-view`, che è un elemento delle pagine.

## Obiettivi

- `page-map.ts` e `map-theme.ts` non leggono più `data-split*`; `map-theme.ts` non legge più `#maint-view`. Chiedono lo stato a `split-layout.ts`. (`page-map.ts` continua a usare `#maint-view` per osservare le proprie righe: è un elemento del suo lato.)
- Le domande della disposizione hanno una risposta sola, in `split-model.ts`, provata sulle nove combinazioni raggiungibili.
- Il volo sul telefono parte dopo che la mappa ha ricevuto i nuovi margini, senza i timer di 350 e 900 ms.
- Stesse risposte della v0.4.21 sulle combinazioni raggiungibili, con le divergenze di oggi elencate e decise una per una (sotto).

## Non obiettivi

- Nessun cambio di aspetto, larghezze, soglie (1’100 e 1’280 px) o testi.
- Nessun file nuovo, nessun cambio a `map-link.ts` o all'ADR 0003: `split-layout.ts` è già importato da `main.ts` e diventa importabile anche dai due lati come module di servizio della disposizione (una riga nella regola 5 di `CODING_STANDARDS.md`).
- Restano gli altri tempi: il nuovo tentativo ogni 500 ms (fino a 24 volte) quando la mappa non è ancora pronta, l'attesa di 300 ms per raggruppare gli spostamenti della mappa, i 150 ms del lato mappa.
- Non rifà le pagine dello spazio di lavoro (ticket 10) né il formato dei numeri (ticket 11). Non tocca `nudgeMap()` (vedi Osservazioni).

## Architettura proposta

### `split-model.ts` (puro): lo stato e una risposta per domanda

```ts
export type SplitState = {
  open: boolean;        // spazio di lavoro aperto
  narrow: boolean;      // finestra sotto 1’100 px
  split: SplitChoice;   // ciò che è sullo schermo: 'map' | 'half' | 'list' ('list' sempre a finestra stretta)
  sideBySide: boolean;  // mappa e lavoro affiancati per larghezza (dalla geometria; non guarda `open`)
  view: 'map' | 'list'; // vista del telefono; 'list' quando la finestra è larga o il lavoro è chiuso
};
export const liveOf = (s: SplitState) => s.sideBySide || (s.narrow && s.view === 'map'); // = mapIsLive di oggi
export const mapBesideWork = (s: SplitState) => s.open && s.sideBySide;   // sostituisce mapBeside (senza `usable`)
export const clickTellsPage = (s: SplitState) => s.open && liveOf(s);     // sostituisce workspaceBeside
export const mapInView = (s: SplitState) => !(s.open && !s.narrow && s.split === 'list'); // sostituisce mapShownFor
```

`mapIsLive(g, view)` resta per l'uso interno di `split-layout.ts` e diventa `liveOf` applicata alla geometria, così la regola è una sola. `usable` (la mappa ha risposto: `mapLink.visibleIds() !== null`) resta un ingresso dei chiamanti: è stato della mappa, non della disposizione.

### Tabella delle risposte (le nove combinazioni raggiungibili)

| Finestra | Larghezza | Lavoro | Vista | `liveOf` | `mapBesideWork` | `clickTellsPage` | `mapInView` |
|---|---|---|---|---|---|---|---|
| larga | Mappa grande | aperto | list | sì | sì | sì | sì |
| larga | Mappa grande | chiuso | list | sì | no | no | sì |
| larga | Metà | aperto | list | sì | sì | sì | sì |
| larga | Metà | chiuso | list | sì | no | no | sì |
| larga | Solo elenco | aperto | list | no | no | no | **no** |
| larga | Solo elenco | chiuso | list | no | no | no | sì |
| stretta | — | chiuso | list | no | no | no | sì |
| stretta | — | aperto | list | no | no | no | sì |
| stretta | — | aperto | map | sì | no | sì | sì |

### `split-layout.ts`: lo stato, un avviso, un comando

- `splitState(): SplitState` — costruito da `lastGeo`, `narrowView` e dall'apertura del lavoro. Prima di `initSplitLayout` (`workspace` non ancora assegnato) risponde con la geometria della finestra e `open: false`, senza leggere il DOM.
- `onSplitChange(fn): () => void` — chiama gli ascoltatori (copiati prima della chiamata, così uno può togliersi) **in fondo al callback `requestAnimationFrame` di `apply()`**, dopo `pushPadding()`, cioè dopo che i margini sono arrivati alla mappa con `mapLink.setPadding`. È l'unico punto di chiamata: il `ResizeObserver` del pannello ricalcola solo i margini e non avvisa.
- `showMapThen(fn): boolean` — finestra stretta e lavoro aperto con vista `list`: tiene `fn` in una coda a un solo posto (l'ultima richiesta vince), chiama `setSplitView('map')` e svuota la coda nello stesso punto di `onSplitChange`; restituisce `true` («ho cambiato vista»). In ogni altro caso (vista già `map`, finestra larga, lavoro chiuso) esegue `fn` subito e restituisce `false`. Se il lavoro si chiude prima che la coda sia svuotata, la coda si svuota senza eseguire. Conserva l'inquadratura che `setSplitView('map')` chiede oggi (`frameWanted`).
- `showListView()` — `setSplitView('list')`, esportata per `pickPoint`.
- Gli attributi `data-split*` restano, scritti da `paint()`, per il foglio di stile e per le prove nel browser. L'evento `swissfm:split-view` non ha più chi lo manda: il suo ascoltatore viene tolto.

### Chi cambia che cosa

| File | Oggi | Dopo |
|---|---|---|
| `split-model.ts` | `geometry`, `mapIsLive`, `coveredPadding` | più `SplitState`, `liveOf`, `mapBesideWork`, `clickTellsPage`, `mapInView`; `mapIsLive` usa `liveOf` |
| `split-layout.ts` | possiede lo stato, scrive gli attributi, ascolta `swissfm:split-view` | più `splitState`, `onSplitChange`, `showMapThen`, `showListView`; via l'ascoltatore dell'evento |
| `page-map.ts` | legge il `<body>`, `MutationObserver` sul `<body>`, timer 350/900 ms, manda l'evento | `splitState()` + `mapBesideWork`/`mapInView`; `onSplitChange` (con il confronto `layoutKey` di oggi); `showMapThen` |
| `page-map-model.ts` | `mapBeside`, `mapShownFor` | tolte |
| `map-theme.ts` | legge `#maint-view` e il `<body>`, manda l'evento | `clickTellsPage(splitState())`; `pickPoint` con `showMapThen`/`showListView` |
| `map-theme-model.ts` | `workspaceBeside` | tolta |

### Divergenze di oggi, decise una per una

1. **`mapBeside` con lavoro chiuso.** Oggi, con «Metà» e lavoro chiuso, `mapBeside('half', true)` risponde vero. Nessuno lo chiama a lavoro chiuso (il segnaposto è dentro il lavoro). **Si corregge**: `mapBesideWork` richiede `open`. Il caso di `tools/test_page_map_v0420.mjs` che lo fissa viene tolto.
2. **`workspaceBeside` con vista `map` e lavoro chiuso.** Oggi `workspaceBeside({workspaceHidden:true, splitView:'map'})` risponde vero; lo stato non è raggiungibile perché `paint` scrive `list` a lavoro chiuso. **Si rende esplicito**: `clickTellsPage` richiede `open`. Il caso di `tools/test_map_theme_v0420.mjs` che lo fissa viene tolto.
3. **`usable`** resta al chiamante. Mappa non pronta → il segnaposto apre la scheda, come oggi, sia a finestra larga sia stretta.

## Alternative considerate

1. **Lasciare com'è e aggiungere prove nel browser.** Nessun codice da cambiare. Respinta: le prove del browser coprono i casi visti, non tutte le combinazioni; il prossimo cambio di disposizione tocca di nuovo tre file con regole proprie.
2. **Un module nuovo `layout.ts` con il proprio stato** (prima versione di questa bozza). Respinta dai revisori: duplica lo stato di `split-layout.ts` con un `set()` da tenere allineato, ammette stati impossibili, richiede di riscrivere l'ADR 0003 e un metodo nuovo su `MapSide`, e circa 12 file invece di 6.
3. **Domande dentro `map-link.ts`** (`mapLink.layout()` registrato da `split-layout.ts`, come `registerMap`). Respinta: `map-link.ts` è il contratto fra mappa e pagine; la disposizione non appartiene a nessuno dei due lati, e ogni domanda nuova allargherebbe quel contratto.
4. **Tenere evento e `MutationObserver`, ma leggere gli attributi con una sola funzione `readSplit()`.** Poche righe. Respinta: lo stato fa ancora il giro oggetto → stringhe → oggetto, e il volo sul telefono non ha un momento sicuro a cui agganciarsi, quindi i timer restano.
5. **Due avvisi (`onChange` subito, `onSettled` dopo i margini), un `ResizeObserver` dedicato o `map.resize()` prima del volo.** Respinte: il contenitore della mappa non cambia misura (cambiano solo i margini), e il callback `requestAnimationFrame` di `apply()` è già il momento «margini inviati». `map.resize()` in MapLibre 6.18 emette sempre `movestart`/`move`/`moveend`, che ridisegnerebbero le pagine a ogni volo.

## Rischi e mitigazioni

- **Avviso troppo presto.** Chiamato in fondo ad `apply()` invece che nel callback, la pagina misurerebbe con i margini vecchi. Mitigazione: un solo punto di chiamata, nel callback, dopo `pushPadding()`; verificato dallo script del browser (Verifica, punto 3).
- **`pickPoint`.** Registra `picking` e `pickFinish` **prima** di chiamare `showMapThen`, altrimenti un secondo `pickPoint`, Esc o un clic su un edificio nel frattempo non lo vedrebbero. Alla fine chiama `showListView()` solo se `showMapThen` ha restituito `true`.
- **Volo di prova.** Sul telefono `showOnMap` chiama `mapLink.flyTo(id)` prima del cambio vista per sapere se l'edificio ha una posizione (come oggi): parte un volo con i margini vecchi, poi quello buono dopo i margini nuovi. Accettato; l'alternativa sarebbe un metodo nuovo su `MapSide`.
- **Ridisegni in più.** `onSplitChange` scatta a ogni `apply()`; `page-map.ts` ridisegna solo se `mapInView` cambia (il confronto `layoutKey` di oggi resta).
- **Regressioni.** La tabella è scritta prima, dalle funzioni di oggi; gli script del browser della v0.4.20/21 devono restare verdi.
- **Sicurezza e scalabilità:** non applicabili (stato locale dell'interfaccia, nessun dato nuovo, nessuna richiesta al server).
- **Ritorno indietro:** un solo commit sul web; basta annullarlo.

## Osservazioni (fuori da questo lavoro)

- `nudgeMap()` manda un `resize` della finestra «perché MapLibre ascolta la finestra» (commento in `split-layout.ts`), ma MapLibre 6.18 osserva il proprio contenitore con un `ResizeObserver`, e il contenitore non cambia misura: la chiamata è probabilmente inutile. Da verificare in un ticket a parte.

## Verifica (criteri di successo)

1. `tools/test_split_v0423.mjs` (prova del modello, nel repository): le nove righe della tabella per `liveOf`, `mapBesideWork`, `clickTellsPage`, `mapInView`; `mapIsLive(geometry(...), view)` uguale a `liveOf` sulle stesse righe.
2. Ricerca testuale: nessuna occorrenza di `dataset.split` o `data-split` in `page-map.ts` e `map-theme.ts`; nessuna di `maint-view` in `map-theme.ts`. Due file nominati, non tutto il web.
3. `tools/browser_disposizione_v0423.mjs` (script del browser, nel repository, eseguibile con Puppeteer contro un programma avviato): a 1’360 px con «Metà» il segnaposto di una riga di Oggi fa volare la mappa e la pagina resta; dopo «Mappa grande» → «Metà» `mapLink.visibleIds()` letto dentro `onSplitChange` corrisponde ai margini nuovi; a 390 × 844 il segnaposto passa alla vista «Mappa» e l'edificio è nella parte libera senza attese fisse; «Posiziona» → «Indica sulla mappa» → clic → torna all'elenco.
4. Gli script del browser della v0.4.20/21 (nelle postazioni di prova) restano verdi: `correzioni.mjs`, `insieme.mjs`, `v2fix.mjs`, `ultimi_m10.mjs`.

## Piano di realizzazione dettagliato

1. **Tabella, rossa.** `tools/test_split_v0423.mjs` con le nove righe della tabella sopra; importa le funzioni nuove da `split-model.ts` (ancora assenti → rossa).
2. **`split-model.ts`**: `SplitState`, `liveOf`, `mapBesideWork`, `clickTellsPage`, `mapInView`; `mapIsLive(g, view)` riscritta come `liveOf({open:true, narrow:g.narrow, split:g.split, sideBySide:g.sideBySide, view})`. La tabella passa; `test_split_v0420.mjs` resta verde.
3. **`split-layout.ts`**: `splitState` (con la guardia prima dell'avvio), `onSplitChange`, `showMapThen`, `showListView`; ascoltatori e coda svuotati in fondo al callback `requestAnimationFrame` di `apply()`; coda svuotata senza eseguire quando `apply()` vede il lavoro chiuso; via l'ascoltatore di `swissfm:split-view`.
4. **`page-map.ts`**: `showOnMap(id, legacy)`:
   - `usable && mapBesideWork(s)` → `if(!mapLink.flyTo(id)) hooks.notice(NO_POSITION)`;
   - `usable && s.open && s.narrow` → `if(!mapLink.flyTo(id)){ hooks.notice(NO_POSITION); return; }` poi `showMapThen(() => mapLink.flyTo(id))`;
   - altrimenti `legacy()`.
   Via i timer 350/900 ms; `mapShown()` → `mapInView(splitState())`; il `MutationObserver` del `<body>` → `onSplitChange`, con lo stesso confronto `layoutKey`.
5. **`map-theme.ts`**: `pickBuilding` → `clickTellsPage(splitState())`; `pickPoint`: imposta `picking`, `pickFinish` e gli ascoltatori come oggi, poi `const switched = showMapThen(() => {})`; nella chiusura `if(switched) showListView()`.
6. **Pulizia**: togliere `mapBeside`, `mapShownFor` (`page-map-model.ts`) e `workspaceBeside` (`map-theme-model.ts`); in `test_page_map_v0420.mjs` e `test_map_theme_v0420.mjs` togliere i casi delle divergenze 1–2 e spostare gli altri nella tabella nuova.
7. **Script del browser** `tools/browser_disposizione_v0423.mjs` (Verifica, punto 3).
8. **Documenti**: regola 5 di `CODING_STANDARDS.md` aggiunge «`split-layout.ts` è il module di servizio della disposizione: entrambi i lati possono importarne `splitState`, `onSplitChange`, `showMapThen`, `showListView`»; `GLOSSARY.md` aggiunge **Disposizione**: «Come stanno la mappa e lo spazio di lavoro: affiancati in una delle tre larghezze, oppure uno alla volta su finestra stretta. _Avoid_: layout, split». Commenti nel codice con il segno `v0.4.23`.
9. **Verifica**: `tsc`, tutte le prove dei modelli, gli script del browser (punti 3–4), compilazione del web.

File toccati (dalla radice del repository): `web/src/split-model.ts`, `web/src/split-layout.ts`, `web/src/page-map.ts`, `web/src/page-map-model.ts`, `web/src/map-theme.ts`, `web/src/map-theme-model.ts`, `tools/test_split_v0423.mjs` (nuovo), `tools/browser_disposizione_v0423.mjs` (nuovo), `tools/test_page_map_v0420.mjs`, `tools/test_map_theme_v0420.mjs`, `CODING_STANDARDS.md`, `GLOSSARY.md`. Stima: circa 200 righe.
