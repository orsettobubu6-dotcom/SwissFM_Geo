# SwissFM Geo C# v0.1.6 — Consolidamento cartografia

## Base

Continua v0.1.5 senza cambiare il GeoPackage né il database gestionale. Fonte dati: REA Ticino nel GeoPackage originale (SHA-256 `463df697c87552ed6bb1e8a5e4f0aceea6431be6cb58d1f3e778c93500cb71d8`).

## Correzioni

### 1. REA assente dopo cambio sfondo

`web/src/map-style-lifecycle.ts` ripristina le fonti e i layer dopo eventi `style.load` e, come sicurezza, `styledata`. La routine è idempotente e protetta da ricorsione. Il payload del viewport è conservato in memoria e riapplicato alla nuova sorgente, seguito da una nuova richiesta HTTP. Gli overlay federali facoltativi non possono interrompere il ripristino REA. Viene invalidata la richiesta viewport precedente prima di `setStyle(..., {diff:false})`.

**Verifica:** `node --experimental-strip-types tools/test_map_style_lifecycle.mjs`. Il browser reale, i tre stili e il recupero dopo WebGL context loss devono essere verificati su Windows.

### 2. Conteggio diverso tra viewport e Analizza area

Prima `Viewport()` contava tutti i punti nel bounding box LV95 della proiezione dei 4 angoli; `AreaSummary()` filtrava ulteriormente gli oggetti effettivamente nel bbox WGS84. Questo produceva 163 vs 158 in un caso dell'utente. Ora entrambi utilizzano `GeoExtent` con identico test di inclusione `Contains()`: il rettangolo LV95 serve soltanto come preselezione SQL conservativa. Una griglia viene ricalcolata con cella più grande se eccede il numero massimo di simboli: nessuna parte della popolazione REA è eliminata per limitare i cluster.

**Verifica:** due nuovi test C# controllano uguaglianza viewport/area, integrità della somma dei cluster e caso limite `limit=1`; `tools/test_geo_count_equivalence_v016.py` controlla il motivo dell'errore sui dati reali.

### 3. SUP e codici di categoria null

La tematizzazione usa espressioni MapLibre numeric-safe con fallback `-1`, e **nessuna SUP mancante viene interpretata come superficie 0 m²**. I simboli senza SUP sono grigi.

### 4. CSV, hover e tema scuro

- CSV di **sola pagina visibile**, con numero pagina e totale indirizzi, escaping dei caratteri di formula e controllo che i filtri coincidano con lo snapshot.
- Passaggio del mouse/focus sul risultato indirizzo evidenzia il punto corrispondente; movimento sul punto REA evidenzia l'indirizzo nella pagina corrente (quando presente).
- Tema scuro limitato all'applicazione, con persistenza locale. Il basemap ufficiale non viene alterato.

## Rischio residuo: font esterno

Il 404 per `Open Sans Regular` osservato sullo stile Imagery di swisstopo potrebbe dipendere da un endpoint glyph esterno non disponibile. Questa release **non dichiara risolto il 404**: senza verifica del contenuto remoto, riscrivere arbitrariamente il font stack o l'URL glyph può peggiorare la cartografia e le attribuzioni. Controllare nel browser la richiesta precisa; se il provider conferma un difetto, valutare uno stile copia con fallback verificato e rispettoso della licenza, senza redistribuire font proprietari.

## Checklist Windows

1. Estrarre ZIP in directory nuova, non sovrascrivere v0.1.5.
2. `dotnet build SwissFm.sln -c Release`.
3. `$env:SWISSFM_REQUIRE_GPKG='1'; dotnet run --project tests/SwissFm.ContractChecks`.
4. `node --experimental-strip-types tools/test_map_style_lifecycle.mjs` (Node 22+).
5. `powershell -ExecutionPolicy Bypass -File tools/smoke_v016_windows.ps1` con server avviato.
6. Nel browser: 3 sfondi × due zoom × 2 temi, cluster e punti REA presenti; il conteggio di Analizza area coincide con il numero effettivo del viewport sullo stesso bbox; SUP nulle in grigio; mouse hover; CSV corrente. Verificare devtools, font imagery e WebGL context recovery separatamente.

## Limiti

La conversione SwissCrs è approssimata per visualizzazione, non per il catasto. `impronta` è vuota nel GeoPackage; si mostrano punti REA, non sagome reali. Le mappe esterne richiedono connettività. Non modificare il software per consentire contabilità di produzione: le chiusure annuali restano disabilitate finché non collaudate.
