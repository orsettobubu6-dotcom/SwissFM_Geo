# 0.4.44.6 DEV — Persistent Geo integrity
Base 0.4.44.5 DEV. Roadmap originale immutata; nessun gate approvato.

## Modifiche effettive
- `SqliteStore.EnsureLiveTelemetrySchema`: aggiunge in modo ripetibile la tabella `fm_live_conflicts_dev` anche quando il DB possiede già il blocco v0430. Lo schema è additivo e non modifica le letture storiche.
- `LiveTelemetryService.IngestCore`: nella medesima transazione SQLite, quando un candidato differisce dal valore già registrato allo stesso timestamp, salva riferimento alla misura, binding, candidato in millesimi, origine (MQTT diretto / Collector) e primo istante di ricezione UTC. L'originale resta invariato. Un replay identico del conflitto non crea un secondo record. Non sono salvati payload grezzi né credenziali. Differenze sotto la risoluzione legacy in millesimi e differenze di sola qualità non sono rilevate da questa quarantena. L'origine non è una prova dell'identità fisica del produttore.
- Integrità: FK, corrispondenza punto-binding attivo, candidato diverso dall'originale, vincoli di dominio e trigger append-only, incluso rifiuto del normale `INSERT OR REPLACE` su identità esistenti. Questi vincoli non proteggono da un amministratore SQLite che disattivi o rimuova lo schema.
- Limite DEV: 100'000 ID sequenziali nella quarantena per database. Un nuovo conflitto a capacità esaurita fallisce la transazione, senza eliminare evidenze. Un conflitto già archiviato rimane idempotente. Questo può ritardare/bloccare l'importazione; NON è una garanzia di consegna senza perdita. La coda MQTT diretta di Geo resta volatile. Servono monitoraggio della capacità, politica di conservazione e collaudo di backpressure prima del rilascio.
- `LiveTelemetryService.Building` e `web/src/live-ui.ts`: conteggio persistente per binding nell'API esistente, con i filtri di autorizzazione già presenti. Avviso nell'elenco dei binding attivi. Il conteggio indica candidati distinti, non messaggi ricevuti o guasti attualmente aperti. Il frontend non è stato collaudato in browser.
- `tools/conflitti_geo_dev.py`: consultazione locale, paginata, read-only, senza riparazioni. Solo su copie autorizzate del DB Geo; non sostituisce un controllo di accesso lato server. Include binding ritirati; selezione esplicita del portafoglio. Non collegare questo script ad endpoint pubblici.
- `.github/workflows/experimental-g01-g02.yml`: aggiunge build Geo API e ContractChecks oltre ai test sperimentali esistenti; workflow non eseguito qui. Nuove asserzioni nel test V0431Checks1 (C# NOT_RUN).

## Uso offline
```sh
python3 -B -I tools/conflitti_geo_dev.py copia_geo.sqlite --portfolio 1 --limit 100
```
Usare il vero ID del portafoglio; per la pagina seguente passare `--after` con `next_after`. Exit 0: nessun conflitto registrato per quel portafoglio; 2: conflitti presenti; 1: errore (incluso schema assente). Un registro vuoto non dimostra l'assenza di anomalie. Non sono modificati i dati. Usare copie coerenti ferme, proteggere eventuali report e sidecar SQLite.

## Verifica e rischi residui
20 nuove prove Python/SQLite sull'effettivo DDL e SQL di inserimento estratti dal codice C#, più le 207 prove DEV precedenti. Il test del limite usa una fixture con ID al confine; non è uno stress test da 100'000 eventi. Verifica di transpile TypeScript limitata al file modificato; build completa e browser NOT_RUN. Nessun SDK .NET 10, Windows, Mosquitto o agente Swarm autonomo disponibile. 4 processi concorrenti per le regressioni. G01: calibrazione versionata e integrazione dei bilanci nei rapporti ancora aperte. G02: recupero storico oltre 7 giorni, restore spool, persistenza end-to-end, gestione saturazione e qualificazione reale ancora aperti. Non modificare dati reali con questa DEV.
