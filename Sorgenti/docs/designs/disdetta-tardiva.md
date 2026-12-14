# Disdetta tardiva: ultimo termine passato, ricezione, prova, seconda persona

Stato: realizzata nella v0.4.29 su decisione approvata del proprietario · Sostituisce la regola della v0.4.19 (`docs/VERIFICA_V0419.md`) · Codice: `src/SwissFm.Application/ContractService.cs` (`Decide`, `ResolveLate`, `LateInvoices`), `web/src/contract-model.ts`, `web/src/contract-ui.ts`

> Non è consulenza giuridica: la data che conta va confermata da chi segue i contratti. Il programma fa aritmetica sulle date inserite dal contratto; fa stato il contratto (per locazioni e assicurazioni, la legge).

## La regola

1. Una disdetta arrivata all'altra parte entro l'ultimo giorno utile ma registrata dopo si può registrare **anche dopo il termine**, ma **solo per l'ultimo termine passato**: quello che precede il termine in corso (nell'API `previous_term`). I termini più vecchi restano chiusi.
2. Campi obbligatori:
   - **data di ricezione** da parte dell'altra parte (`received_on`): non futura, non prima dell'inizio del contratto né del primo giorno in cui la disdetta poteva avere senso, **non dopo l'ultimo giorno utile**. Se la ricezione è dopo, la disdetta è rifiutata con la frase «La disdetta è arrivata tardi: ricevuta il …, dopo l'ultimo giorno utile (…) … Conta la data in cui l'altra parte l'ha ricevuta, non quella di spedizione … Vale per il termine del …»;
   - **prova** (`proof`): testo, per esempio «raccomandata n. …» o «conferma scritta del …», da 10 a 300 caratteri.
   La **data di spedizione** (`sent_on`) resta, facoltativa: non può essere futura né successiva alla ricezione. La data che conta per la validità è solo la ricezione, e la frase lo dice.
3. **Quattro occhi.** La registrazione crea una richiesta in attesa (`fm_contract_late_v0429`, stato `PENDING`), non una decisione. Deve confermarla un'**altra** persona con diritto di scrittura sull'edificio. Chi l'ha proposta non può confermarla (403 «Quattro occhi: …»); può invece rifiutarla o ritirarla. Chiunque abbia il diritto può rifiutarla (motivo obbligatorio, almeno 5 caratteri). Si annulla come ogni decisione («Annulla la decisione» sul termine della richiesta ritira quella in attesa; sulla disdetta già confermata scrive un `REOPEN`). Finché non è confermata il contratto continua e la sua frase dice «Disdetta tardiva in attesa di conferma …».
4. **Fatture successive.** Dopo la conferma il dettaglio del contratto (`GET /api/fm/{pid}/contracts`, campo `late_invoices`) elenca le fatture (non note di credito, non rifiutate) dello stesso fornitore (stessa scrittura canonica del controllo dei doppioni) ripartite su quell'edificio con data **dopo** il termine: conteggio, totale, prime 20, frase «… da contestare o stornare». `alerts.late_invoices` conta i contratti con fatture da contestare, `alerts.late_pending` le richieste in attesa.

## Quale meccanismo quattro occhi è riusato

Quello delle fatture (`FinancialService.VerifyInvoice`): l'autore è registrato (qui `proposed_by` nella richiesta, come `created_by` in `fm_resource_scopes` per le fatture), chi conferma deve essere diverso dall'autore e avere diritto di scrittura (`AuthService.RequirePortfolio/RequireBuilding(..., true)`), l'eccezione è la stessa `UnauthorizedAccessException("Quattro occhi: …")` e il rifiuto è un'azione propria con motivo (come `RejectInvoice`). Non esiste un'infrastruttura di approvazione generica (anche `OperationsService.FourEyesBlocksClose` e `FinancialService` ripetono il confronto autore/revisore), quindi non se n'è inventata una: la richiesta è una riga con autore e stato. La conferma scrive la decisione `TERMINATE` della v0.4.10 (data di spedizione = spedizione indicata, altrimenti ricezione; nota = prova), per cui tutto ciò che già leggeva le decisioni (elenco, finestra delle fatture, mappa, «Oggi») si comporta come per una disdetta normale. Eventi nel registro di sicurezza: `NET_CONTRACT_LATE_PROPOSE`, `_CONFIRM`, `_REJECT`, `_CANCEL`.

