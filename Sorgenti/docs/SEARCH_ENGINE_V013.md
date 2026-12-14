# SwissFM Geo C# v0.1.3 — Ricerca professionale REA per indirizzo e civico

Data: 14 novembre 2026 · Stato: **preview — verifica .NET 10 su Windows necessaria**.

## Funzioni implementate

- Ricerca pubblica per **via + numero civico + località o Comune**, numero postale di avviamento, **EGID**.
- Suggerimenti automatici dopo 220 ms, con annullamento delle richieste precedenti e visualizzazione sicura (`textContent` / DOM, nessun HTML non fidato).
- Ricerca senza distinzione di maiuscole e degli accenti tramite indice FTS5 con `unicode61 remove_diacritics 2`.
- Correzione **limitata ai nomi dei Comuni di una sola parola**, se la ricerca esatta non produce indirizzi e la distanza di Levenshtein è <=2 senza pareggi: `Lugao` → `Lugano`. Non modifica mai automaticamente nomi civici o EGID.
- Confronto **esatto** dei numeri civici dopo normalizzazione NFKC/maiuscole/punteggiatura: `15`, `15A` e `150` rimangono distinti.
- Filtro server per codice Comune e categoria REA; conteggio di **ingressi** e di **EGID distinti**; paginazione massimo 50/ pagina e massimo 200 pagine.
- Selezione del risultato sulla mappa MapLibre; collegamento all'anagrafica REA precedente invariato.
- Indice **pubblico derivato** `data/geo_search_v013.sqlite`: GeoPackage originalissimo aperto sempre in sola lettura. La nuova API NON indicizza dati privati, fatture o costi FM.

## Copertura reale della fonte

Verificata con query SQLite sul GeoPackage fornito:

| Grandezza | Valore |
|---|---:|
| Edifici distinti | 197'857 |
| Ingressi REA (`ingresso`) | 203'727 |
| Ingressi con numero civico registrato | 137'829 |
| Ingressi senza numero civico registrato | 65'898 |
| Comuni nella tabella `territorio` collegati agli ingressi | 100 |

La presenza di un ingresso non implica che possieda un numero civico. Il sistema non inferisce numeri mancanti né presenta superfici stimate come misurate.

### Casi di riferimento

- `Via Casoro 14` → ingresso dell'**EGID 728736**, Figino, Comune di Lugano.
- `Via Campagna 15 Camorino` → ingresso dell'**EGID 690099**, Camorino, Comune di Bellinzona.
- `728736` → EGID esatto e relativi ingressi.
- `Lugao` → proposta di correzione *Lugano*, se non esiste una corrispondenza esatta.
- `Via Camoghe` → trova anche il nome con accento **Via Camoghè**.

## API (pubbliche, nessun accesso al gestionale)

- `GET /api/geo/search-v2?q=Via%20Casoro%2014&page=1&page_size=20`
- `GET /api/geo/search-v2?q=Via%20Campagna%2015%20Camorino`
- `GET /api/geo/search-v2?q=Lugao`
- `GET /api/geo/search-v2?q=728736`
- `GET /api/geo/search-v2?q=Lugano&municipality_code=<codice>&category=1030`
- `GET /api/geo/search-filters`

La risposta contiene `items` con indirizzo, civico, NPA, località, Comune, EGID/EDID, categoria e posizione cartografica; inoltre `total_addresses`, `total_buildings`, `has_more`, `did_you_mean`. Non eliminare il vecchio endpoint `/api/geo/search`, per compatibilità con applicazioni già installate.

## Come collaudare su Windows

1. Conservare la versione C# precedente in una cartella separata; estrarre questa release in una nuova cartella.
2. Dal root del progetto eseguire:

```powershell
dotnet build SwissFm.sln -c Release
# Crea/verifica solo l'indice derivato di ricerca (non modifica il GeoPackage):
dotnet run --project src/SwissFm.Api -- --build-search-index
$env:SWISSFM_REQUIRE_GPKG = '1'
dotnet run --project tests/SwissFm.ContractChecks
# Avvia API + MapLibre con il metodo precedente:
powershell -ExecutionPolicy Bypass -File tools/run_local_windows.ps1
```

3. In un'altra PowerShell:

```powershell
powershell -ExecutionPolicy Bypass -File tools/smoke_http_windows.ps1
```

4. Aprire `http://127.0.0.1:8765`, cercare **Via Casoro 14** e **Via Campagna 15 Camorino**, provare `Lugao`, filtri di categoria e cambio pagina. La mappa deve spostarsi sul punto restituito.

L'indice presente nello ZIP completo è derivato esattamente dal GeoPackage con SHA-256 `463df697c87552ed6bb1e8a5e4f0aceea6431be6cb58d1f3e778c93500cb71d8`. Se il contenuto del GeoPackage cambia, il backend C# controlla la sua impronta e ricostruisce l'indice in modo atomico. L'indice può essere rigenerato in sola lettura della fonte tramite il comando CLI; il file indice è sostituibile, il dato REA originale **no**.

Per un indice in un percorso diverso, impostare `SWISSFM_SEARCH_DB` (cartella scrivibile). Se l'indicizzazione deve avvenire su un volume di rete o un dispositivo lento, può essere necessario attendere la prima creazione o avviarla prima del browser.

## Verifiche effettivamente eseguite nella preparazione

- **10 controlli indipendenti SQLite/FTS5** sul GeoPackage reale, superati; esercitati indirizzi, civici, EGID, accenti e congruenza conteggi.
- **TypeScript `tsc --noEmit`** superato.
- **7 ulteriori test C#** aggiunti alla suite contrattuale, ma **non eseguiti qui** per assenza dell'SDK .NET. Compilazione dell'intera soluzione e smoke HTTP da verificare sul Windows di destinazione.
- Nessuna modifica al GeoPackage sorgente, nessuna modifica ai costi o ai sigilli finanziari.

## Limitazioni progettuali note

La correzione di refusi riguarda per ora i nomi dei Comuni di una sola parola; non implementa correzione probabilistica di ogni singolo toponimo o strada. I risultati sono relativi agli ingressi REA censiti nel file e non garantiscono aggiornamento live con UST. I test di concorrenza degli aggiornamenti della fonte, i test WebGL completi e l'intera suite C# devono ancora passare nel sistema di destinazione.
