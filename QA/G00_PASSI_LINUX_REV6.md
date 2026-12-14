# G00 · Passi eseguibili su Linux · baseline congelata R0 REV6

Candidato: commit `d6e4459`, etichetta locale `baseline-r0-rev6`, impronta sorgenti `8b0f13615fb9db30693f5a8ab0c6ef7672f0c52a303bbe3b331a6788f263a23d`. Da questo punto `Sorgenti/` non si modifica. Questo file sta fuori dal kit e non entra nelle impronte.

Ambiente verificato il 14.12.2026: contenitore Linux x64, root, `unshare -n` funzionante, SDK .NET 10.0.100, Python 3.13.18, Node 22.23.5, Chromium di Playwright. **Non è la VM/CI autorizzata di B01**: un esito ottenuto qui è una prova di sviluppo, non l'evidenza del gate.

## I 54 passi di `tools/baseline_g00.sh`

| # | Passi | Qui | Cosa serve / scostamento |
|---|---|---|---|
| 1 | piattaforma | Eseguibile | — |
| 2–3 | build Debug e Release `-warnaserror` | Eseguibile | Lo script lavora su una copia pulita senza `.git`: il problema del formato SHA-256 non si presenta |
| 4–5 | ContractChecks e inventario dei saltati | Eseguibile | Attesi 524 / 0 / 21. I 20 skip critici restano: manca il GeoPackage |
| 6–10 | 5 suite pure degli strumenti | Eseguibile | PyYAML già presente (versione da allineare a 6.0.3) |
| 11–13 | 3 suite SQL sulla fixture | Eseguibile | — |
| 14–40 | 27 suite Python del prodotto | Eseguibile dopo installazione | `pip install -r tools/requirements-collector.txt` (amqtt 0.12.2, paho-mqtt 2.2.0: scaricabili). Le prove di aggiornamento REG-002…005, 017, 018 e REG-006 escono NOT_RUN senza `SWISSFM_REL_BASE` (sorgenti 0.4.41 … 0.4.43.2, non nel pacchetto) |
| 41 | Geo + archivio ripristinato (rete privata) | Eseguibile | Root e `unshare -n` presenti |
| 42–52 | 11 copioni del browser | Eseguibile con riserva | `puppeteer-core` da installare (non fissato: RR-18) e `CHROME_BIN` sul Chromium di Playwright. La regressione visiva ha riferimenti `linux156`: con un altro Chromium può fallire per differenze di resa, senza che sia un difetto del prodotto |
| 53 | Smoke Linux del file pubblicato | Eseguibile | — |
| 54 | REG431-020 baseline completa | Eseguibile | PASS solo se nessun passo precedente è FAIL |

Durata attesa: da 2 a 3 ore (la CI assegna 180 minuti). I passi girano uno dopo l'altro.

## Scostamenti dichiarati rispetto alla roadmap

1. Node 22.23.5 invece di 24.22.3 (il kit fissa la 24).
2. Ambiente non autorizzato: nessun run ID di CI, nessuna verifica da una seconda macchina.
3. Broker amqtt, non Mosquitto: vale per G00, non per B05–B07.
4. Senza le versioni precedenti le prove di aggiornamento restano NOT_RUN.

## Fuori portata su Linux (restano per chiudere G00)

- G00-C02 e C06: build Release e avvio su Windows nativo, NTFS.
- G00-C04: GeoPackage ufficiale con impronta del titolare, per i 20 controlli critici.
- G00-C07: browser senza skip critici nell'ambiente di riferimento.
- B01: CI autorizzata. B03: parità byte per byte con la 0.4.43.3 e archivi storici (`SWISSFM_REL_BASE`).

## Comandi

```text
cd Sorgenti
python3 -m pip install -r tools/requirements-collector.txt -r tools/requirements-ci.txt -r tools/requirements-fixture.txt
npm install --prefix /tmp/pptr puppeteer-core
export PATH=/root/.dotnet:$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1
export SWISSFM_PUPPETEER=/tmp/pptr CHROME_BIN=/opt/pw-browsers/chromium
bash tools/baseline_g00.sh --elenca-passi        # 54 nomi, non esegue nulla
bash tools/baseline_g00.sh "$PWD" /tmp/g00_rev6   # scrive g00_<data>_XXXXXX con log, esiti.tsv, evidenze.json, tree.hash
```

`tree.hash` deve valere `8b0f1361…a23d`. Se differisce, la corsa non riguarda questo candidato.
