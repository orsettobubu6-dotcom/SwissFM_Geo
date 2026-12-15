# B07 · Ripristino con broker vero · R0 REV10

**Natura della prova:** prova di sviluppo in un ambiente non autorizzato. Non è evidenza di gate e non chiude B07.

- Candidato: REV10, impronta sorgenti `da30039a8878edfd52fafb4fcb8cb674e542bb727d747ff07a75932d5e82aad4`
- Ambiente: Linux, Mosquitto 2.0.18 vero, Collector vero (build Release) in modalità ordinaria, QoS 1, sessione persistente
- Sonda: `QA/sonda_ripristino_mqtt.py` (riusa il banco di `QA/sonda_mqtt_ordinaria_rev7.py`)
- Evidenza: `QA/b07_ripristino_rev10/report.json`
- Il kit non è stato toccato: nessuna modifica a `Sorgenti/`.

## Cosa fa ogni scenario

Ogni scenario usa i comandi veri del prodotto: `--copia-sicurezza`, `--verifica-copia`, `--ripristina <copia> --sovrascrivi`.
Dopo il ripristino il Collector viene riavviato davvero e ogni lettura attesa è confrontata una per una con l'archivio.

| Scenario | Cosa succede | Attese | Trovate | Perse | Doppie | Riconsegne DUP |
|---|---|---|---|---|---|---|
| R1 | Copia con il programma acceso, altre 200 letture, kill -9, ripristino, riavvio, rinvio di tutto | 600 | 600 | 0 | 0 | 0 |
| R2 | Letture con ID rimaste in coda al broker durante il ripristino | 450 | 450 | 0 | 0 | 0 |
| R3 | Come R2, senza ID del produttore | 450 | 450 | 0 | 0 | 0 |
| R4 | Letture con ID in volo al kill, riconsegnate con DUP all'archivio ripristinato | 450 | 450 | 0 | 0 | 20 |
| R5 | Come R4, senza ID del produttore | 450 | 450 | 0 | 0 | 20 |

In tutti gli scenari: integrità SQLite `ok`, nessuna lettura estranea, nessuna quarantena, `archivio_meta` con una sola riga.

## Cosa dimostra

- Il ripristino senza `--sovrascrivi` viene rifiutato e l'archivio resta com'era (R1).
- Dopo il ripristino l'archivio contiene esattamente le letture della copia, con una nuova identità di archivio (R1).
- Le letture rinviate che erano già nella copia non vengono doppiate: 150 su 150 riconosciute (R1).
- Ciò che il broker tiene in coda o riconsegna con DUP dopo il ripristino entra una volta sola, con e senza ID (R2–R5).

## Cosa bisogna sapere

**Le letture confermate dopo la copia spariscono con il ripristino.** In R1 erano 200: il Collector le aveva confermate al
broker, quindi il broker non le rimanda. Dopo il ripristino l'archivio ne contiene 300 e non 500. Tornano solo se il
produttore le rinvia (nella prova lo fa, e si arriva a 600). È il comportamento atteso di una copia di sicurezza, ma chi
ripristina deve saperlo: il ripristino riporta l'archivio al momento della copia, e il broker non colma il vuoto.

## Cosa non dimostra

- Solo Linux: su Windows il ripristino non è stato provato con un broker.
- Solo modalità ordinaria; la modalità durevole sperimentale non è coperta.
- Geo non partecipa: «riavvio effettivo» qui è il riavvio del Collector, non la riconciliazione vista da Geo.
- Le riconsegne DUP sono 20 per scenario (la finestra in volo di Mosquitto), non migliaia.
- I messaggi senza ID della prova hanno un'ora e payload tutti diversi: il limite noto (messaggio senza ID identico al
  precedente sullo stesso numero di pacchetto) non è né riprodotto né escluso.
- Nessun ripristino da una copia di una revisione precedente, nessun disco pieno, una sola corsa.

## Come ripeterla

```
cd Sorgenti
dotnet build src/SwissFm.Collector -c Release -p:EnableSourceControlManagerQueries=false
python3 -B ../QA/sonda_ripristino_mqtt.py --root "$PWD" --out <cartella vuota>
```
