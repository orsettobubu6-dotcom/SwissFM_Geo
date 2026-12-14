# 0.4.44.4 DEV — riconciliazione e audit pre-ripristino
Base: 0.4.44.3 DEV. G00/G01/G02 non qualificati; roadmap originale inalterata.

## Nuovi strumenti sperimentali
- `tools/riconcilia_dev.py`: confronto su copie SQLite distinte, senza modifiche SQL. Mapping esplicito storico uno-a-uno, controlla unità Geo e corrispondenza topic/chiave, confronto in millesimi e qualità, estremi UTC [inizio,fine). Le letture Collector non registrano l'unità: la sua correttezza è dichiarata dall'operatore e va verificata esternamente. Le letture solo Geo non sono automaticamente fantasma; potrebbero avere altra origine. Nessun recupero/sovrascrittura automatico; report con contatori completi ed esempi limitati. Nessuna atomicità tra le due copie. Utilizzare copie ferme e coerenti. Exit 0 corrispondenza osservata, 2 differenze o assenza dati, 1 errore.
- `tools/confronta_ripristino_dev.py`: verifica il manifest di export, confronta identità, schema, contenuto logico e sei tabelle critiche (letture, spool, ricevute, tre quarantene/conflitti). Distingue righe aggiunte, assenti, modificate, uguali. Non autorizza mai il ripristino, nemmeno in caso di corrispondenza. I dati del broker e di Geo, l'effettiva consegna e la configurazione non sono verificati. Exit 0 corrispondenza osservata senza autorizzazione, 2 differenze, 1 errore.
- `LiveTelemetryService`: contatore `conflicting_duplicate` (sottoinsieme di duplicate, volatile) e mantenimento del dato originale. Pull del Collector: allarme aggregato su valori discordanti; timestamp fuori finestra scartato invece di essere spostato all'arrivo. Mantiene il contratto precedente della funzione di ingestione diretta. Non risolve il recupero automatico delle letture vecchie o dei timestamp conflittuali. Nessuna quarantena persistente lato Geo aggiunta.

## Esempi (mapping da fornire dopo verifica storica)
```json
[{"codice":"E-001","point_id":123,"unita":"kWh","topic":"edificio/energia","value_key":"value"}]
```
```sh
python3 -B -I tools/riconcilia_dev.py collector.sqlite geo.sqlite mapping.json --start 2026-01-01T00:00:00Z --end 2026-02-01T00:00:00Z
python3 -B -I tools/confronta_ripristino_dev.py collector.sqlite cartella_export
```
I report possono contenere dati sensibili: non pubblicarli senza autorizzazione. Usare copie offline di cui si possiede l'accesso. La modalità SQLite read-only non modifica le tabelle; in modalità WAL SQLite può usare sidecar. Non usare in produzione senza collaudo.

## Prove e limiti
17 nuovi test Python su DDL reali estratti dai sorgenti, con fixture sintetiche; non simulano il codice C# o un broker. Aggiunte asserzioni C# ai ContractChecks, non eseguite per assenza SDK. Nessun Swarm di agenti: coordinatore parallelo a quattro worker per le suite. Nessuna approvazione del gate; le evidenze precedenti non valgono per questo hash.
Restano aperti: collaudo reale Windows/Linux e Mosquitto, recupero storico tramite ledger, restore verificato e riconciliazione atomica, integrazione dei reset nei bilanci, calibrazione e incertezze, G03–G11.
