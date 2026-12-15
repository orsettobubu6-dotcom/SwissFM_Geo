# B05–B06 · Sonda con Mosquitto vero · R0 REV7

**Prova di sviluppo, non evidenza di gate.** Ambiente non autorizzato (contenitore Linux, Ubuntu 24.04), solo dati sintetici.

- Candidato: commit `542e6c0`, impronta sorgenti `aa5745a4a1babe9ea08c37dfda13950673aa3199f9e56b7236cc23789831d660`, build Release.
- Broker: Mosquitto 2.0.18 (pacchetto Ubuntu), isolato su 127.0.0.1.
- Collector vero, modalità MQTT **ordinaria** (senza interruttore sperimentale).
- Sonda: `QA/sonda_mqtt_ordinaria_rev7.py`. Ogni lettura attesa è confrontata una per una con l'archivio, nei due sensi; il solo conteggio non basta.
- Data: 2026-12-15. Evidenze: `QA/b05_b06_mosquitto_rev7/` (`report.json`, `esito.txt`).

| Scenario | Attese | Perse | Doppie | Riconsegne DUP del broker | kill -9 | Esito |
|---|---:|---:|---:|---:|---:|---|
| S1 consegna semplice, con ID | 200 | 0 | 0 | 0 | 0 | PASS |
| S2 Collector fermo, 300 letture in coda, riavvio | 350 | 0 | 0 | 0 | 1 | PASS |
| S3 kill -9 del Collector sotto carico, con ID | 3'000 | 0 | 0 | 7 | 6 | PASS |
| S4 riavvio del broker con sessione conservata | 400 | 0 | 0 | 20 | 0 | PASS |
| S5 broker ucciso, sessione persa, riconnessione | 300 | 0 | 0 | 0 | 0 | PASS |
| S6 archivio bloccato in scrittura per 12 s | 220 | 0 | 0 | 0 | 0 | PASS |
| S7 kill -9 sotto carico, senza ID, payload diversi | 2'000 | 0 | 0 | 6 | 5 | PASS |
| S8 carico con ID e kill -9 | 10'300 | 0 | 0 | 20 | 1 | PASS |

In ogni scenario: `archivio_meta` ha una riga sola, quarantena vuota, nessuno scarto, `integrity_check` ok, una ricevuta per ogni lettura con ID.

La sonda esistente del kit per la modalità durevole sperimentale (`tools/qualifica_mqtt_durevole_dev.py`, 4 cicli da 64 eventi) dà PASS sullo stesso candidato: `report_durevole.json`.

## Limiti di questa prova

- **Non sono i 12 casi «Riconsegne» del laboratorio**: quel copione non è nel kit. Gli scenari qui coprono gli stessi guasti, ma vanno ripetuti in laboratorio.
- **Il limite noto non è stato riprodotto né escluso.** Un messaggio senza ID con gli stessi byte del precedente sullo stesso numero di pacchetto richiede il riuso del numero (65'535 messaggi nella stessa sessione). S7 usa payload tutti diversi.
- S6: con l'archivio bloccato per 12 s il Collector ha atteso senza scrivere e senza perdere nulla, ma non ha mostrato né la riga di registro «could not be stored» né la frase della pagina: l'attesa di SQLite è più lunga del blocco. Il percorso dell'errore resta coperto solo da `test_raccoglitore_v0431`.
- S8: il carico si esaurisce in circa 10 s, quindi un solo kill -9 è caduto durante la pubblicazione.
- Non provati: disco pieno, Windows, TLS e credenziali del broker, durata di più giorni, riavvio di Geo (B07).
- Mosquitto è avviato come root con `user root` nello scenario S4, per poter scrivere il file di persistenza nella cartella di prova.

## Come ripetere

```
dotnet build src/SwissFm.Collector -c Release -warnaserror
python3 -B QA/sonda_mqtt_ordinaria_rev7.py --root Sorgenti --out <cartella nuova fuori dai sorgenti>
```

Servono `mosquitto` e `paho-mqtt` 2.x. `--only S3,S4` esegue solo alcuni scenari.
