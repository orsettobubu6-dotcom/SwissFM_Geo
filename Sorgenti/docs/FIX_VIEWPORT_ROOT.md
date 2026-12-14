# SwissFM Geo C# — correzioni viewport e root (14 novembre 2026)

## Diagnosi

- **GET /**: il percorso precedente chiamava `SendFileAsync` senza indicare un tipo MIME esplicito. Con `X-Content-Type-Options: nosniff`, il browser può presentare la risposta come testo. Corretto con `Results.File(..., "text/html; charset=utf-8")`.
- **GET /api/geo/viewport**: il client mostrava un 500 generico, senza stack trace disponibile. La query di selezione territoriale è stata verificata con SQLite sul GeoPackage reale; il punto esatto di fallimento nel runtime C# **non è stato identificato**. Il metodo è stato riscritto per usare `SqliteDataReader.GetDouble/GetInt64/GetString`, parametri SQL e raggruppamento in C# senza dipendere da alias calcolati; la risposta include lo stesso contratto GeoJSON. Si tratta di un **fix candidato che richiede test .NET/HTTP sulla macchina Windows**, non di una correzione già dimostrata.

## Verifiche disponibili

1. `py tools/check_viewport_sqlite.py` — dati del GeoPackage in sola lettura.
2. `dotnet build SwissFm.sln -c Release` — compilazione obbligatoria.
3. `dotnet run --project tests/SwissFm.ContractChecks` — la suite include tre nuovi test `Geo viewport` (GRID, BUILDINGS, input invalidi).
4. Avviare API e frontend come da README, quindi `powershell -ExecutionPolicy Bypass -File tools/smoke_http_windows.ps1` — deve confermare MIME di `/`, ricerca REA, conteggio e viewport.
5. In Chrome: DevTools → Network → `GET /api/geo/viewport` → status 200 e FeatureCollection, con punti/arancioni e cluster sulla mappa.

Se il viewport continua a produrre un 500, cercare il `request_id` nella risposta HTTP e la stessa identificazione nei log del server (includono lo stack trace). Non mostrare dettagli interni ai client e non usare il GeoPackage in scrittura.

## Limitazioni

- Queste modifiche non aggiornano le dipendenze NuGet e non attestano la sicurezza di `SQLitePCLRaw`.
- L'SDK .NET 10 non era disponibile nell'ambiente di preparazione: compilazione, test C# e browser HTTP **devono essere eseguiti sul computer Windows**.
- Coordinate convertite con formula approssimata per la mappa, non per la misurazione ufficiale.
