# SwissFM Geo C# v0.3.0 — Workbench gestionale, PREVIEW

**Base:** SwissFM Geo C# v0.1.8. Questa versione implementa una prima gestione FM operativa, non è una release di produzione né una certificazione contabile o normativa. Il GeoPackage REA è solo in lettura. Tutti i dati privati, OPEX, budget, attività e contratti rimangono nel database gestionale distinto.

## Funzioni disponibili

| Versione logica | Modulo | Garanzie |
|---|---|---|
| v0.1.9 | Formulario gestionale in un'unica interfaccia MapLibre, correzione KPI controlli eseguiti | Un controllo PASSED con checked_on non è arretrato |
| v0.2.0 | Ordini di lavoro; DRAFT→OPEN→ASSIGNED→IN_PROGRESS→DONE→CLOSED; cancellazione; note e prova; piano periodico | Transazioni immediate, evento immutabile, revisore di chiusura diverso dall'autore, avanzamento piano solo dopo ordine chiuso |
| v0.2.1 | Gerarchia impianti, scheda tecnica asset, garanzia, criticità, PDF/PNG/JPEG privati limitati a 512 KiB | Controllo cicli/ownership, checksum SHA-256, download come allegato e non in directory pubblica |
| v0.2.2 | Fornitori e condizioni contrattuali, SLA di riferimento, rinnovo e preavviso | Collegamento al fornitore soggetto a corrispondenza documentale, revisioni con storico |
| v0.2.3 | Indici cumulativi dei contatori, reset documentati, minuti tecnici, quantità materiali; budget OPEX/CAPEX | Niente costi fittizi; rappen interi, approvazione budget a quattro occhi |
| v0.3.0 | Vista contestuale edificio-portafoglio, coda operativa, paginazione ordini, dati autorizzati, registri attività | Isolamento dati per portafoglio, niente divulgazione dall'API pubblica REA |

### API di base

- `GET /api/fm/{portfolioId}/queue?as_of=YYYY-MM-DD`: coda e scadenze operative.
- `GET /api/fm/{portfolioId}/building/{buildingId}?year=2026&page=1`: schede tecniche, ordini, contratti, budget, allegati e metadati di troncamento; ordini paginati da 50.
- `GET /api/fm/service-codes`: classificazioni dei servizi.
- `POST /api/fm/orders` con `Idempotency-Key`: creazione ordine.
- `POST /api/fm/orders/transition`: passaggio di stato con motivazione e riferimento probatorio.
- `POST /api/fm/orders/time`, `/material`: consuntivo minuti e materiali, non CHF.
- `POST /api/fm/plans`, `/plans/action`: piani periodici e avanzamento solo con ordine correttamente chiuso.
- `POST /api/fm/asset-specs`: schede impianto.
- `POST /api/fm/suppliers`, `/contract-terms`: anagrafiche e termini contrattuali.
- `POST /api/fm/meter-indexes`: letture cumulative e reset documentati.
- `POST /api/fm/budgets`, `/budgets/approve`: budget draft e approvazione indipendente.
- `POST /api/fm/evidence`, `GET /api/fm/{pid}/evidence/{eid}`: allegati privati verificati da portafoglio, risorsa e checksum.

Le API private richiedono autenticazione, sessione e protezione anti-CSRF del server preesistente. La UI esclude la modalità pubblica ed è contestualizzata a portafoglio ed edificio. Le autorizzazioni non vanno delegate al solo frontend.

## Installazione nuova (Windows, .NET 10, Node 22)

Dal **root del progetto estratto**:

```powershell
cd web
npm install
npm audit --audit-level=high
npm run build
cd ..
dotnet build SwissFm.sln -c Release
python tools/test_fm_v030_sql.py
$env:SWISSFM_REQUIRE_GPKG='1'
dotnet run --project tests/SwissFm.ContractChecks
dotnet run --project src/SwissFm.Api -- --init
dotnet run --project src/SwissFm.Api -- --bootstrap-admin admin
dotnet run --project src/SwissFm.Api
```

Aprire `http://127.0.0.1:8765`. `--init` crea un database nuovo vuoto: non eseguire sopra un archivio gestionale già esistente.

## Migrazione da v0.1.8 su copia

1. Arrestare il server e verificare un backup del database gestionale precedente, compresi WAL se presenti.
2. Estrarre v0.3.0 in una **directory distinta**. Non sostituire i sorgenti o i dati del precedente programma in uso.
3. Dal root del nuovo progetto: `dotnet run --project src/SwissFm.Api -- --migrate-copy "C:\old\swissfm.sqlite" "C:\new\swissfm-v030.sqlite"`.
4. Verificare `PRAGMA integrity_check`, `PRAGMA foreign_key_check`, conteggi documenti e scope prima/dopo. La procedura di copia è non distruttiva per il file precedente.
5. Avviare con `$env:SWISSFM_DB='C:\new\swissfm-v030.sqlite'` e con `SWISSFM_GPKG` rivolto al GeoPackage originale, immutato.
6. Non migrare automaticamente account Python e non creare proprietari fittizi di fatture precedenti.

La migrazione C# non è stata compilata o eseguita nel container corrente per assenza dello SDK .NET. Eseguire obbligatoriamente il collaudo su Windows con dati sintetici e backup.

## Definizioni e limiti di business

- **Fattura** ≠ pagamento. Documento verificato ≠ riconciliazione contabile annuale. Le chiusure annuali rimangono intenzionalmente disabilitate (`parityVerified:false`).
- **Budget approvato** ≠ costo effettivo. Non è inserito in `fm_documents` né nei costi verificati.
- **Tempo/materiali** sono quantità documentate, senza tariffazione inventata.
- **Controllo con esito PASSED** non è automaticamente scaduto. La ricorrenza successiva deve essere documentata come nuova occorrenza.
- **Manutenzione chiusa** richiede una seconda identità, non solo la dichiarazione dell'esecutore.
- **Percorsi tecnici, SLA automatici, pagamenti ERP, anagrafica tecnica integrale, DMS di grandi dimensioni, LCC, workflow multi-tenant completo e notifiche proattive** non sono implementati. I form presenti sono il primo ciclo operativo, non un CAFM/CMMS certificato.
- Limiti elenchi: ordini da 50/pagina; altri sottoelenchi possono essere limitati a 100 ma l'API segnala `*_total` e `*_truncated`.
- Allegati fino a 512 KiB, come BLOB privati: non un DMS scalabile.

## Collaudo e sicurezza

- Test SQLite sintetici: `python tools/test_fm_v030_sql.py`; i test non modificano database utente.
- Test .NET contrattuali: `dotnet run --project tests/SwissFm.ContractChecks` **da eseguire su Windows**.
- Frontend: `cd web; npm install; npm audit --audit-level=high; npm run build`; verifica CSP, ruoli, CSRF e scenari reali in un browser.
- Il codice non è stato sottoposto a penetration test esterno; non esporre il server su Internet.
- Ciascuna registrazione privata di nuova introduzione conserva `portfolio_id` e storico del proprio autore.
