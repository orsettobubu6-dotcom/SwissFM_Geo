# SwissFM Geo C# v0.3.1 — Telemetria integrata nel programma

**Stato:** PREVIEW. Basata sulla v0.3.0 con schema additivo della specifica precedente. C# e frontend da compilare e verificare in ambiente .NET 10/Windows. **Non** certificato per impianti, sicurezza OT, diagnosi legionella o fatturazione.

## Funzioni effettivamente sviluppate

- Anagrafe di dispositivi, provenienza e protocollo dichiarato; nessun driver Modbus/BACnet/MQTT operativo e nessuna credenziale OT conservata.
- Anagrafe dei canali per tutte le 20 famiglie di sensori, con codice metrica, unità, tipo lettura e privacy. Stato VALID/SUSPECT/REJECTED e STALE/UNAVAILABLE.
- Inserimento manuale di una lettura con timestamp **UTC** e massimo tre decimali, più importazione JSON/CSV fino a **500 letture per lotto atomico**. Deduplica su timestamp e identificativo evento.
- Valore intero `value_milli` (millesimi dell'unità del canale), campioni e eventi di audit append-only; storico non modificabile dall'API.
- Test della monotonia degli indici cumulativi anche per inserimenti fuori ordine; decrementi richiedono un reset documentato. Nessuna somma automatica di dati con qualità scadente o reset.
- API serie storica limitata a 500 righe, grafico SVG leggibile, senza interpolazione oltre campioni invalidi o reset, lista di misura e qualità.
- Differenza consumi fra **due indici VALID** con periodo effettivo dichiarato, soltanto in assenza di reset e letture sospette intermedie: nessuna fattura o costo inferito.
- Derivazione giornaliera dei gradi-giorno da temperatura media dichiarata con stazione, sorgente, temperatura base e metodo versionato; non è un feed MeteoSvizzera automatico.
- Portafoglio+edificio autorizzati su tutte le API private; i canali RESTRICTED non sono restituiti agli account ANALYST; CSRF di sessione preesistente.

## Prima installazione (NUOVO database)

Da PowerShell, dalla radice del progetto estratto, con .NET 10 SDK e Node 22 installati:

```powershell
cd web
npm install
npm audit --audit-level=high
npm run build
cd ..
dotnet build SwissFm.sln -c Release
python tools/test_telemetry_v031_sql.py
python tools/test_fm_v030_sql.py
dotnet run --project tests/SwissFm.ContractChecks
# Solo se non esiste alcun DB gestionale:
dotnet run --project src/SwissFm.Api -- --init
dotnet run --project src/SwissFm.Api -- --bootstrap-admin admin
dotnet run --project src/SwissFm.Api
```

Apri `http://127.0.0.1:8765`, autenticati, seleziona il portafoglio e un edificio registrato, passa in **Gestionale** e apri **Monitoraggio energetico e tecnico**. Registra dispositivo, canale, letture e gradi-giorno. La mappa REA continua a essere pubblica, ma questo pannello è privato.

## Migrazione v0.3.0 (DB esistente): solo su copia

1. Ferma il servizio e verifica un backup SQLite coerente (include WAL tramite backup API).
2. Estrai la v0.3.1 in **nuova cartella** e usa questa CLI, con percorsi diversi:

```powershell
dotnet run --project src/SwissFm.Api -- --upgrade-telemetry-copy "C:\DB\swissfm-v030.sqlite" "C:\DB\swissfm-v031.sqlite"
$env:SWISSFM_DB = 'C:\DB\swissfm-v031.sqlite'
$env:SWISSFM_GPKG = 'C:\Geo\gestionale_fm_ticino.gpkg'
dotnet run --project src/SwissFm.Api
```

L'originale rimane invariato. La migrazione controlla `PRAGMA integrity_check` e foreign keys sulla copia. Non usare `--init` su un archivio esistente, non copiare singolarmente database con WAL attivo, non eseguire lo schema sul GeoPackage.

Per migrare direttamente una vecchia base Python/v0.1.8 su copia, la CLI `--migrate-copy <db-old> <db-new>` ora applica anche la telemetria, ma richiede comunque tutte le verifiche pregresse di compatibilità e credenziali.

## API private

| Metodo | Endpoint | Operazione |
|---|---|---|
| GET | `/api/fm/telemetry/catalog` | Categorie 1–20, unità e provenienze |
| GET | `/api/fm/{pid}/telemetry/building/{bid}` | Dispositivi, canali, ultimi campioni e HDD (limiti 200/250) |
| GET | `/api/fm/{pid}/telemetry/series?point_id=...&from=...&to=...` | Campioni (max 500), qualita, reset, fonte |
| GET | `/api/fm/{pid}/telemetry/consumption?point_id=...&from=...&to=...` | Differenza indici valida con intervallo effettivo |
| POST | `/api/fm/telemetry/devices` | Crea dispositivo |
| POST | `/api/fm/telemetry/points` | Crea canale |
| POST | `/api/fm/telemetry/samples` | Campioni a lotto, transazione atomica |
| POST | `/api/fm/telemetry/degree-days` | Calcolo e registrazione HDD documentata |

Le API POST richiedono login e `X-CSRF-Token`; i payload usano proprietà `snake_case`. Evitare upload non autenticati e porte esposte a Internet.

## Importazione CSV

File UTF-8 fino a 128 KiB, separatore `;`, una riga per lettura e intestazione ESATTA:

```
observed_at_utc;value;quality;source_event_id;evidence_ref
```

`observed_at_utc` segue `YYYY-MM-DDTHH:MM:SSZ`; `value` accetta punto o virgola decimale (3 cifre massimo); `quality` è `VALID`, `SUSPECT` o `REJECTED`. Reset del contatore va inserito con formulario singolo e documentato. Nessun dato viene scritto se anche un solo elemento del lotto è incoerente.

## Limiti di questa release

- La v0.3.1 **non** legge direttamente contatori reali, non interroga automaticamente MeteoSvizzera, non ha connettori BACnet/Modbus/MQTT, allarmi automatici, notifica push, ticket generati automaticamente o comandi a impianti.
- Lo schema delle regole e degli allarmi è pronto, ma resta non attivato dal servizio: serve un motore di allerta validato e approvazioni prima dell'uso.
- Per molte letture/secondo occorrerà un data store time-series separato e politiche di retention; questa preview usa SQLite gestionale, transazioni brevi e import limitato.
- Il livello 1 è **gestibile con inserimento manuale/CSV**; i livelli 2–5 sono censibili nella tassonomia, non diagnosticati automaticamente. I consumi senza misura e i prezzi energetici sono `non disponibili`, mai zero o stimati.
- L'applicazione è configurata per `localhost` e non deve essere esposta su una rete IT/OT senza ulteriore hardening, supervisione e analisi di sicurezza.

## Collaudi disponibili

- `python tools/test_telemetry_v031_sql.py`: 16 controlli di schema su copia sintetica, cross-portfolio e append-only.
- `python tools/test_fm_v030_sql.py`: 23 controlli precedenti.
- `node --experimental-strip-types tools/test_map_style_lifecycle.mjs` e altri test Node precedenti.
- `dotnet run --project tests/SwissFm.ContractChecks`: prova end-to-end C# sintetica di dispositivi, punti, letture, ACL, consumi, reset e HDD, **da eseguire sul computer con SDK .NET**.
- `cd web && npm install && npm run build`: compilazione Vite con i moduli npm effettivi, **da eseguire sul computer con connessione npm**.
