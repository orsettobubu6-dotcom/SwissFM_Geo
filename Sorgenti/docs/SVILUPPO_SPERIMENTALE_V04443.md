# 0.4.44.3 DEV — integrazione G01/G02

Base 0.4.44.2 DEV. Roadmap e criteri G00 invariati. Nessuna qualificazione, nessun uso produttivo. C# non compilato in questo ambiente; non sono stati eseguiti Windows, Mosquitto e CI reale. Nessuno swarm AI autonomo: suite concorrenti su quattro worker.

## G01: risoluzione esatta
Campo JSON facoltativo del sensore `risoluzione_esatta`, numero positivo rappresentabile in millesimi della sua unità. Ad es. `0.1` kWh. Quando presente, rifiuta valori fuori griglia e sotto lo zero assoluto per C/K; non arrotonda i valori accettati. Le misure scartate seguono il registro legacy ILLEGGIBILE (contenuto limitato e soggetto a potatura), non una conservazione integrale del payload. Senza campo, comportamento storico immutato. Il valore è acquisito nello snapshot della mappa sensore dello spool: una modifica successiva non cambia il replay. I vecchi record non contenenti il campo si interpretano come null. La vista API lo espone; l'editor esistente preserva il campo e impedisce il cambio implicito di unità. Configurazione manuale del campo per ora; non integrato nel motore Geo v031, nessuna nuova unità SQL, nessuna calibrazione. La modifica manuale resta responsabilità del gestore. Risoluzione non equivale ad accuratezza.

## G02: quarantena identità
Gli envelope JSON con identità esplicitamente malformata riconosciuti dal parser vengono scritti in `identita_non_valide_mqtt_dev` prima dell'ACK; payload e topic conservati, deduplica per topic e hash, limite 10'000 record e 64 MiB di topic+payload. Al limite non confermare, nessuna scadenza automatica. Non riguarda JSON illeggibili o payload oversize, che mantengono la semantica legacy; non è una garanzia di zero perdita. Diagnostica segnala quarantena; resta da definire procedura operatore, retention e autenticazione produttori. La tabella entra nella guardia contro downgrade e backup legacy.

## G02: avvio degradato per modello mancante
Solo al vero avvio, impostando `SWISSFM_EXPERIMENTAL_MISSING_MODEL=1`, un file modello assente non blocca il Collector. Un file presente ma invalido resta bloccante; controlla/rapporto e modifiche configurazione rimangono rigorosi. Il modello assente è marcato ASSENTE e resta disabilitato fino a ricarica validata o riavvio, anche se il file appare. Nessun valore simulato inventato. Test applicativi predisposti ma non eseguiti. Il comportamento con problemi di accesso filesystem e l'interfaccia richiedono verifica.

## G02: esportazione di sicurezza
`python3 -B -I tools/esporta_spool_dev.py export /percorso/sensori.sqlite /percorso/nuova-cartella`
`python3 -B -I tools/esporta_spool_dev.py verify /percorso/nuova-cartella`
Usa SQLite Online Backup su transazione read-only con snapshot fissato; verifica integrità, chiavi esterne, schema, conteggi e hash logici di tutte le tabelle ordinarie, incluse ricevute, conflitti, spool, quarantena e sqlite_sequence. Manifest e SHA-256 del file, destinazione nuova, nessuna sovrascrittura, permessi Unix restrittivi. Richiede Python >=3.11. Usare solo database sperimentale fidato e destinazione privata. Non autenticazione, non garanzia di persistenza dopo guasto filesystem, ACL Windows non qualificate, prestazioni archivi grandi non testate, nessun ripristino o import nell'archivio attivo. Una copia precedente non autorizza rollback di ricevute MQTT: rimane vietato il ripristino legacy di archivi durevoli. La verifica non dimostra la provenienza autentica del database.

## Prove e limiti
`python3 -B -I tools/dev_parallel.py --out /cartella/esterna`
Test SQL su DDL estratto e test Python su SQLite reale con WAL, anche scrittura concorrente durante snapshot, non prova del codice C#.
Test C# aggiunti in `tests/SwissFm.ExperimentalChecks`, da compilare ed eseguire.
G00 originale 5/8 secondo la precedente qualificazione 0.4.43.3; non trasferire evidenze al nuovo hash. Gate DEV non approvati. Restano reset integrati nei rapporti, calibrazione, migrazione metrologica, broker, riconciliazione Geo, recovery durabile con politica per ricevute e test multipiattaforma.
