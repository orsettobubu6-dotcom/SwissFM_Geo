# Copia di sviluppo · 14 dicembre 2026

Questa copia separa 81 file di configurazione e supporto, 38 file provvisori e CLAUDE.md. Il candidato originale rimane nell’archivio QA. Nessuna modifica in src/ o tests/. Le impronte sono nuove e i risultati del candidato non valgono come qualifica della copia.

Usare la radice dello ZIP come radice Git, includendo .github e la fixture sintetica. I sette riferimenti a Node 22 sono ora allineati a Node 24.22.3. Le impronte delle azioni sono in docs/RAPPORTO_CI.md. Una futura esecuzione GitHub deve identificare il commit esatto. Non sostituire i valori attesi del kit R0 FIX per accettare questa variante.

Il test storico `tools/browser_disdetta_v0429.mjs` richiede SWISSFM_TEST_HELPERS (cartella attendibile con common.mjs e api.py esterni, assenti nel pacchetto di partenza), SWISSFM_SHOTS (uscita), SWISSFM_TEST_DB (file già preparato dal banco). Usare esclusivamente un database sintetico sacrificabile e il servizio locale di prova. Il test scrive dati. I percorsi sono ora parametri. Nella documentazione storica `${HOME_SVILUPPO}` indica la cartella originale del banco. Restano gli esempi sintetici di percorso nei test che verificano l’assenza di divulgazione di dati.

RR-01 rimane aperto. Il laboratorio deve verificare i messaggi tramite ID, payload, ricevute e riconciliazione dopo riavvio. Ripetere con disco pieno, capienza spool, concorrenza, retained, DUP, QoS 0, persistenza del broker dopo arresto anomalo e ripristino. Una prova limitata non autorizza l’attivazione.

Il titolare deve indicare le condizioni di licenza del prodotto prima della distribuzione. Nessuna licenza aggiuntiva è concessa da questa revisione.
