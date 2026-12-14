# Verifica v0.4.30 — Sensori in diretta, stima degli occupanti

Data: 30.11.2026. Ambiente: Linux x64, .NET 10. **Il pacchetto Windows non è mai stato avviato.** Decisione: `docs/adr/0006-telemetria-in-diretta-solo-in-uscita.md`.

Due scelte del proprietario del 30.11.2026: le misure entrano con un **client MQTT in uscita** (il programma resta solo su localhost); dalle analisi della piattaforma Python si porta **solo la stima degli occupanti** (niente HMM: per la diagnostica restano le regole statistiche spiegabili).

## 1 · Sensori in diretta
- Il programma si collega a un punto di raccolta (broker MQTT 3.1.1) indicato nell'ambiente di avvio (`SWISSFM_MQTT_HOST`, `_PORT`, `_USER`, `_PASSWORD`, `_TLS`, `_CLIENT_ID`; su Windows nel file `data\sensori.cmd`). Senza indirizzo il collegamento è spento. Si abbona soltanto: non pubblica mai. Indirizzo e password non entrano nella banca dati; l'indirizzo e il testo dell'ultimo errore sono mostrati solo all'amministratore.
- **Collegamento** canale ↔ indirizzo esatto del sensore (niente `+` e `#`), solo per canali attivi con origine sensore o contatore, uno per canale; un indirizzo appartiene a un solo portafoglio (409 `LIVE_TOPIC_TAKEN`). Creare e togliere lasciano una riga nel registro; le singole letture no (portano la prova «Lettura automatica, collegamento n. …»).
- **Messaggio**: un numero, oppure JSON con il valore (`value` o il nome indicato nel collegamento, anche annidato) e facoltativamente l'ora del sensore (`ts`, `timestamp` o `time`: ISO 8601 oppure secondi/millisecondi dal 1970; una stringa senza fuso è presa come UTC). Al massimo 4 KiB.
- **Regole di arrivo**: stessa data e ora = non si scrive due volte; più vicina dell'intervallo minimo a un'altra lettura non rifiutata = lasciata fuori; ora del sensore creduta solo fra una settimana fa e dieci minuti da adesso, altrimenti vale l'ora di arrivo; messaggio trattenuto o rinviato dal punto di raccolta senza ora del sensore = non è una lettura nuova; edificio fuori dal portafoglio o canale non attivo = niente.
- **Qualità**: valore fisicamente impossibile (°C, K, ppm, %) o indice negativo = «rifiutata», ma scritta; indice di contatore più basso del precedente o più alto del successivo = «da verificare»; il resto «valida».
- **Guasti**: punto di raccolta assente = nuovi tentativi da 1 a 60 secondi, sottoscrizioni rifatte, quelle di collegamenti tolti disdette; banca dati non scrivibile = le letture aspettano in memoria (al massimo 10’000, nell'ordine di arrivo) e la pagina lo dice; sottoscrizione rifiutata dal punto di raccolta = detto nella frase di stato.

## 2 · Occupanti stimati
- Accanto a un canale di CO₂ (ppm, istantaneo, attivo) si crea un canale **calcolato e riservato** «Occupanti stimati · …» indicando volume del locale e ricambi d'aria all'ora. Gli analisti non lo vedono.
- Bilancio di massa a zona singola, risolto esattamente sul passo reale fra due letture valide distanti da 10 minuti a 3 ore; nessuna stima attraverso un buco. Calcolo ogni minuto, per le letture di CO₂ di qualunque provenienza, nell'ordine in cui sono arrivate.
- È una stima: dipende dai due numeri dichiarati e peggiora con finestre aperte o ventilazione variabile. Ogni stima porta la prova «Stima dalla CO₂, modello n. … (bilancio di massa v1)».

## 3 · Banca dati
Tre tabelle nuove (`fm_telemetry_live_bindings_v0430`, `fm_occupancy_models_v0430`, `fm_occupancy_runtime_v0430`) aggiunte all'avvio, come gli indici della v0.4.25: una banca dati v0.4.29 resta corrente, non serve «aggiorna database». Righe immutabili, solo ritiro, nessuna cancellazione.

## Prove

| Prova | Esito |
|---|---|
| Compilazione Release (avvisi bloccanti), tipi TypeScript, compilazione del web | pulita |
| Controlli di contratto | 213 superati, 0 falliti (16 nuovi; 20 saltati: Internet o Windows) |
| Prove dei modelli | 39 file su 39 (1 nuovo: `test_live_v0430.mjs`) |
| Sicurezza dell'API · HTTP v0.4.28 · portafoglio · disdetta tardiva | 239 · 80 · 66 · 55 superati |
| **Nuova, da capo a capo** `tools/test_live_mqtt_v0430.py`: programma vero, broker MQTT vero (amqtt), messaggi veri | 39 superati: collegamento dopo l'avvio, doppioni, messaggi illeggibili, banca dati bloccata e poi liberata, riavvio del broker, collegamento nuovo e tolto senza riavvio, stime |
| **Nuova, browser** `tools/browser_live_v0430.mjs` (Chrome senza finestra) | 58 ok, 1 FAIL (vedi «Aperti») |
| Revisione senza contesto del codice nuovo | 18 rilievi; corretti quelli su indirizzo fra portafogli, messaggi trattenuti, stime per letture in ritardo, stato dopo un errore della banca dati, contatori fuori ordine, sottoscrizioni vecchie o rifiutate, lettura rifiutata che nascondeva quella buona, stime a edificio tolto, dettagli tecnici mostrati a tutti, coda piena senza avviso, tracce di ritiro riscrivibili |

## Non provato
- **Windows**: il pacchetto è compilato per `win-x64` da Linux e mai avviato; `data\sensori.cmd` non è mai stato eseguito.
- **Mosquitto e sensori veri**: il punto di raccolta di prova è amqtt. In particolare non è provato che Mosquitto conservi e riconsegni le letture arrivate a programma chiuso (dipende dalla sua configurazione).
- **TLS e password** verso il punto di raccolta; un punto di raccolta che rifiuta una sottoscrizione.
- Browser: solo Chrome; lo stato «in attesa» (triangolo) e l'arrivo di letture mentre la pagina è aperta non sono stati guardati a schermo; nessuna prova con lettore di schermo.

## Aperti
- **Telefono (390 px)**: nella prova del browser la scheda dell'edificio lascia circa 32 px di altezza al contenuto, per ogni scheda (anche il dossier): la sezione nuova c'è ma si vede da una fessura. Riguarda `shell.css`, non la sezione; non è stato verificato se accade anche su un telefono vero.
- Dopo un invio la sezione si ridisegna una seconda volta poco dopo: un clic dato in quell'istante può andare perso.
- Rilievi della revisione lasciati: nessun limite al numero di messaggi al secondo (solo l'intervallo minimo per canale e la finestra di una settimana); il lavoro di scrittura avviene nel filo del client MQTT; limiti fissi di 50 collegamenti per indirizzo e 2’000 indirizzi; lo stato del dispositivo non è considerato; un'ora senza fuso è presa come UTC.
- `TelemetryService.Building` risponde ancora `acquisition=MANUAL_OR_DOCUMENTED_IMPORT_ONLY`: il web non lo usa, lo stato vero è nella rotta nuova.
