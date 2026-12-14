# Verifica v0.4.36 — Raccoglitore dei sensori, «Uso semplice, secondo giro»

Data: 02.12.2026. Base: v0.4.35 (sui sorgenti v0.4.34 corretti del proprietario). SwissFM Geo non cambia e resta alla v0.4.34. Disegno: `docs/designs/analisi-telemetria.md`, sezione 18 (dieci punti approvati dal proprietario il 02.12.2026).

**Mai avviato su Windows. Nessun Mosquitto, nessun sensore vero. Confronto mai provato con un file prodotto da CityEnergyAnalyst.**

## Che cosa cambia

1. «Ascolta tutto per 30 secondi»: elenco degli indirizzi che trasmettono, se ne sceglie uno. Non scrive nulla; al massimo 200 indirizzi; solo da questo computer.
2. Punto di raccolta proposto `localhost` e `1883`; un solo pulsante «Prova e salva» (se la prova non riesce: «Salva lo stesso»).
3. Passi: «3 · Prima lettura: in attesa / arrivata»; cerchio vuoto per «da fare», triangolo solo per i guasti; aperto solo il passo in corso.
4. In «Adesso» il motivo accanto a «da verificare» («ora incerta: arrivata subito dopo il collegamento; le prossime saranno valide»).
5. Se su questo computer nessun punto di raccolta risponde, la frase lo dice e nomina Mosquitto.
6. Con una sola lettura, al posto del grafico: «Una sola lettura: il grafico compare dalla seconda.»

## Difetto trovato nella v0.4.35 e corretto

I «Primi passi» restavano a schermo con «2 · Primo sensore: da fare» anche con sensori già configurati: una regola CSS vinceva sull'attributo `hidden` e lo stato dei passi 2 e 3 era fisso nel codice della pagina. Ora i passi sono decisi in un solo posto, dal programma.

## Misure

- Dal primo avvio alla prima lettura: **7 azioni** nella prova (5 Invio, 2 campi; la prova deve cambiare la porta). Con la porta 1883 già proposta: 6 (derivato, non eseguito). v0.4.35: 9 / 8.
- Telefono (390 px), posizione del primo campo al primo avvio: da 1176 px a 829 px.

## Esiti (Linux, rieseguiti dopo l'ultima modifica)

| Prova | Esito |
|---|---|
| Compilazione Release, `-warnaserror` | 0 avvisi, 0 errori |
| ContractChecks | 301 superati, 0 falliti, 20 saltati |
| `tools/test_uso_v0436.py` | 96 su 96 |
| `tools/test_uso_v0435.py` | 133 su 133 |
| `tools/test_correzioni_v0434.py` | 74 su 74 |
| `tools/test_analisi_v0433.py` | 204 su 204 |
| `tools/test_analisi_v0432.py` | 134 su 134 |
| `tools/test_raccoglitore_v0431.py` | 111 su 111 |
| `tools/browser_raccoglitore_v0434.mjs` | 32 ok |
| `tools/browser_uso_v0435.mjs` (adattato) | 93 ok |
| `tools/browser_uso_v0436.mjs` | 112 ok |

Le prove di SwissFM Geo non sono state rieseguite: il suo codice non è cambiato dalla v0.4.35 (rilievo sulla soglia dei 15 s: `docs/VERIFICA_V0435.md`).

## Controlli esistenti modificati

Numero di versione nelle prove; `browser_uso_v0435.mjs` adattato al pulsante unico, al campo già riempito e alla frase per una sola lettura; `test_uso_v0435.py` alla nuova frase per la porta chiusa su questo computer; `test_analisi_v0433.py` cerca le parole dei motivi dove ora stanno (`pagina.js`). Elenco completo: `docs/RACCOGLITORE_V0431.md`, «v0.4.36».

## Scelte non decise dal proprietario (da confermare)

- I «Primi passi» restano finché arriva la prima LETTURA, non il primo sensore.
- «Ascolta tutto» dura sempre 30 secondi interi e ignora gli indirizzi di sistema (`$…`) e quelli non validi per un sensore.
- Il programma propone anche che cosa misura il sensore dal nome del valore (co2, temp, umid, kw, kwh); si può cambiare.
- Lo stato (`/api/stato`) ha due campi in più (`ultima.motivo`, `primi_passi`). `GET /api/letture` non cambia.

## Non provato

Windows; Mosquitto vero (permessi sull'ascolto di tutti gli indirizzi, `$SYS`, molto traffico); porta 1883 vera; TLS; lettore di schermo; browser diversi da Chrome.

## Ancora aperto dal proprietario

Regole 15.1 e 15.2; soglia dei 15 s nella prova di lettura di SwissFM Geo; file vero di CityEnergyAnalyst; prova su Windows.
