# Verifica v0.4.23 — Disposizione: lo stato della mappa accanto al lavoro in un solo posto

Data: 29.11.2026. Ambiente: Linux x64, .NET 10. **Il pacchetto Windows non è mai stato avviato.**

Realizzazione del disegno approvato `docs/designs/disposizione.md` (rivisto con il metodo Elephant–Goldfish, approvato il 29.11.2026), ticket 09.

## Che cosa cambia
- Per chi usa il programma: nulla di visibile, salvo il segnaposto di una riga sul telefono, che passa alla vista «Mappa» e vola sull'edificio appena i margini nuovi sono arrivati alla mappa (prima: due voli ritardati a 350 e 900 ms).
- Nel codice: `split-layout.ts` è il solo posto dello stato della disposizione (`splitState`, `onSplitChange`, `showMapThen`, `showListView`); `split-model.ts` ha una risposta per domanda (`liveOf`, `mapBesideWork`, `clickTellsPage`, `mapInView`). `page-map.ts` e `map-theme.ts` non leggono più gli attributi `data-split*` e la mappa non legge più `#maint-view`. Tolte `mapBeside`, `mapShownFor`, `workspaceBeside`, l'evento `swissfm:split-view` e i timer di 350/900 ms.

## Revisione del codice (due assi, revisori senza contesto)
- **Specifica**: conforme. Riserva: il controllo «`visibleIds` letto dentro `onSplitChange`» è verificato dall'effetto (il filtro della pagina coincide con la vista dopo il cambio di larghezza), non leggendo dentro l'ascoltatore.
- **Regole del codice**, corrette subito: due richieste di vista nello stesso fotogramma (la seconda aspetta la prima invece di volare con i margini vecchi); un callback che fallisce non ferma gli altri; commento rimasto orfano; percorso di Puppeteer non più legato a una macchina.
- Verificato e non raggiungibile: segnaposto con spazio di lavoro chiuso (le finestre elenco si aprono solo dallo spazio di lavoro).

## Prove

| Prova | Esito |
|---|---|
| Compilazione `-warnaserror`, tipi TypeScript | pulita |
| Controlli di contratto | 147 superati, 0 falliti (server invariato) |
| Prove dei modelli | 32 file su 32 (nuova: tabella delle 9 combinazioni, 45 controlli) |
| Script del browser della Disposizione (nel repository) | 25 ok, 0 FAIL |
| Browser: insieme · correzioni · telefono e posizione | 231 · 143 · 66, tutti superati (insieme: copia che usa il pulsante «Mappa» al posto dell'evento tolto) |
| Funzionali | 96 superati, 0 falliti (binario Linux pubblicato) |
| Pacchetto: ricostruzione dai sorgenti dello zip | manifest verificato, compilazione senza avvisi, 147 controlli e 32 prove dei modelli ripassati, web compilato |
