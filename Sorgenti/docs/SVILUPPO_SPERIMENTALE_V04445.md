# 0.4.44.5 DEV — bilanci segmentati e calibrazione
Base 0.4.44.4 DEV; roadmap invariata. Nessuna approvazione G00–G02.

## Modifiche
- `SwissFm.Analisi/TotaliSegmentati.cs`: nuovo motore puro per un periodo UTC, basato su `SegmentiContatore`. Conta esclusivamente intervalli interamente contenuti, con entrambe le letture valide, limite di durata e limiti orari opzionali. Nessuna interpolazione né attribuzione oltre il confine. Somma nota separata dal totale (null salvo copertura integrale). Il vecchio motore non cambia. `SegmentiContatore` rifiuta eventi enum invalidi e rollover contraddittori con un cambio di segmento.
- `SwissFm.Domain/CalibrazioneLineare.cs`: derivazione opzionale y=g*x+b, conserva il valore grezzo, unità e versione del metodo. u(y)=sqrt((g*u(x))²+(x*u(g))²+u(b)²), incertezze standard k=1 indipendenti, propagazione al primo ordine; nessuna covarianza modellata. Vietata extrapolazione oltre il dominio di ingresso, guadagno non positivo, non finiti, pH, conteggi e stati. Non è certificazione e non è collegata alla persistenza o alle API.
- `tools/bilancio_contatore_dev.py`: strumento offline realmente eseguibile su copie SQLite del Collector, mapping esplicito, intervallo inclusivo agli estremi per le letture; eventi confermati dall'operatore, con riferimento di evidenza, applicati al timestamp della seconda lettura. Un singolo rollover confermato con modulo noto; calo non spiegato non è rollover. Nessuna misura inventata. Per lacune, reset, sostituzioni, qualità non valida e confini non misurati, restituisce soltanto il consumo noto. Unità dichiarata dall'operatore, non prova della configurazione storica. Il modulo è unico nel periodo; se cambia con una sostituzione, suddividere il calcolo. Le due implementazioni C# e Python condividono la politica conservativa ma non sono ancora confrontate a runtime; il Python non è un'esecuzione del C#.

## Uso offline
Salvare una configurazione JSON, ad esempio (dati di esempio, adattare al proprio archivio):
```json
{"archive_id":"identita-archivio","codice":"E-001","topic":"edificio/energia","value_key":"value","unita":"kWh","max_gap_seconds":900,"modulo_milli":null,"max_rate_milli_hour":null,"events":[{"utc":"2026-12-01T08:30:00Z","kind":"RESET","evidence":"verbale manutenzione 123"}]}
```
```sh
python3 -B -I tools/bilancio_contatore_dev.py copia.sqlite contatore.json --start 2026-12-01T00:00:00Z --end 2026-12-02T00:00:00Z
```
Exit 0 copertura integrale secondo il metodo (non certificazione), 2 parziale/assenza dati, 1 errore. Timestamps UTC canonici; eventi solo nel periodo e con lettura precedente nel periodo. Usare copie ferme; SQLite read-only può usare sidecar WAL. Hash righe e configurazione per confronto, non autenticazione. Il riferimento evidenza è una dichiarazione dell'operatore. Non immettere le somme parziali in fatture.

## Verifica
21 nuove prove Python/SQLite su DDL effettivo del Collector con fixture sintetiche, oltre alle suite precedenti. Nuove asserzioni C# nel progetto ExperimentalChecks NON ESEGUITE: SDK .NET 10 assente. G00 necessita Windows/Linux e dataset di riferimento, G02 richiede prove broker e restore. Riconciliazione automatica, quarantena persistente Geo, integrazione nei rapporti storici e API, calibrazione versionata nel database e qualificazione rimangono aperti. Nessuno Swarm autonomo: runner locale a quattro worker.
