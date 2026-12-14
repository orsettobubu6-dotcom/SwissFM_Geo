# Sicurezza dell'API — v0.4.4.3

Eseguita il 21–22.11.2026 su Linux x64 (.NET SDK 10). Esaminati `src/SwissFm.Api/Program.cs` (98 rotte) e `src/SwissFm.Application/Security.cs`, più i servizi che applicano i permessi.
Regola verificata: **ogni utente accede soltanto alle operazioni e ai dati autorizzati**.

La prova è `tools/test_api_security_v0443.py`: installa una banca dati nuova, crea due portafogli (A e B) e otto utenti, riempie A con un oggetto di ogni tipo, poi attacca.
Non usa internet né GeoPackage; dura circa un minuto; è nel job `autonomous` della CI. **194 controlli, tutti superati.**

## Difetti trovati e corretti

| # | Difetto | Gravità | Correzione |
|---|---|---|---|
| 1 | Chi non ha accesso a un portafoglio poteva scoprire **quali numeri di oggetto esistono**: per ordini, piani, canali di misura, regole e casi d'allarme, saldi del fondo la risposta era «non trovato» (404) se il numero non esisteva e «non autorizzato» (403) se esisteva. Nessun contenuto veniva letto. | bassa | Il permesso sul portafoglio è verificato prima di cercare l'oggetto (10 punti in 5 servizi): la risposta è sempre 403. |
| 2 | Alla **creazione** di un intervento si poteva indicare come incaricato un utente senza accesso a quel portafoglio (la regola c'era solo nel passaggio «assegnato»). | bassa | Stessa regola alla creazione; le ditte esterne scritte a mano restano ammesse. |
| 3 | In modalità archivio locale, `/api/geo/federal-rea` faceva partire una richiesta verso il registro federale **senza accesso**. | bassa | Richiede l'accesso, come in modalità online. |
| 4 | Un accesso inviato come `text/plain` (il formato di un modulo di un altro sito) produceva un errore interno 500. Nessuna sessione veniva creata. | minima | Rifiutato con 415 prima di essere letto. |
| 5 | La funzione di riconciliazione, spenta in questa versione, scriveva un errore con traccia nel registro a ogni chiamata. | minima | Scrive un avviso di una riga. |

Nessuno dei difetti permetteva di leggere o modificare dati di un portafoglio non autorizzato.

## Che cosa è stato verificato

| Area | Controlli | Contenuto |
|---|---|---|
| Inventario | 2 | Le rotte sono lette dal sorgente: **una rotta nuova non coperta fa fallire la prova**. Nessuna rotta PUT, DELETE o PATCH. |
| Autenticazione | 21 | Senza accesso: 36 letture private e 54 scritture → 401, nessun dato nelle rotte pubbliche. Stessa risposta per password sbagliata e utente inesistente. Pausa dopo 5 errori, solo per quell'utente. Password solo come PBKDF2-SHA256 (600 000 iterazioni), mai in chiaro nel file. Accesso da un altro sito → 403. |
| Sessioni | 26 | Cookie HttpOnly, SameSite=Strict, 8 ore; identificativo casuale di 256 bit, salvato solo come impronta. Cookie alterati rifiutati. Uscita, scadenza, **permesso tolto, ruolo abbassato, utente disattivato, cambio password: effetto immediato sulle sessioni già aperte**. |
| CSRF | 17 | Senza token: 54 scritture → 403. Rifiutati il token di un altro utente, dell'amministratore, di un'altra sessione propria, il token nell'indirizzo, Origin estraneo, «null», porta sbagliata. Nessuna intestazione CORS. Nessuna lettura modifica dati. |
| Ruoli | 10 | Sola lettura: legge 27 viste, 54 scritture → 403. MANAGER: niente portafogli, edifici, date d'ingresso, nomi altrui. Campi in più (`role`, `id`, `created_by`) ignorati. Nessuna rotta di rete crea utenti o concede permessi. Chi propone un budget non lo approva. |
| Isolamento tra portafogli | 35 | Utente di B e utente senza portafogli contro A: 27 viste e 54 scritture → 403, nessun dato di A in alcuna risposta. Con il **proprio** numero di portafoglio e gli identificativi di A: 54 letture e 81 scritture, nessuna accettata. Oggetti inesistenti: stessa risposta. Allegati, chiavi di idempotenza, numeri di portafoglio anomali. Alla fine: in nessuna tabella una riga di A scritta da chi non vi ha accesso. |
| Richieste malevole | 61 | Intestazione Host di un altro sito (DNS rebinding) → 400; ascolto solo su questo computer. 14 percorsi per uscire dalla cartella: nessun file esposto. Iniezioni: 481 nei parametri, 1 456 nei campi di testo, nessun errore interno. JSON troncato, annidato 5 000 livelli, 20 MB, XML, moduli. Allegati eseguibili, HTML, SVG, percorsi `../` rifiutati. Intestazioni di protezione su ogni risposta. Messaggi d'errore senza dettagli tecnici. Registro senza password né token. **Zero errori interni in tutta la prova.** |

## La prova rileva davvero i difetti?

Sette difetti introdotti apposta nel codice, uno alla volta; la prova è stata rieseguita ogni volta.

| Difetto introdotto | Controlli falliti |
|---|---|
| Accesso al portafoglio sempre concesso | 15 |
| Token CSRF non verificato | 9 |
| Scadenza della sessione e disattivazione ignorate | 3 |
| Edificio non verificato nel portafoglio | 4 |
| Utente di sola lettura può scrivere | 7 |
| Intestazione Host non verificata | 9 (compresi gli effetti a cascata) |
| Appartenenza dell'oggetto al portafoglio non verificata | 1 |

L'ultimo è rilevato da un solo controllo perché quella verifica non è mai l'unica difesa: l'edificio dell'oggetto viene controllato comunque.

## Altre prove sul codice definitivo

| Prova | Esito |
|---|---|
| `dotnet build -warnaserror` | 0 errori, 0 avvisi |
| Controlli di contratto | 58 superati, 0 falliti, 20 saltati (GeoPackage). Uno è stato aggiornato: si aspettava «non trovato» proprio nel caso del difetto 1. |
| Prove funzionali | 96 su 96 |
| Registro federale reale | 34 su 34 |
| Utenti e quattro occhi | 29 su 29 |
| Prove SQL | 23 / 16 / OK |

## Limiti noti, non corretti

- **Non si può togliere un accesso senza modificare la banca dati a mano**: mancano i comandi per disattivare un utente e per revocare un portafoglio. Il programma rispetta subito la revoca (verificato), ma manca lo strumento per farla. Previsto nella v0.4.5 «Amministrazione».
- La pausa dopo 5 password sbagliate è per nome utente: chi usa questo computer e conosce un nome può mettere in pausa quell'utente (da 30 secondi a 5 minuti).
- La sessione dura 8 ore fisse, senza scadenza per inattività e senza «esci da tutti i dispositivi».
- Il token CSRF è salvato in chiaro nella tabella delle sessioni: chi legge il file della banca dati ha comunque accesso a tutto.
- Una richiesta malformata riceve 400 prima del controllo dei permessi: il messaggio riguarda solo la richiesta, nessun dato.
- Traffico in chiaro (HTTP): accettabile solo perché il programma ascolta su `localhost`. Non va esposto in rete così com'è.
- La prova gira in modalità online; le rotte dell'archivio locale (GeoPackage) sono pubbliche per scelta e contengono solo dati del registro.
- **Windows**: eseguibile compilato, mai avviato.
