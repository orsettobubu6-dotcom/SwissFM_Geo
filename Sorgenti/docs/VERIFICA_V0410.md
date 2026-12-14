# Verifica v0.4.10 — Contratti: decisione (rinnova, disdici, rinegozia)

Data: 25.11.2026. Ambiente: Linux x64, .NET 10. **Il pacchetto Windows non è mai stato avviato.** Nessuna lettera viene prodotta.

## Che cosa è stato fatto

1. Accanto a ogni contratto con un termine, in **Oggi** e nella **scheda dell'edificio**, i pulsanti di decisione. Il nome segue il contratto:

   | Contratto | Pulsanti |
   |---|---|
   | Rinnovo tacito | Lascia rinnovare · Disdici · Rinegozia |
   | Da rinnovare | Rinnova · Lascia terminare · Rinegozia |
   | A termine, non rinnovabile | Lascia terminare · Rinegozia |

2. Una finestra sola: dice che cosa succede prima di confermare; nota facoltativa.
3. **Effetto sull'avviso**:
   - rinnovare o lasciar terminare: l'avviso si chiude e viene contato come «già deciso»;
   - rinegoziare: l'avviso resta, con l'etichetta «in rinegoziazione», perché la data vale comunque;
   - disdire un rinnovo tacito **senza** data di spedizione: l'avviso resta, con «Registra la spedizione»;
   - disdire **con** data di spedizione: il contratto diventa «disdetto» e termina a quella scadenza.
4. **Un contratto disdetto non si rinnova più nel calcolo**: dopo il termine resta fermo alla sua data di fine e poi passa tra gli scaduti «per disdetta».
5. **Rinnovo tacito registrato**: la scheda dell'edificio dice da quando corre il periodo in corso e se era stato deciso («come deciso», «senza una decisione registrata», «la disdetta era decisa ma non risulta spedita»).
6. **«Annulla la decisione»**: la decisione si può ritirare; quella annullata resta nello storico.
7. Storico: ogni decisione è una riga nuova con chi e quando. Nulla viene sovrascritto.

Rotta nuova: `POST /api/fm/contract-decision`. `GET /api/fm/{pid}/contracts` restituisce in più `decision`, `options`, `can_send`, `renewed`, lo stato `TERMINATED` e `alerts.decided`.
Tabella nuova creata al primo uso (nessun aggiornamento del database): `fm_contract_decision_v0410`.
Codice: `ContractService.Decide` e `Load`, `web/src/contract-model.ts`, `web/src/contract-ui.ts`.

## Regole del server

- Solo chi può scrivere su quell'edificio (non il ruolo di sola lettura); contratti di altri portafogli rifiutati senza rivelarne l'esistenza.
- La decisione vale per il termine in corso: se nel frattempo il termine è cambiato, viene rifiutata e chiede di ricaricare.
- Un contratto non rinnovabile non si può «rinnovare».
- La data di spedizione vale solo per la disdetta di un rinnovo tacito; non può essere futura né precedere l'inizio del contratto.
- Con una disdetta spedita registrata, nessun'altra decisione finché non la si annulla.
- Contratti scaduti o senza dati sufficienti: nessuna decisione possibile.

## Prove eseguite sulla versione consegnata

| Prova | Esito |
|---|---|
| Compilazione C# con avvisi come errori | 0 avvisi, 0 errori |
| Controlli di contratto | 86 superati, 0 falliti, 20 saltati (1 nuovo: 20 rifiuti senza alcuna modifica, poi le decisioni seguite su 5 date diverse) |
| Sicurezza dell'API | 213 su 213; 109 rotte, tutte coperte, la nuova compresa |
| Utenti e quattro occhi | 29 su 29 |
| Prova funzionale completa | 96 su 96 |
| Registro federale in linea, installazione nuova | 34 su 34 |
| Prove del codice TypeScript | 22 file su 22 (nuovo: `test_contract_decision_v0410.mjs`, 37 verifiche) |
| Browser, decisioni (`v410`) | 18 su 18, telefono 390 px compreso |
| Browser, avvisi della v0.4.9 (`v49`) | 16 su 16, rieseguita |

Tre attese della prova nel browser erano sbagliate e sono state corrette prima dell'esito qui sopra: due confronti sul formato del risultato SQL,
e il conteggio «già decisi», che non comprende un contratto disdetto la cui fine è oltre 90 giorni (comportamento voluto).

## Limiti

- **Nessuna lettera** e nessun invio: il programma registra solo la decisione e la data di spedizione scritta dall'utente.
- «Rinnova» su un contratto da rinnovare chiude l'avviso ma **non sposta la scadenza**: il rinnovo firmato va registrato a parte, altrimenti alla data il contratto risulta scaduto.
- Una decisione non richiede un secondo utente (nessun controllo a quattro occhi).
- Lo storico completo delle decisioni è nella banca dati; nella pagina si vede solo quella in vigore.
- Un contratto disdetto che termina oltre 90 giorni non compare più in Oggi: resta nella scheda dell'edificio.
- Il rinnovo tacito è dedotto dalle date, solo per la regola «fine del periodo»; con le regole di calendario (fine mese, trimestre, anno) non viene indicato.
- La nota è facoltativa anche per la disdetta.
- Non fatto: scadenzario a 12 mesi, CSV. Non verificato: Windows; contratti reali; utente di sola lettura nel browser (verificato nei controlli del server).
