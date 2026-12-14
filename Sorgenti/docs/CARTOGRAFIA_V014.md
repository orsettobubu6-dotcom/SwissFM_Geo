# SwissFM Geo C# v0.1.4 — Workbench cartografico

Data: 14 novembre 2026. Natura: **preview di codice da compilare e collaudare su Windows**.

## Cosa è stato implementato

1. **Tre basemap swisstopo** MapLibre: `ch.swisstopo.basemap.vt`, `ch.swisstopo.lightbasemap.vt`, `ch.swisstopo.imagerybasemap.vt`.
2. **Cluster server-side leggibili**, con cifra, dimensione crescente e zoom al clic. Il backend comunica `total_in_bbox`, `represented_buildings` e l'eventuale troncamento: non trasformare un campione in un totale.
3. **Tematizzazione** per categoria REA (1020, 1060, 1030, 1040, altre), SUP stimata o simbolo uniforme. La legenda espone sempre la semantica. SUP è *stimata*, non misurata SIA 416.
4. **Scheda edificio** con barre delle superfici e origine. Evidenziazione del punto EGID; se la ricerca partiva da un ingresso EDID, usa il punto dell'edificio dopo il caricamento del dettaglio.
5. **Ricerca per coordinate** LV95 E/N, WGS84 lon/lat o lat/lon, con dominio svizzero; non modifica l'originale.
6. **Lettura coordinate della mappa** in LV95 approssimato e controllo di scala metrico.
7. **Selezione territoriale dei punti visibili**: `GET /api/geo/area-summary?bbox=...`, con totale completo e raggruppamento categorie. Selezione del rettangolo con Shift+trascina per zoomare e successiva analisi dell'area. Nessuna pretesa di intersezione di poligoni catastali.
8. **Distanza cartografica indicativa** tra due punti, basata sulla formula haversine. Non equivale alla distanza misurata con GNSS o stazione totale e non dovrebbe essere usata come risultato tecnico-legale.
9. **Robustezza MapLibre**: ripristino dei layer quando cambia lo stile; WMS sotto le etichette REA; `AbortController` per scartare richieste viewport ormai superate.

## Contratti API aggiunti

| API | Input | Output | Controlli |
|---|---|---|---|
| `GET /api/geo/coordinates` | `q=LV95 2713759 / 1090207` | E/N originali, lon/lat visualizzazione, CRS e nota di qualità | due valori, range svizzero, niente NaN/Infinity |
| `GET /api/geo/coordinates` | `q=WGS84 8.98, 46` | E/N approssimati, lon/lat originali, ordine | valore e ordine verificati |
| `GET /api/geo/area-summary` | `bbox=8.85,45.95,9.05,46.06` | totale edifici nel rettangolo e categorie | bounded bbox, candidati da indici geografici, filtro punto in coordinate cartografiche, nessun LIMIT |
| `GET /api/geo/viewport` | precedente | proprietà `area_sup_m2`, `area_origin`, metadati `represented_buildings` | la SUP resta dichiarata stimata |

## Esattezza cartografica e sistema di riferimento

**Archivio:** coordinate originali CH1903+/LV95 **EPSG:2056**. **Visualizzazione MapLibre:** WGS84 lon/lat nel GeoJSON e coordinate Web Mercator sullo schermo.

La trasformazione del prototipo è il polinomio svizzero approssimato, non la trasformazione ufficiale REFRAME/CHENyx06. Un controllo indipendente su 994 punti REA ticinesi con PROJ (`EPSG:2056 -> EPSG:4326`, `always_xy=True`) ha osservato scarto planimetrico medio **0,430 m**, massimo **0,680 m**, per questo campione. Il risultato non deve essere generalizzato ad altri territori o interpretato come accuratezza dei punti REA; per output di misura occorre una libreria PROJ/REFRAME con grigliati ufficiali e un controllo geodetico dedicato. Per la lettura del centro mappa l'interfaccia arrotonda al metro, non al millimetro.

La distanza visualizzata è una distanza sferica fra punti scelti dall'utente, non una misura di tracciamento, di confine o topografica. La scala Web Mercator varia con la latitudine: evitare misure da pixel senza una geometria ed una trasformazione appropriate.

## Limiti del GeoPackage corrente

