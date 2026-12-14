# v0.4.44.16 DEV — Checkpoint Collector e recupero storico (C01)

**Non qualificato .NET.** Nuova modalità sperimentale, disattivata per impostazione predefinita. Non attivarla su un patrimonio operativo prima del collaudo HTTP/.NET su copie e della qualificazione G00–G02. Non modifica i valori già acquisiti e non sostituisce il collaudo di backup/ripristino.

## Contratto e configurazione

Aggiornare **entrambi** i programmi su un ambiente di prova. Identificare preventivamente il Collector corretto e il suo GUID `archivio_id`, confrontandolo con il database locale o una risposta autorizzata. Configurare il processo Geo:

```
SWISSFM_COLLECTOR_URL=http://127.0.0.1:8770
SWISSFM_COLLECTOR_DURABLE=1
SWISSFM_COLLECTOR_ARCHIVE_ID=<GUID esatto minuscolo, formato D>
SWISSFM_COLLECTOR_FROM_UTC=<inizio UTC, yyyy-MM-ddTHH:mm:ssZ>
```

Per un Collector remoto sono obbligatori HTTPS con certificato verificabile e `SWISSFM_COLLECTOR_KEY` (non inserirlo nei log, nei rapporti o nei file condivisi). URL senza credenziali, query o frammenti. Non modificare URL, GUID o inizio una volta creato il checkpoint. L'inizio della prima acquisizione deve essere non futuro, non prima del 2000 e al massimo 90 giorni nel passato. Non è una finestra mobile: le ripartenze successive conservano lo stesso inizio e possono recuperare arretrati oltre i sette giorni. I dati anteriori all'inizio dichiarato non sono richiesti. `da` è applicato a tutte le pagine. Il nuovo pin viene creato solo dopo una prima pagina validata. Una volta attivata la modalità persistente, disattivarla non riattiva automaticamente il percorso legacy: occorre riconciliare offline. Rimuovere l'URL ferma la sincronizzazione. Non è prevista una funzione di reset in questa versione.

Il Collector risponde a `GET /api/letture?dopo=…&limite=…&da=…&checkpoint=1` con le proprietà precedenti e `ancora_sha256` (vuota per ID 0, nulla se la riga manca) e `massimo_id`. ID archivio, ancora, massimo ID e pagina sono letti in una sola transazione. Impronta SHA-256 dell'esportazione, non di tutti i campi del DB: prefisso UTF-8 `SWISSFM-EXPORTED-ROW-1:` e, per ciascuno degli otto campi ordinati, lunghezza UTF-8 decimale ASCII, `:`, valore UTF-8. Campi: id, indirizzo, chiave, istante UTC, valore intero in millesimi, qualità, motivo, fonte oraria. Nessuna firma digitale. Niente nuove rotte o endpoint di scrittura.

## Persistenza e integrità

Tabella additiva `fm_collector_checkpoint_dev` in Geo. Un'unica sorgente per DB, pin dell'hash URL/GUID/inizio, cursore e impronta dell'ultima riga, massimo ID remoto osservato all'ultimo avanzamento, contatori cumulativi. Stessa transazione immediata per scritture della telemetria/conflitti e aggiornamento compare-and-swap. Se il CAS fallisce anche le scritture della riga vengono annullate; a ogni nuovo round si rilegge lo stato persistito. Migrazione ripetibile. Le modifiche alle identità, la cancellazione e la regressione del cursore sono vietate dai trigger ordinari. Non proteggono da un amministratore che sostituisce l'intero DB o disattiva i trigger.

La modalità persistente rifiuta pagine malformate, archivio non corrispondente, ancora mancante o diversa, arretramento del massimo ID rispetto al valore registrato, tempo non canonico o oltre il limite futuro, valori non rappresentabili esattamente in millesimi, topic/chiave non canonici. Rifiuta oltre 50 collegamenti attivi per riga. Le risposte HTTP hanno limite 2 MiB e timeout sull'intero corpo. Le letture storiche non vengono spostate all'ora di arrivo: devono essere successive all'inizio e al momento di creazione del collegamento, con appartenenza al portafoglio sia all'osservazione che oggi. Mantiene regole preesistenti di qualità, intervallo minimo e duplicati. Una riga valida ma senza collegamento, fuori scope, troppo vicina o illeggibile a livello del canale viene contabilizzata esplicitamente nei contatori persistenti; il cursore rappresenta **righe esaminate**, non una garanzia che tutte siano diventate campioni. Le esclusioni sono aggregate, non un registro individuale permanente. Nessun riempimento automatico in caso di collegamento aggiunto successivamente.

## Audit offline (sola lettura)

```
python -B -I tools/checkpoint_collector_dev.py COPIA_GEO.sqlite COPIA_COLLECTOR.sqlite
```

Esiti: `ANCHOR_MATCH_OBSERVED_DEV`, `MISMATCH`, `NOT_CONFIGURED`, errore con exit 2. Confronta GUID, ancora e massimo ID, riporta contatori, non ripara, non autorizza la riapertura di una sincronizzazione. Usare copie coerenti da backup SQLite, non semplici copie del file mentre il WAL è attivo. Le due transazioni di lettura sono distinte, non uno snapshot atomico tra sistemi.

## Limiti residui

- Controllo dell'ultima riga, non hash della storia completa; una modifica del prefisso con ancora e massimo invariati non è necessariamente rilevabile. Massimo remoto registrato soltanto quando una riga è elaborata; non quando una pagina è vuota. Un rollback del DB Geo insieme alle misure non è identificabile dal solo checkpoint. Non autorizzare ripristini in base a questo esito.
- Non prova l'identità del dispositivo fisico, l'integrità delle misure MQTT o la completezza dei dati acquisiti; MQTT diretto può ancora scrivere gli stessi canali e la qualità è ricalcolata come prima. Nessuna modifica all'associazione permanente Collector–Geo per singolo sensore.
- C# e HTTP end-to-end non collaudati nell'ambiente di sviluppo: i test C# sono predisposti e non eseguiti. Le prove SQLite usano SQL di produzione ma una tabella campioni sintetica nei test di crash. Crash del processo non equivale a perdita di alimentazione. Non misurate le prestazioni per decine di migliaia di sensori; un commit per riga può ridurre il throughput. Limiti e fail-closed possono bloccare il recupero fino alla riconciliazione.
- Non implementati reset manuale, migrazione tra archivi, recupero selettivo di righe escluse, verifica integrale dei backup o qualifica normativa. Conservare i due database e i log. G00 NO-GO fino al collaudo reale.
