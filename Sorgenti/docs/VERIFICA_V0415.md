# Verifica v0.4.15 — Liste lunghe e scadenzario dei contratti

Data: 26.11.2026. Ambiente: Linux x64, .NET 10. **Il pacchetto Windows non è mai stato avviato.**
Chiude i difetti 4 e 5 del beta test completo della v0.4.11.1 e aggiunge lo scadenzario dei contratti (punto d del lavoro sui contratti).

## Cosa cambia

| | Prima | Ora |
|---|---|---|
| Difetto 4 · «Da approvare» in Oggi | 12 righe e un solo pulsante, «Interventi da verificare», anche con 1’588 voci in attesa: fatture e budget oltre i primi sei non si raggiungevano | Un pulsante per ogni tipo che ha altre righe: «Tutte le fatture da verificare (796)», «Tutti i budget da approvare (1’493)». Ognuno apre l'elenco completo, 25 righe per pagina |
| Difetto 5 · Budget in Costi | Tutti in una pagina: 897 budget, 63’490 px | 25 alla volta con «Mostra altri 50», filtro per stato (tutti, da approvare, approvati, ritirati) e conteggio |
| Scadenzario | Oggi mostrava 12 contratti e scriveva «lo scadenzario completo non è ancora disponibile» | Pulsante «Scadenzario dei contratti (n)» in Oggi: tutti i contratti del portafoglio |

## La finestra dell'elenco

Una sola finestra per le due cose, con in testa il nome del portafoglio.

**Da approvare** (fatture, budget, investimenti)
- Le righe sono lette dal server una pagina alla volta, nello stesso ordine e con gli stessi dati delle prime sei di Oggi.
- Una fattura si verifica, respinge o ritira dalla riga. Dopo l'azione l'elenco si rilegge e resta sulla stessa pagina.
- Una riga di budget porta a Costi con il filtro «Da approvare» già attivo. Una riga di investimento porta alla pagina Stato dell'edificio.
- Gli interventi da verificare restano nella pagina Interventi, che ha già le pagine.

**Scadenzario dei contratti**
- Quattro filtri con il numero: «Entro 90 giorni», «In corso», «Dati mancanti», «Terminati».
- «Entro 90 giorni» ha l'ordine e le frasi di Oggi. «In corso» è ordinato per la prossima data che conta (ultimo giorno per la disdetta o per decidere, altrimenti la fine) e diviso per mese.
- Ricerca per fornitore, numero di contratto, edificio.
- I pulsanti di decisione sono gli stessi di Oggi. Dopo una decisione l'elenco si aggiorna da solo.
- Una riga apre la scheda dell'edificio sui suoi contratti.

Lo scadenzario usa la regola unica della v0.4.13: i numeri dei filtri sono quelli del server.

## Per chi usa l'API

Una rotta nuova, di sola lettura: `GET /api/fm/{pid}/approvals?kind=invoices|budgets|investments&page=1&page_size=25` (righe per pagina da 1 a 100). Risponde `total`, `has_more`, `items`. Le rotte sono 112. Nessuna tabella nuova.

## Prove eseguite sulla versione consegnata

| Prova | Esito |
|---|---|
| Compilazione C# con avvisi come errori | 0 avvisi, 0 errori |
| Controllo dei tipi TypeScript e compilazione dell'interfaccia | senza errori |
| Controlli di contratto | 92 superati, 0 falliti, 20 saltati (1 nuovo) |
| Sicurezza delle rotte | 213 su 213, 112 rotte |
| Utenti e doppio controllo | 29 su 29 |
| Funzionale | 96 su 96 |
| Registro federale in linea | 34 su 34 |
| Modelli dell'interfaccia | 23 file su 23 (1 nuovo, 46 controlli) |
| Browser, liste con 796 fatture e 1’493 budget in attesa (nuova) | 13 su 13 |
| Browser, scadenzario con 85 contratti (nuova) | 14 su 14 |
| Browser, messaggi (v0.4.14) | 10 su 10 |
| Browser, due portafogli (v0.4.11, v0.4.11.1) | 17 su 17, 11 su 11 |
| Browser, letture (v0.4.12) e regola contratti (v0.4.13) | 16 su 16, 8 su 8 |
| Browser, promemoria e decisione (v0.4.9, v0.4.10) | 16 su 16, 18 su 18 |
| Browser, fatture (v0.4.6, v0.4.7) | tutte superate |
| Browser, tutti i moduli della scheda | 27 inviati, 26 riusciti (il 27° è rifiutato apposta) |
| Browser, giro delle pagine | 80 pagine, nessun errore |

Misure con 1’493 budget: la pagina Costi mostra 25 righe, è alta meno di 9’000 px e si apre in meno di 3 secondi.

Le prove del browser delle v0.4.9 e v0.4.10, che nella v0.4.14 fallivano in 5 punti per i giorni scritti a mano, ora contano i giorni da oggi: superate.

## Limiti

- Windows mai avviato.
- **Il server manda ancora tutti i budget e tutte le fatture dell'esercizio a ogni apertura di Costi** (885 KB con 1’493 budget). Ho ridotto ciò che si vede, non ciò che viaggia: i totali della pagina sono calcolati dall'interfaccia su tutte le righe. Su un programma locale non si nota; dividerlo in pagine sul server richiede di spostare lì i totali.
- Lo scadenzario non ha un indirizzo proprio: si apre da Oggi e non si può mettere tra i segnalibri. Non si esporta e non si stampa.
- Lo scadenzario legge tutti i contratti del portafoglio in una volta; le pagine sono fatte dall'interfaccia. Provato con 85 contratti, non con migliaia.
- I budget non si approvano dalla finestra: la riga porta a Costi, dove c'è il pulsante.
- Accessibilità della finestra nuova non misurata con lo strumento automatico; provata a 390 px senza scorrimento orizzontale.
