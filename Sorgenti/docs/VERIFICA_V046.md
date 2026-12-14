# SwissFM Geo v0.4.6 — Fattura da ovunque, verifica in un clic

Eseguita il 25.11.2026 su Linux x64 (.NET SDK 10, Chrome). Nessun aggiornamento della banca dati richiesto.

## Che cosa cambia

| Prima | Ora |
|---|---|
| La fattura si inseriva solo nella scheda dell'edificio sulla mappa; da Costi «Registra fattura» chiudeva il gestionale | **«Nuova fattura» apre una finestra sopra la pagina corrente**; al salvataggio si chiude e si resta dove si era |
| Da Oggi, Interventi, Energia, Stato nessun collegamento | Pulsante **«Nuova fattura» nell'intestazione di ogni pagina** del gestionale; comando **«Nuova fattura» nella ricerca Ctrl+K**, anche dalla mappa; «Registra fattura» in Costi apre la stessa finestra |
| Edificio da scegliere ogni volta | **Già scelto** se in alto è selezionato un edificio, se è aperto un intervento o se sulla mappa è aperto un edificio; la finestra dice perché. Altrimenti si sceglie nella finestra |
| Fornitore da scrivere | Elenco dei **fornitori già usati**; se per l'edificio e il servizio scelti c'è **un solo contratto in vigore**, il suo fornitore è proposto e la finestra indica il contratto |
| Per verificare: numero della fattura scritto a mano nella scheda sulla mappa | **«Verifica» e «Respingi»** accanto a ogni fattura in **Oggi** e nell'elenco di **Costi** |
| Una fattura sbagliata non si poteva togliere | **«Respingi»** (un collega) o **«Ritira»** (chi l'ha registrata), con motivo obbligatorio |

La scheda dell'edificio sulla mappa resta com'era.

## Regole

- La finestra invia la stessa richiesta del modulo esistente: una riga, un edificio, tutto l'esercizio scelto (proposto: l'anno della data della fattura). Il server applica gli stessi controlli.
- L'importo si può scrivere come `1250.50`, `1'250.50`, `1250,5`. Un importo non valido non viene inviato.
- **Quattro occhi invariati**: chi registra una fattura non la verifica. Chi l'ha registrata vede «Ritira» e la spiegazione, non «Verifica»; il server lo controlla comunque.
- **Respinta o ritirata**: la fattura non viene cancellata. Passa tra le «Respinte», il suo importo non conta, il motivo resta con il documento e nel giornale. Il numero torna libero (il documento respinto diventa «F-1 (respinta n. 7)»), così la fattura corretta si registra con lo stesso numero.
- Una fattura già verificata non si respinge.
- Fornitori e contratti proposti vengono solo dal portafoglio e dall'edificio dell'utente; sono proposte, ogni campo resta modificabile.

## Prove

| Prova | Esito |
|---|---|
| `dotnet build -warnaserror` | 0 errori, 0 avvisi |
| Controlli di contratto | **77 superati**, 0 falliti, 20 saltati (GeoPackage). 2 nuovi: respingere/ritirare (13 rifiuti senza alcuna modifica, ripetizione della stessa richiesta, riuso del numero); proposte della finestra |
| Sicurezza dell'API (105 rotte) | **210 su 210**. 2 rotte nuove nell'inventario; 11 controlli nuovi: chi è fuori dal portafoglio o in sola lettura non verifica, non respinge e non riceve fornitori o contratti altrui |
| Browser | **31 su 31**: apertura da Oggi, Interventi, Costi, ricerca Ctrl+K e mappa; edificio precompilato; importo errato; numero doppio; verifica da Oggi; respingere da Costi con motivo; riuso del numero; telefono (390 px) |
| Prove funzionali | 96 su 96 |
| Registro federale reale · utenti · SQL · modelli dell'interfaccia | 34 su 34 · 29 su 29 · 23 / 16 / OK · 19 su 19 |

## Limiti

- **Un pulsante «+» delle azioni rapide non esiste in questa versione**: al suo posto c'è «Nuova fattura» nell'intestazione di ogni pagina del gestionale.
- La finestra registra fatture a **una riga su un edificio**. Più righe, più edifici, IVA dettagliata e note di credito restano all'API.
- Le fatture di **investimento (CAPEX)** in attesa compaiono in Oggi ma non nell'elenco di Costi, che mostra l'esercizio: si verificano da Oggi (ne mostra 6 alla volta).
- Il fornitore è proposto dal contratto solo dopo aver scelto il servizio; da un intervento aperto viene proposto l'edificio, non il fornitore (l'intervento non ne ha uno).
- Gli edifici proposti sono quelli dell'esercizio selezionato sulla mappa.
- **Windows**: eseguibile compilato, mai avviato.
