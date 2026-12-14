# SwissFM Collector 0.4.44.1 — ramo sperimentale G00/G01/G02

Base: v0.4.43.3 (sorgenti originali conservati). La numerazione numerica 0.4.44.1 è necessaria per gli strumenti di packaging esistenti. NON è una release qualificata. Il ramo è una copia locale, non un branch Git pubblicato. Nessun gate è approvato; la roadmap originale non è stata modificata. I documenti di qualificazione già presenti nel sorgente sono storici. Le evidenze della 0.4.43.3 non si applicano al nuovo hash.

## G00

Rieseguito il verificatore strict sulla baseline con le sue evidenze: exit 2, 5/8 PASS, 19 impedimenti esterni. Conservati i criteri originali. Verificato il nuovo albero con le suite SQL storiche (60), verificatore (54), CI statica (25) e nuovi test SQL (8). Nessun .NET SDK, Windows, broker Mosquitto o GeoPackage disponibile. La nuova pipeline `experimental-g01-g02.yml` è manuale, distinta dalla qualificazione; deve essere eseguita realmente su Windows e Linux. La qualificazione G00 rimane sul ramo originale, prima di integrare il codice sperimentale. Il nuovo pacchetto deve essere verificato con nuove evidenze, non con quelle storiche.

## G01

- `SwissFm.Domain/RegistroMetrologico.cs`: 17 codici legacy, base per famiglia, scala, offset, limiti di plausibilità storici, conversioni decimali, separazione temperature assolute/differenze, pH non lineare; sette unità aggiuntive disponibili soltanto per conversione (non abilitate per la persistenza).
- Collector e API condividono codici, controllo dei millesimi e limiti storici di plausibilità. Il CHECK SQL v031 rimane invariato e una prova confronta i codici. Conservati arrotondamento storico del Collector e rifiuto di cifre in eccesso dell'API. Non sono ancora implementati risoluzione configurabile, dominio per tutte le quantità, tipi di lettura condivisi, timestamp più precisi nel contratto persistente, migrazione del catalogo SQL, motivi di qualità end-to-end o calibrazione. I valori decimali non rappresentano NaN/infinito; la conversione non accetta unità incompatibili. I limiti storici non sono limiti fisici universali.

## G02

- Modalità opt-in soltanto per database di prova: `SWISSFM_EXPERIMENTAL_DURABLE_MQTT=1`. Il modo precedente rimane predefinito e mantiene il rischio di perdita. Il servizio rifiuta la modalità precedente se rimangono eventi nello spool.
- `spool_mqtt_dev` nel medesimo archivio SQLite (WAL, synchronous FULL): massimo 10'000 eventi e 64 MiB di contenuti contabilizzati, non limite fisico sul file SQLite. Dati e mapping minimo dei sensori acquisiti nel momento di accodamento. ID locale UUID, ordine per ID incrementale. Salvataggio prima dell'ACK manuale (QoS>0); errore senza ACK automatico e richiesta di riconnessione. QoS0 best effort. Payload oltre limite storico scartato secondo la politica preesistente, non conservato integralmente.
- Elaborazione FIFO e rimozione spool nella stessa transazione delle letture/scarti; rollback mantiene la voce. Batch di 100 per iterazione; non qualificato per grandi volumi. Conflitti di valore a codice e timestamp identici vengono conservati in `conflitti_letture`, senza modificare la lettura originale; un valore identico è trattato secondo i contatori/scarti legacy.
- Limiti: non dimostrato con broker reale, crash di processo durante commit/ACK, dischi pieni, lock o ripristini. Non esiste ancora identità stabile end-to-end del messaggio lato produttore; UUID locale non deduplica una riconsegna broker. Messaggi senza timestamp o timestamp troncati al secondo conservano i limiti legacy; mappatura acquisita al momento della persistenza, non garantita per cambi broker concorrenti. La quarantena non ha ancora una politica di conservazione e non è esposta via API. Il backup/hash logico legacy non qualifica spool o conflitti, il ripristino di una copia vecchia può perdere eventi confermati. Non usare backup/restore legacy, downgrade o archivi reali in modalità sperimentale. Rimangono aperti reset/rollover/sostituzione, riconciliazione Geo, indipendenza CEA, QoS e identità multigateway, persistenza di qualità/provenienza e benchmark.

## Esecuzione delle prove

```
python3 -B -I tools/test_dev_g01_g02_sql.py
dotnet build tests/SwissFm.ExperimentalChecks/SwissFm.ExperimentalChecks.csproj -c Release -warnaserror
dotnet run --project tests/SwissFm.ExperimentalChecks/SwissFm.ExperimentalChecks.csproj -c Release --no-build
```

I primi otto controlli sono stati eseguiti via Python/SQLite sulle stringhe DDL C#; non eseguono il codice C#. I test C# nuovi sono predisposti ma NOT_RUN. Il workflow sperimentale non attribuisce PASS ai gate. Le suite di regressione storiche che riproducono la perdita MQTT restano valide soltanto per la modalità legacy; prima della promozione occorre sostituire l'aspettativa diagnostica con requisiti di conformità per la modalità nuova, senza cancellare la storia.

## Decisione

G00 baseline 0.4.43.3: NO-GO, 5/8. G00 nuovo ramo: non qualificato. G01 e G02: implementazioni parziali sperimentali, non approvabili. Nessun rilascio in produzione, nessuna dichiarazione di assenza di perdita. Prossimo passo: collaudo .NET su Linux e Windows, GeoPackage e CI sulla baseline; poi test broker, fault injection, revisione della migrazione e qualificazione G01 prima di G02.
