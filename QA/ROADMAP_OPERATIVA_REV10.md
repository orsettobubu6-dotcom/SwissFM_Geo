# SwissFM Geo · Roadmap operativa proposta dopo la R0 REV10

Data: 15.12.2026 · Candidato: R0 REV10, versione 0.4.44.24 DEV, impronta sorgenti `da30039a…aad4`

**Cos'è questo documento.** È la mia proposta di sequenza di lavoro, costruita su ciò che ho misurato in questa sessione.
Non sostituisce la roadmap originale del 05.12.2026 (12 gate, 117 criteri, 12 regressioni E01–E12) né la master roadmap:
i criteri restano quelli. Qui cambiano solo l'ordine operativo, le condizioni di uscita e le decisioni da prendere.
Nessun gate è approvato da questo documento. Non contiene date: non ho dati sulla capacità del gruppo di lavoro.

## 1. La tesi in tre punti

1. **G00 non è più bloccato dal codice.** Su Linux e su Windows non resta nessun FAIL attribuibile al prodotto. Ciò che
   manca è materiale (sorgenti storici, GeoPackage, immagini di riferimento) e un ambiente autorizzato.
2. **Il rischio maggiore oggi è il bersaglio mobile.** Sei revisioni in pochi giorni, ognuna con impronta nuova: ogni
   prova vale per una sola di esse. La REV10 ha cambiato solo documenti e ha comunque azzerato le evidenze.
3. **Alcune decisioni del titolare bloccano più lavoro di qualsiasi difetto.** Sono elencate al §6, in ordine di effetto.

## 2. Dove siamo, criterio per criterio (G00)

«Provato in sviluppo» vuol dire: eseguito da me su questa impronta, con log conservati in `QA/`, in un ambiente non autorizzato.

| Criterio | Stato misurato sulla REV10 | Cosa manca per chiuderlo |
|---|---|---|
| C01 impronte e manifesto | Provato in sviluppo; stessa impronta su Linux e Windows | Ripetizione in CI autorizzata |
| C02 build Release Windows e Linux | Provato in sviluppo, senza avvisi | Ripetizione in CI autorizzata |
| C03 suite SQL | Superate nella sequenza Linux | Ripetizione in CI autorizzata |
| C04 controlli di contratto | 524 superati, 0 falliti, 21 saltati, su entrambi i sistemi | **20 dei 21 salti sono critici:** serve il GeoPackage |
| C05 intermittenza `totali.csv` | Non affrontata in modo mirato; mai comparsa nelle mie corse | Prova mirata con istantanea fissa |
| C06 avvio del Collector pubblicato | Provato in sviluppo su entrambi i sistemi | Ripetizione in CI autorizzata; installatore |
| C07 browser e API | Linux 10 copioni su 11, Windows 9 su 11; nessun difetto del prodotto | Immagini di riferimento; attese valide solo su Linux |
| C08 copia e ripristino | Sonda B07: 5 scenari su 5 su entrambi i sistemi, confronto lettura per lettura | L'impronta logica v1 non copre lo stato delle consegne MQTT |

Richieste aggiuntive della master roadmap per R0:

| Richiesta | Stato | Cosa manca |
|---|---|---|
| 54 passi della baseline | Linux: 47 superati, 2 falliti, 5 non eseguiti | I 2 falliti sono il passo visivo e il finale che ne dipende |
| Parità con la 0.4.43.3 e archivi 0.4.41–0.4.43.2 | Non eseguita (5 passi) | I sorgenti di quelle versioni |
| Suite storiche su Windows | 14 superate, 16 fallite, 5 non eseguite (misura sul codice REV9, identico) | 13 suite sono scritte per Linux; 2 da analizzare |
| Mosquitto vero (B05–B07) | 13 scenari su 13 su entrambi i sistemi, 19'170 letture, 0 perse, 0 doppie | Ripetizione in laboratorio; casi non coperti al §4 |

## 3. Sequenza proposta

### Fase A · Fermare il bersaglio

- Dichiarare la REV10 candidato unico. Nessuna modifica a `Sorgenti/` finché la Fase B non è chiusa.
- Ogni difetto trovato nel frattempo va in un elenco, non in una revisione.
- **Proposta di regola nuova:** calcolare un'impronta separata per i documenti. Oggi correggere un changelog cambia
  l'impronta dei sorgenti e invalida build e prove che non sono cambiate di un byte.

