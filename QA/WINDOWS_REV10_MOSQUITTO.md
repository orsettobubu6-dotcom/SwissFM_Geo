# Sonde Mosquitto su Windows · R0 REV10 (B05, B06, B07)

**Natura della prova:** prova di sviluppo su un runner GitHub, non su una CI autorizzata. Non è evidenza di gate.

- Corsa: run `49626988342`, commit `decfb07`, runner `windows-2022`
- Candidato: REV10, impronta sorgenti `da30039a8878edfd52fafb4fcb8cb674e542bb727d747ff07a75932d5e82aad4` (calcolata sul runner, uguale a Linux)
- Broker: Mosquitto 2.0.18 vero, scaricato da mosquitto.org e controllato contro la sua impronta SHA-256
- Collector vero (build Release, avviato con `dotnet`), modalità ordinaria, QoS 1
- Flusso: `.github/workflows/windows-mosquitto.yml`
- Evidenze: `QA/windows_rev10_mosquitto/` (i due rapporti e il log del job)

## B05–B06 · consegna con guasti reali (`QA/sonda_mqtt_ordinaria_rev7.py`)

| Scenario | Attese | Perse | Doppie | Riconsegne DUP | Kill |
|---|---|---|---|---|---|
| S1 consegna semplice | 200 | 0 | 0 | 0 | 0 |
| S2 Collector fermo, 300 letture in coda, riavvio | 350 | 0 | 0 | 0 | 1 |
| S3 kill sotto carico, con ID | 3'000 | 0 | 0 | 4 | 6 |
| S4 riavvio del broker con sessione conservata | 400 | 0 | 0 | 20 | 0 |
| S5 broker ucciso, sessione persa, riconnessione | 300 | 0 | 0 | 0 | 0 |
| S6 archivio bloccato in scrittura per 12 s | 220 | 0 | 0 | 0 | 0 |
| S7 kill sotto carico, senza ID, payload diversi | 2'000 | 0 | 0 | 4 | 5 |
| S8 carico con ID e kill | 10'300 | 0 | 0 | 20 | 1 |

Totale: 16'770 letture, 0 perse, 0 doppie.

## B07 · ripristino (`QA/sonda_ripristino_mqtt.py`)

| Scenario | Attese | Perse | Doppie | Riconsegne DUP |
|---|---|---|---|---|
| R1 copia a programma acceso, altre letture, kill, ripristino, riavvio, rinvio | 600 | 0 | 0 | 0 |
| R2 letture con ID in coda al broker durante il ripristino | 450 | 0 | 0 | 0 |
| R3 come R2, senza ID | 450 | 0 | 0 | 0 |
| R4 letture con ID in volo al kill, riconsegnate dopo il ripristino | 450 | 0 | 0 | 20 |
| R5 come R4, senza ID | 450 | 0 | 0 | 20 |

Totale: 2'400 letture, 0 perse, 0 doppie. Come su Linux, in R1 le 200 letture confermate dopo la copia spariscono con
il ripristino finché il produttore non le rinvia.

## Differenze rispetto alla corsa Linux

- **Congelamento del Collector:** sospensione del processo di Windows al posto dei segnali di Linux.
- **S4:** su Windows il broker non si può chiudere con garbo dall'esterno. Salva la sessione ogni secondo e viene
  terminato dopo un salvataggio: lo scenario è un «broker terminato con sessione appena salvata», non un arresto ordinato.
- **«kill -9»** nei nomi degli scenari: su Windows è la terminazione forzata del processo.

## Limiti

- Una sola corsa, un solo runner.
- Il Collector è avviato con `dotnet`, non dal file `.exe` pubblicato né dall'installatore.
- S6: in 12 s il blocco non supera l'attesa di SQLite, quindi né la riga di registro né la frase della pagina compaiono (come su Linux).
- Il limite noto (messaggio senza ID identico al precedente sullo stesso numero di pacchetto) non è né riprodotto né escluso.
- Non provati: disco pieno, TLS e credenziali del broker, durata di più giorni, Geo, modalità durevole sperimentale.
