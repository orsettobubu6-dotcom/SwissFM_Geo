# SwissFM Collector 0.4.44.2 DEV — sviluppo coordinato G00/G01/G02

Base 0.4.44.1 DEV, derivata dalla 0.4.43.3. Copia locale, non pubblicata. Roadmap originale intatta. Non è una release produttiva. Gli strumenti non consentono di avviare uno swarm di agenti autonomi; le suite indipendenti sono eseguibili in quattro processi concorrenti con `tools/dev_parallel.py`. Non è una qualificazione.

## G00
- Rieseguito strict sulla 0.4.43.3 con le sue evidenze originali: exit 2, 5/8 PASS, 19 blocchi esterni (12 CI, 4 Windows, 2 seconda macchina, 1 GeoPackage). Non trasferire tali evidenze al nuovo hash.
- Nuovo coordinatore di regressioni parallele: esecuzione, exit code, timeout, log SHA-256, output fuori dall'albero. Non sostituisce il verificatore ufficiale. .NET 10, Mosquitto e dataset non disponibili nell'ambiente locale; Windows e CI reale non eseguiti.

## G01
- `RisoluzioneMetrologica`: politica sperimentale esplicita di quantizzazione in decimal, controllo dominio prima e dopo quantizzazione, residuo con segno, rifiuto della precisione non autorizzata e di unità sconosciute. Non collegata ancora ai contratti sensore, all'API o alla persistenza. Il comportamento legacy in millesimi resta invariato. Restano da integrare risoluzione, calibrazione, tipi di lettura, grandezze/unità estese, qualità end-to-end e migrazione transazionale; i limiti universali non sono deducibili dal solo codice unità.

## G02
- `SegmentiContatore`: funzione pura separata dal metodo storico; riconosce intervalli non determinabili al cambio segmento, reset o sostituzione; rollover singolo soltanto dichiarato e con modulo noto. Nessuna modifica delle misure o dei totali esistenti; non ancora integrata con eventi persistenti, rapporti e UI. Rifiuta timestamp duplicati/non UTC. I dati di qualità, intervalli incompleti e limiti di portata vanno integrati prima di usare questo metodo per fatturazione.
- Spool: opzionale `swissfm_event_v1` con `source` e `id` (ASCII, 1–128 caratteri), ad es. `{"value":12,"ts":"2026-12-01T11:59:01Z","swissfm_event_v1":{"source":"gw1","id":"event1"}}`. Il produttore deve mantenere ID immutabili e namespace univoci. Ricevuta e spool nella stessa transazione; stessa chiave sorgente/topic/ID e stesso SHA-256 dei byte = riconsegna identica; stesso ID ma byte differenti = quarantena, non sostituzione dell'originale. Identità asserita, non autenticata: non garantisce isolamento tra broker o produttori mal configurati. Nessuna deduplica per valore o packet ID MQTT. I messaggi senza envelope mantengono la semantica precedente. Envelope invalido riconosciuto: niente ACK, possibile blocco per messaggio persistente malformato; procedura operativa di quarantena da completare.
- Il ledger ha un limite sperimentale di 100'000 ricevute e la nuova quarantena di identità 10'000 record / 64 MiB di soli payload. Al limite, backpressure, nessuna scadenza silenziosa. Non sono limiti fisici del database. Conservazione a lungo termine e costi di scansione da verificare. I conflitti storici di valore hanno una tabella distinta, senza politica di conservazione qualificata.
- Marcatore persistente dell'uso della modalità durevole. La nuova versione rifiuta la modalità legacy per archivi marcati o con dati sperimentali. Rifiuta backup/verifica/ripristino legacy degli archivi identificabili come durevoli e ripristino con la modalità sperimentale attivata. È una protezione fail-closed, NON un backup G02 implementato. Non impedisce l'uso manuale di vecchi binari, né identifica tutti gli archivi 0.4.44.1 già svuotati prima dell'introduzione del marcatore o quelli danneggiati irriconoscibili. Vietato usare archivi reali o il downgrade. La modalità resta opt-in (`SWISSFM_EXPERIMENTAL_DURABLE_MQTT=1`).
- Restano da qualificare: broker e ACK, crash reale tra commit e ACK, deduplica inter-broker, QoS0, spool/ledger pieno, filesystem ENOSPC, ripristino coerente con ricevute e conflitti, reset/sostituzione integrati, sincronizzazione Geo, avvio senza CEA, benchmark e retention. Il percorso legacy predefinito conserva il rischio di perdita.

## Verifiche
`python3 -B -I tools/dev_parallel.py --out /percorso/esterno`

`dotnet build tests/SwissFm.ExperimentalChecks/SwissFm.ExperimentalChecks.csproj -c Release -warnaserror`

`dotnet run --project tests/SwissFm.ExperimentalChecks/SwissFm.ExperimentalChecks.csproj -c Release --no-build`

I test SQL estraggono lo schema C# ma NON eseguono il codice C# né MQTT. I test C# sono predisposti, non eseguiti. La roadmap G00–G11 non è approvata; G01/G02 restano sperimentali. Nessuna certificazione, nessuna promessa di zero perdita.
