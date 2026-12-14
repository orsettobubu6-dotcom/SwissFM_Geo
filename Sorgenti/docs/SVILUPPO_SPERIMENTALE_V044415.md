# 0.4.44.15 DEV — C01 Stabilità e identità

Nessuna espansione funzionale. Nessuna migrazione o scrittura sui database operativi.

## Contratto HTTP Collector
`CollectorPageContract.Valid` controlla l'intera pagina prima dell'ingestione: ID interi strettamente crescenti oltre il cursore, massimo 1000, ultimo ID esattamente quello dell'ultima riga, pagina vuota senza avanzamento, `altre` booleano e pagina piena se true. I buchi numerici sono ammessi. Conservata la compatibilità con il rewind di una pagina vuota di un Collector legacy senza archivio identificato; la perdita dell'identità dopo identificazione è rifiutata. Una pagina malformata non viene applicata e non fa avanzare il cursore. I payload non interpretabili con ID valido seguono ancora il comportamento precedente (scarto segnalato); i rifiuti per finestra temporale restano. Non risolve rollback con stesso ID archivio, cursore volatile, recupero oltre sette giorni, replay di configurazioni storiche o autenticazione dell'origine. 14 nuovi casi C# nei ContractChecks, da eseguire con .NET 10. Cambiamento fail-closed: una sorgente incompatibile può bloccare il pull fino a correzione.

## Audit locale dell'associazione
`python -B -I tools/audit_associazione_dev.py COLLECTOR.sqlite GEO.sqlite associazione.json rapporto.json`

Input: dichiarazione esplicita, controllata dall'operatore, con portfolio_id, building_id, egid (null per edificio manuale), point_id, binding_id, channel_code, mapping_sha256 (identità contatore, non gli eventi), site_id, boundary, evidence. Esempio sintetico in fixtures/stability_dev. Non è una configurazione autorizzata e non è salvata nel gestionale.

L'audit usa due copie SQLite private, fino a 256 MiB ciascuna, comprensive di commit WAL. Ricalcola il rapporto congiunto costi/emissioni dai motori esistenti; verifica schema, hash e risultati, anche quando un documento alterato è stato nuovamente sottoposto a hash. Verifica punto cumulativo attivo, unità, scope, EGID, collegamento attivo e data di creazione, un'unica membership che copra le date UTC del periodo. Confronta inclusivamente le letture di inizio e fine, valori, qualità, topic/chiave e testo di evidenza del collegamento. Rifiuta reset flag non nullo sul lato Geo e segnala conflitti noti nei due archivi. Se la tabella conflitti Collector manca, lo stato resta incompleto. Una tabella Geo mancante causa errore. Nessuna autorizzazione, scrittura, correzione o importazione automatica.

Exit 0 MATCH_OBSERVED_DEV; 2 DIFFERENCES/INCOMPLETE; 1 errore di contratto o rapporto non riproducibile. Un match osservato non dimostra l'identità di istanza Geo, autenticità del documento o origine Collector (il testo automatico è condiviso con MQTT). Nessuna atomicità distribuita. CEA e regressione non sono ricalcolate dall'audit; non è una verifica delle quarantene complessive o della conformità legale. Il matching non è una certificazione di completezza della consegna, né concessione dei diritti di accesso. Non esporre l'eseguibile come endpoint HTTP.

## Qualificazione
Il runner DEV comprende la nuova suite Python; i ContractChecks C# devono essere eseguiti separatamente. G00–G02 restano non qualificati fino a build reale, test applicativi e prove esterne. Non si modifica la roadmap originale.