Uscita: impronta del candidato scritta in un solo posto e accettata dal titolare.

### Fase B · Chiudere G00 senza toccare il codice

In ordine di effetto:

1. **GeoPackage del titolare** → sblocca i 20 controlli critici saltati (C04). È il singolo materiale che pesa di più.
2. **Sorgenti 0.4.41–0.4.43.2** → sblocca i 5 passi non eseguiti e la parità con la 0.4.43.3.
3. **Passo visivo sul banco di riferimento** (Chromium 156, caratteri Debian 13, profilo `linux156`) → chiude i 2 FAIL di Linux.
4. **CI autorizzata.** I flussi che ho messo alla radice del repository eseguono già tutto su Windows; il titolare può
   autorizzarli così come sono o indicarne un altro. Va deciso anche come trattare gli oggetti Git SHA-256, che gli
   strumenti standard di GitHub non leggono.
5. **Prova mirata dell'intermittenza `totali.csv`** (C05): è l'unico criterio di G00 su cui non ho nessuna misura.

Uscita: gli 8 criteri di G00 con evidenza da CI autorizzata sulla stessa impronta.

### Fase C · Una sola revisione di correzione, poi di nuovo fermi

Tutto ciò che richiede di toccare il kit va raccolto in una revisione sola, eseguita una volta:

- suite storiche: marcare ciascuna «Linux e Windows» oppure «solo Linux», invece di lasciarle fallire su Windows;
- le due suite degli strumenti che su Windows falliscono senza una causa nota;
- il caso SP-5 su Windows, che oggi non è più esercitato;
- le decisioni del §6 che cambiano il prodotto (ricevute, messaggi senza ID, impronta logica v2).

Uscita: G00 ripetuto per intero sulla nuova impronta, su entrambi i sistemi, in CI autorizzata.

### Fase D · G02 prima di G01 nel lavoro, non nei gate

Il grafo dei gate resta G00 → G01 → G02. Ma il lavoro su G02 è molto più avanti di quello su G01, e conviene finirlo
mentre le prove sono fresche:

| Criterio G02 | Stato | Cosa resta |
|---|---|---|
| C02 conferma dopo la scrittura | Fatto dalla REV5, provato con Mosquitto | Laboratorio |
| C03 crash prima e dopo la scrittura | Provato con kill sotto carico | Laboratorio |
| C04 duplicati | Provato offline e con riconsegne vere | Il limite noto del messaggio senza ID |
| C05 disco pieno, archivio bloccato | Archivio bloccato: solo 12 s. Disco pieno: **mai provato** | Prova con disco pieno vero e blocco lungo |
| C09 copia coerente e ripristino | Provato (B07) | Impronta logica v2 |
| C01 spool durevole | **Da decidere**, vedi sotto | — |
| C06, C07, C08, C10 | Non toccati da me | Tutto |

**Sullo spool (C01).** Dalla REV5 il Collector conferma un messaggio solo dopo averlo scritto: ciò che non è confermato
resta nel broker. Nelle mie prove questo è bastato per non perdere nulla, senza spool. La modalità durevole
sperimentale, nelle misure riportate dalla master roadmap, perdeva più della modalità ordinaria. La mia proposta è
scrivere una decisione di architettura che dica se C01 si considera soddisfatto dal broker come deposito, oppure se lo
spool resta richiesto per le sorgenti che non hanno un broker (Modbus, M-Bus, BACnet). È una lettura mia: decide il titolare.

### Fase E · G01 e G03 in parallelo, poi il resto come da master roadmap

Non ho misure su questi gate, quindi non propongo cambi d'ordine. Tre raccomandazioni che vengono da ciò che ho visto:

- **Windows dal primo giorno.** Alla prima corsa su Windows sono usciti sei controlli falliti che su Linux non si
  vedevano, uno dei quali era un difetto del prodotto. Ogni lavoro nuovo va provato su entrambi i sistemi prima di contarlo.
- **Prova lunga anticipata.** I 7 giorni di funzionamento continuo sono previsti in G11. Conviene farne una prima già
  dopo la Fase C, come prova di sviluppo: con 10 sensori al minuto il registro delle ricevute si riempie in circa 7
  giorni, cioè esattamente alla fine della prova.
