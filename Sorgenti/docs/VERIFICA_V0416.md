# Verifica v0.4.16 — Elenchi a scelta al posto dei numeri scritti a mano

> **Correzione (v0.4.19):** «l'intervento appena creato è già scelto» era vero solo se nel modulo non ne era scelto un altro. Corretto con la v0.4.19 (`VERIFICA_V0419.md`).

Data: 26.11.2026. Ambiente: Linux x64, .NET 10. **Il pacchetto Windows non è mai stato avviato.**
Chiude il difetto 2 del beta test completo della v0.4.11.1.

## Il difetto

Nella scheda dell'edificio 16 campi chiedevano un «ID»: bisognava ricordare il numero letto nel messaggio di conferma. Uno era già stato sostituito nella v0.4.12 (il contatore). Qui sono sostituiti gli altri 15.

| Modulo | Campo, prima | Ora |
|---|---|---|
| Nuovo ordine di lavoro | ID componente, ID piano periodico | Componente, Piano periodico (facoltativi) |
| Passaggio di stato, ore, materiale | ID ordine (3 campi) | Intervento |
| Azione sul piano | ID piano, ID ordine chiuso | Piano periodico, Intervento chiuso |
| Controllo | ID asset | Componente (facoltativo) |
| Condizioni del contratto | ID fornitore del catalogo | Fornitore del catalogo (facoltativo) |
| Scheda tecnica | ID componente | Componente già registrato |
| Verifica della fattura | ID fattura | Fattura da verificare |
| Approvazione del budget | ID budget | Budget da approvare |
| Allegato | ID risorsa | «Allegato a» e «Quale» |
| Telemetria, canale | ID dispositivo | Dispositivo (facoltativo) |
| Telemetria, lettura | ID canale | Canale di misura |

Resta «ID evento sorgente» nella lettura di telemetria: è un testo libero dell'import, non un numero interno.

## Come si comportano gli elenchi

- Ogni voce dice di che cosa si tratta: «n. 1 · Revisione 2026 · in corso · scade il 15.12.2026», «F-1 · Termo SA · CHF 4’320.50 · 15.06.2026».
- Un elenco vuoto dice perché: «Nessun intervento aperto in questo edificio».
- Un campo obbligatorio con una sola voce possibile è già scelto.
- L'intervento appena creato, o appena fatto avanzare, è già scelto nei moduli di passaggio, ore e materiale: i quattro passaggi di stato si fanno senza risceglierlo.
- Passaggio, ore e materiale offrono solo gli interventi non chiusi e non annullati.
- L'avanzamento di un piano offre solo gli interventi chiusi di quel piano per la sua scadenza attuale, cioè gli unici che il server accetta. Con le altre azioni (sospendi, riprendi, chiudi) il campo è spento.
- Una fattura o un budget proposti da chi guarda sono nell'elenco ma non si possono scegliere, con il motivo: «tua: serve un altro utente».
- L'elenco dell'allegato segue il tipo scelto: interventi, componenti, contratti, controlli, fatture.
- Un componente appena registrato compare negli elenchi senza ricaricare la scheda.

## Per chi usa l'API

Una rotta nuova, di sola lettura: `GET /api/fm/{pid}/choices?building=`. Risponde interventi, piani, componenti, controlli, contratti e fatture dell'edificio, fornitori del portafoglio e budget in bozza, al massimo 300 per elenco, e in `truncated` i nomi degli elenchi tagliati. Le rotte sono 113. Nessuna tabella nuova. Le rotte di scrittura non cambiano: ricevono gli stessi numeri di prima.

## Prove eseguite sulla versione consegnata

| Prova | Esito |
|---|---|
| Compilazione C# con avvisi come errori | 0 avvisi, 0 errori |
| Controllo dei tipi TypeScript e compilazione dell'interfaccia | senza errori |
| Controlli di contratto | 93 superati, 0 falliti, 20 saltati (1 nuovo) |
| Sicurezza delle rotte | 213 su 213, 113 rotte |
| Utenti e doppio controllo | 29 su 29 |
| Funzionale | 96 su 96 |
| Registro federale in linea | 34 su 34 |
| Modelli dell'interfaccia | 24 file su 24 (1 nuovo, 37 controlli) |
| Browser, elenchi a scelta (nuova) | 29 su 29 |
| Browser, tutti i moduli della scheda in catena | 27 inviati, 26 riusciti (il 27° è rifiutato apposta) |
| Browser, liste e scadenzario (v0.4.15) | 13 su 13, 14 su 14 |
| Browser, messaggi (v0.4.14) | 10 su 10, dopo averla adattata: vedi sotto |
| Browser, due portafogli (v0.4.11, v0.4.11.1) | 17 su 17, 11 su 11 |
| Browser, letture (v0.4.12) e regola contratti (v0.4.13) | 16 su 16, 8 su 8 |
| Browser, promemoria e decisione (v0.4.9, v0.4.10) | 16 su 16, 18 su 18 |
| Browser, fatture (v0.4.6, v0.4.7) | tutte superate |
| Browser, giro delle pagine | 80 pagine, nessun errore |

La prova dei messaggi scriveva a mano il numero di un intervento inesistente. Ora quel numero non si può più scrivere: la prova inserisce una voce non più valida nell'elenco e verifica che il server risponda con la stessa frase.

## Limiti

- Windows mai avviato.
- **Ogni elenco mostra al massimo i 300 più recenti.** Se un edificio ne ha di più, sotto la coda operativa compare una riga che dice quali elenchi non sono completi; le voci più vecchie non si possono scegliere. Non c'è una ricerca dentro l'elenco. Il taglio è provato sul server (305 interventi), non nel browser.
- Gli elenchi sono quelli del browser: su un telefono una voce lunga viene troncata dal sistema. Provato a 390 px: nessun elenco esce dallo schermo.
- Il budget da approvare offre i budget di questo edificio e quelli generali del portafoglio, non quelli di altri edifici.
- I titoli di alcuni moduli dicono ancora «ordine di lavoro» dove gli elenchi dicono «intervento».
- Restano i moduli così come sono: questa versione toglie i numeri, non ridisegna la scheda.