- `edificio`: **197'857** punti REA con EGID univoci.
- `ingresso`: **203'727** ingressi con EDID e indirizzi; il punto dell'ingresso **non coincide necessariamente** con quello dell'edificio.
- `impronta`: **0** poligoni. È vietato inventare o derivare un contorno catastale dal simbolo o dai pixel di sfondo.
- `particella`: dati attributivi, ma geometrie non inserite nel file: non confondere EGRID/numero fondo con un poligono effettivo.
- `sintesi_edificio`: **97'855 SUP stimate**. Filtri cartografici e legende devono segnalare origine e copertura.
- L'EGID non conferisce autorizzazione a visualizzare fatture, documenti e dati FM privati. Le API qui aggiunte restituiscono soltanto aggregazioni di dati pubblici REA.

## Test eseguiti e limiti

Eseguiti in questo ambiente: `tools/test_cartography_v014.py` in sola lettura, TypeScript `tsc --noEmit` con shim MapLibre, test Node delle formule e verifica archivio ZIP. **Compilazione .NET 10, test contrattuali C#, Vite/MapLibre live e prove Windows ancora da eseguire**: la piattaforma di creazione non possiede un SDK .NET 10, né le dipendenze npm già installate. Un test di `tsc` con shim non equivale a compilazione con i tipi ufficiali MapLibre né a un collaudo WebGL.

Test consigliati su Windows:

```powershell
dotnet build SwissFm.sln -c Release
$env:SWISSFM_REQUIRE_GPKG='1'
dotnet run --project tests/SwissFm.ContractChecks
cd web
npm install
npm run build
cd ..
python tools/test_cartography_v014.py data/gestionale_fm_ticino.gpkg
powershell -ExecutionPolicy Bypass -File tools/run_local_windows.ps1
```

Nel browser: verificare i 3 sfondi, cluster numerati/zoom, colore categoria/SUP, misura a due clic, LV95 dell'EGID 728736, analisi area, schema delle superfici, WMS e console.

## Prossimo ampliamento per un GIS professionale

**A. Dati e georeferenziazione**: catalogo dataset ufficiali con anno, licenza, scala, accuratezza, datum, attributi, granularità ed eventuale copertura. Scaricare con STAC quando l'uso richiede molte feature; REST GeoAdmin per query puntuali. Conservare la versione temporale del confine comunale e gestire le fusioni.

**B. Impronte e particelle**: importare geometrie ufficiali di misurazione (dove disponibili con diritti appropriati), collegare con EGID/EGRID, auditare il matching (1:1, 1:n, n:m), copertura e conflitti; controlli topology `ST_IsValid`, RTree, punti entro impronta, sovrapposizioni, disallineamenti. Nessun matching silenzioso o attribuzione di proprietà da prossimità.

**C. Geodesia**: PROJ/REFRAME per LV95↔WGS84/LV03, quota LN02/LHN95 secondo il contesto, grigliati e prove di controllo. Distinguere accuratezza della coordinata, precisione della visualizzazione e accuratezza della trasformazione.

**D. Analisi spaziali**: selezione poligonale, buffer con metriche/CRS corretti, intersezioni topologiche, aggregazioni spaziali e denominatori con copertura. Geometrie da dati pubblici non significano misure ufficiali di superficie.

**E. Energia, rumore, pericoli, 3D**: overlay UFE/UFAM con classificazione di provenienza e data; nessuna equiparazione fra potenziale energetico e consumo effettivo. swissBUILDINGS3D 3.0 Beta: EGID integrato non ancora per il Ticino nel rilascio federale del 4.6.2026; ogni match geometrico richiede controlli e un punteggio di affidabilità.

**F. Performance e API**: introdurre tiles vettoriali localizzati, generazione a finestre, indici RTree e cache controllate solo quando i test dimostrano un bisogno; non caricare 197'857 punti in un solo payload del browser.

**G. Export interoperabile**: GeoJSON EPSG:4326 con avvertenze, GeoPackage EPSG:2056 con metadati, CSV con E/N originali, report esplicito dei filtri e della data origine. Mai esportare coordinate approssimate come coordinate catastali.

Fonti ufficiali: [stili vettoriali swisstopo](https://docs.geo.admin.ch/visualize-data/vector-tiles.html), [WMTS e EPSG:2056](https://docs.geo.admin.ch/visualize-data/wmts.html), [swissBUILDINGS3D](https://www.swisstopo.admin.ch/it/modello-del-territorio-swissbuildings3d-3-0-beta).
