# Esito delle prove · R0 REV8

**Prove di sviluppo, non evidenza di gate.** Candidato: commit `e80360c`, impronta sorgenti `eb6e195071d41240bcdb2ec1c6eac8b1ba83e7d0ff18e03e641d1079f2ff0600`, identica su Linux e su Windows. Data: 2026-12-15.

## Windows · runner GitHub `windows-2022`, run `49543012603`

| Passo | Esito |
|---|---|
| Collector: build `-warnaserror`, file unico win-x64, prova di avvio | PASS |
| Geo: interfaccia web, restore, dipendenza SQLite nativa, build `-warnaserror` | PASS |
| Geo: controlli di contratto | PASS · 524 superati, 0 falliti, 21 saltati (REV7: 518 / 6 / 21) |
| ExperimentalChecks | PASS · 0 falliti |
| Geo: file unico win-x64 e prova di avvio | PASS |

Non eseguiti su Windows: suite Python, browser, installatore NSIS, Mosquitto, GeoPackage. Log: `QA/windows_rev8_ci/`.

## Linux · `tools/baseline_g00.sh`, corsa `g00_20261215_124524_aPsnN0`

47 PASS, 2 FAIL, 5 NOT_RUN su 54 passi: stesso esito della REV7.

| Passo | Esito | Causa |
|---|---|---|
| `browser_visiva_v04432` | FAIL | Etichetta della versione nelle immagini di riferimento storiche; si chiude sul banco di riferimento (Chromium 156, caratteri Debian 13) |
| `REG431-020` | FAIL | Conseguenza del passo visivo |
| `test_compat_v04431/2/3`, `test_regressioni_v04431/2` | NOT_RUN | Mancano i sorgenti 0.4.41 … 0.4.43.2 (`SWISSFM_REL_BASE`) |

Log ed evidenze: `QA/g00_rev8_linux/`.

## Da ripetere sulla REV8

La sonda Mosquitto (`QA/B05_B06_MOSQUITTO_REV7.md`) è stata eseguita sulla REV7. La REV8 non tocca il percorso MQTT, ma l'impronta è cambiata.
