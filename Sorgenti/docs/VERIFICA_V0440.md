# Verifica v0.4.40 — Raccoglitore dei sensori: grafici in tempo reale, curva del modello, sensori di prova

Data: 04.12.2026. Base: v0.4.39. SwissFM Geo non cambia e resta alla v0.4.34. Disegno: `docs/designs/analisi-telemetria.md`, sezione 22. Richiesta del proprietario del 04.12.2026: capire in tempo reale sui grafici, con dati di simulazione; scelte sue: tutti i sensori insieme; sensori finti rimovibili E curva del modello.

**Mai avviato su Windows. Nessun Mosquitto, nessun sensore vero. Nessun file prodotto davvero da EnergyPlus/OpenStudio o da CityEnergyAnalyst (solo file costruiti in quei formati).**

## Che cosa cambia

1. **Vista «Grafici».** Un grafico piccolo per sensore, stesso asse del tempo (15 minuti, 1 ora, 6 ore, 24 ore, 7 giorni). Si aggiorna da sola ogni 5 secondi, chiedendo solo le letture nuove; «Ferma l'aggiornamento» / «Riprendi». Il nome di un sensore ingrandisce il suo grafico: valore sotto il puntatore o le frecce, minimo, media, massimo, copertura, tabella dei punti. Un contatore è disegnato come consumo all'ora, non come indice che sale.
2. **Curva del modello.** Per un sensore con un modello: «Previsto dal modello (anno tipo)», a gradini orari e a tratti corti, con legenda, famiglia «raffronto». Non cambia qualità né dati certi. Il Raccoglitore legge ora anche i file orari di EnergyPlus/OpenStudio (ora di fine intervallo riportata all'inizio; unità dal nome della colonna convertite in kWh).
3. **Sensori di prova (finti).** «Prova con sensori finti» fa partire quattro sensori le cui letture sono generate dal programma (CO₂, temperatura, potenza, contatore di energia con il suo modello), senza punto di raccolta. «Togli i sensori finti» li elimina e cancella le loro letture.
4. **Totali sul telefono.** A 390 px ogni riga è una scheda: nulla scorre di lato.

## Come sono tenuti separati i dati inventati

- File a parte accanto a `sensori.json`: `prova.json`, `prova.sqlite`, `prova_modello.csv`. `sensori.json` e l'archivio vero non vengono mai toccati (provato: identici byte per byte prima, durante e dopo).
- Avviso fisso «DATI INVENTATI: sensori di prova attivi» in ogni vista; «(finto)» nel nome e segno «finto» accanto.
- `GET /api/letture` (quella che legge SwissFM Geo) non li restituisce mai. Le altre letture `/api/*` li danno solo se chiesti con `finti=si`. Rapporto ed esportazione li escludono; c'è un rapporto a parte, marcato.
- I codici che cominciano con `PROVA-` sono riservati: **una configurazione esistente con un codice simile viene ora rifiutata all'avvio.**
- Avvio e rimozione non lasciano righe nel registro delle modifiche (che sta nell'archivio vero).

## Misure

- Dal primissimo avvio ai grafici in movimento con i sensori finti: **1 azione** (un Invio sul pulsante; da tastiera 14 Tab per arrivarci). Dopo la prova il coordinatore ha aggiunto, sotto i tre passi, il pulsante «Vai a «Prova con sensori finti»», perché il riquadro stava solo in fondo alla pagina: con quello sono 2 Invio. Il pulsante è stato provato a mano in Chrome a 390 px (porta il fuoco sul pulsante d'avvio, visibile; nessun errore in console); non ha ancora un controllo suo nelle prove.
- 12 sensori × 7 giorni (120'960 letture), tempi visti dal cliente sulla stessa macchina: primo disegno circa 0,2 s (massimo visto 0,4 s), 82 kB; un aggiornamento 6–12 ms, 3–5 kB.

## Esiti (Linux, rieseguiti dal coordinatore)

| Prova | Esito |
|---|---|
| Compilazione Release, `-warnaserror` | 0 avvisi, 0 errori |
| ContractChecks | 345 superati, 0 falliti, 20 saltati |
| `tools/test_grafici_v0440.py` | 165 su 165 |
| `tools/test_analisi_v0439.py` | 107 su 107 * |
| `tools/test_uso_v0438.py` | 159 su 159 |
| `tools/test_correzioni_v0437.py` | 11 su 11 * |
| `tools/test_uso_v0436.py` | 96 su 96 * |
| `tools/test_uso_v0435.py` | 133 su 133 * |
| `tools/test_correzioni_v0434.py` | 74 su 74 * |
| `tools/test_analisi_v0433.py` | 204 su 204 * |
| `tools/test_analisi_v0432.py` | 134 su 134 * |
| `tools/test_raccoglitore_v0431.py` | 111 su 111 * |
| `tools/browser_grafici_v0440.mjs` | 90 ok (più tre corse a 90 durante lo sviluppo) |
| `tools/browser_analisi_v0439.mjs` | 67 ok |
| `tools/browser_uso_v0438.mjs` | 138 ok |
| `tools/browser_correzioni_v0437.mjs` | 9 ok |
| `tools/browser_uso_v0436.mjs` | 112 ok |
| `tools/browser_uso_v0435.mjs` | 93 ok |
| `tools/browser_raccoglitore_v0434.mjs` | 32 ok |

\* eseguite prima dell'ultima modifica (il pulsante sotto i tre passi: solo `impostazioni.js` e `impostazioni.css`); dopo di essa sono state rieseguite la compilazione, i controlli di contratto, tutte le prove nel browser e le due prove che toccano quella parte.

Le prove di SwissFM Geo non sono state rieseguite: il suo codice non è cambiato.

## Controlli esistenti modificati

Numeri di versione; le rotte di scrittura sono 10 (le prime otto come prima); le viste sono 6; una riga attesa in `V0438Checks1` (la regola di ciò che sta in alto conta veri e finti, ma non cambia); in `test_analisi_v0433.py` la descrizione del modello ha tre campi in più.

## Scelte non decise dal proprietario (elenco completo: disegno, 22.9)

1. Aggiornamento ogni 5 secondi con richieste ripetute.
2. La vista si apre sul periodo di 1 ora.
3. La curva del modello è disegnata solo se il modello ha un solo sensore; negli altri casi una nota rimanda a «Misurato e previsto».
4. Un file di EnergyPlus deve coprire l'anno intero (8'760 ore), come quello di CityEnergyAnalyst.
5. Quattro sensori finti con una lettura ogni 5 secondi (contatore: una al minuto), più le ultime 24 ore generate all'avvio.
6. I sensori finti contengono apposta quattro stranezze al giorno (un superamento di CO₂, una lettura «da verificare», una «rifiutata», un buco di 20 minuti) perché le viste di qualità abbiano qualcosa da mostrare.
7. Dopo un riavvio i sensori finti ripartono; il tempo a programma spento resta un buco.

## Da sapere

- Nei periodi di 15 minuti e 1 ora la differenza dal modello dice quasi sempre «non calcolabile»: il modello è orario.
- I sensori finti lasciati accesi scrivono circa 53'000 letture al giorno nel file di prova, senza limite automatico.

## Non provato

Windows, in particolare la cancellazione dei file di prova mentre una richiesta li sta leggendo; un file vero di EnergyPlus/OpenStudio; lettore di schermo; browser diversi da Chrome; sensori finti accesi per giorni.

## Ancora aperto dal proprietario

Azzeramento vero di un contatore (regola d'arrivo); virgola o punto in «co2 = 812, temperatura = 21,5»; punto di raccolta incluso; SP-R1; numero degli indirizzi oltre il 200°; regole 15.1 e 15.2; prova su Windows.
