# Verifica v0.4.13 — Una sola regola per «contratto in corso»

Data: 25.11.2026. Ambiente: Linux x64, .NET 10. **Il pacchetto Windows non è mai stato avviato.**
Chiude i difetti 2, 3 e 6 del beta test della v0.4.10.

## I tre difetti

Tre punti del programma decidevano ognuno a modo suo se un contratto è in corso o in scadenza:

| Difetto | Prima | Ora |
|---|---|---|
| 2 · Numero in alto | «Contratti (60 giorni)»: contava la prima scadenza scritta entro 60 giorni; ignorava rinnovi taciti e decisioni. Nella prova: 23 in alto, 123 in Oggi | «Contratti (90 giorni)»: lo stesso numero del riquadro di Oggi, sempre |
| 3 · Finestra fattura | Proponeva solo i contratti con la prima scadenza non ancora passata: 13 su 151 in corso | Propone tutti i contratti in corso oggi |
| 6 · Titolo nella scheda | «prossimo termine» mostrava il giorno per spedire, anche se già passato | Mostra l'ultimo giorno utile per disdire o decidere |

## La regola

Un contratto è **in corso oggi** se è già iniziato e non è terminato. In particolare:

- un rinnovo tacito lo tiene in corso anche dopo la prima scadenza scritta;
- una disdetta spedita lo fa terminare alla sua scadenza, non prima: fino a quel giorno resta in corso;
- un contratto senza dati sufficienti conta come in corso, salvo che la sua scadenza scritta sia passata.

Un contratto **ha un termine vicino** se una disdetta, una decisione o una fine cade entro 90 giorni e chiede ancora qualcosa.

La regola sta in un punto solo, `ContractService` (`IsRunning`, `Running`, `AlertCount`), e la usano l'elenco, Oggi, il numero in alto e la finestra fattura.

## Altre due cose

- Il numero «Contratti (90 giorni)» è cliccabile e porta a Oggi.
- I numeri in alto si aggiornano dopo un'azione fatta da una finestra (fattura, verifica, decisione). Prima restavano fermi finché non si cambiava portafoglio: l'ho trovato provando questa versione.

Nessuna rotta nuova e nessuna tabella nuova. Nella risposta di `GET /api/fm/{pid}/queue` il campo `contracts_expiring_60d` è sostituito da `contract_terms_90d`.

## Prove eseguite sulla versione consegnata

| Prova | Esito |
|---|---|
| Compilazione C# con avvisi come errori | 0 avvisi, 0 errori |
| Controlli di contratto | 89 superati, 0 falliti, 20 saltati (1 nuovo) |
| Sicurezza dell'API | 213 su 213 |
| Utenti e quattro occhi | 29 su 29 |
| Prova funzionale completa | 96 su 96 |
| Registro federale in linea | 34 su 34 |
| Prove del codice TypeScript | 22 file su 22 |
| Browser, regola unica (`v413`, nuova) | 8 su 8 |
| Browser, rieseguite: letture, due portafogli, indirizzi, avvisi, decisioni, fatture | tutte superate |

Il controllo nuovo mette nove contratti in situazioni diverse (tacito con prima scadenza passata, a termine vicino e lontano, scaduto,
senza dati con e senza scadenza, non ancora iniziato, altro edificio, altro portafoglio) e verifica che numero in alto, elenco e
finestra fattura dicano la stessa cosa, prima e dopo due decisioni.

## Limiti

- Un contratto sotto disdetta resta proposto nella finestra fattura fino alla sua scadenza: è voluto, le fatture arrivano fino a quel giorno.
- Un contratto senza dati e senza scadenza scritta è considerato in corso per sempre.
- Non verificato: Windows; contratti reali.
- Aperti dal primo beta test: 4, 5, 7, 8, 9, 10. Aperti dal beta test completo: da 2 a 18. Aperti dai collegamenti: da A a G.