- **Sicurezza (B08) subito dopo G00,** come già previsto: è il primo lavoro funzionale che la baseline sblocca.

## 4. Cosa le prove fatte non coprono

- Disco pieno, TLS e credenziali del broker, durata di più giorni.
- Il messaggio senza ID identico al precedente sullo stesso numero di pacchetto: né riprodotto né escluso.
- Geo durante un ripristino del Collector.
- Il programma installato: tutte le prove su Windows avviano i programmi con `dotnet`, non dall'installatore.
- Qualsiasi dispositivo reale e qualsiasi dato reale: solo dati di prova.

## 5. Cosa propongo di non fare

- Non adottare un analizzatore di stile sull'intero codice prima di G00: 115'000 avvisi di impaginazione, nessun difetto.
- Non portare nel prodotto la scansione dei processi di PowerToys: il controllo già inserito nella REV8 basta.
- Non riscrivere le suite storiche per farle passare su Windows: marcarle è sufficiente e non cambia le asserzioni.
- Non produrre un'altra revisione per un solo ritocco.

## 6. Decisioni del titolare, in ordine di effetto

| # | Decisione | Cosa blocca | La mia raccomandazione |
|---|---|---|---|
| 1 | Quale CI è «autorizzata» | Tutto G00: oggi ogni prova è di sviluppo | Autorizzare i flussi alla radice del repository |
| 2 | Conservazione delle ricevute MQTT | La prova lunga; l'uso reale oltre 7 giorni | Scadenza per età, più lunga della sessione del broker |
| 3 | Messaggi QoS 1 senza ID del produttore | La chiusura di B06 | Accettarli solo se portano un'ora; dichiarare il limite |
| 4 | Impronta logica v2 con lo stato delle consegne | G00-C08 e G02-C09 | Includerlo |
| 5 | Spool durevole o broker come deposito | G02-C01 | Broker per MQTT; spool solo per i protocolli senza broker |
| 6 | Suite storiche valide solo su Linux | Windows in G00 | Marcarle, senza cambiare le asserzioni |
| 7 | Immagini di riferimento per Windows | Il passo visivo su Windows | Crearle sul banco, una volta, a candidato fermo |
| 8 | Impronta separata per i documenti | Evita di azzerare le evidenze per un changelog | Adottarla |

## 7. Limiti di questa proposta

- Viene da una sessione di lavoro su un solo candidato, in ambienti non autorizzati.
- Sui gate da G01 in poi, tranne G02, non ho nessuna misura: lì mi limito a seguire la master roadmap.
- Le raccomandazioni del §6 sono opinioni tecniche; nessuna è stata provata come alternativa.

## 8. Stato dopo l'esecuzione (R0 REV11, 15.12.2026)

Eseguito con cinque agenti in parallelo e una revisione unica. Esiti in `QA/ESITO_REV11.md`.

| Fase | Stato | Cosa resta |
|---|---|---|
| A · fermare il bersaglio | Fatto in parte: il candidato ora è la REV11 | L'accettazione del titolare |
| B · chiudere G00 senza codice | Fatta la sola prova di `totali.csv` (60 confronti identici su 60) | GeoPackage, sorgenti storici, passo visivo sul banco, CI autorizzata |
| C · revisione unica | Fatta: REV11 | L'elenco dei 7 difetti noti in `QA/ESITO_REV11.md` |
| D · lavoro su G02 | Disco pieno vero e blocco lungo provati su Linux; ricevute con scadenza; copia che copre lo stato delle consegne | Decisione sullo spool (ADR 0007, proposta); G02-C06, C07, C08, C10 non toccati |
| E · G01, G03 e seguenti | Non iniziata | Tutto: servono contratti, dati e dispositivi reali |

Decisioni del §6: le raccomandazioni 2, 4, 6 e 8 sono state applicate nella REV11. La 3 è stata applicata in forma diversa: i
messaggi senza ID restano accettati e il limite è reso visibile, perché rifiutarli avrebbe rotto la compatibilità con la
0.4.43.3. La 5 è solo proposta. La 1 e la 7 restano del titolare.
