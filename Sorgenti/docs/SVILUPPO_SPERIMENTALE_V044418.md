# v0.4.44.18 DEV — Historical reconciliation

Estensione offline del backup coordinato v0.4.44.17. Richiede un pacchetto verificato e il digest del manifest conservato separatamente dall'operatore. Non è un sistema di recupero automatico. Nessun accesso ai DB operativi, nessuna modifica di schemi/cursori, nessuna autorizzazione. Operare in una directory privata con copie autorizzate. Python 3.11+, SQLite, nessuna dipendenza aggiuntiva.

## Uso

`python -B -I tools/riconcilia_storico_dev.py backup_nuovo mapping.json --start 2026-12-01T00:00:00Z --end 2026-12-02T00:00:00Z --manifest-sha256 DIGEST_ATTESO --max-details 1000 > rapporto_storico.json`

Esempio mapping sintetico (sostituire tutti gli ID con quelli verificati):

```json
[{"codice":"energy","point_id":103,"binding_id":103,"portfolio_id":1,"building_id":1,"unit":"kWh","topic":"meter","value_key":"energy"}]
```

Intervallo UTC semichiuso [start,end); per bilanci cumulativi includere separatamente l'endpoint finale. Data iniziale non precedente alla configurazione del checkpoint. Mapping 1:1 esplicito, unico anche per topic/chiave; più associazioni allo stesso topic/chiave e cambi di binding nel periodo non sono supportati. Verificare unità e mapping storici lato Collector: non sono memorizzati nelle letture. Il binding deve esistere prima dell'inizio (o esattamente all'inizio); sono ammessi binding ritirati al termine o dopo. Membership unica per tutte le date UTC del periodo, senza sovrapposizione; non ricostruisce le autorizzazioni precedenti.

## Controlli
- Verifica il manifest v1 prima e dopo la scansione usando il digest indipendente obbligatorio. Il digest non autentica la fonte; nessuna difesa da un attore ostile con accesso concorrente alla directory.
- Conta tutte le letture con id <= checkpoint e osservata_utc >= from_utc, cioè il predicato dell'export durevole, e confronta con rows_seen. I buchi nella sequenza degli ID non sono di per sé una perdita. La corrispondenza del conteggio non prova l'identità di tutte le letture percorse: assenza di un registro individuale storico.
- Confronta per timestamp canonico, valore milli, qualità, topic/chiave, evidenza binding, marker ORA_INCERTA, reset e source_event_id. Geo ricalcola qualità: differenza = caso da esaminare, non prova di corruzione. Non dimostra l'origine Collector (anche MQTT può avere la medesima evidenza).
- Righe Collector senza riscontro dietro il cursore: collector_only_traversed; oltre il cursore: collector_only_pending; righe già presenti oltre il cursore: match_pending. L'assenza dietro il checkpoint può dipendere da esclusioni legittime; non assegnare cause per deduzione dai contatori aggregati.
- Geo-only, differenze, conflitti noti, righe non mappate ed assenza dati. I dettagli includono ID delle righe e timestamp. Hash deterministico delle righe comparate e non mappate, non dei contenuti dei conflitti (già nel manifest). Limite 200000 righe di confronto complessive, 1000 mapping, fino a 10000 dettagli; suddividere l'intervallo e verificare omitted_details. Conflitti contati per codice/punto, non per causa, nessuna lettura dei payload. Nessuna prova di completezza delle misure o delle perdite prima dell'archiviazione.
- Exit 0 MATCH_OBSERVED_DEV, exit 2 DIFFERENCES / INCOMPLETE_SCOPE / PENDING; exit 1 input non valido. Precedenza differenze, scope incompleto, pending. Le righe oltre checkpoint sono anche contate separatamente. Rapporti possono contenere dati sensibili: proteggere l'output, non esporre via HTTP.

## Regressione
`python -B -I tools/test_dev_v044418_history.py`
`python -B -I tools/dev_parallel.py --out /percorso/esterno/nuovo`

Prossimo intervento: registro individuale di esiti per riga e binding nella stessa transazione della misura e del checkpoint. Non inventare esiti retroattivi, non abilitare replay automatico. G00 resta NO-GO, .NET e riavvio servizi da qualificare.
