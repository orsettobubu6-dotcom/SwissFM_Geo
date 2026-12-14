# Verifica v0.4.14 — Messaggi

Data: 26.11.2026. Ambiente: Linux x64, .NET 10. **Il pacchetto Windows non è mai stato avviato.**
Chiude i difetti 3, 10, 11, 12 e 14 del beta test completo della v0.4.11.1. In più corregge un difetto nuovo, trovato durante queste prove (vedi «La data di oggi»).

## Cosa cambia

| Difetto | Prima | Ora |
|---|---|---|
| 3 · La conferma non scompare | Il messaggio in basso restava fino al successivo: dopo un'azione senza esito si leggeva ancora la conferma di quella precedente | Scompare da solo: dopo 6 secondi se è breve, fino a 15 se è lungo. Un messaggio nuovo fa ripartire il tempo |
| 12 · Codici interni | «Registrazione completata: ID 1. DRAFT», «… ASSIGNED» | Una frase per ogni modulo: «Intervento n. 1 creato in bozza.», «Intervento n. 1: ora è assegnato.», «Fattura n. 2 verificata: ora è nei costi.» |
| 11 · Testi tecnici | «Campo non valido: new_status», «Risorsa non presente nel portafoglio autorizzato», «Ordine assente», «Righe non quadrate», «Backup target non vuoto», prefisso «Error:» | «Campo obbligatorio mancante: stato.», «Contratto n. 12: non esiste in questo portafoglio oppure non è accessibile.», «Intervento non trovato in questo portafoglio: controllare il numero.», «La somma delle righe non corrisponde al totale della fattura.», «Il file di destinazione esiste già: scegliere un nome nuovo.» |
| 14 · Ricerca con caratteri non validi | Rispondeva «riprovare più tardi», come per un guasto di rete | Rifiutata subito: «La ricerca contiene caratteri non validi: scrivere solo via, numero, località o EGID.» |
| 10 · Banca dati di zero byte | Trattata come una banca dati vecchia da aggiornare; «Primo avvio» si rifiutava | Conta come assente: «Primo avvio» la sostituisce. Un file con dati non viene mai sovrascritto |

Riscritti in tutto 35 messaggi brevi del server (intervento, piano, budget, contatore, canale, componente, fattura, allarme). Uno è rimasto com'era, «Documento già registrato», perché la finestra della fattura lo riconosce dal testo.

Chi non esiste e chi è in un altro portafoglio ricevono la stessa frase: il messaggio non rivela se un numero esiste altrove.

## Comandi

| Caso | Prima | Ora |
|---|---|---|
| `--status` o `--prepare` su un file danneggiato | «SQLite Error 26: 'file is not a database'» | «… non è una banca dati leggibile, oppure è danneggiata o in uso esclusivo da un altro programma. Ripristinare l'ultima copia di sicurezza.» |
| Manca la cartella `db\schema` | «Could not find a part of the path …» | «Nella cartella del programma manca un file necessario (cartella db\schema): scaricare di nuovo il pacchetto completo.» |
| Manca la cartella `web\dist` | «Compilare web/ con npm ci && npm run build. API attive.» | «SwissFM Geo è avviato, ma l'interfaccia non c'è: nella cartella del programma manca web\dist. Scaricare di nuovo il pacchetto completo …» |

## La data di oggi (difetto nuovo)

Il server prendeva «oggi» dall'ora UTC. In Svizzera, nella prima ora dopo mezzanotte (due ore in estate), la data di oggi era rifiutata come futura: una fattura con la data del giorno non si registrava. Il 1° gennaio, nella stessa ora, era rifiutato l'anno nuovo.

L'ho trovato perché una prova è girata alle 00:00: 5 controlli funzionali sulle fatture sono falliti, e fallivano anche sulla v0.4.13.

Ora «oggi» è il giorno del computer su cui gira il programma. I messaggi sono due e distinti: «Data non valida: data del documento.» e «La data non può essere futura: data del documento.» Stessa correzione nell'interfaccia per il limite massimo di due campi data.

Resta com'è la telemetria, che lavora in UTC per scelta (ora delle letture).

## Prove eseguite sulla versione consegnata

| Prova | Esito |
|---|---|
| Compilazione C# con avvisi come errori | 0 avvisi, 0 errori |
| Controllo dei tipi TypeScript e compilazione dell'interfaccia | senza errori |
| Controlli di contratto | 91 superati, 0 falliti, 20 saltati (2 nuovi) |
| Sicurezza delle rotte | 213 su 213, 111 rotte |
| Utenti e doppio controllo | 29 su 29 |
| Funzionale | 96 su 96 (dopo la correzione della data; prima 91) |
| Registro federale in linea | 34 su 34 |
| Modelli dell'interfaccia | 22 file su 22 |
| Browser, messaggi (nuova) | 10 su 10 |
| Browser, tutti i moduli della scheda | 27 inviati, 26 riusciti; il 27° è rifiutato apposta e ora risponde «Campo obbligatorio mancante: stato.» |
| Browser, regressioni due portafogli (v0.4.11, v0.4.11.1) | 17 su 17, 11 su 11 |
| Browser, letture (v0.4.12) e regola contratti (v0.4.13) | 16 su 16, 8 su 8 |
| Browser, giro delle pagine | 80 pagine, nessun errore |
| Browser, fatture (v0.4.6, v0.4.7) | tutte superate |
| Browser, promemoria e decisione (v0.4.9, v0.4.10) | 13 su 16 e 16 su 18: vedi sotto |
| Comandi su file vuoto, danneggiato, cartelle mancanti | 7 casi, tutti con il messaggio atteso |

### Le 5 prove non superate

Le prove del browser delle v0.4.9 e v0.4.10 contengono numeri di giorni scritti a mano il 25.11 («tra 5 giorni», «mancano 36 giorni»). Eseguite il 26.11 trovano un giorno in meno. Ho letto i 5 testi prodotti: le date e i conteggi sono giusti. Le prove vanno riscritte con date relative; non l'ho fatto in questa versione.

Una prova di sicurezza aveva lo stesso problema della mezzanotte (finestra temporale scritta in UTC ma calcolata sul giorno locale): corretta la prova, non il programma.

## Limiti

- Windows mai avviato.
- I messaggi riscritti sono i più frequenti, non tutti: restano testi brevi in aree meno usate (telemetria, allarmi, parametri delle liste).
- Non c'è una prova automatica della scomparsa del messaggio fuori dal browser.
- Nessuna rotta nuova, nessuna tabella nuova. Chi legge i testi d'errore da un proprio programma li trova cambiati.
