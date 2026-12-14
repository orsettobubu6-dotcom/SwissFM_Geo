# v0.4.44.19 DEV — Registro persistente degli esiti Collector

## Contratto
La modalità persistente già opzionale registra una ricevuta per ogni riga elaborata: archivio, ID, ID precedente, ordinale, impronta della riga esportata e numero dei collegamenti. Per ogni collegamento registra un esito distinto. Una riga senza collegamenti è documentata mediante ricevuta con `matched=0`. Il punto di migrazione e tutti i contatori precedenti sono fissati in `fm_collector_receipt_origin_dev`; non si inventano esiti retroattivi. Le modalità MQTT diretta e Collector legacy non scrivono il registro.

Esiti: `STORED_VALID`, `STORED_SUSPECT`, `STORED_REJECTED`, `DUPLICATE` (valore coincidente, non prova di stessa qualità), `CONFLICT` (valore differente), `TOO_CLOSE`, `UNREADABLE`, `OUT_OF_SCOPE`, `HISTORICAL_SCOPE`. Un input può avere più esiti se più collegamenti sono interessati. Non sono memorizzati payload, credenziali o copie dei valori: il riferimento è l'ID Collector con hash. Questo è un registro di quarantena logica, non una coda di reinserimento. Le pagine non valide sono respinte prima dell'elaborazione, senza avanzamento e senza ricevuta individuale.

La transazione C# esistente scrive campioni/conflitti, ricevuta, esiti e checkpoint. Il trigger SQLite verifica l'identità, il predecessore, l'ordinale, il numero di esiti e le differenze esatte dei contatori. Nessuna cancellazione o sostituzione ordinaria. Un errore deve risalire al chiamante e causare rollback della transazione; `RAISE(ABORT)` da solo annulla soltanto lo statement, non un commit esplicito successivo effettuato da un altro client. Sono necessarie autorizzazioni filesystem e integrità dei sorgenti.

## Audit offline
Usare soltanto un backup coordinato verificato v0.4.44.17+ e l'hash del manifest custodito indipendentemente:

    python -B -I tools/registro_esiti_dev.py COPIA_VERIFICATA --manifest-sha256 HASH

Confronta la catena di ricevute con gli ID realmente eleggibili nell'archivio, le impronte e la riconciliazione esatta dei contatori partendo dal punto di migrazione. `LEDGER_MATCH_OBSERVED_DEV` indica coerenza osservata, non assenza di anomalie; `PARTIAL_PREFIX` segnala storia antecedente non documentata; `LEGACY_NO_LEDGER` indica un backup privo del nuovo schema. Codici uscita 0, 2 e 1 (errore). Nessun reinserimento o ripristino autorizzato.

## Limiti e collaudo
33 prove aggiuntive su SQL effettivo e Python, incluse tre terminazioni di processo, migrazione, scrittura concorrente non ancora qualificata a livello C#, audit su backup verificato. Dati sintetici. Il registro non è crittograficamente firmato, non è una prova dell'origine fisica o della persistenza del campione a seguito di modifiche successive, non è un backup del payload. Le righe antecedenti alla migrazione non sono ricostruibili dal solo checkpoint. Le dimensioni crescono con il numero di letture e collegamenti: nessuna eliminazione automatica, quota/retention/benchmark ancora da definire. Un audit accetta al massimo 200000 ricevute e 10000 dettagli; il backup resta limitato a 256 MiB per DB. In caso di disco pieno l'ingestione deve arrestarsi; niente scarto silenzioso. Prima di produzione: compilazione .NET 10, fault injection HTTP/MQTT reale, prova di rollback C# e stress con misure di capacità. Modalità persistente disattivata per default. Roadmap originale invariata, G00 NO-GO.
