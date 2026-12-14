# SwissFM Geo C# v0.3.0 PREVIEW — Rapporto tecnico di rilascio

Data: 15 novembre 2026 · Base: v0.1.8 sorgenti verificati.

## Esito

È stato sviluppato il **codice di una preview v0.3.0** per la gestione di interventi, manutenzioni, asset, contratti, contatori, budget e allegati, collegato alla mappa MapLibre tramite il workbench esistente. Questa consegna NON equivale a una v0.3.0 validata in produzione: in questo container non è disponibile .NET 10 e non è possibile verificare la nuova compilazione C#.

### Funzioni principali implementate

- Ordini: idempotenza lato server, passaggi di stato verificati, assegnazione, completamento, chiusura con revisore differente, journal append-only, tempi e materiali documentati.
- Piani: periodicità in mesi, sospensione e ripresa, avanzamento alla prossima scadenza soltanto dopo chiusura corretta dell'ordine collegato.
- Asset: informazioni di fabbricante, modello, matricola, garanzia, criticità e parentela senza cicli; revisioni storicizzate.
- Fornitori/contratti: registro fornitori per portafoglio, condizioni economiche in rappen, termini di rinnovo e SLA di riferimento.
- Contatori: letture cumulative con 3 decimali, rifiuto di diminuzioni non spiegate, reset documentati.
- Budget: draft e approvazione da secondo account, separati dalle fatture e dalle spese effettive.
- Allegati: PDF/JPEG/PNG privati fino a 512 KiB, checksum e download autorizzato.
- Controlli: correzione del falso arretrato per controlli già eseguiti e verificati.
- Interfaccia: workbench contestuale edificio+portafoglio con formulario e liste paginabili degli ordini; dati riservati nascosti da accessi anonimi.

### Validazione eseguita nel container

- **23/23 test SQL/SQLite** sullo schema additivo usando una copia sintetica; `integrity_check=ok` e zero FK orfane.
- Test Node: ciclo dei layer MapLibre, font/null guards, 12 assert filtri GIS — tutti superati.
- Modulo UI `operations-ui.ts` verificato con `tsc --noEmit` offline.
- Archivi ZIP con test d'integrità positivo e checksum dell'originale GeoPackage conservato.
- Modifiche alle API, test di contratto C# addizionali predisposti, ma **non compilati né eseguiti** in questo ambiente.

### Non implementato o non attestato

- Riconciliazione annuale (`parityVerified:false`, mantenuta disabilitata).
- Pagamento delle fatture; importi preventivi non trasformati in costi effettivi.
- SLA automatici, notifiche, gestione completa fornitori/multi-tenant, DMS di file grandi, 3D catastale, LCC prospettico.
- Test di carico, test browser Windows, test reali di upload e migrazione completa.
- NuGet e npm attuali necessitano `dotnet restore`, `npm install`, `npm audit` sulla macchina di destinazione.

### Migrazione

Eseguire `--migrate-copy` **soltanto su una copia di backup**. Schema SQL additivo; GeoPackage REA non aggiornato. Verificare conteggi di fatture, ACL e periodi prima/dopo. Non importare fatture in produzione prima del collaudo.

Vedere `docs/GESTIONALE_V030.md` e `docs/COLLAUDO_V030.md` nel progetto per installazione, API, precondizioni e criteri di accettazione.

### File tecnici

- `db/schema/schema_fm_v030.sql`
- `src/SwissFm.Application/OperationsService.cs`
- `web/src/operations-ui.ts`
- `src/SwissFm.Api/Program.cs`
- `tests/SwissFm.ContractChecks/Program.cs`
- `tools/test_fm_v030_sql.py`

Stato: **Preview tecnica v0.3.0, non ancora pronta per produzione**.
