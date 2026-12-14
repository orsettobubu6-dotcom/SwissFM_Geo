# Collaudo C# v0.1.2 — tracciabilità

## Evidenze verificate in questa sessione

- Disponibili e letti i sorgenti del pacchetto viewport/root, stesso progetto già verificato su Windows dall'utente (19/19 test C#, homepage HTML e cluster REA funzionali).
- `tsc --noEmit` del frontend aggiornato: PASS.
- Schema SQL inizializzato in un database temporaneo, 11/11 script SQL applicati con SQLite Python: PASS.
- Fixture sintetica `management_synthetic_2025.sqlite`: `PRAGMA integrity_check = ok`.
- XML csproj/Directory.Packages.props, JSON e script Python: controlli sintattici PASS.
- SHA-256 del GeoPackage originale letto dallo ZIP completo: `463df697c87552ed6bb1e8a5e4f0aceea6431be6cb58d1f3e778c93500cb71d8`.
- Confermata tramite documentazione NuGet la disponibilità di `Microsoft.Data.Sqlite 10.0.15` e `SQLitePCLRaw.bundle_e_sqlite3 2.1.14`.

## Prove da eseguire su Windows

1. `dotnet restore SwissFm.sln` + `tools/verify_dependencies.ps1`, verificando che il grafo non carichi `SQLitePCLRaw.lib.e_sqlite3` 2.1.11 o precedenti.
2. `dotnet build SwissFm.sln -c Release` e `dotnet run --project tests/SwissFm.ContractChecks` con il dataset completo. Attesi 25 test dichiarati, **non ancora verificati**.
3. `dotnet run --project src/SwissFm.Api -- --sqlite-version`: la libreria SQLite caricata deve essere >= 3.50.2.
4. Smoke HTTP `tools/smoke_http_windows.ps1`, root 200 HTML, `/api/auth/me` 401 anonimo, favicon SVG 200, ricerca REA e viewport coerenti.
5. Browser: prova login, assenza del form asset senza accesso, logout, selezione di due portafogli con EGID condiviso, cambi rapidi di filtri.
6. Su copie di dati fittizi: prova importi al centesimo, doppia richiesta identica e verifica da account diverso; nessuna riattestazione annuale finché disabilitata.

## Bloccanti per produzione

Compilazione della nuova versione non confermata, asset NuGet non ancora analizzati su Windows, migrazione contabile non collaudata end-to-end su dati autorizzati, test HTTPS/pubblicazione non previsti: **preview locale soltanto**.
