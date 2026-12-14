# Stato esecuzione della roadmap M0–M7

Data: 14 novembre 2026. Derivato da sorgenti v0.9.3 originali, non da un progetto riscritto astratto.

| Gate | Lavoro realmente preparato | Cosa manca per dichiararlo superato | Stato |
|---|---|---|---|
| **M0 — Baseline/contratti** | Archivio sorgente conservato, 71 test originali rieseguiti, fixture sintetica con sigillo Python, Unicode, schema/versioni e SHA GPKG | Inventario API esaustivo e confronto end-to-end su tutti gli endpoint | **Parziale, baseline verificata** |
| **M1 — .NET/SQLite** | Soluzione .NET 10, 6 progetti, schema, transaction boundary immediato, GeoPackage RO, backup | Compilazione SDK e test reali C# | **Sorgenti pronti, gate non superato** |
| **M2 — Security** | Nuovi account PBKDF2/reset, sessioni, CSRF, ACL portfolio/edificio/risorsa, localhost, login limiter | Audit dinamico, prova revoche/CSRF e migrazione di tutti gli utenti | **Parziale, non collaudato** |
| **M3 — Contabilità** | Creazione fatture con OPEX/CAPEX, IVA, dedup Unicode, allocazioni, 4 occhi, idempotenza, candidato sigillo | Verificare hash byte-per-byte e abilitare solo dopo, portare import CSV e test reale di riconciliazione | **Parziale, chiusura disabilitata** |
| **M4 — FM/strategico** | CRUD elementi selezionati, superfici, contratti, controlli, contatori, riepiloghi con NULL/0, inventari paginati | Matrice API completa e equivalenza semantica con Python su casi limite e concorrenza | **Parziale** |
| **M5 — Geografia/federale** | REA GPKG RO, EGID, ricerca Comuni, GRID, layer e GeoAdmin puntuale, polinomio per display | Test SDK, campioni CRS ufficiali estesi, live API, provenance/license per ogni layer | **Parziale** |
| **M6 — MapLibre** | Interfaccia unica TypeScript, `tsc --noEmit` riuscito, filtri/CSV snapshot, fallback WebGL, npm config locale | `npm install` e Vite build, test browser WebGL reali, zero CDN delle librerie verificato | **Parziale** |
| **M7 — Pilota** | Comandi Windows, backup/copia, manifest fonte, release gate fail-closed, CI GitHub Actions | Windows build/test, backup/restore collaudato, revisione sicurezza indipendente, licenze e accettazione | **Non superato** |

## Perché le fasi non sono tutte marcate come completate

Il compilatore `dotnet` non è disponibile nella sessione di sviluppo e il container non può risolvere `dot.net`.
Dichiarare la soluzione completa in assenza di compilazione, test del database sul backend C# e verifiche browser
sarebbe tecnicamente infondato. L'implementazione sorgente è consegnata per permettere di eseguire questi gate
su Windows con un SDK vero, senza ricominciare il lavoro.

## Criteri per sbloccare contabilità e produzione

- Test parità per `ledger_golden_expected.json` sulla versione C# realmente compilata.
- Nessun accesso incrociato a fatture, contratti e componenti con portafogli che condividono EGID.
- Fatture complete, IVA e note di credito al centesimo, idempotenza e test di concorrenza.
- `portfolio_total_chf = null` se almeno un edificio è incompleto.
- Un import gestito soltanto se porta attore, ownership e prove nella stessa transazione.
- `MapLibre` servito localmente e funzionante con connessione cartografica online e fallback senza WebGL.
- Backup ripristinabile su Windows, installazione con dipendenze firmate, revisione sicurezza e LPD.

**I punti non sviluppati o non verificabili non devono essere trattati come funzioni operative.**
