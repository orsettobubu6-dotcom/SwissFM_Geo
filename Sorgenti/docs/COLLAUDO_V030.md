# Collaudo v0.3.0 — stato verificato

## Eseguito nel container

- 23 verifiche SQL/SQLite sul nuovo schema additivo, dati **sintetici** in copia temporanea: superate.
- `PRAGMA integrity_check` e `PRAGMA foreign_key_check` sul DB sintetico migrato: superati.
- 3 suite Node già esistenti (ciclo vita layer, font/valori null, filtri: 12 assert): superate.
- `tsc --noEmit` diretto sul nuovo modulo `web/src/operations-ui.ts`: superato.
- Controllo TypeScript dell'intero frontend con shim temporanei per moduli npm non installati: superato (controllo statico, non build Vite).
- GeoPackage original: controllo SHA-256 e `quick_check` nella preparazione dell'archivio completo (specificati nel rapporto).

## Aggiunto ma NON eseguito in questo ambiente

- 4 test contrattuali C# addizionali: lifecycle manutenzione+idempotenza+quattro occhi; budget+allegati; impianti+contratti+contatori; KPI controlli scaduti.
- Compilazione backend .NET 10 e test .NET complessivi (SDK non installato).
- `npm install`/`npm audit`/build Vite con pacchetti deck.gl/maplibre/Turf effettivi (registry non raggiungibile).
- Browser WebGL Windows, flussi autenticati con i ruoli e migrazione di un database reale su copia.

## Gate per considerare v0.3.0 idonea a un pilota locale

1. `dotnet build SwissFm.sln -c Release` con zero errori; eseguire test con GeoPackage reale.
2. Nessuna regressione rispetto ai 46 test v0.1.7 confermati dall'utente; tutte le nuove prove verdi.
3. Eseguire una prova sintetica end-to-end: crea portafoglio/edificio, ordini, tempo, materiali; chiudi con secondo account; fai avanzare piano; crea budget e fai approvare con account differente.
4. Verificare che un utente non possa vedere o modificare dati di portafogli diversi, nemmeno su EGID condivisi.
5. Eseguire migrazione su **copia**, quindi confrontare conteggi, checksum allegati, fatture e ACL.
6. Provare upload/download di PDF sintetico (non con script HTML eseguibile) e blocco MIME/oversize.
7. Collaudare i cambi di sfondo, la scheda pubblica, i filtri GIS e il workbench sul browser effettivo.
8. Verificare audit dipendenze e backup-ripristino Windows.

**Stato complessivo:** PREVIEW tecnica. Non attestata per produzione.
