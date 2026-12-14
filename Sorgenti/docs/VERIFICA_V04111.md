# Verifica v0.4.11.1 — Collegamenti e operazioni: difetti trovati e corretti

Data: 25.11.2026. Ambiente: Linux x64, .NET 10. **Il pacchetto Windows non è mai stato avviato.**
Solo interfaccia: server, rotte e banca dati sono quelli della v0.4.10.

## Come ho cercato

- 93 controlli cliccati uno per uno su 10 pagine del gestionale, con due portafogli.
- Indirizzi diretti: con e senza portafoglio, portafoglio inesistente, pagina inesistente, anno assurdo, edificio di un altro portafoglio.
- Ricarica della pagina, tasto Indietro, segnalibro aperto senza accesso.
- Passaggi mappa ↔ gestionale: «Vedi su mappa», barra di ritorno, i quattro pulsanti «Apri nel gestionale» della scheda edificio.
- Righe di Oggi, ricerca Ctrl+K, cambio di stato di un intervento, cambio di utente nella stessa scheda del browser.

## Difetti corretti in questa versione

| N. | Difetto | Da | Effetto prima |
|---|---|---|---|
| 1 | **Regressione mia della v0.4.11.** «Vedi su mappa» da una pagina aperta dal suo indirizzo | 0.4.11 | Il gestionale restava aperto, passava al primo portafoglio e mostrava «Edificio non presente nel riepilogo» |
| 2 | Ricarica della pagina (F5) | precedente | Con due portafogli tornava sempre al primo, qualunque fosse l'indirizzo |
| 3 | Segnalibro aperto senza accesso, poi accesso | precedente | Pagina giusta, portafoglio sbagliato (il primo) |
| 4 | Pagina aperta dal suo indirizzo | precedente | Dati mostrati sotto un menu «Portafoglio» vuoto |
| 5 | Indirizzo senza portafoglio | precedente | Passava al primo portafoglio invece di restare su quello a schermo |
| 6 | Portafoglio cambiato dall'indirizzo | precedente | Il menu «Edificio» restava quello del portafoglio di prima; con la v0.4.11 anche «Nuova fattura» li avrebbe proposti |
| 7 | Portafoglio non disponibile nell'indirizzo | precedente | Pagina vuota senza spiegazione; ora un messaggio e un portafoglio valido |
| 8 | Indirizzo senza edificio | precedente | Il menu «Edificio» mostrava ancora l'edificio di prima mentre la pagina li mostrava tutti |

La regressione 1 è entrata con la mia correzione di poche ore fa: la mappa «seguiva» il gestionale anche quando era il gestionale a chiedere il cambio, e i due si azzeravano a vicenda. La prova della v0.4.11 non apriva le pagine dal loro indirizzo e non l'ha vista.

## Difetti trovati e lasciati aperti

| N. | Difetto | Gravità |
|---|---|---|
| A | Tasto Indietro: non torna alla pagina precedente del gestionale (le pagine non entrano nella cronologia). Scelta di progetto già nota | Media |
| B | Senza accesso, un indirizzo di «Costi» mostra il titolo «Oggi» finché non si entra | Lieve |
| C | Ricerca Ctrl+K: trova solo interventi ed edifici del portafoglio a schermo | Lieve |
| D | Ricerca Ctrl+K: scegliere un intervento imposta anche il filtro «Edificio» | Lieve |
| E | «Apri» sulla riga di un intervento significa «porta allo stato Aperto», non «apri la scheda»: nome ambiguo | Lieve |
| F | Con un portafoglio inesistente nell'indirizzo parte ancora una richiesta, rifiutata dal server | Lieve |
| G | Causa di fondo dei difetti 4 e 6: due gestori leggono l'indirizzo e si sovrappongono. Ora è reso innocuo, non rimosso | Tecnica |

Nessun controllo «morto» tra i 93 cliccati: quelli senza effetto erano filtri già attivi.

## Che cosa ha funzionato senza correzioni

- I quattro pulsanti «Apri nel gestionale» della scheda: pagina, edificio e portafoglio giusti; Esc riporta alla scheda.
- Barra «Torna a …» dopo la mappa: stessa pagina, stessa selezione, anche se nel frattempo si cambia portafoglio sulla mappa.
- Righe di Oggi: intervento, fattura e budget portano alla pagina giusta.
- Cambio di stato di un intervento: finestra di conferma, poi salvato nel portafoglio a schermo.
- Cambio di utente nella stessa scheda: il secondo utente non vede nulla del primo.

## Prove eseguite sulla versione consegnata

| Prova | Esito |
|---|---|
| Browser, indirizzi e collegamenti con due portafogli (`v4111`, nuova) | 11 su 11 |
| Browser, due portafogli (`v411`) | 17 su 17 |
| Giro delle pagine: amministratore di due portafogli e sola lettura | 80 visite, nessun errore |
| Browser, un portafoglio: avvisi, decisioni, fatture (`v49`, `v410`, `v46`, `v47`) | tutte superate |
| Prove del codice TypeScript | 22 file su 22 |
| Controllo dei tipi e compilazione dell'interfaccia | senza errori |

Non rieseguite, perché il codice del server non è cambiato: controlli di contratto, sicurezza, utenti, prova funzionale, registro in linea.

## Limiti

- Operazioni provate dall'interfaccia in questo giro: cambio di stato, verifica, decisione, nuova fattura. Le altre (piani, controlli, letture, investimenti, allarmi) sono coperte solo dalla prova funzionale del server, non rieseguita dal browser.
- Non verificato: Windows; più di due portafogli; due schede del browser insieme.
- Restano aperti i difetti da 2 a 10 del beta test.
