# SwissFM Geo 0.4.44.8 DEV — Catena di analisi senza BIM

Base 0.4.44.7 DEV. Roadmap invariata. Sviluppo sperimentale G03/G06/G08, non qualifica. Nessuna nuova dipendenza, nessun accesso a dispositivi o scrittura DB.

## Catena operativa offline
1. `topology`: un albero radiale di consumo dichiarato (un padre per nodo, radice unica, foglie disgiunte); rifiuta cicli, nodi non collegati e riferimenti inesistenti. Non descrive reti magliate, produzione, accumulo o flussi bidirezionali.
2. `groups` e `calculate`: espansione dei perimetri dei contatori in foglie, riuso del LoC-B a partizione della 0.4.44.7. Rifiuta gruppi sovrapposti. Non include automaticamente gruppi virtuali, e non confonde quota di energia associata ai contatori con capacità di disaggregazione.
3. `balance`: residuo radice meno figli disgiunti, stessi periodo UTC e unità. Gli input sono totali dichiarati, non estratti dal Collector; non sostituisce TotaliSegmentati. Completezza mancante -> residuo nullo. Limiti assoluti dichiarati -> intervallo conservativo residuo ± somma dei limiti, senza ipotesi di indipendenza. Limite mancante -> intervallo ignoto. Non è una valutazione GUM dell'incertezza standard o estesa; non attribuisce il residuo né lo usa per fatturazione. Non valida l'autenticità delle evidenze.
4. `chain`: pianificatore greedy che ricalcola il LoC dopo ogni aggiunta, sceglie il rapporto incremento/costo più alto entro il budget in rappen, con spareggio deterministico. Solo nuovi gruppi disgiunti (non sostituisce o suddivide automaticamente contatori a monte). Non garantisce l'ottimo globale, non valorizza sovrapposizioni, non genera nuovi contatori virtuali. Limiti: 2000 nodi, 100 candidati, 20 interventi. Costi e pesi ipotetici nelle fixture. Nessuna valutazione delle offerte o dei costi d'installazione reali.
5. `svg`: sinottico gerarchico statico, etichette XML escaped, contrassegna nodi proposti, massimo 80 nodi. Non collegato alla UI o alla telemetria live. Nessuna IFC/BIM.

## Avvio
```sh
python -B -I tools/catena_energia_dev.py fixtures/catena_dev/centro_commerciale.json
python -B -I tools/catena_energia_dev.py fixtures/catena_dev/centro_commerciale.json --svg > sinottico.svg
```
Sono presenti anche `piscina.json` e `campus.json`: esempi sintetici della sola componente elettrica, non cataloghi completi o modelli ingegneristici validati. Il centro commerciale dimostrativo ha LoC iniziale 25%, previsto 55%, quota energia fisica 50% -> 80%, costo ipotetico CHF 450. Bilancio 1000-500=500 kWh, limiti assoluti 10+5 kWh, intervallo 485–515 kWh. Nessuna misura o tariffa reale.

## C#
`TopologiaEnergeticaDev.cs` implementa albero radiale, espansione foglie, integrazione con `CoperturaEnergeticaDev.Calcola`, limiti conservativi del residuo. Sei nuove asserzioni in ExperimentalChecks, non eseguite perché SDK assente. Il pianificatore e SVG sono operativi soltanto in Python offline; non sono portati in C# o integrati con API, database e frontend. Nessuna modifica alle misure, ai flussi MQTT o alle procedure di ripristino. Non è stata eseguita una verifica della parità Python/C#.

## Collaudo e prosecuzione
31 nuove prove Python; suite DEV integrate in `tools/dev_parallel.py`. Il piano è un prototipo a dati dichiarati; il successivo passaggio è compilare il C#, collegare topologia e misure segmentate a un catalogo versionato, aggiungere vincoli di sincronizzazione e provenienza, integrare API e UI soltanto dopo test. G00–G02 rimangono prioritari per la qualificazione. Non è una release professionale. Nessuna certificazione svizzera.
