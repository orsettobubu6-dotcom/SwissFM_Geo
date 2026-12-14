# SwissFM Geo 0.4.44.24 DEV · R0 REV6 — prove del registro delle ricevute MQTT

Base: R0 REV5 (impronta sorgenti `a21fb22178969b747b4f5b478986e881599c64ad4b63a503acad3af15aa72b07`). La versione applicativa resta 0.4.44.24 DEV, come nella REV5. Nessun gate approvato. G00 e G02 restano aperti. Le prove offline di questa revisione non sostituiscono la sequenza nativa con Mosquitto del collaudo.

## Perché

La REV5 ha introdotto `src/SwissFm.Collector/Archivio/ConsegneMqtt.cs`: nella modalità ordinaria la conferma QoS 1 segue una ricevuta scritta nella stessa transazione SQLite della lettura. Il file non aveva alcuna prova (CODING_STANDARDS, regola 2) e la REV5 non aveva un changelog. Il collaudo REV4 lasciava aperti B06 · DUP (3 casi su 12 senza lettura) e G02-C04 sul percorso ordinario.

## Prove nuove (offline, senza broker)

`tests/SwissFm.ExperimentalChecks/RicevuteOrdinarieRev6.cs`, chiamato da `Program.cs`. L'arresto è simulato a livello di archivio: «prima del commit» significa che la prima consegna non ha raggiunto SQLite; «dopo il commit» che è stata salvata ma la conferma non è partita. Ogni caso usa un archivio nuovo, un riavvio (nuovo `Archivio` sullo stesso file), una sessione ripresa e la riconsegna con DUP e lo stesso numero di pacchetto.

| Arresto | Evento | REV4 (collaudo, Mosquitto) | REV6 (offline) |
|---|---|---|---|
| Prima del commit | Ora e ID | 1 lettura | 1 lettura |
| Prima del commit | Solo ID | 0 letture | 1 lettura |
| Prima del commit | Senza ora e ID | 0 letture | 1 lettura, con sessione nota |
| Dopo il commit | Ora e ID | 1 lettura | 1 lettura, riconsegna riconosciuta |
| Dopo il commit | Solo ID | 1 lettura | 1 lettura, riconsegna riconosciuta |
| Dopo il commit | Senza ora e ID | 1 lettura | 1 lettura, riconsegna riconosciuta |

Una seconda riconsegna dello stesso pacchetto non aggiunge mai letture. Le colonne non vanno sommate: la REV4 è misurata con il broker, la REV6 solo sull'archivio.

Altre prove: duplicato identico di un produttore ignorato anche con un pacchetto nuovo; duplicato discordante in quarantena senza toccare la misura originale e senza doppio conteggio alla riconsegna (G02-C04, percorso ordinario); ricevute distinte per sorgente; identità malformata mai trasformata in misura; passaggio allo spool sperimentale rifiutato su un archivio ordinario; copia RETAIN senza ora che non consuma l'identificativo; sessione ripresa mai osservata trattata come sconosciuta; limite delle ricevute rispettato in modo atomico (nessuna lettura, ricevuta o contatore parziale), con i duplicati noti e i messaggi anonimi ancora gestiti al limite.

Risultati su Linux con SDK 10.0.100: ExperimentalChecks 149 PASS, 0 FAIL (prima 84; 65 nuove). ContractChecks invariati: 524 superati, 0 falliti, 21 saltati, stesso elenco della REV5.

## Limite noto, documentato da una prova

Un messaggio **senza identificativo** che ha gli stessi byte del messaggio precedente con lo stesso numero di pacchetto, perso prima del commit, è preso per la riconsegna di quel messaggio e non viene salvato. MQTT riusa il numero di pacchetto dopo la conferma e l'archivio non può sapere se la conferma precedente è arrivata al broker. Riguarda per esempio un sensore senza ora che ripete lo stesso valore. Con un identificativo del produttore l'ambiguità scompare (stessa prova, seconda metà). Raccomandazione invariata: ID stabili per ogni produttore e ora del sensore. La prova si chiama «REV6 LIMITE NOTO» e non è una correzione.

## Contropressione e avviso del registro delle ricevute

- Registro pieno (100’000 identità, oppure quarantena piena): prima il gestore della consegna trattava `SpoolSaturoException` come un errore generico, chiudeva la connessione e si ricollegava ogni pochi secondi, con un messaggio generico. Ora la tratta come il disco pieno: nessuna conferma, nessuna riconnessione, nuovo tentativo ogni 3 secondi e una frase esplicita nella pagina (`ServizioMqtt.FraseRegistroPieno`). Nessuna ricevuta scade da sola: la regola di conservazione resta una decisione del titolare.
- Avviso anticipato all’80 % del limite (`Archivio.StatoRicevuteMqtt`, `StatoCollegamento.AvvisoRicevute`): la pagina lo mostra quando non c’è nulla di più urgente. La lettura dello stato non crea tabelle né chiavi.
- Nessun cambiamento della politica di ammissione, delle chiavi salvate o dello schema.

## File modificati rispetto alla REV5

| File | Motivo |
|---|---|
| `src/SwissFm.Collector/Archivio/ConsegneMqtt.cs` | Costanti pubbliche del limite e della soglia; `StatoRicevuteMqtt` in sola lettura. |
| `src/SwissFm.Collector/Acquisizione/Servizi.cs` | Registro pieno gestito come contropressione; avviso anticipato a ogni giro del collegamento. |
| `src/SwissFm.Collector/Acquisizione/StatoCollegamento.cs` | Frase di avviso del registro, dopo le frasi più urgenti. |
| `src/SwissFm.Collector/SwissFm.Collector.csproj` | `InternalsVisibleTo` per le prove sperimentali. |
| `tests/SwissFm.ExperimentalChecks/Program.cs` | Chiamata delle prove nuove. |
| `MANIFEST_V044424.txt` | Rigenerato come nella REV5 (la versione non cambia). |
| `README.md` | Riga di testa con il riferimento a questa revisione. |

Nuovi file: `tests/SwissFm.ExperimentalChecks/RicevuteOrdinarieRev6.cs`, `docs/CHANGELOG_R0_REV6.md`.

Fuori da `Sorgenti`: `LEGGIMI.md`, `crea_windows.py`, `SHA256SUMS`, `Windows/prepara.py` e `Windows/SwissFM.nsi` portano il nome REV6 e la nuova impronta.

## Da fare nel laboratorio

1. Ripetere la sequenza «Riconsegne» con Mosquitto (12 casi) e il carico da 10’300 letture su questa copia.
2. Riprodurre il limite noto con un broker vero e decidere se accettarlo o vietare i messaggi anonimi QoS 1.
3. Decisione del titolare sulla conservazione delle ricevute (oggi nessuna scadenza: a 10 sensori al minuto il limite si raggiunge in circa 7 giorni).
4. B07: riavvio di Geo e avanzamento del checkpoint sulla copia.

## Nota per la compilazione

In una copia Git con formato oggetti SHA-256 l'SDK 10.0.100 non legge le informazioni del repository (`Unsupported repository extension 'objectformat'`). Compilare con `-p:EnableSourceControlManagerQueries=false` oppure da una copia senza `.git`.
