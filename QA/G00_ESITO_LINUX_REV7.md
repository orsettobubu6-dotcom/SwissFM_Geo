# G00 · Esito su Linux · R0 REV7 (prova di sviluppo, non evidenza del gate)

Candidato: commit `542e6c0`, impronta sorgenti `aa5745a4a1babe9ea08c37dfda13950673aa3199f9e56b7236cc23789831d660`. Corsa `g00_20261215_072140_PINMjA` del 15.12.2026, `tree.hash` uguale all'impronta. File originali in `QA/g00_rev7_linux/`. Ambiente e comandi come in `G00_PASSI_LINUX_REV6.md` (Node 22.23.5, Chromium 158, broker amqtt, ambiente non autorizzato).

**47 PASS, 2 FAIL, 5 NOT_RUN su 54 passi. G00 resta NO-GO.** Sulla REV6 erano 45, 4 e 5.

| Passo | Esito | Causa |
|---|---|---|
| Python test_base_v0443 | PASS (era FAIL) | Stato delle consegne MQTT fuori da `archivio_meta` |
| Python test_raccoglitore_v0431 | PASS (era FAIL) | Testi storici dell'archivio occupato |
| Browser browser_visiva_v04432 | FAIL, 4 immagini su 12 | Profilo «storico»: il riferimento porta l'etichetta 0.4.43.3. Il profilo `SWISSFM_QA_VISIVO=linux156` richiede Chromium 156 e i caratteri del banco Debian 13; qui differisce in 12 immagini su 12 per la resa |
| REG431-020 baseline completa | FAIL | Conseguenza del passo visivo |
| test_compat_v04431/2/3, test_regressioni_v04431/2 | NOT_RUN | Manca `SWISSFM_REL_BASE` (sorgenti 0.4.41 … 0.4.43.2) |

Per chiudere G00 restano: il passo visivo sul banco di riferimento, le prove di aggiornamento con le versioni precedenti, Windows nativo, il GeoPackage per i 20 controlli critici e la CI autorizzata.
