# SwissFM Geo 0.4.44.24 DEV · R0 REV7 — compatibilità delle suite storiche dopo la correzione MQTT

> Testo corretto nella R0 REV10 dopo una rilettura contro il codice (vedi `CHANGELOG_R0_REV10.md`). Il codice di questa revisione non è cambiato.

Base: R0 REV6 (impronta sorgenti `8b0f13615fb9db30693f5a8ab0c6ef7672f0c52a303bbe3b331a6788f263a23d`). La versione applicativa resta 0.4.44.24 DEV. Nessun gate approvato. G00 e G02 restano aperti.

## Perché

La sequenza G00 eseguita sulla REV6 (`QA/g00_rev6_linux_corsa2/`, prova di sviluppo) ha dato 45 PASS, 4 FAIL e 5 NOT_RUN. I quattro FAIL erano: `test_base_v0443` e `test_raccoglitore_v0431`, due suite storiche che fallivano per effetto della correzione MQTT della REV5 (la conferma QoS 1 data solo dopo il commit SQLite, con una ricevuta nella stessa transazione); `browser_visiva_v04432` (vedi «Non corretto qui»); il passo finale `REG431-020`, che fallisce se un passo prima di lui è fallito. Questa revisione ripara le prime due nel prodotto, senza cambiare le asserzioni delle suite storiche (quelle delle versioni fino alla 0.4.44.24, cioè non le prove REV6 e REV7 di questo ramo).

## Correzioni

1. **Stato delle consegne MQTT fuori da `archivio_meta`.** Dalla REV5 sessione, numeri di pacchetto, ricevute, quarantena e contatori stavano in `archivio_meta`. La copia di sicurezza storica conta in quella tabella una sola riga, l'identità dell'archivio (`test_base_v0443`). Ora stanno nella tabella `consegne_mqtt(chiave, valore)`.
   - La tabella nasce solo all'apertura di una sessione MQTT o alla prima consegna QoS 1, mai con `Apri()`. L'elenco `Schema` di `Archivio.cs` non cambia.
   - Ricevuta e lettura restano nella stessa transazione SQLite.
   - La tabella non entra nell'impronta logica v1, come `ripristini`. La copia è una copia del file: porta con sé le ricevute della stessa istantanea delle letture. Dopo un ripristino l'identità dell'archivio cambia, la sessione risulta sconosciuta e i numeri di pacchetto sono azzerati; le ricevute con identificativo del produttore restano valide, quindi la riconsegna di un messaggio con identificativo è riconosciuta anche dopo il ripristino. Per un messaggio senza identificativo non c'è più memoria del numero di pacchetto: una riconsegna DUP senza identificativo e senza ora in una sessione sconosciuta è scartata come ripetuta (prova REV6 «anonymous DUP in unknown session»). La sessione è segnata «sconosciuta» solo se il broker dichiara una sessione ripresa; con una sessione nuova è registrata la sessione nuova. `file_sha256` del riferimento copre tutto il file. Un'impronta logica v2 che includa la tabella è una decisione del titolare.
   - Un archivio scritto dalla REV5 o dalla REV6 è migrato alla prima apertura di sessione MQTT o alla prima ammissione QoS 1, nella stessa transazione; il controllo è ripetuto a ogni nuova connessione di scrittura e non trova più nulla da spostare. Se una chiave esiste in entrambe le tabelle resta il valore di `consegne_mqtt` e quello di `archivio_meta` è cancellato. Prima della migrazione lo stato del registro resta leggibile e il passaggio allo spool sperimentale resta rifiutato.
2. **Archivio occupato: testi storici.** Quando SQLite non lascia scrivere (codici 5 occupato, 6 bloccato, 10 errore di lettura/scrittura, 13 disco pieno) la conferma QoS 1 resta trattenuta, come nella REV5. La riga di registro torna a contenere «could not be stored»; è di nuovo di livello errore (nella REV5 era un avviso) e dice quante letture aspettano e la pagina torna a dire che l'archivio non si lascia scrivere e quante letture aspettano (`test_raccoglitore_v0431`). La frase propria resta solo per il registro delle consegne pieno.

## Prove

- `tests/SwissFm.ExperimentalChecks/RicevuteOrdinarieRev6.cs`: le interrogazioni delle prove REV6 leggono la tabella nuova. Le attese sono le stesse, tranne una: la prova «reading the ledger state writes nothing» ora pretende che la tabella non esista e che `archivio_meta` abbia una riga; 10 prove nuove «REV7» su tabella creata solo quando serve, `archivio_meta` con la sola identità, copia storica riuscita, impronta v1 senza la tabella, ricevute nella copia, migrazione REV5/REV6 e riconsegna riconosciuta dopo la migrazione.
- Linux, SDK 10.0.100: ExperimentalChecks 159 PASS, 0 FAIL. ContractChecks 524 superati, 0 falliti, 21 saltati, stesso elenco. `test_base_v0443` 125 su 125. `test_raccoglitore_v0431` 111 su 111.
- Esito della sequenza G00 su questa revisione: vedere `QA/` nella radice del kit.

## Non corretto qui

- **Regressione visiva.** Nel profilo predefinito «storico» i riferimenti mostrano la versione 0.4.43.3 e quattro immagini differiscono solo per l'etichetta della versione. Il progetto prevede già il profilo `SWISSFM_QA_VISIVO=linux156`, con riferimenti che portano l'etichetta 0.4.44.24, da eseguire con Chromium 156 e i caratteri del banco Debian 13. Su un banco diverso (Chromium 158, altri caratteri) quel profilo differisce in tutte le 12 immagini per la resa. I riferimenti non sono stati rigenerati: quelli storici sono conservati intatti e quelli del profilo Linux si rigenerano solo nel laboratorio di riferimento.
- **Prove di aggiornamento** (REG-002 … REG-006, REG-017, REG-018): servono i sorgenti 0.4.41 … 0.4.43.2 in `SWISSFM_REL_BASE`.
- Il limite noto dei messaggi senza identificativo (REV6) è invariato.

## File modificati rispetto alla REV6

| File | Motivo |
|---|---|
| `src/SwissFm.Collector/Archivio/ConsegneMqtt.cs` | Tabella `consegne_mqtt`, creazione su richiesta, migrazione, lettura dello stato. |
| `src/SwissFm.Collector/Archivio/Spool.cs` | Il rifiuto del cambio di modalità guarda la tabella nuova e le chiavi non migrate. |
| `src/SwissFm.Collector/Acquisizione/Servizi.cs` | Riga di registro e frase storiche per l'archivio occupato. |
| `tests/SwissFm.ExperimentalChecks/RicevuteOrdinarieRev6.cs` | Tabella nuova nelle interrogazioni; 10 prove REV7. |
| `MANIFEST_V044424.txt`, `README.md` | Rigenerato; riga di testa. |

Nuovo file: `docs/CHANGELOG_R0_REV7.md`. Fuori da `Sorgenti`: `LEGGIMI.md`, `crea_windows.py`, `SHA256SUMS`, `Windows/prepara.py`, `Windows/SwissFM.nsi` (etichetta e impronta della revisione), e le note e le evidenze sotto `QA/`.
