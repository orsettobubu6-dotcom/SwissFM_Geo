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
| 42–52 | 11 copioni del browser | Eseguibile con riserva | `puppeteer-core` da installare (non fissato: RR-18), `SWISSFM_PUPPETEER` sulla cartella del modulo e `SWISSFM_CHROME` sul Chromium di Playwright. La regressione visiva ha riferimenti `linux156`: con un altro Chromium può fallire per differenze di resa, senza che sia un difetto del prodotto |
| 53 | Smoke Linux del file pubblicato | Eseguibile | — |
| 54 | REG431-020 baseline completa | Eseguibile | PASS solo se nessun passo precedente è FAIL |

Durata misurata qui: circa 42 minuti (la CI assegna 180 minuti). I passi girano uno dopo l'altro.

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
export SWISSFM_PUPPETEER=/tmp/pptr/node_modules/puppeteer-core SWISSFM_CHROME=/opt/pw-browsers/chromium CHROME_BIN=/opt/pw-browsers/chromium
bash tools/baseline_g00.sh --elenca-passi        # 54 nomi, non esegue nulla
bash tools/baseline_g00.sh "$PWD" /tmp/g00_rev6   # scrive g00_<data>_XXXXXX con log, esiti.tsv, evidenze.json, tree.hash
```

`tree.hash` deve valere `8b0f1361…a23d`. Se differisce, la corsa non riguarda questo candidato.

## Esito della corsa del 14.12.2026 (prova di sviluppo, non evidenza del gate)

Corsa `g00_20261214_215110_zZaPUu`, `tree.hash` uguale all'impronta del candidato. File originali in `QA/g00_rev6_linux_corsa2/` (log, esiti, evidenze, ambiente). Una prima corsa è stata scartata: `SWISSFM_PUPPETEER` puntava alla cartella sbagliata e nessun copione del browser era partito.

**45 PASS, 4 FAIL, 5 NOT_RUN su 54 passi. G00 resta NO-GO.**

| Passo | Esito | Causa |
|---|---|---|
| Python test_base_v0443 | FAIL, 1 controllo su 125 | La copia di sicurezza attende una sola riga in `archivio_meta`. Dalla REV5 la tabella contiene anche sessione, numeri di pacchetto e ricevute MQTT (134 righe nella prova) |
| Python test_raccoglitore_v0431 | FAIL, 2 controlli su 111 | Con l'archivio bloccato la suite attende la riga di registro «could not be stored» e la frase «non si lascia scrivere». Dalla REV5 la conferma è trattenuta e i testi sono altri |
| Browser browser_visiva_v04432 | FAIL, 4 immagini su 12 | Il riferimento mostra il numero di versione 0.4.43.x, la pagina 0.4.44.24, in una zona non mascherata. Precede la REV5. Le immagini di riferimento le aggiorna solo il titolare |
| REG431-020 baseline completa | FAIL | Conseguenza dei tre precedenti |
| test_compat_v04431/2/3, test_regressioni_v04431/2 | NOT_RUN | Manca `SWISSFM_REL_BASE` (sorgenti 0.4.41 … 0.4.43.2) |

Superati tra gli altri: build Debug e Release, ContractChecks 524 / 0 / 21, le 5 suite pure, le 3 SQL, 20 suite Python sulle 22 eseguite, Geo in rete privata, 10 copioni del browser su 11, avvio del file pubblicato.

I primi due FAIL sono effetti della correzione MQTT della REV5 su comportamenti che le suite storiche fissano. La roadmap chiede di riparare senza cambiare le asserzioni: serve una decisione del titolare prima di toccare `src/`.
