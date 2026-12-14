# SwissFM Geo 0.4.44.20 DEV — transazioni e risorse

## Modalità sperimentale
Solo per la sincronizzazione persistente già prevista in 0.4.44.19. `SWISSFM_COLLECTOR_BATCH_SIZE` accetta un intero da 1 a 32 (default 1); configurazioni errate bloccano l'avvio del pull persistente. Non abilita di per sé `SWISSFM_COLLECTOR_DURABLE`. Nessun cambio schema o politica di conservazione. Non attivare in produzione prima della qualificazione G00.

Il servizio valida tutta la pagina come prima, poi divide in blocchi limitati. Ogni blocco ha un solo lock di scrittura SQLite e una sola transazione immediata; ogni riga conserva la sua ricevuta, gli esiti e il proprio compare-and-swap. L'algoritmo di classificazione è condiviso con l'ingestione singola. I contatori volatili vengono pubblicati solo dopo commit. In caso di errore il blocco intero viene annullato, mentre i blocchi precedenti restano confermati. Alla successiva iterazione il cursore è riletto dal database. Il limite di 50 collegamenti per riga rimane; un blocco di 32 può avere fino a 1600 esiti. Una transazione più lunga può aumentare la contesa e i tempi di risposta; la cancellazione è controllata fra righe e prima della richiesta di commit, non interrompe necessariamente un comando SQLite già in corso.

## Diagnostica spazio (sola lettura)
`python -B -I tools/pressione_archivio_dev.py COPIA_GEO.sqlite --minimum-free-mib 1024 --maximum-wal-mib 128`

Soglie di esempio, esplicite e non prescrittive. Exit 2 per pressione rilevata o errore di invocazione. L'inventario legge solo metadata filesystem: database, WAL, SHM, rollback journal, spazio libero del filesystem. Non apre SQLite, non forza checkpoint, non cancella file, non impone quote. I valori sono osservazioni non atomiche, possono cambiare immediatamente e non includono necessariamente quote, spazio fisico allocato o riserve del volume. Non usare il risultato per autorizzare automaticamente un ripristino.

## Benchmark riproducibile
`python -B -I tools/benchmark_batch_dev.py --rows 4096`
`python -B -I tools/benchmark_batch_dev.py --rows 512 --bindings 50`

Solo directory temporanee, SQLite WAL con synchronous FULL e autocheckpoint 1000 pagine. DDL, INSERT ricevute/esiti e CAS del sorgente reale; campioni sintetici e impronte sintetiche, nessun servizio C#, nessun protocollo o vero controllo metrologico. Il digest funzionale comprende campioni, ricevute, esiti e checkpoint, escluso esclusivamente updated_utc che viene riportato separatamente. I tempi sono una misura locale, non una promessa di throughput o prestazione hardware. SQLite Python 3.46.1: non soddisfa il requisito del runtime applicativo >=3.50.2 e non va usato per qualificarlo. Il benchmark non costituisce motivo per ridurre la durabilità SQLite. Nessuna cancellazione automatica dello storico.

## Regressione
`python -B -I tools/test_dev_v044420_batch.py`
`python -B -I tools/dev_parallel.py --out DIRECTORY_ESTERNA`

Test di guasto su SQLite: errore a metà/fine batch, CAS obsoleto, writer lock, lettore WAL, SQLITE_FULL con limite pagine, uscita processo prima/dopo commit. Il limite di pagine non equivale a un disco fisico pieno. Non è stato eseguito il servizio C#; compilazione, collaudo MQTT/HTTP/Windows, misure di RSS, policy retention, saturazione reale e stress prolungato restano aperti. G00 NO-GO.
