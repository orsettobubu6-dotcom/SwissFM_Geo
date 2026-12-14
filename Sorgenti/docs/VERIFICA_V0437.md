# Verifica v0.4.37 — Raccoglitore dei sensori, correzioni dopo la revisione del 03.12.2026

Data: 03.12.2026. Base: v0.4.36 (zip dei sorgenti con SHA-256 `e3851b28…ded07`, lo stesso esaminato dalla revisione). SwissFM Geo non cambia e resta alla v0.4.34.

**Mai avviato su Windows. Nessun Mosquitto, nessun sensore vero, nessun TLS. Confronto mai provato con un file prodotto da CityEnergyAnalyst.**

## Rilievi della revisione

| Rilievo | Gravità | Esito |
|---|---|---|
| SP-1 · i 30 secondi non comprendevano il collegamento | medio | corretto |
| SP-2 · «Prova e salva» poteva salvare valori diversi da quelli provati | medio | corretto |
| SP-3 · dopo 200 indirizzi un indirizzo non valido era contato come «altro» | basso | corretto |
| ST-R1 · `catch (IOException){}` nella pulizia di due controlli | basso, residuo | corretto (messaggio su stderr) |
| SP-R1 · firma di `IngestReading` non compatibile a livello binario | basso, residuo | NON toccato: è codice di SwissFM Geo, decide il proprietario |
| Numero degli indirizzi oltre il 200° | domanda | NON realizzato: decide il proprietario (disegno, sezione 19) |
| 13 nuovi `SW003` di Slopwatch | nota | non toccati: la revisione non li classifica come difetti |

## Misure

- CONNACK ritardato di 2,5 s: «Ascolta tutto» 30,04 s e «Prova» dell'indirizzo 30,01 s in tutto (la revisione aveva misurato 32,57 s sulla v0.4.36). Con un messaggio in arrivo «Prova» risponde ancora subito.
- Porta cambiata da 18885 a 18886 mentre la prova è in corso: alla rotta del salvataggio e nel file va 18885; il campo torna a 18885; il programma si collega.
- 200 indirizzi validi più 11 forme non utilizzabili: `indirizzi=200`, `altri=false`, `ignorati=11`.

La prova nel browser di SP-2 non è stata eseguita sul codice di prima: il «prima» è la riproduzione della revisione.

## Esiti (Linux, rieseguiti dopo l'ultima modifica)

| Prova | Esito |
|---|---|
| Compilazione Release, `-warnaserror` | 0 avvisi, 0 errori |
| ContractChecks | 305 superati, 0 falliti, 20 saltati |
| `tools/test_correzioni_v0437.py` | 11 su 11 |
| `tools/browser_correzioni_v0437.mjs` | 9 ok |
| `tools/test_uso_v0436.py` | 96 su 96 |
| `tools/test_uso_v0435.py` | 133 su 133 |
| `tools/test_correzioni_v0434.py` | 74 su 74 |
| `tools/test_analisi_v0433.py` | 204 su 204 |
| `tools/test_analisi_v0432.py` | 134 su 134 |
| `tools/test_raccoglitore_v0431.py` | 111 su 111 |
| `tools/browser_raccoglitore_v0434.mjs` | 32 ok |
| `tools/browser_uso_v0435.mjs` | 93 ok |
| `tools/browser_uso_v0436.mjs` | 112 ok |

Le prove di SwissFM Geo non sono state rieseguite: il suo codice non è cambiato. Nota sulla soglia dei 15 s di `test_collector_pull_v0431.py` (`docs/VERIFICA_V0435.md`): nella revisione del proprietario la prova dà 49 su 49, quindi il rilievo riguarda la velocità della macchina di prova usata qui, non il programma.

## Non provato

Windows; Mosquitto vero; porta 1883 vera; TLS; lettore di schermo; browser diversi da Chrome; un punto di raccolta che ritarda il collegamento oltre i 10 secondi insieme a messaggi in arrivo.

## Ancora aperto dal proprietario

SP-R1; numero degli indirizzi oltre il 200°; regole 15.1 e 15.2; file vero di CityEnergyAnalyst; prova su Windows.
