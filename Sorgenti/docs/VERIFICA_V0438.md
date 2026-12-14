# Verifica v0.4.38 — Raccoglitore dei sensori, «Uso semplice, terzo giro»

Data: 04.12.2026. Base: v0.4.37. SwissFM Geo non cambia e resta alla v0.4.34. Disegno: `docs/designs/analisi-telemetria.md`, sezione 20 (dieci punti approvati dal proprietario il 04.12.2026).

**Mai avviato su Windows: vale soprattutto per «Avvia con Windows», che qui è provato solo su una cartella temporanea e con risposte simulate. Nessun Mosquitto, nessun sensore vero, nessun TLS.**

## Che cosa cambia

1. «Registra entrambi» / «Registra tutti e N»: da un messaggio con più numeri, un sensore per numero in un solo salvataggio (al massimo 8; tutti o nessuno; una copia del file, una riga nel registro delle modifiche).
2. Passo 2 nell'ordine indirizzo, valore, nome; il nome è proposto. «Ascolta tutto per 30 secondi» è il pulsante principale, l'altro si chiama «Prova questo indirizzo».
3. Risultato in parole: «Il sensore manda 2 numeri: co2 = 812, temperatura = 21,5. Quale registrare?»; il messaggio grezzo sta sotto «Dettagli».
4. Primo avvio: solo titolo e «Primi passi» finché non c'è un sensore; un guasto del collegamento resta sempre visibile.
5. Telefono: le viste su una riga che scorre di lato.
6. Guasti: prima una frase corta, poi «Cosa fare» con la spiegazione intera.
7. «Adesso»: «Persone presenti» solo dove è configurata; il motivo della qualità su una riga sua.
8. «Avvia con Windows» nelle Impostazioni (solo su Windows); i due file `.cmd` restano.

## Misure (prova nel browser, solo tastiera)

- Dal primo avvio a DUE sensori (CO₂ e temperatura dallo stesso messaggio) con la prima lettura visibile: **6 azioni** (5 Invio, 1 campo: la porta di prova). Con la porta 1883 già proposta: 5 (derivato). v0.4.37: 14 (misurato sulla v0.4.37 prima delle modifiche).
- Telefono (390 px), posizione del primo campo al primo avvio: da 829 px a 376 px. Riga delle viste: da 148 px a 55 px.

## Esiti (Linux, rieseguiti dal coordinatore dopo l'ultima modifica)

| Prova | Esito |
|---|---|
| Compilazione Release, `-warnaserror` | 0 avvisi, 0 errori |
| ContractChecks | 316 superati, 0 falliti, 20 saltati |
| `tools/test_uso_v0438.py` | 159 su 159 |
| `tools/test_correzioni_v0437.py` | 11 su 11 |
| `tools/test_uso_v0436.py` | 96 su 96 |
| `tools/test_uso_v0435.py` | 133 su 133 |
| `tools/test_correzioni_v0434.py` | 74 su 74 |
| `tools/test_analisi_v0433.py` | 204 su 204 |
| `tools/test_analisi_v0432.py` | 134 su 134 |
| `tools/test_raccoglitore_v0431.py` | 111 su 111 |
| `tools/browser_raccoglitore_v0434.mjs` | 32 ok |
| `tools/browser_uso_v0435.mjs` (adattato) | 93 ok |
| `tools/browser_uso_v0436.mjs` (adattato) | 112 ok |
| `tools/browser_correzioni_v0437.mjs` | 9 ok |
| `tools/browser_uso_v0438.mjs` | 138 ok, vedi sotto |

### `browser_uso_v0438.mjs`: non è stabile al primo colpo, detto com'è

Cinque corse del coordinatore: 133/5, 137/1, 137/1, 138/0, 138/0. Tre cause trovate nel copione di prova, non nel programma, e corrette nel copione:

1. la pagina restava aperta mentre il copione fermava il programma: la sua richiesta rifiutata finiva fra gli errori della console;
2. la misura a 390 px del motivo «ora incerta» arrivava, su una macchina lenta, dopo i 30 secondi in cui quel motivo esiste: ora il copione riavvia il programma prima di quella misura;
3. la finestra «il programma si sta riavviando» si chiudeva prima che la console riferisse la richiesta caduta.

Nella prima corsa (lanciata dopo 35 minuti di altre prove) tre controlli sono falliti in fila dopo «Salva lo stesso»: lo stato in alto diceva ancora «Collegato» dopo 40 secondi. Non si è più ripetuto in quattro corse e la causa NON è stata accertata: può essere il copione che non ha raggiunto il pulsante, oppure il programma che non ha applicato la modifica. Da tenere d'occhio.

Le prove di SwissFM Geo non sono state rieseguite: il suo codice non è cambiato.

## Controlli esistenti modificati

`V0435Checks1` (la frase del messaggio: «Quale registrare?», senza «JSON»); `V0436Checks1` (le rotte di scrittura sono 8, le prime sei quelle di prima); `browser_uso_v0435.mjs` e `browser_uso_v0436.mjs` (ordine dei campi, riquadro nascosto al primo avvio, riassunto in parole, selettore del motivo); numeri di versione. Elenco completo: `docs/RACCOGLITORE_V0431.md`, «v0.4.38».

## Scelte non decise dal proprietario (da confermare)

- **Virgola decimale** nella frase del risultato («21,5»), mentre il resto della pagina e la regola 13 di `CODING_STANDARDS.md` usano il punto («21.5 °C»). La virgola viene dall'esempio approvato; va scelto uno dei due.
- Una riga sola nel registro delle modifiche per i sensori aggiunti insieme.
- L'indirizzo+valore già configurato è rifiutato solo da «Registra entrambi», non dal modulo del singolo sensore.
- Il riquadro «Collegamento» compare appena il punto di raccolta è impostato, anche quando dice «Collegato».
- Nuova lettura `GET /pagina/configurazione/controlla-indirizzo` (le regole dell'indirizzo restano nel programma, non nella pagina).
- «Avvia con Windows»: scrive `Raccoglitore dei sensori.cmd` nella cartella Esecuzione automatica dell'utente; riconosce il collegamento creato da `Avvio_automatico_SI.cmd`; spegnendo toglie entrambi. `Avvio_automatico_NO.cmd` invece toglie solo il suo collegamento.

## Non provato

Windows, tutto: l'eseguibile, i tre `.cmd`, la cartella Esecuzione automatica vera, il file `.cmd` eseguito all'accesso, percorsi con spazi o `%`, antivirus. Mosquitto; porta 1883 vera; TLS; lettore di schermo; browser diversi da Chrome; un messaggio con più di 8 numeri nella pagina.

## Ancora aperto dal proprietario

Punto di raccolta incluso nel Raccoglitore (cambia la regola «solo in uscita»); SP-R1 (`IngestReading`); numero degli indirizzi oltre il 200°; regole 15.1 e 15.2; file vero di CityEnergyAnalyst; prova su Windows.
