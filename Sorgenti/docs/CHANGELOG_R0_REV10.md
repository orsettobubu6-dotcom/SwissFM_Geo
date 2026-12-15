# SwissFM Geo 0.4.44.24 DEV · R0 REV10 — changelog REV7–REV9 corretti

Base: R0 REV9 (impronta sorgenti `839390502497b81a591f00fa7324f0faeb909eecd265bab6dd02b6e7c9d77bc8`). La versione applicativa resta 0.4.44.24 DEV. Nessun gate approvato. G00 e G02 restano aperti.

**Questa revisione cambia solo documenti.** Nessun file sotto `src/`, `tests/`, `tools/` o `web/` è diverso dalla REV9: l'impronta dei sorgenti cambia perché i changelog ne fanno parte.

## Perché

I changelog delle REV7, REV8 e REV9 sono stati riletti da due revisori automatici che non conoscevano il lavoro precedente: uno ha letto solo i documenti, l'altro li ha confrontati con il codice e con le differenze di ogni revisione (`QA/REVISIONE_EGM_CHANGELOG_REV7_REV9.md` nella radice del kit). Non hanno trovato affermazioni false, ma undici imprecisioni e diversi passaggi che un lettore nuovo non può seguire.

## Correzioni ai changelog

Ogni changelog corretto porta in testa una nota che rimanda qui.

| Changelog | Cosa è stato precisato |
|---|---|
| REV7 | quali erano i quattro FAIL di G00; cosa succede a una riconsegna dopo un ripristino, con e senza identificativo; quando parte la migrazione e quale valore vince se una chiave è in entrambe le tabelle; la riga di registro è di nuovo un errore e copre i codici SQLite 5, 6, 10 e 13; una prova REV6 ha cambiato attesa; file fuori da `Sorgenti` |
| REV8 | con quale flusso è stata fatta la corsa Windows; il rifiuto con uscita 4 vale per gli errori Windows 32 e 33 e viene prima della diagnosi di archivio guasto; conteggio dei sei controlli e ruolo di DB-006 (b); `FileShare.ReadWrite` e `Delete`; il confronto CR LF è incondizionato; cos'è il limite 26.4.3; i flussi del kit stanno sotto `Sorgenti/.github/workflows/`; file fuori da `Sorgenti` |
| REV9 | cinque strumenti e una suite, non quattro; chi ha fatto la revisione del codice; `sha256_del_log` vale anche per `esiti.tsv` e ripiega sul testo se il file non c'è; tre tentativi in tutto, al massimo 0,4 s; due asserzioni cambiano anche su Linux nel testo (unione v0.4.35, argomenti di `icacls`); accettazione del titolare del 15.12.2026; ExperimentalChecks 159; elenco dei file modificati |

Una correzione riguarda l'accettazione del titolare: la REV9 diceva che le cinque asserzioni cambiavano «solo per Windows». La prova degli argomenti di `icacls` gira su ogni sistema e la sua attesa è cambiata anche su Linux, dove passa come prima.

## Parole usate nei changelog di questo ramo

| Parola | Significato |
|---|---|
| Collector (Raccoglitore) | il programma che riceve le letture dei sensori, anche via MQTT, e le scrive nell'archivio SQLite |
| Geo | l'applicazione che legge l'archivio e lo presenta; il prodotto intero si chiama SwissFM Geo |
| kit | la cartella consegnata: `Sorgenti/`, gli script Windows, `LEGGIMI.md`, `SHA256SUMS`; la sua radice è la radice del repository |
| impronta sorgenti | lo sha256 calcolato da `tools/manifest_sorgente.py` su tutti i file di `Sorgenti`; identifica una revisione |
| titolare | il proprietario del progetto: decide gate, immagini di riferimento, deroghe alle regole |
| gate, G00, G02 | i traguardi della tabella di marcia del titolare. G00: la 0.4.44.24 senza regressioni su Linux e Windows. G02: acquisizione affidabile senza perdite. Un gate lo approva solo il titolare, su un ambiente autorizzato |
| sequenza G00 | i 54 passi di `tools/baseline_g00.sh` |
| prova di sviluppo | una prova eseguita fuori dall'ambiente autorizzato: informa, ma non vale come evidenza per un gate |
| asserzione storica | ciò che pretende un controllo o una suite delle versioni fino alla 0.4.44.24; la regola del progetto vieta di cambiarla per far passare una prova |
| R0, REVn | la fase di recupero della compatibilità e le sue revisioni di sviluppo |
| impronta logica v1 | lo sha256 del contenuto dell'archivio (non del file) usato da copia e ripristino; elenca le tabelle che conta |
| riferimento | il file `.verifica.json` accanto a una copia di sicurezza, con `file_sha256` e impronta logica |
| ricevuta | la riga che ricorda un messaggio MQTT già scritto, per riconoscerne la riconsegna |
| quarantena | dove finisce un messaggio che contraddice una ricevuta, senza toccare la lettura originale |
| identificativo del produttore | l'ID che il sensore mette nel messaggio; senza, il messaggio è «anonimo» |
| spool sperimentale | la modalità con coda persistente, disattivata; l'altra è la modalità ordinaria |
| manifesto, evidenza | i file con cui gli strumenti di qualifica dichiarano i log di una corsa e le loro impronte; il verificatore le ricalcola |
| canarino | la prova CI-006: un comando che deve fallire, per dimostrare che un errore ferma il job |
| profilo `linux156` | le immagini di riferimento per Chromium 156 con i caratteri di Debian 13, del laboratorio di riferimento |

## Verifiche

- `git diff` tra la REV9 e questa revisione, limitato a `Sorgenti/src`, `Sorgenti/tests`, `Sorgenti/tools` e `Sorgenti/web`: vuoto.
- Le corse della REV9 (G00 su Linux, Windows, sonda Mosquitto, `QA/ESITO_REV9.md`) valgono per il codice, che è identico, ma portano l'impronta della REV9: per un'evidenza legata a questa impronta vanno ripetute.

## File modificati rispetto alla REV9

- `docs/CHANGELOG_R0_REV7.md`, `CHANGELOG_R0_REV8.md`, `CHANGELOG_R0_REV9.md`, `CHANGELOG_R0_REV10.md` (nuovo), `README.md`, `MANIFEST_V044424.txt`
- Fuori da `Sorgenti`: `LEGGIMI.md`, `crea_windows.py`, `SHA256SUMS`, `Windows/prepara.py`, `Windows/SwissFM.nsi`.
