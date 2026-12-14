# 0.4.44.7 DEV — Monitoring Coverage & Virtual Meters (senza BIM)

Base: 0.4.44.6 DEV. Roadmap G00–G11 originale non modificata. Sviluppo anticipato sperimentale G03/G06, senza approvazione dei gate; priorità formale G00–G02 invariata. Nessuna modifica alla telemetria, all'archivio, alle API o alla grafica. Nessun IFC/BIM, nessuna nuova dipendenza, nessun comando agli impianti.

## Riferimento scientifico
Alessandro Flamini, *IoT e Digital Twin Applicati Agli Impianti Tecnici Di Edificio: Modelli Sperimentali Open Source*, dottorato, A.A. 2024–2025, pp. 68–84, in particolare fig. 40 (p. 73), fig. 41 (p. 74). Il codice è un'implementazione autonoma ispirata alla metodologia, non una copia del codice dell'autore, non una riproduzione completa del modello multilivello e non un requisito normativo svizzero.

## Motori C# puri
- `src/SwissFm.Analisi/CoperturaEnergeticaDev.cs`: piano esplicito di rami terminali disgiunti e gruppi di monitoraggio non sovrapposti. Ogni ramo dichiara uso zonale, energia, origine misurata/stimata ed evidenza. Il riferimento deve essere positivo e coincidere con la somma di tutti i rami (inclusi quelli non monitorati). Tutte le energie in una stessa unità e periodo UTC, al millesimo di unità, limite 10^18 unità e 100'000 rami. Non è un importatore di topologie o un verificatore dell'attendibilità delle evidenze. Il chiamante deve verificare che siano realmente disgiunti e che i pesi, anche stimati, rappresentino il periodo e l'energia di riferimento; un residuo non identificato non va dichiarato come uso noto monitorato. La copertura non è calcolabile se il riferimento è nullo.
- Per gruppo g, E_g = somma delle energie dei rami; p_g = massimo peso di un uso zonale / E_g. Il coefficiente B è 0 se p <= 0,5, 0,25 se 0,5 < p <= 0,75, 0,5 se 0,75 < p < 1, e 1 se p = 1. Gruppo a energia nulla: coefficiente 0 per convenzione senza effetto sul totale. LoC = somma(E_g * coefficiente B) / riferimento. Le quote di energia monitorata sono diverse dal LoC. Separati gli indicatori fisici da quelli che includono gruppi virtuali dichiarati. Nessun doppio conteggio tra i gruppi. Questo adattamento non riproduce l'assegnazione automatica dei pesi per circuiti multipli o l'aggregazione gerarchica della tesi. Non confondere LoC con disponibilità temporale o qualità metrologica. Nessuna soglia legale o decisione GO/NO-GO.
- `src/SwissFm.Analisi/ContatoreVirtualeDev.cs`: estensione del bilancio storico mediante `TotaliSegmentati`, con periodo UTC identico e dati completi, interi in millesimi; le fonti devono essere distinte e i perimetri figli disgiunti e sottoinsiemi del principale. Il residuo negativo viene mantenuto come anomalia. Un totale mancante rende il residuo nullo (non calcolabile), non zero. Il risultato include fonti e rami non attribuiti, ma non attribuisce il residuo automaticamente a questi rami. Il chiamante deve confermare topologia, unità, origine, segni, sincronizzazione e assenza di produzione/accumulo nel perimetro. Non utilizzabile per flussi bidirezionali o fatturazione legale. Propagazione delle incertezze e versionamento persistente delle fonti non implementati. I gruppi virtuali del piano LoC non sono creati automaticamente dal bilancio: occorre una validazione esplicita della loro rappresentatività prima di inserirli.

## Dimostratore offline (Python standard library)
```sh
python -B -I tools/copertura_energetica_dev.py fixtures/loc_dev/piano_esempio.json
```
Il piano JSON è configurato manualmente, solo dati sintetici; output JSON su stdout; errore 2 su piano rifiutato. Nessuna lettura o scrittura del database. Numeri decimali serializzati come stringhe ove appropriato. Il risultato separa `quota_fisica`, `quota_con_virtuali`, `loc_fisico`, `loc_con_virtuali`, `energia_stimata`, rami scoperti. Esempio: riferimento 1000 kWh; 500 kWh gruppo fisico (400 HVAC + 100 LIGHT, coefficiente B 0,5), 300 kWh gruppo virtuale ipotetico (coefficiente B 1), 200 kWh non coperti. Quote 0,5 e 0,8, LoC 0,25 e 0,55. Il piano è una simulazione, non contiene prove reali per qualificare il gruppo virtuale.

## Test
- `tools/test_dev_v04447_loc.py`: 20 prove sul dimostratore Python, inclusi confini esatti del coefficiente, sovrapposizioni, unità, origine, riconciliazione e CLI. `tools/dev_parallel.py` comprende la nuova suite.
- `tests/SwissFm.ExperimentalChecks/Program.cs`: 16 nuove asserzioni C# sul LoC e contatori virtuali, inclusa una prova con risultato effettivo di `TotaliSegmentati` con reset. Compilazione ed esecuzione C# NOT_RUN nell'ambiente attuale.
- Il test Python è un'implementazione separata: non dimostra la parità con il C# prima dell'esecuzione dei test .NET. La pipeline sperimentale esistente può eseguire i test C# su Windows/Linux.
- Nessuna qualificazione normativa, niente audit di installazioni reali, niente collaudo MQTT. Nessun gate approvato.

## Prossimo passaggio
Completare qualificazione G00–G02; quindi collegare il piano di monitoraggio al catalogo impiantistico, verificare topologia e misure originali, documentare le fonti, integrare il calcolo nei rapporti e aggiungere sinottici 2D soltanto dopo la validazione del modello. Non modificare le misure storiche.
