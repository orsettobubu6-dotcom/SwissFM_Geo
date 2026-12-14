# SwissFM Geo C# v0.3.3 — Regole, allarmi e analisi dei consumi

**Stato:** PREVIEW tecnica, realizzata a partire dai sorgenti originali v0.3.1. La compilazione .NET 10 e Vite completa va effettuata su Windows con dipendenze npm installate. Non connettere ad attuatori o reti OT: tutte le operazioni sono interne al database gestionale.

## v0.3.2 — Sistema allarmi e ordine di lavoro

- `db/schema/schema_alarm_v032.sql`: nuove tabelle private. Lo schema delle regole v0.3.1 rimane invariato e NON si attiva automaticamente.
- `AlarmService.cs`: crea una regola immutabile **DRAFT** collegata al canale, edificio, portafoglio e procedura; la regola diventa **ACTIVE** solo con approvazione di un **altro utente** abilitato.
- Condizioni `GT`, `GE`, `LT`, `LE`, `EQ`, `NE` su letture in **millesimi dell'unità** del canale; necessità di 1–12 campioni consecutivi VALID, senza reset e con gap massimo documentato. I valori storici diventati vecchi non possono generare un allarme di soglia attuale.
- `STALE`: segnala la vecchiaia dell'**ultima lettura VALID** dopo il ritardo configurato; se il canale non ha mai avuto letture VALID, restituisce `NO_DATA`, non un allarme inventato. Il controllo non usa il valore zero come sostituto della mancanza di dati.
- Valutazione atomicamente serializzata, rilevamento del *fronte di salita* e massimo **un caso attivo per regola**. Nuovi casi soltanto dopo una ripresa documentata della condizione normale.
- Stati `RAISED → ACKNOWLEDGED → RESOLVED/FALSE_POSITIVE` con motivazione, prova e cronologia append-only. L'approvazione di una regola non permette a nessuno di saltare le fasi di presa in carico.
- Un operatore autorizzato può collegare **una sola volta** il caso a un **ordine di lavoro FM in DRAFT**. L'ordine non viene assegnato, spedito o eseguito automaticamente. Nessun prezzo, scadenza o intervento tecnico è inferito dai dati.
- Background worker **disattivato per impostazione predefinita**. Per attivare il solo controllo periodico sul server locale, usare `SWISSFM_ALARM_WORKER_ENABLED=1`; ciclo di 5 minuti e massimo 500 regole per ciclo. Non esistono email, notifiche push, webhook o comandi verso impianti.
- Tutte le API sono protette da sessione, CSRF e autorizzazioni edificio/portafoglio; `ANALYST` può consultare soltanto le informazioni non `RESTRICTED`.

## v0.3.3 — Analisi energia a 15 minuti

- `EnergyAnalyticsService.cs`: supporta soltanto canali esplicitamente configurati con `sampling_seconds=900`, in intervalli UTC fino a **31 giorni** e massimo **20'000 campioni** per richiesta.
- **Indici cumulativi** `kWh` e `m3`: differenze solo fra due letture contigue VALID, senza reset, distanti *esattamente 900 s*. Il consumo aggregato si chiama **consumo osservato sugli intervalli validi**, e NON rappresenta l'intero periodo quando manca anche un solo intervallo. Il totale completo è `null` se il periodo non ha copertura piena oppure il confine temporale non è allineato alla griglia da 15 minuti.
- **Potenza istantanea** `kW` e `W`: picco osservato, media e percentile P95; **nessuna conversione dei valori puntuali in kWh**. Un campione `kW` non è, per definizione, una media di potenza sul quarto d'ora.
- Analisi: campioni VALID/SUSPECT/REJECTED, reset, intervalli irregolari, copertura, potenza/portata di picco e timestamp, baseload medio 00:00–06:00, P95, distribuzione oraria locale, profilo per giorno della settimana, consumi giornalieri osservati.
- Serie al livello UTC; aggregazione oraria in `Europe/Zurich`, con conversione che rispetta ora legale/solare. L'ora locale 02:00 di fine ottobre può ripetersi; le misure UTC rimangono distinte. Le barre orarie sono un'**esplorazione**, non un conteggio normativo.
- Picchi possibili: soglia empirica `mediana + 6×1.4826×MAD` su almeno 16 intervalli validi, con MAD positivo. Un picco segnalato **non equivale** a guasto o diagnosi; con dati insufficienti non vengono prodotte anomalie artificiali.
- Confronto fra due intervalli della **stessa durata e copertura completa**: differenza e variazione percentuale. Con dati incompleti restituisce `null`, non un confronto fuorviante; il confronto non è normalizzato automaticamente per meteo.
- HDD: verifica della disponibilità per ogni giorno per una **specifica stazione e metodo**, senza mescolare basi o fonti; le temperature sono giornaliere documentate e non un feed MeteoSvizzera automatico.