## Perché

- La regola della v0.4.19 chiudeva la registrazione appena il termine passava, ma una raccomandata arrivata in tempo e registrata il giorno dopo la fine del termine è un caso reale; le conseguenze (contratto ancora pagato) sono pesanti.
- Resta chiuso l'abuso già visto («far terminare un contratto a un termine di anni fa», verifica indipendente della v0.4.19: con un rinnovo di 120 mesi si chiudeva un contratto dieci anni indietro): un solo termine all'indietro, quello per cui l'ultimo giorno utile è appena passato.
- Una scrittura che cambia retroattivamente lo stato di un contratto e fa scattare contestazioni di fatture non la fa una persona sola.
- Conta la ricezione, non la spedizione, perché la disdetta produce effetto quando arriva all'altra parte; la spedizione resta come dato.

## Casi limite

- **Primo termine:** non c'è un termine prima: nessuna disdetta tardiva (`previous_term` nullo).
- **Ricezione l'ultimo giorno utile:** valida. Il giorno dopo: rifiutata, anche se spedita in tempo.
- **Termine non ancora scaduto:** l'ultimo termine «passato» è quello il cui ultimo giorno utile è passato; il termine stesso può essere ancora futuro (la disdetta tardiva lo fa terminare alla sua data, stato `TERMINATED`) o già trascorso (stato `ENDED`, contratto non più proposto nella finestra delle fatture).
- **Richiesta superata:** passato l'ultimo giorno utile del termine successivo, quel termine diventa «l'ultimo passato» e la richiesta pendente non lo è più: resta visibile (`stale`), non si può più confermare, solo rifiutare.
- **Dati del contratto cambiati nel frattempo** (preavviso, regola): alla conferma l'ultimo giorno utile è ricalcolato; se la ricezione risulta dopo, la conferma è rifiutata.
- **Una sola richiesta in attesa** per contratto; una decisione già registrata sul termine in corso non la impedisce.
- **Decisioni già salvate dalla v0.4.19** con nota di prova: restano valide e si leggono come prima («registrata dopo l'ultimo giorno utile con la prova nella nota»); non hanno richiesta né conferma.
- **Fatture senza collegamento al contratto:** non hanno un numero di contratto, quindi sono abbinate per fornitore ed edificio; può esserci un fornitore con più contratti sullo stesso edificio: l'elenco è un avviso da controllare, non una decisione.
- **Note di credito, fatture rifiutate:** non contano.

## Interfaccia

Pulsante «Disdetta tardiva» accanto ai contratti con un termine passato su cui è possibile; finestra con data di ricezione (campo obbligatorio, `aria-required`), spedizione facoltativa, prova; testo «conta la data in cui l'altra parte l'ha ricevuta; verifichi il contratto», l'ultimo giorno utile e «non è consulenza giuridica». Il contratto mostra la riga di stato (in attesa / confermata) e, dopo la conferma, il riquadro con le fatture da contestare o stornare. Chi può, vede «Conferma la disdetta tardiva» e «Rifiuta»; il proponente vede «Annulla la richiesta». In «Oggi», nel blocco dei contratti, le richieste in attesa (con i pulsanti) e i contratti con fatture da contestare. Formati da `web/src/ui-format.ts`.

## Prove

`tests/SwissFm.ContractChecks/V0429Checks3.cs` (termine corrente, ultimo passato, penultimo rifiutato, ricezione tardiva rifiutata, stessa persona non conferma, fatture dopo il termine, richiesta superata); i due controlli v0.4.19 sulla disdetta tardiva sono riscritti con la nuova regola in `V0419Checks3.cs`; `tools/test_api_v0429_disdetta.py` (HTTP); `tools/test_contracts_v0419.mjs` (parole e pulsanti); `tools/browser_disdetta_v0429.mjs` (browser).
