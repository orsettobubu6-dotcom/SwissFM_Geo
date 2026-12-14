# Verifica geografica e catastale — v0.4.4.2

Eseguita il 21.11.2026 su Linux x64 (.NET SDK 10, Node 22, Chrome). Regola verificata ovunque: **un risultato corretto oppure un errore esplicito, mai un dato inventato**.
I casi di riferimento sono in `tests/SwissFm.ContractChecks/GeoReferenceChecks.cs` (17 controlli, senza rete: il registro federale è sostituito da risposte programmate).

## 1. LV95 ↔ WGS84

Riferimento: 14 punti calcolati dal servizio REFRAME di swisstopo (origine di Berna, Mendrisio, Chiasso, Lugano, Bellinzona, Airolo, Ginevra, Müstair, Sciaffusa, Basilea, Zermatt, St. Moritz, i due angoli del Paese).

| | v0.4.4.1 (polinomio approssimato) | v0.4.4.2 (formule rigorose swisstopo) |
|---|---|---|
| Scarto massimo LV95 → WGS84 | 2,29 m (Ginevra) | 1,5 cm |
| Scarto massimo WGS84 → LV95 | 0,84 m | 1,6 cm |
| Andata e ritorno, griglia di 25 km su tutta la Svizzera | 4,6 m | 1,3 mm |

**Difetto corretto**: la conversione sbagliava fino a 2,3 m. Ora usa la proiezione cilindrica obliqua su Bessel 1841 e la traslazione CH1903+ → WGS84 (674.374 / 15.056 / 405.346 m).
La quota non è nota al programma e vale 0: l'effetto sulla posizione è inferiore a 2 cm. Soglia dei controlli: 5 cm.

## 2. Inserimento di coordinate

Accettate, con lo stesso risultato: `2720113.5 1081027.25`, con apostrofi delle migliaia, con virgola decimale, con prefisso `LV95` o `EPSG:2056`; WGS84 nei due ordini, con l'ordine dichiarato nella risposta.
Rifiutate con una frase (22 casi): testo vuoto, un solo numero, tre numeri, lettere, E e N scambiati, LV03, fuori dalla Svizzera (Parigi, Roma, 0/0), valori negativi, coppie ambigue (8.98 8.98), NaN, infinito, 200 cifre.

## 3. EGID

- EGID 0, negativo o di oltre 10 cifre: rifiutato senza interrogare il registro.
- EGID assente dal registro: «non trovato» (404), distinto da «registro non raggiungibile» (503).
- Righe di altri EGID nella risposta: ignorate.
- Ricerca: 5 o più cifre, oppure «EGID 2001», sono un EGID; 4 cifre sono un NPA; 11 cifre non sono un EGID.

## 4. Edifici duplicati

- Più ingressi dello stesso EGID = un edificio; il nome viene dall'indirizzo ufficiale, in qualsiasi posizione sia nella risposta; righe ripetute contate una volta.
- Nella banca dati un EGID è una riga sola: aggiunto a un secondo portafoglio riusa la stessa riga e **conserva le coordinate della prima lettura**; nello stesso portafoglio la seconda aggiunta è rifiutata.

## 5. Geometrie e attributi anomali

| Caso | Comportamento |
|---|---|
| Punto dell'edificio assente, zero, scambiato, in LV03 | si usa il punto dell'ingresso, **dichiarato come tale** nella scheda e all'aggiunta |
| Nessun punto utilizzabile | nessuna posizione: niente coordinate salvate, niente collegamento alla mappa, avviso all'aggiunta |
| Coordinate fuori dalla Svizzera | scartate, mai corrette |
| Anno 0 o 9999, superficie negativa o non numerica, data impossibile, NPA non numerico | campo vuoto |
| Numero di abitazioni sconosciuto | «n.d.», non 0; il dettaglio delle abitazioni è dichiarato «non richiesto» |
| Riga con il solo EGID | edificio senza altri dati; l'aggiunta è rifiutata perché manca il Comune |

**Difetti corretti**: la località postale era mostrata come Comune (Rancate per un edificio del Comune di Mendrisio); «#» compariva nel nome della via quando manca il numero civico;
le abitazioni sconosciute erano mostrate come 0; il punto dell'ingresso era presentato come punto dell'edificio.

## 6. Servizi federali non disponibili

14 guasti simulati (connessione rifiutata, nome non risolto, nessuna risposta, HTTP 500/503/429/404, pagina HTML, corpo vuoto, JSON troncato, JSON senza `results`, `results` non lista, lista al posto dell'oggetto, risposta oltre 512 kB):
ognuno produce un errore con frase (503 non raggiungibile, 502 risposta non utilizzabile), **mai «non trovato» e mai dati**; l'errore non resta in memoria e la richiesta successiva riesce.
La sedicesima richiesta in un minuto è rifiutata localmente (429) senza contattare il registro; le risposte già lette non vengono richieste di nuovo.

Prova con il programma avviato e il registro irraggiungibile: ricerca, edificio, scheda, dati REA e aggiunta al portafoglio rispondono 503 «Registro federale non raggiungibile: controllare la connessione a internet»; nessun edificio viene aggiunto; la conversione di coordinate continua a funzionare.

**Difetto corretto**: una risposta federale senza elenco di risultati (pagina di manutenzione in JSON) era letta come «nessun edificio».

## Esito delle prove

| Prova | Esito |
|---|---|
| `dotnet build -warnaserror` | 0 errori, 0 avvisi |
| Controlli di contratto (41 precedenti + 17 nuovi) | 58 superati, 0 falliti, 20 saltati (richiedono il GeoPackage) |
| Prove funzionali sul programma avviato | 96 su 96 |
| Registro online, contro il servizio federale reale | 34 su 34 |
| Utenti e quattro occhi | 29 su 29 |
| Prove SQL | 23 / 16 / OK |
| Modelli dell'interfaccia (`tools/test_*.mjs`) | 19 su 19 |
| Browser: ricerca «Via ai Grotti Rancate», «EGID 11158706», scheda | senza «#», «località Rancate», abitazioni «n.d.», punto sull'edificio |

## Non verificato

- **Archivio locale (GeoPackage)**: i 20 controlli saltati e `GeoCatalogue`/`GeoSearchService` sui dati reali; qui il file non c'è. La conversione corretta vale anche lì; in quel percorso un guasto federale dà ora 502 con frase.
- **Windows**: l'eseguibile è compilato ma mai avviato (invariato dalla v0.4.4.1).
- Sagome catastali: il programma mostra il punto del registro, non il perimetro.
- Edifici già salvati con versioni precedenti conservano latitudine e longitudine calcolate allora (fino a 2,3 m di scarto sulla mappa); le coordinate LV95 salvate sono quelle esatte del registro.
- Nota fuori tema: `--bootstrap-admin` senza banca dati mostra «SQLite Error 14» invece di una frase (l'ordine corretto è `1_Primo_avvio.cmd`).
