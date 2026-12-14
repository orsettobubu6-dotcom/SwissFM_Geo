# SwissFM Geo — v0.1.7 / raffinamento cartografico

Data: 15 novembre 2026 · Stato: **PREVIEW da collaudare in Windows**

## Scopo

Proseguire dalla v0.1.6 mantenendo intatti il backend C#/.NET 10, la contabilità, le API e il GeoPackage Ticino originale. Integrare una presentazione cartografica più professionale senza generare attributi o geometrie catastali inesistenti.

## Architettura

- **MapLibre GL JS 5.6.0**: unica mappa, interazioni, carta swisstopo, clustering di riferimento, selezione e strumenti già attivi.
- **deck.gl 9.4.1** (`@deck.gl/maplibre`, `@deck.gl/layers`): *solo* bagliori decorativi dei raggruppamenti e dei punti selezionati. `MapLibreOverlay({interleaved:false})` con rendering separato; la mappa e l'API continuano a funzionare se deck.gl non parte. Non sostituisce i punti REA usati per le selezioni.
- **Turf.js 7.4.0** (moduli `@turf/buffer`, `@turf/helpers`): buffer WGS84 intorno al punto REA selezionato (100, 250, 500 metri). È una rappresentazione approssimata per analisi esplorativa, non un perimetro ufficiale né una misura catastale.
- **swisstopo**: Light Base Map di default; Base Map e Imagery selezionabili. Fonte e attribuzioni rimangono in mappa.

## Modifiche a frontend

1. Header e identità grafica più leggibili, gerarchia informativa più chiara.
2. Sidebar riorganizzata con titoli, ricerca evidenziata e strumenti GIS.
3. Overlays cartografici leggeri e leggibili (legenda, conteggio viewport, EGID selezionato, coordinate).
4. Bagliori GPU disattivabili senza perdere i punti e i cluster MapLibre.
5. Buffer indicativo che si ricostruisce dopo i cambi di sfondo.
6. Tema scuro, stampa fascicolo e accessibilità preservati; fallback senza WebGL per la parte tabellare.
7. I campi e la provenienza `registrato` / `stimato` continuano ad essere mostrati nei fascicoli tecnici.

## Integrità e limiti

- Non modificati file `.cs`, `.sql`, database gestionali, API, riconciliazione, permessi o GeoPackage.
- I punti REA non sono contorni catastali e il buffer è calcolato intorno alla coordinata del punto REA, non intorno alle sagome dell'edificio.
- Solo 500 cluster per viewport ricevono l'effetto decorativo GPU; il conteggio ufficiale resta quello del server (nessun limite artificiale introdotto nelle API).
- I layer e gli effetti non sono una rappresentazione delle altezze edilizie o di consumi economici.
- L'integrazione deck.gl/Turf.js **non è stata compilata contro i pacchetti reali** in questo ambiente perché `registry.npmjs.org` non era raggiungibile. È passato soltanto il controllo TypeScript offline con dichiarazioni temporanee e i test indipendenti.
- Il rendering browser, il comportamento su GPU lenta e la compatibilità di pacchetto vanno verificati su Windows prima di un rilascio.

## Collaudo effettuato

- `tsc --noEmit` con shim temporanei per i soli moduli npm non installabili; il progetto distribuito contiene soltanto il precedente shim MapLibre.
- `node --experimental-strip-types tools/test_visual_data_v017.mjs`: PASS, filtro cluster, coordinate finite, limite solo grafico.
- `node --experimental-strip-types tools/test_map_style_lifecycle.mjs`: PASS, recupero layer dopo cambio stile.
- `python tools/test_geo_count_equivalence_v016.py`: PASS, compatibilità dei criteri geografici del progetto.
- `python tools/test_building_dossier_v015.py`: PASS, incluse fonti/metodo di superfici e indirizzo Via Casoro 14.
- `python tools/test_address_search.py`: PASS, incluse Via Casoro 14 e Via Campagna 15.
- `tinycss2`: parsing CSS senza errori.

## Collaudo obbligatorio su Windows

1. Estrarre in una directory nuova, senza sostituire la v0.1.6 funzionante.
2. Installare le dipendenze npm dal repository ufficiale verificando l'integrità della risoluzione e creando `web/package-lock.json` da versionare:

   ```powershell
   cd web
   npm install
   npm run build
   cd ..
   ```
3. Ricompilare e testare C# (`dotnet build SwissFm.sln -c Release`; `dotnet run --project tests/SwissFm.ContractChecks`).
4. Avviare l'API e controllare i tre sfondi swisstopo. Deve continuare a rispondere `GET /api/geo/viewport` senza 500.
5. Verificare che il toggle deck.gl non disabiliti selezione, hover, tooltip e conteggi; provare anche WebGL disabilitato.
6. Cercare `Via Casoro 14` → EGID 728736. Attivare buffer 100/250/500 m e cambiare lo sfondo almeno tre volte.
7. Verificare la distinzione registrato/stimato nella scheda edificio e la funzione stampa.
8. Verificare eventuali 404 di font/glyphs swisstopo: gli errori di risorsa remota non sono riparati da questo rilascio.

## Fonti di implementazione

- https://deck.gl/docs/developer-guide/base-maps/using-with-maplibre
- https://deck.gl/docs/api-reference/maplibre/overview
- https://turfjs.org/docs/api/buffer
- https://docs.geo.admin.ch/visualize-data/vector-tiles.html
