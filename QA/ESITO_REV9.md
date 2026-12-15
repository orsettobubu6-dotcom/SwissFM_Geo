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

## Non provato sulla REV9

Sonda Mosquitto (eseguita sulla REV7), suite Python e browser su Windows, installatore, GeoPackage, il nuovo tentativo ripetuto di `ApertoDaAltri` con un antivirus vero.

## Aperto

Cinque asserzioni storiche cambiate per Windows aspettano l'accettazione del titolare: elenco in `Sorgenti/docs/CHANGELOG_R0_REV9.md`.
