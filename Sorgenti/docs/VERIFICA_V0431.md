# Verifica v0.4.31 — Raccoglitore dei sensori

Data: 30.11.2026. Ambiente: Linux x64, .NET 10. **Nessuno dei due pacchetti Windows è mai stato avviato.**

Decisione del proprietario del 30.11.2026: oltre alla telemetria dentro SwissFM Geo serve un programma che lavori anche da solo e passi le letture a SwissFM Geo quando c'è.

## 1 · Raccoglitore dei sensori (programma nuovo)
Descrizione, file di configurazione `sensori.json`, contratto HTTP e limiti: `docs/RACCOGLITORE_V0431.md`. In breve: client MQTT in uscita, archivio SQLite proprio di sola aggiunta, stesse regole di arrivo e di qualità di SwissFM Geo (chiamate, non ricopiate), stima degli occupanti, pagina locale di sola lettura, esportazione CSV nel formato d'importazione di SwissFM Geo. Ascolta solo su localhost; in rete solo con una chiave di almeno 24 caratteri.

## 2 · SwissFM Geo legge il Raccoglitore
- `SWISSFM_COLLECTOR_URL` e `SWISSFM_COLLECTOR_KEY` (su Windows in `data\sensori.cmd`). Spento se l'indirizzo manca.
- All'avvio chiede l'ultima settimana, poi solo le letture nuove, ogni minuto. Ogni lettura entra nei canali collegati allo stesso indirizzo e allo stesso nome del valore, con le regole delle letture in diretta (un solo nucleo comune, `IngestCore`). SwissFM Geo ricalcola sempre le qualità riproducibili. L'unica indicazione che conserva dal Raccoglitore è il fatto d'arrivo `ORA_INCERTA`, riconosciuto soltanto con `qualita=SUSPECT`, `motivo=ORA_INCERTA` e `ora_fonte=ARRIVO`: può abbassare una lettura altrimenti `VALID` a `SUSPECT` e aggiunge il motivo a `evidence_ref`, senza attenuare un `SUSPECT` o `REJECTED` ricalcolato. I vecchi Raccoglitori privi dei tre campi restano compatibili.
- Ogni archivio del Raccoglitore aggiornato espone un `archivio_id` stabile. Se cambia, SwissFM Geo riparte una sola volta da `dopo=0` con la finestra dell'ultima settimana; una normale pagina vuota non basta ad azzerare il cursore. Alla prima risposta di un Raccoglitore appena aggiornato, con cursore già positivo e identità prima sconosciuta, la stessa finestra viene riletta una volta per prudenza.
- Raccoglitore assente, chiave sbagliata, risposta rotta o troppo grande: stato «non risponde» e nuovi tentativi da 5 a 300 secondi. Banca dati non scrivibile: il giro si ferma senza saltare letture e riprende.
- La frase di stato dice quale sorgente è attiva; indirizzo e testo degli errori solo all'amministratore.

## Prove

| Prova | Esito |
|---|---|
| Compilazione Release dell'intera soluzione (avvisi bloccanti) | pulita |
| Controlli di contratto | 219 superati, 0 falliti (6 nuovi; 20 saltati: Internet o Windows) |
| **I due programmi veri insieme** `tools/test_insieme_v0431.py` (broker amqtt) | 28 superati: SwissFM Geo chiuso mentre arrivano le letture, recupero all'apertura con ora e valore esatti, nessun doppione dopo chiusura e riapertura, arresto e ripartenza del Raccoglitore |
| Raccoglitore da solo `tools/test_raccoglitore_v0431.py` | 108 superati |
| SwissFM Geo con un raccoglitore finto `tools/test_collector_pull_v0431.py` | 48 superati (pagine oltre 1’000 letture, chiave sbagliata, risposte rotte, banca dati bloccata, raccoglitore reinstallato) |
| Telemetria in diretta v0.4.30 · sicurezza dell'API · portafoglio v0.4.29 | 39 · 239 · 66 superati |

Le prove da capo a capo sono state eseguite sul codice finale prima del solo cambio del numero di versione (0.4.30 → 0.4.31); dopo il cambio sono stati rifatti compilazione e controlli di contratto.

## Non provato
- **Windows**: i due eseguibili sono compilati per `win-x64` da Linux e mai avviati; `Avvia_Raccoglitore.cmd` e `data\sensori.cmd` mai eseguiti.
- **Mosquitto e sensori veri**, TLS e password verso il punto di raccolta, il Raccoglitore su un altro computer della rete (ascolto in rete con chiave), https fra SwissFM Geo e Raccoglitore.
- Funzionamento per giorni, disco pieno, pagina del Raccoglitore con tastiera e lettore di schermo (resa solo una volta in Chrome).
- Importazione in SwissFM Geo dei CSV esportati dal Raccoglitore.
- Le prove del browser e dei modelli della v0.4.30 non sono state ripetute: il web non è cambiato.

## Aperti
- Le letture più vecchie di una settimana non vengono recuperate (stessa finestra delle letture in diretta): dopo una chiusura più lunga si usa l'esportazione CSV.
- La stima degli occupanti esiste in entrambi i programmi e non si trasferisce: SwissFM Geo calcola la sua dalle letture di CO₂ recuperate.
- Il Raccoglitore non ha utenti: chi usa il computer vede la pagina. Con una chiave, pagina e dati della pagina rispondono solo a questo computer.
- Restano gli aperti della v0.4.30 (`docs/VERIFICA_V0430.md`): scheda da telefono, doppio ridisegno della sezione.