## API (autenticate)

| HTTP | Endpoint | Nota |
|---|---|---|
| GET | `/api/fm/{pid}/alarms/building/{bid}` | Regole/casi visibili, max 200 ciascuno, `*_truncated` |
| POST | `/api/fm/alarms/rules` | Crea DRAFT; JSON `AlarmRuleCreate` in snake_case |
| POST | `/api/fm/alarms/rules/action` | APPROVE/DISABLE/ENABLE; quattro occhi |
| POST | `/api/fm/alarms/evaluate` | `portfolio_id`, `building_id`; valutazione atomica per edificio |
| POST | `/api/fm/alarms/cases/action` | ACKNOWLEDGE/RESOLVE/FALSE_POSITIVE, note, prova |
| POST | `/api/fm/alarms/cases/work-order` | Collega ordine DRAFT, idempotente per caso |
| GET | `/api/fm/{pid}/energy/profile` | `point_id`, `from`, `to` UTC; massimo 31 giorni |
| GET | `/api/fm/{pid}/energy/compare` | Parametri precedenti più `compare_from`,`compare_to` |
| GET | `/api/fm/{pid}/energy/hdd-summary` | `building_id`, `from`, `to` YYYY-MM-DD, `station`,`method` |

I POST richiedono `X-CSRF-Token`. Non esporre la preview oltre localhost. Non usare i nuovi endpoint come prova di conformità tecnica, energetica, legale o di sicurezza del funzionamento degli impianti.

## Installazione su Windows — nuova base

```powershell
cd web
npm install
npm audit --audit-level=high
npm run build
cd ..
dotnet build SwissFm.sln -c Release
python tools/test_fm_v030_sql.py
python tools/test_telemetry_v031_sql.py
python tools/test_alarm_energy_v033_sql.py
dotnet run --project tests/SwissFm.ContractChecks
# Solo nuovo database, non inizializzare quello esistente:
dotnet run --project src/SwissFm.Api -- --init
dotnet run --project src/SwissFm.Api -- --bootstrap-admin admin
dotnet run --project src/SwissFm.Api
```

### Aggiornamento di una base v0.3.1: SOLO su copia

Interrompi l'applicazione e fai un backup SQLite coerente (con WAL tramite SQLite Backup API), poi:

```powershell
dotnet run --project src/SwissFm.Api -- --upgrade-alarm-copy "C:\\DB\\swissfm-v031.sqlite" "C:\\DB\\swissfm-v033.sqlite"
$env:SWISSFM_DB = 'C:\\DB\\swissfm-v033.sqlite'
dotnet run --project src/SwissFm.Api
```

Il DB vecchio non viene modificato. Lo schema v0.3.2 è additivo e ripetibile. Per un vecchio database v0.3.0 occorre prima applicare la migrazione telemetria v0.3.1 su copia; per un vecchio Python usare la procedura già documentata in v0.3.1 con collaudo di compatibilità. Il GeoPackage REA e l'indice civici restano immutati.

## Limiti e casi non ancora sviluppati

- No ingest automatica da BACnet, MQTT, Modbus, smart meter API o MeteoSvizzera. Input dei sensori resta manuale/CSV come in v0.3.1.
- No comunicazioni automatiche all'esterno e nessuna azione di apertura/chiusura impianti.
- Le regole sono di soglia o staleness, **non** ML, predictive maintenance, leak detection certificata o indicatori normativi.
- Nessuna ricostruzione del consumo nelle lacune della serie; fatture, costi, certificati energetici e SQM restano entità separate.
- Il servizio usa SQLite e impone limiti per operazione; più dispositivi ad alta frequenza richiederebbero una piattaforma time-series dedicata e retention pianificata.
- Se non si abilita il worker, le regole sono valutate soltanto con il pulsante «Valuta ora».
- Il controllo TypeScript offline NON sostituisce Vite con `npm install`; i test SQLite NON sostituiscono C# e il collaudo di sistema a due utenti.

## Collaudi eseguiti e richiesti

- Eseguiti: 21 test SQLite allarmi, 16 telemetria, 23 gestione v0.3.0; map lifecycle + cluster fonts + filtri Node; TypeScript con stub temporanei per le dipendenze non installate; verifica che il GeoPackage originale non sia modificato.
- Predisposti ma non eseguiti qui: 2 nuovi test C# end-to-end con due utenti, SQLite e valori sintetici; compilazione .NET 10/Vite, `npm audit`, browser e prova del worker periodico.
- Il ledger annuale resta `PARITY_NOT_VERIFIED`: nessun nuovo flag lo abilita.
