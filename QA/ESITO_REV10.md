# Esito R0 REV10 · Linux, Windows, Mosquitto

Commit `107ce1b`, impronta sorgenti `da30039a8878edfd52fafb4fcb8cb674e542bb727d747ff07a75932d5e82aad4`, la stessa nelle tre corse. La REV10 cambia solo documenti rispetto alla REV9. Prove di sviluppo in ambienti non autorizzati: non sono evidenza di gate. G00 resta NO-GO.

| Prova | Esito |
|---|---|
| Linux, sequenza G00 (corsa in `g00_rev10_linux/`) | 47 PASS, 2 FAIL, 5 NOT_RUN su 54, come REV7–REV9 |
| Windows, run 49606957472: Geo (controlli di contratto 524 / 0 / 21), Collector, job di qualifica | success |
| Sonda Mosquitto 2.0.18, 8 scenari, 16'770 letture | 0 perse, 0 duplicate |
| Sonda del kit per la modalità durevole, 4 cicli da 64 eventi | PASS |

FAIL di G00: `browser_visiva_v04432` (etichetta della versione nelle immagini di riferimento; si chiude sul banco con Chromium 156) e `REG431-020`, che ne dipende. NOT_RUN: tre `test_compat_*` e due `test_regressioni_*` (mancano i sorgenti 0.4.41–0.4.43.2).

Non ripetuto sulla REV10: le suite Python su Windows (`WINDOWS_REV9_SUITE.md`; il codice è identico). Limiti della sonda Mosquitto: quelli di `ESITO_REV9.md`.
