# Esito R0 REV9 · Linux e Windows

Commit `4d97061`, impronta sorgenti `839390502497b81a591f00fa7324f0faeb909eecd265bab6dd02b6e7c9d77bc8` (uguale su Linux e su Windows). Prove di sviluppo in ambienti non autorizzati: non sono evidenza di gate. G00 resta NO-GO.

## Windows · run GitHub Actions 49579516420 (`windows-2022`)

| Job | Esito |
|---|---|
| Geo: build, controlli di contratto (524 superati, 0 falliti, 21 saltati), ExperimentalChecks, file unico, avvio | success |
| Collector: build, file unico, 17 prove di avvio | success |
| Job di qualifica del kit: provenienza, build, Collector, sonda NTFS, EVD-014, log caricati | success |

Log completi in `windows_rev9_ci/` (controllati: nessuna credenziale). Il job di qualifica gira dalla cartella `Sorgenti` e parte a ogni push: non è la catena di qualifica del kit.

## Linux · sequenza G00, corsa `g00_20261215_154254_oo3jQ4`

47 PASS, 2 FAIL, 5 NOT_RUN su 54 passi, come REV7 e REV8.

| Passo | Esito | Motivo |
|---|---|---|
| `browser_visiva_v04432` | FAIL | etichetta della versione nelle immagini di riferimento; si chiude sul banco di riferimento (Chromium 156) |
| `REG431-020` | FAIL | conseguenza del passo visivo |
| `test_compat_v04431/2/3`, `test_regressioni_v04431/2` | NOT_RUN | mancano i sorgenti 0.4.41–0.4.43.2 (`SWISSFM_REL_BASE`) |

File originali in `g00_rev9_linux/` (senza le cartelle delle schermate).

## Sonda Mosquitto · stessa impronta

Mosquitto 2.0.18 vero, Collector in modalità ordinaria, seme 20261215, sonda `QA/sonda_mqtt_ordinaria_rev7.py` (invariata rispetto alla corsa sulla REV7, salvo l'attesa del thread che pubblica). 8 scenari su 8 PASS: 16'770 letture attese, 0 perse, 0 duplicate.

| Scenario | Letture | Perse | Duplicate | Riconsegne DUP | kill -9 |
|---|---|---|---|---|---|
| S1 consegna semplice | 200 | 0 | 0 | 0 | 0 |
| S2 Collector fermo, coda al broker, riavvio | 350 | 0 | 0 | 0 | 1 |
| S3 kill -9 sotto carico, con ID | 3'000 | 0 | 0 | 9 | 6 |
| S4 riavvio del broker, sessione conservata | 400 | 0 | 0 | 20 | 0 |
| S5 broker ucciso, sessione persa | 300 | 0 | 0 | 0 | 0 |
| S6 archivio bloccato in scrittura per 12 s | 220 | 0 | 0 | 0 | 0 |
| S7 kill -9 sotto carico, senza ID, payload diversi | 2'000 | 0 | 0 | 5 | 5 |
| S8 carico con ID e kill -9 | 10'300 | 0 | 0 | 20 | 1 |

Sonda del kit per la modalità durevole sperimentale (4 cicli da 64 eventi): PASS. Evidenze in `b05_b06_mosquitto_rev9/`.

Limiti invariati rispetto alla REV7 (`B05_B06_MOSQUITTO_REV7.md`): non sono i 12 casi «Riconsegne» del laboratorio; il limite noto del messaggio senza ID identico al precedente non è né riprodotto né escluso; in S6 il blocco è più corto dell'attesa di SQLite; in S8 un solo kill -9; non provati disco pieno, TLS, durata di più giorni, Windows.

## Non provato sulla REV9

Suite Python e browser su Windows, installatore, GeoPackage, il nuovo tentativo ripetuto di `ApertoDaAltri` con un antivirus vero.

## Asserzioni storiche cambiate per Windows: accettate dal titolare

Il 15.12.2026 il titolare ha accettato le cinque asserzioni cambiate solo per Windows dalla REV8 e dalla REV9 (N-7, unione v0.4.35, DB-006 b, sonda NTFS `CON`, EVD-014 `(RD)`), elencate in `Sorgenti/docs/CHANGELOG_R0_REV9.md`. Il changelog nel kit non è stato modificato per non cambiare l'impronta: l'accettazione è registrata qui.

Resta aperto il rilievo su v0.4.43 SP-5 caso 2 su Windows (il rifiuto dato da SQLite non è più esercitato).
