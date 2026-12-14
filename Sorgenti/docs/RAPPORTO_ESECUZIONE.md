# SwissFM Geo — Esecuzione roadmap C#/.NET 10 (PREVIEW)

**Data:** 14 novembre 2026  
**Sorgente:** SwissFM Geo v0.9.3 Python (archivio conservato nella cartella `baseline/`)  
**Interfaccia richiesta:** MapLibre GL JS + TypeScript, senza UI alternativa  
**Stato:** codice di migrazione preparato; **non compilato e non autorizzato all'uso operativo**.

## Stato reale per fase

| Fase | Materiale implementato | Test superati / lacune bloccanti |
|---|---|---|
| M0 — baseline | v0.9.3 conservata; fixture contabile sintetica, signature Python, golden Unicode, inventario API | Baseline Python 71/71, non ancora equivalenza API esaustiva |
| M1 — infrastruttura | Soluzione .NET 10 modulare, Sqlite transazionale immediato, GeoPackage RO, copia/backup | Manca compilazione e test runtime .NET |
| M2 — identità | Backend login locale PBKDF2, sessione/CSRF, portfolio ACL e revoche | Non testato via HTTP in C#; account Python richiedono reset controllato |
| M3 — contabilità | Fattura, ripartizioni, IVA, Unicode, centesimi interi, quattro occhi, idempotenza; candidato sigillo | **Chiusura annuale disabilitata** fino alla parità SHA-256 byte-per-byte e test reali C#; CSV import non migrato |
| M4 — gestionale | Asset/contratti/contatori/controlli, portafogli, indicatori e paginazione | Copertura parziale; mancano test C# con dati reali e casi limite |
| M5 — GIS/online | REA da GPKG RO, EGID, viewport GRID, servizio federale puntuale, CRS display | Non testate le chiamate HTTP federali live; CRS circa 0,67 m di max scarto su 150 campioni |
| M6 — MapLibre | Nuova UI in TS, fallback WebGL, gestione snapshot e export coerente | `tsc --noEmit` passa; npm/Vite bundle e WebGL reali non verificati |
| M7 — rilascio | Script Windows, fixture, CI e rilascio fail-closed | **Non superato**: mancano SDK, ambiente Windows, security audit e test UX |

## Evidenze riproducibili

- **71 test Python originali superati** in una copia isolata della v0.9.3.
- **TypeScript**: `tsc --noEmit` riuscito (controllo statico, non browser e non Vite build).
- **Fixture contabile sintetica:** fattura CHF 100.00, superficie GF 100 m², due account per quattro occhi, sigillo Python `d96487e00ef063857662f6e7c311d7001972e725f569aea382a6cf6eab29a097`.
- **GeoPackage:** 197'857 edifici, `quick_check=ok`, SHA-256 `463df697c87552ed6bb1e8a5e4f0aceea6431be6cb58d1f3e778c93500cb71d8`; non modificato.
- Python helper scripts sintatticamente validi e JSON del progetto parseable.
- **Non eseguiti:** compilazione ASP.NET Core, test contrattuali C#, API HTTP C#, npm install/Vite, MapLibre WebGL live, test Windows e pen test.

## Motivo del blocco

Il container non dispone di `dotnet`, `csc` o `msbuild`; l'accesso esterno richiesto per installare l'SDK è indisponibile. Quindi non sarebbe affidabile definire le fasi concluse o la release pronta per produzione.

## Come proseguire con evidenza verificabile

1. Sul computer Windows 11 con SDK **.NET 10 LTS**, Node.js 22 e accesso NuGet/npm, estrarre il pacchetto completo.
2. Dal root, eseguire `powershell -ExecutionPolicy Bypass -File tools/setup_windows.ps1`. Qualsiasi errore di compilazione/contratto blocca la migrazione.
3. Eseguire `dotnet run --project src/SwissFm.Api -- --geo-status` e verificare i 197'857 edifici.
4. Prima di migrare dati gestionali, fare backup e usare `tools/migrate_copy_windows.ps1` su una **copia**, mai sul DB originale.
5. Ottenere parità firma SHA-256 tra Python e C# sulla fixture e su dati reali autorizzati; solo allora abilitare le chiusure.
6. Completare import CSV con ownership transazionale e l'intera matrice API; ripetere test browser di MapLibre e collaudi di concorrenza, sicurezza e ripristino su Windows.
7. Documentare tutte le evidenze in `docs/ACCEPTANCE_EVIDENCE_TEMPLATE.json`. Il gate deve restare chiuso finché mancano prove.

## Decisioni di sicurezza

- Il sorgente C# è una **PREVIEW non pronta per l'uso con documenti riservati**.
- Il GPKG pubblico è separato e RO; gli importi ipotetici non vengono mostrati come dati effettivi.
- L'EGID identifica un edificio ma non conferisce ownership sui documenti privati.
- Le password `scrypt` Python non vengono trasferite automaticamente a PBKDF2; è richiesto reset controllato degli account.
- Le fatture ripartite su portafogli diversi non sono supportate finché non viene definita una governance dedicata.
- Non pubblicare il servizio verso Internet finché M7 non è superata.
