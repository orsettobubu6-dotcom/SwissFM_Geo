# Verifica v0.4.39 — Raccoglitore dei sensori: contatori, totali, freschezza, soglie con pausa, grafici

Data: 04.12.2026. Base: v0.4.38. SwissFM Geo non cambia e resta alla v0.4.34. Disegno: `docs/designs/analisi-telemetria.md`, sezione 21 (sei punti approvati dal proprietario il 04.12.2026).

Gli spunti vengono dallo studio di tre progetti aperti (MyEMS, Emoncms, OpenRemote). Sono state prese solo idee: nessun codice dei tre è stato copiato o tradotto (due sono AGPL).

**Mai avviato su Windows. Nessun Mosquitto, nessun contatore vero, nessun TLS.**

## Che cosa cambia

| Punto | Definizione | In breve |
|---|---|---|
| Contatori | `contatore v1` | Consumo = aumento fra due letture valide consecutive. Un calo non aggiunge nulla ed è riferito. Le letture non cambiano mai. |
| Limite fisico | campi `limite_orario_min`, `limite_orario_max` | Un aumento con ritmo orario fuori dai limiti non conta come dato certo: va fra gli esclusi, con il motivo. |
| Totali | `totali v1`, `min-media-max v1` | Giorni e mesi di calendario svizzero, calcolati alla lettura, mai conservati. Sotto il 50 % di copertura: «non calcolabile». |
| Freschezza | `freschezza v1` | Aggiornato, in ritardo, molto in ritardo, fermo, ora nel futuro, mai trasmesso: parola, forma e colore. |
| Soglie | `superamenti v2`, `silenzio v1` | Episodi più vicini della pausa sono un solo evento; «nessuna lettura valida da N minuti» è un evento a sé. Nessuna notifica. |
| Grafici | `riduzione v1` | Al più 500 punti conservando i picchi; la linea si interrompe sui buchi; la pagina dice «Grafico ridotto a N punti su M». |

Esempi con i numeri (azzeramento, buco, salto fuori limite, 29.03.2026 di 23 ore e 25.10.2026 di 25 ore): disegno, sezione 21.

## Limite importante trovato (regola d'arrivo, non toccata)

Dopo un azzeramento o una sostituzione VERA del contatore, la regola d'arrivo della v0.4.30 (codice di SwissFM Geo) segna «da verificare» ogni lettura più bassa dell'ultima valida, e continua finché il contatore non supera il vecchio valore. Per tutto quel tempo, che può durare mesi, il contatore non ha dati certi: il calo e i consumi successivi si vedono solo nel raffronto «tutte le letture». Serve una decisione del proprietario, per esempio un modo per confermare un azzeramento.

## Altri difetti di versioni precedenti trovati

- Il grafico «ultime 24 ore» usava in silenzio solo le 2'000 letture più recenti: con un sensore fitto mostrava solo le ultime ore. Nella pagina è superato; `/api/serie` senza il parametro nuovo è rimasta com'era.
- Il grafico univa con una linea i punti ai due lati di un buco. Ora la linea si interrompe.

## Esiti (Linux, rieseguiti dal coordinatore sul codice finale, una corsa sola per prova)

| Prova | Esito |
|---|---|
| Compilazione Release, `-warnaserror` | 0 avvisi, 0 errori |
| ContractChecks | 331 superati, 0 falliti, 20 saltati |
| `tools/test_analisi_v0439.py` | 107 su 107 |
| `tools/test_uso_v0438.py` | 159 su 159 |
| `tools/test_correzioni_v0437.py` | 11 su 11 |
| `tools/test_uso_v0436.py` | 96 su 96 |
| `tools/test_uso_v0435.py` | 133 su 133 |
| `tools/test_correzioni_v0434.py` | 74 su 74 |
| `tools/test_analisi_v0433.py` | 204 su 204 |
| `tools/test_analisi_v0432.py` | 134 su 134 |
| `tools/test_raccoglitore_v0431.py` | 111 su 111 |
| `tools/browser_raccoglitore_v0434.mjs` | 32 ok |
| `tools/browser_uso_v0435.mjs` | 93 ok |
| `tools/browser_uso_v0436.mjs` | 112 ok |
| `tools/browser_correzioni_v0437.mjs` | 9 ok |
| `tools/browser_uso_v0438.mjs` | 138 ok |
| `tools/browser_analisi_v0439.mjs` | 67 ok (più tre corse a 67 durante lo sviluppo) |

Le prove di SwissFM Geo non sono state rieseguite: il suo codice non è cambiato.

## Controlli esistenti modificati

Numeri di versione; `test_analisi_v0432.py`, «la soglia è descritta»: la risposta ha un campo in più (`pausa_minuti: 0`), gli altri sono uguali.

## Scelte non decise dal proprietario (elenco completo: disegno, 21.9)

1. Contatore = il tipo `CUMULATIVE` che esisteva già; nessun campo nuovo.
2. Buco di un contatore = più di due volte l'intervallo atteso.
3. Un aumento normale appartiene al periodo della seconda lettura. Un aumento su un buco conta nel giorno solo se il buco sta tutto dentro il giorno; se passa la mezzanotte è riferito a parte e conta nel mese. **Il totale del mese può quindi essere diverso dalla somma dei giorni.**
4. Copertura di un contatore = tempo coperto dagli aumenti contati. **Un contatore letto una volta al giorno ha i giorni «non calcolabili» e i mesi calcolabili.**
5. «Aggiornato» entro 2 intervalli (non 3 come proposto), per restare d'accordo con «muto» della copertura.
6. La durata minima di un superamento esisteva già (`durata_minima_minuti`, predefinita 10). Aggiunta solo la pausa.
7. Silenzio contato sulle sole letture valide; predefinito 12 intervalli.
8. Media aritmetica, non pesata sul tempo.
9. Nel grafico ridotto letture valide e «da verificare» sono ridotte insieme: un triangolo «da verificare» può non comparire nel disegno (resta nei dati e nelle tabelle).

## Da migliorare (visto nelle schermate)

Sul telefono la tabella dei totali ha righe molto alte e scorre di lato: si legge male.

## Non provato

Windows; Mosquitto; un contatore vero; i due giorni del cambio dell'ora con il programma vero (solo nei controlli di contratto, con date fisse); archivi grandi (tempi non misurati); oltre 200'000 letture nel grafico.

## Ancora aperto dal proprietario

Azzeramento del contatore (sopra); virgola o punto nella frase «co2 = 812, temperatura = 21,5»; punto di raccolta incluso; SP-R1; numero degli indirizzi oltre il 200°; regole 15.1 e 15.2; file vero di CityEnergyAnalyst; prova su Windows.
