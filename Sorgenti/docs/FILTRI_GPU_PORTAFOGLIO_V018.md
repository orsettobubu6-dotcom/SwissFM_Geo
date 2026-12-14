# SwissFM Geo C# v0.1.8 — Cartografia filtrabile e portafogli

## Perimetro

Base: v0.1.7.1; UI MapLibre + deck.gl 9 + Turf.js; backend ASP.NET Core e GeoPackage REA in sola lettura.

### Filtri pubblici realmente collegati al database

- `year_min`, `year_max`: **anno di costruzione REA**, non anno dei costi.
- `sup_min`, `sup_max`: **SUP presente in sintesi_edificio**; nel dataset considerato è stimata. Non è superficie SIA 416 verificata.
- `category`: codice REA, non tassonomia FM.
- Null: inclusi in assenza di filtro sulla dimensione, esclusi quando si filtra quella dimensione. Lo slider usa valori iniziali 1000–2026 per l'anno e 0–15'000 m² per SUP; spostare l'estremo significa attivare il relativo vincolo.

Il server applica i filtri **prima** della griglia dei cluster. `/api/geo/viewport` e `/api/geo/area-summary` condividono il predicato tramite `ReaMapFilter`. Il numero definitivo degli edifici è determinato dall'API: non da DataFilterExtension, che opera sul sottoinsieme dei punti attualmente in memoria nel browser. A grandi scale la GPU non può filtrare correttamente i singoli membri di cluster preaggregati: per quelli il backend ricalcola la griglia. Non presentare mai la stima dell'anteprima come un totale.

### Filtri GPU

`ReaDeckEffects` utilizza `DataFilterExtension` per la **sola anteprima grafica dei punti REA visibili e individuali**, con filtri a due dimensioni (anno e SUP) e una categoriale (categoria). L'overlay GPU non è il sistema di controllo per la selezione o il conteggio; MapLibre mantiene la gestione dei click, coordinate e layer swisstopo.

Il rendering GPU è opzionale e caricato in modo lazy; se non disponibile, il backend e MapLibre restano fruibili.

### Portafogli privati

- Solo dopo login e lettura autorizzata da `GET /api/portfolio/{pid}/overview`.
- `fm-ledger-map`: verde = stato annuo `RECONCILED`; ambra = `INCOMPLETE`. **Non equivale allo stato di pagamento di una fattura**.
- `portfolio-arcs`: `ArcLayer` collega ciascun edificio al **centroide aritmetico virtuale** delle posizioni visibili del portafoglio selezionato. È una relazione grafica di appartenenza: non un collegamento contrattuale, fisico, logistico o stradale. Disattivato se più di 250 punti.
- Dopo logout, cambio portafoglio o anno, tutte le geometrie e gli stati privati sono rimossi. Nessuna informazione gestionale è aggiunta alle API geografiche pubbliche.
- `PathLayer`: il renderer accetta esclusivamente waypoint WGS84 documentati (`evidence_ref` e minimo due punti) ed è **inattivo senza una fonte protetta**. La versione NON crea percorsi di tecnici né associazioni geografiche a fornitori.
- Scadenze di manutenzione per edificio e certificati energetici verificati non sono oggi un dato affidabile nel riepilogo: nessuna tematizzazione viene inventata. Richiedono API private specifiche e verifiche documentali.

### Accettazione

1. `dotnet build SwissFm.sln -c Release`
2. `dotnet run --project tests/SwissFm.ContractChecks` con `SWISSFM_REQUIRE_GPKG=1`
3. `node --experimental-strip-types tools/test_map_filters_v018.mjs`
4. `python tools/test_filters_sql_v018.py`
5. API avviata: `powershell -ExecutionPolicy Bypass -File tools/smoke_v018_windows.ps1`
6. Browser: muovere gli slider, provare categoria 1030, verificare filtro null, passaggio cluster↔punti, cambio sfondo ×3, logout con layer privati attivi, controllo console WebGL e `npm audit --audit-level=high`.

Le prove locali senza SDK .NET e registro npm non sono una build o un collaudo browser completo.
