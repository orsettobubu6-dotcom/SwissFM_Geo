# Revisione «pesce rosso» dei changelog REV7–REV9

Metodo: Elephant-Goldfish Model (google/elephant-goldfish-model, commit 9e9b717), due revisori senza la memoria della conversazione. Uno ha letto solo i tre changelog; l'altro li ha confrontati con il codice e con le differenze di ogni revisione. Nessun file del kit è stato cambiato: i changelog stanno dentro l'impronta dei sorgenti, quindi le correzioni qui sotto sono proposte per la prossima revisione.

## Esito

Nessun punto bloccante: i changelog non citano nulla che non esista e non descrivono un comportamento che il codice non ha. Le affermazioni verificate una per una sono elencate in fondo.

## Imprecisioni rispetto al codice (da correggere nei changelog)

| # | Dove | Cosa dice | Cosa fa il codice |
|---|---|---|---|
| 1 | REV9, asserzioni storiche | «tutte e solo per Windows; su Linux identiche» | la prova degli argomenti di `icacls` gira su ogni sistema: la sua attesa `(R)` → `(RD)` è cambiata anche su Linux |
| 2 | REV7, correzione 2 | la riga di registro torna a «could not be stored» | la riga passa anche da avviso a errore e porta il numero di letture in attesa; il ramo copre i codici SQLite 5, 6, 10 e 13, non solo «occupato» |
| 3 | REV7, correzione 1 | migrazione «una volta, alla prima sessione» | parte anche alla prima ammissione QoS 1 ed è ricontrollata a ogni nuova connessione di scrittura; se una chiave esiste in entrambe le tabelle vince `consegne_mqtt` e l'altra è cancellata |
| 4 | REV8, prodotto | «se il sistema rifiuta, esce con codice 4» | solo per gli errori Windows 32 e 33; un altro rifiuto (accesso negato) finisce nel ramo generico con un'altra frase; il controllo viene prima della diagnosi di archivio guasto |
| 5 | REV9, strumenti | impronta dei byte «per un log» | vale anche per `esiti.tsv`; se il file non esiste torna in silenzio all'impronta del testo |
| 6 | REV9, prodotto | «riprova tre volte a 200 ms» | tre tentativi in tutto, due attese: al massimo 0,4 s |
| 7 | REV9, perché | «quattro strumenti» | la tabella ne nomina sei in cinque righe |
| 8 | REV7, prove | le prove REV6 hanno «le stesse attese» | una ha cambiato attesa (la tabella non c'è e `archivio_meta` ha una riga) |
| 9 | REV8, tabella | lettura con `FileShare.ReadWrite` | `ReadWrite` e `Delete` |
| 10 | REV8 e REV9 | unione v0.4.35 «solo per Windows» | la sostituzione CR LF è incondizionata; su Linux non ha effetto |
| 11 | REV7–REV9, file modificati | elenco dei file | mancano il flusso `.github/workflows/windows-dev.yml` alla radice e i file sotto `QA/`; la REV9 non ha elenco |

## Punti che un lettore nuovo non segue

- Due «prime esecuzioni su Windows» (REV8 e REV9) senza dire in cosa differiscono; la REV8 dice che i flussi «non partono» e la REV9 ne esegue uno.
- REV7: 4 FAIL di G00 citati, solo 2 spiegati; nessun esito di G00 dopo la correzione.
- «Asserzioni storiche» non è definito; la regola che le vieta compare solo nella REV9; la REV8 conta DB-006 sia tra i difetti del prodotto sia tra quelli dei controlli.
- Termini mai spiegati: gate, G00, G02, kit, titolare, prova di sviluppo, impronta logica v1, limite 26.4.3, SP-5 caso 2, manifesto, evidenza, canarino, profilo `linux156`.
- Dopo un ripristino non è detto se una riconsegna è riconosciuta o persa.

## Errore trovato nelle mie note QA (corretto)

`QA/WINDOWS_REV7_CI.md` e i miei messaggi riportavano «ExperimentalChecks 173 su 173» su Windows. Il numero giusto è 159, come su Linux: il conteggio sommava le 14 prove di avvio del passo successivo dello stesso job. Ricontato sui log della REV9 e rieseguito su Linux (159 PASS).

## Verificato come esatto

Impronte di base delle tre revisioni; tabella `consegne_mqtt` creata solo con MQTT; ricevuta e lettura nella stessa transazione; tabella fuori dall'impronta logica v1 e dentro la copia; nuova identità dopo il ripristino; 10 prove nuove nella REV7; `ApertoDaAltri` solo su Windows, dopo il blocco e prima della pulizia, uscita 4 e frase già esistente; `ClearAllPools`; N-7 e DB-006 (b) come descritti; `shutil.which`; sonda `CON`; `testo_di_log` e log non UTF-8; due prove `test_REV9_…`; conteggi Linux 524 / 0 / 21 e delle suite degli strumenti; file `src` e `tests` elencati uguali alle differenze.

Non verificabile leggendo: i comportamenti dichiarati di Windows e lo scenario dell'antivirus.
