# SwissFM Geo 0.4.44.24 DEV · R0 REV11 — revisione unica di correzione

Base: R0 REV10 (impronta sorgenti `da30039a8878edfd52fafb4fcb8cb674e542bb727d747ff07a75932d5e82aad4`). La versione applicativa resta 0.4.44.24 DEV. Nessun gate approvato. G00 e G02 restano aperti.

Questa revisione raccoglie in una volta sola le correzioni previste dalla «Fase C» della roadmap operativa
(`QA/ROADMAP_OPERATIVA_REV10.md`, fuori dal kit). Nessuna asserzione storica è stata cambiata, tolta o saltata.

## 1. Ricevute MQTT: scadono per età

Prima nessuna ricevuta scadeva: con 10 sensori al minuto il registro (100'000 ricevute) si riempiva in circa 7 giorni.

- Nuova chiave `conservazione_ricevute_giorni` in `sensori.json`: da 1 a 3650, 30 se manca. Un valore sbagliato è rifiutato
  come gli altri errori di configurazione. I file esistenti si caricano come prima.
- Una ricevuta più vecchia di quei giorni viene tolta dentro la normale transazione di scrittura, le più vecchie per prime,
  al massimo 200 per scrittura. Il contatore resta esatto.
- **L'età non è misurata sull'orologio del computer.** È misurata su un orologio del registro, che avanza solo quando arriva
  una consegna QoS 1 e al massimo di un'ora per consegna. Una ricevuta non scade mai prima dei giorni impostati, e il tempo
  a programma spento non la invecchia. Dove arriva meno di un messaggio all'ora le ricevute vivono più a lungo; la pagina lo dice.
- Gli archivi delle REV5–REV10 vengono aggiornati alla prima sessione MQTT (una colonna e un indice in più su
  `consegne_mqtt`). Le ricevute già presenti partono dall'età zero.
- Con il registro ancora pieno resta il comportamento della REV6: conferme trattenute e spiegazione sulla pagina.
- `/api/stato` e la pagina dicono quante ricevute sono conservate e dopo quanti giorni scadono.

**LIMITE NOTO.** Scaduta la ricevuta, un evento che il produttore rimanda con lo stesso ID viene scritto una seconda volta se
non porta un'ora, o se porta un'ora più vecchia di 7 giorni. Se porta un'ora recente lo ferma la chiave delle letture
(sensore, istante). Le riconsegne del punto di raccolta non sono toccate. Due prove chiamate «LIMITE NOTO» lo fissano.

L'impronta dello schema dei dati del rapporto cambia per gli archivi che usano MQTT QoS 1, per via della colonna nuova.

## 2. Messaggi senza ID e senza ora: il limite diventa visibile

Un messaggio QoS 1 senza ID del produttore e senza ora, identico al precedente sullo stesso numero di pacchetto, non si
distingue da una riconsegna. **L'accettazione non cambia:** rifiutarli avrebbe rotto la compatibilità con la 0.4.43.3.
Il Raccoglitore ora li conta e, se ce ne sono, la pagina avvisa e spiega che un ID o un'ora tolgono il limite.

## 3. Copia di sicurezza: coperto anche lo stato delle consegne MQTT

La tabella `consegne_mqtt` entrava nella copia ma non nell'impronta logica: una copia con lo stato alterato risultava integra.

- «impronta logica v1» resta identica byte per byte.
- Accanto nasce «stato consegne v1», scritta nel file `.verifica.json` della copia solo se l'archivio ha usato MQTT.
- `--verifica-copia` fallisce (uscita 1) e `--ripristina` si rifiuta se lo stato delle consegne non corrisponde.
- Le copie fatte dalle revisioni precedenti si verificano e si ripristinano come prima.

**Limite.** Il file di verifica non è firmato: togliendo la nuova impronta, una copia passa per una copia precedente, che
resta valida. È il rischio già registrato sulla firma della copia.

## 4. Strumenti di qualifica su Windows

- `verifica_roadmap.py` e `firma_approvazione.py` scrivono sempre in UTF-8. Su Windows scrivevano nella codifica locale:
  chi li leggeva andava in errore al primo «», e `verifica_roadmap.py --json` si arrestava. Due prove nuove riproducono
  il caso anche su Linux.
- Quattro prove leggevano l'uscita degli strumenti senza dichiararne la codifica, e una scriveva `tree.hash` con il fine
  riga di Windows: ora sono portabili. Ciò che asseriscono è invariato.
- Nuovo controllo di contratto «SP-5, la domanda a SQLite»: dalla REV8 su Windows il rifiuto del ripristino arrivava
  prima che SQLite venisse interrogato. Il controllo apre una connessione nel momento giusto e prova che quel percorso
  rifiuta ancora, senza toccare nulla. SP-5 è invariato.

## 5. Impronta del solo codice e piattaforme delle suite

- `manifest_sorgente.py . --codice` stampa una seconda impronta, calcolata come la prima ma senza i documenti sotto `docs/`
  che nessun programma, controllo o strumento nomina. L'impronta dei sorgenti e il manifesto non cambiano di un byte.
  `README.md` e 29 documenti letti dai controlli restano dentro.
- Nuovo file `tools/suite_piattaforme.tsv`: per ogni suite della baseline dice se vale su Linux e Windows o solo su Linux,
  con il motivo. Cinque suite sono marcate «solo Linux» (`test_ci_v04433`, `test_correzioni_v0443`, `test_sqlite_v04431`,
  `test_riserve_v04431`, `test_cybersecurity_v04432`). Le altre restano visibili su Windows anche se contengono alcuni
  controlli validi solo su Linux.

## 6. Proposta di decisione sullo spool

`docs/adr/0007-il-punto-di-raccolta-fa-da-deposito.md`, in stato **proposta**: per MQTT il punto di raccolta fa da deposito,
lo spool durevole resta richiesto solo per i protocolli senza punto di raccolta. G02-C01 resta aperto finché il titolare non decide.

## Verifiche su Linux

| Verifica | REV10 | REV11 |
|---|---|---|
| Build Release con avvisi come errori | 0 avvisi | 0 avvisi |
| Controlli di contratto | 524 / 0 / 21 | 525 / 0 / 21 |
| ExperimentalChecks | 159 | 308 |
| `test_strumenti_v04432` | 115 | 125 |
| `test_verifica_roadmap` | 54 | 56 |

Gli esiti della sequenza G00 e delle corse su Windows stanno in `QA/ESITO_REV11.md`, fuori dal kit.

## Non verificato

- Su Windows nulla di questa revisione prima della corsa CI.
- La pagina del Raccoglitore in un browser vero per le parti nuove.
- Gli aggiornamenti dalle versioni 0.4.41–0.4.43.2: mancano i loro sorgenti.
- La modalità durevole sperimentale non è toccata.

## Debolezze note, non corrette qui

Dalle sonde di guasto sulla REV10 (`QA/SONDE_GUASTO_REV10.md`), nessuna perde dati: l'avviso di archivio bloccato arriva
dopo circa 31 secondi; il disco pieno non viene nominato; la pagina dice «1 letture aspettano» anche con molte in coda al
punto di raccolta; il registro scrive una sola riga per episodio.
