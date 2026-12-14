# SwissFM Geo 0.4.44.9 DEV — Swiss External Data Chain

Base v0.4.44.8, 756 hash del manifest verificati. Nessun BIM/IFC, nessuna nuova dipendenza di terze parti. Sviluppo sperimentale G06/G10, non qualificazione. Non modifica né avvia Collector o Geo. La versione del Collector identifica il pacchetto DEV, non una nuova funzionalità del suo eseguibile.

## Catena realmente operativa
`tools/meteo_ch_dev.py`: registro delle fonti (`fixtures/meteo_ch_dev/fonti.json`, inventario documentale), ricerca STAC per codice stazione, import CSV orario, archivio climatico SQLite separato, selezione esplicita dello snapshot, calcolo dei gradi-ora, collegamento al bilancio cumulativo esistente (`bilancio_contatore_dev.balance`) in sola lettura. Il selettore delle stazioni usa coordinate LV95 e quote dichiarate in JSON; filtra per distanza planimetrica e dislivello, non costituisce un giudizio di rappresentatività (esposizione, valle, microclima). Non importa ancora automaticamente le coordinate dei metadati ufficiali.

- Documentazione ufficiale: https://opendatadocs.meteoswiss.ch/a-data-groundbased/a1-automatic-weather-stations e https://opendatadocs.meteoswiss.ch/general/download . Attribuzione per dati scaricati: Source: MeteoSwiss. Il formato è `;`, punto decimale, Windows-1252, timestamp UTC; dal 2018 le medie orarie si riferiscono all'ora terminante al timestamp. Il programma rifiuta file contenenti righe precedenti al 2018. Non supporta ancora la suddivisione/gestione dei decenni misti o l'unione di snapshot per periodi che li attraversano. La corrispondenza dei codici di parametro e delle strutture STAC va confermata con il dataset e i metadati reali; non si dichiara la conformità del client a STAC. Gli intervalli di plausibilità numerica sono scelte DEV, non soglie normative. Non vengono applicate correzioni o interpolazioni.
- Snapshot atomico: byte originali, SHA-256, stazione, origine, modalità, timestamp d'importazione e valori derivati. Una nuova revisione crea un nuovo ID, anche se lo stesso timestamp cambia. Nessuna revisione selezionata automaticamente; ogni rapporto usa un ID esplicito. Verifica incrociata del CSV e delle righe normalizzate alla lettura. Hash e trigger non garantiscono autenticità contro un amministratore in grado di riscrivere l'intero database. Importazione locale non equivale a provenienza verificata.
- Modalità `SYNTHETIC`, `LOCAL_UNVERIFIED`, `HTTPS_FETCHED`. Quest'ultima significa scaricato via HTTPS dal server consentito, non certificato. Discovery per stazione e file orari con URL sul dominio federale previsto, TLS standard, redirect e proxy di ambiente disabilitati, limite di risposta, timeout socket; nessun download arbitrario. Il test reale STAC non è riuscito per DNS indisponibile nell'ambiente; non è stato possibile convalidare lo schema effettivo del servizio. Niente retry automatico o ETag per ora.
- Database distinto creato esclusivamente con `init`, marker applicazione e versione; mai inizializzare un DB esistente. Nessuna modifica dei database operativi. Le revisioni non sono cancellate: conservazione e quota globale da definire prima di usare l'archivio in produzione. Max 24 MiB per CSV, 100000 righe, rapporto fino a 366 giorni.
- Gradi-ora DEV: somma oraria max(0, T_base - T_media), in K·h. Temperatura base esplicita; non è una procedura SIA o un calcolo di risparmio normalizzato. Zero effettivo distinto da mancanza; risultato totale nullo se mancano ore; valore parziale separato. Gli intervalli si selezionano con timestamp UTC canonici, estremi esatti; per un giorno civile svizzero convertire gli estremi da Europe/Zurich a UTC (23/25 ore nei passaggi DST).
- Catena meteo-contatore: riuso del bilancio segmentato storico (contatore cumulativo kWh, identità/mapping dichiarati, qualità VALID, eventi espliciti). Se entrambe le serie coprono tutto lo stesso periodo e i gradi-ora sono positivi, calcola kWh/K·h. Indicatore descrittivo, non regressione o causalità; non separa ACS o carico di base. L'operatore deve confermare che il contatore rappresenti il riscaldamento dell'edificio e che la stazione sia pertinente. Il risultato include hash del CSV e delle misure/configurazione del contatore, non un'attestazione normativa. Non modifica le letture.

## Esecuzione
```sh
python -B -I tools/meteo_ch_dev.py init meteo_dev.sqlite
python -B -I tools/meteo_ch_dev.py import meteo_dev.sqlite fixtures/meteo_ch_dev/hourly_synthetic.csv ZZZ --synthetic
python -B -I tools/meteo_ch_dev.py climate meteo_dev.sqlite ID_RESTITUITO --start 2025-01-01T00:00:00Z --end 2025-01-01T04:00:00Z --base 18
python -B -I tools/meteo_ch_dev.py stations fixtures/meteo_ch_dev/stations_synthetic.json --max-distance 2000 --max-altitude 100
# online, non collaudato in questo ambiente:
python -B -I tools/meteo_ch_dev.py discover lug
python -B -I tools/meteo_ch_dev.py fetch meteo_dev.sqlite lug URL_CSV_DALLA_DISCOVERY
# stesso periodo, con una copia autorizzata del Collector e la sua configurazione bilancio:
python -B -I tools/meteo_ch_dev.py counter meteo_dev.sqlite ID_RESTITUITO --start 2025-01-01T00:00:00Z --end 2025-01-01T04:00:00Z --base 18 --collector copia_collector.sqlite --config mapping_contatore.json
```
Il comando `climate`/`counter` restituisce anche risultati incompleti con campi nulli: exit 0 significa esecuzione riuscita, non copertura completa. Controllare i campi del rapporto.

CEA: `LettoreModello.cs`, `ConfrontoModello.cs`, `Verdetto.cs` già presenti, non modificati; l'integrazione dei dati climatici effettivi con la baseline CEA deve seguire la qualificazione temporale e metrologica. ODTP rimane riferimento per provenienza e workflow; nessun codice importato. opendata.swiss è nel registro ma non è ancora interrogato da un client CKAN. Nessuna emissione CO2 o tariffa calcolata con fattori non verificati. Prossima dipendenza: validare STAC e i dati ufficiali, metadati e versioni dei parametri; collegare poi le serie climatiche alla baseline CEA per periodi realmente omogenei.

## Qualificazione
29 prove nuove, Python standard library e SQLite. 14 suite DEV complessive, 307 controlli se tutti superati. Nessuna build .NET, nessun broker reale, API o browser. Nessuna qualificazione G00–G11, nessuna certificazione svizzera. Roadmap originale invariata.
