# v0.4.44.17 DEV — Paired database recovery

Non è un ripristino in produzione. Il nuovo strumento `tools/disaster_recovery_dev.py` richiede Python 3.11+ e SQLite, due database distinti già migrati, Collector con spool durevole e quarantena, Geo con checkpoint configurato. Limite sperimentale 256 MiB logici per database. Rifiuta schema incompleto, tabelle virtuali/colonne nascoste o generate, errori di integrità e FK, cambio identità, ancora non coincidente, arretramento massimo ID. Non attivare modalità DEV in produzione.

## Procedura su copie autorizzate
1. Arrestare Geo, Collector e ogni altro writer. Verificare indipendentemente che non possano riavviarsi. Operare su un percorso locale privato con spazio libero adeguato. Conservare separatamente le configurazioni, certificati, segreti, broker MQTT, dati meteo e modelli, senza esportarli in chiaro in un luogo condiviso.
2. `python -B -I tools/disaster_recovery_dev.py export GEO.sqlite COLLECTOR.sqlite backup_nuovo --services-stopped`
3. Annotare l'hash `manifest_sha256` stampato su stderr in un archivio fidato indipendente, con data, operatore, ambiente e sorgente. Verificare il codice di uscita. Proteggere i file: possono contenere dati personali, contratti, hash password e payload MQTT. La copia non è cifrata dallo strumento.
4. `python -B -I tools/disaster_recovery_dev.py verify backup_nuovo --manifest-sha256 HASH_ATTESO`
5. `python -B -I tools/disaster_recovery_dev.py drill backup_nuovo prova_isolata --manifest-sha256 HASH_ATTESO`
6. Verificare `ISOLATED_COPY_MATCH_DEV` e le limitazioni. Non installare i file negli archivi operativi e non avviare servizi sulle copie. Per collaudare la ripartenza applicativa serve ambiente .NET/MQTT isolato, procedura autorizzata, credenziali, configurazione, riconciliazione delle associazioni e test HTTP.

Ogni directory di destinazione deve essere inesistente. Copia mediante SQLite backup API con transazione di lettura per DB; verifica logica prima e dopo, controllo `data_version` su entrambe le connessioni. Le due transazioni non sono atomicamente coordinate; l'attestazione dell'operatore non è una verifica del fermo. Il controllo di concorrenza riduce il rischio di scritture durante la copia ma non sostituisce l'arresto dei writer. Il manifest pubblicato per ultimo è il marker di completamento; un'interruzione può lasciare una directory parziale, che deve essere rifiutata e conservata o rimossa manualmente dopo verifica. `fsync` file e directory su POSIX; non è una prova di tenuta a perdita di alimentazione. Nessuna sovrascrittura o installazione automatica.

SHA-256 dei file e confronto schema/valori/conteggi delle tabelle con il metodo logico DEV già presente; non è la qualificazione del formato backup C# esistente. Non confronta tutte le letture fra Geo e Collector: la corrispondenza del checkpoint riguarda l'ancora e il massimo ID, non la provenienza per singolo canale né la completezza della telemetria. L'hash del manifest indipendente è facoltativo per CLI; necessario se si vuole confrontare con un riferimento conservato fuori dal pacchetto. Non è una firma. Il ripristino isolato è una copia verificata, non un riavvio dei servizi. Non gestisce il ripristino da un DB corrotto: richiede sorgenti leggibili e coerenti. Non esporre tramite API HTTP.

Regressione: `python -B -I tools/dev_parallel.py --out /percorso/esterno/nuovo`.
