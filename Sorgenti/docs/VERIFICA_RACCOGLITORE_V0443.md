# Verifica v0.4.43 — Raccoglitore dei sensori: base riproducibile (gate G00 della roadmap)

Data: 06.12.2026. Base: v0.4.42. SwissFM Geo non cambia (v0.4.34). Disegno: `docs/designs/analisi-telemetria.md`, sezione 25 (25.10 = scelte da confermare, 25.12 = correzioni dopo gli audit). Evidenze per check: `docs/EVIDENZE_G00.md`. Controlli saltati: `docs/INVENTARIO_SKIP_G00.md`.

**Mai avviato su Windows. Nessun Mosquitto, nessun sensore vero.** (Questo file non si chiama `VERIFICA_V0443.md` perché quel nome è di un documento di SwissFM Geo.)

## Che cosa cambia
1. Istantanea unica per ogni rapporto (riga `# Istantanea:`; `--istantanea` / `?istantanea=` per rifarlo identico). Chiude l'intermittente su `totali.csv` alla radice. Se configurazione, modello o scarti sono cambiati: rifiuto con il motivo.
2. Copia, verifica e ripristino dell'archivio (`--copia-sicurezza`, `--verifica-copia`, `--ripristina`, `--sovrascrivi`), con «impronta logica v1». Il ripristino dà all'archivio una nuova identità, è atomico, è rifiutato a programma acceso (blocco sull'archivio).
3. Strumenti: `tools/verifica_pacchetto.py`, `tools/manifest_sorgente.py`, `tools/baseline_g00.sh`, `tools/inventario_skip.py`; CI estesa (Linux; lavoro Windows scritto, mai eseguito).
4. Sensori finti: file WAL troncato dopo la creazione (circa 26 MB in tutto).

## Protocollo
Sviluppo (Sonnet), audit indipendente (Opus): DA CORREGGERE → ciclo 1 → DA CORREGGERE (due difetti medi nuovi) → ciclo 2 → **APPROVATO CON RISERVE**. Cicli di correzione: 2 (il massimo).

## Esiti (Linux, corsa del coordinatore con `tools/baseline_g00.sh`, 06.12.2026 14:40–15:20)
| Prova | Esito |
|---|---|
| Compilazione Debug e Release `-warnaserror` | 0 avvisi, 0 errori |
| ContractChecks | 404 superati, 0 falliti, 20 saltati (tutti di Geo: GeoPackage assente) |
| SQL fm_v030 / telemetry_v031 / alarm_energy_v033 | superate (23, 16, 21) |
| 14 serie Python | 13 superate; `test_analisi_v0433` 1 FAIL alle 14:59:52 (a cavallo dell'ora), poi 204/204 due volte alle 15:22 |
| `test_geo_ripristino_v0443` (Geo vero, rete privata) | superata |
| 9 script nel browser | tutti superati |
| Avvio del file pubblicato (Linux) | superato |
| `test_api_security_v0443.py` (Geo) | NON ESEGUITA: richiede la porta 8765 |

Il FAIL di `test_analisi_v0433`: secondo l'auditor è una corsa della sola prova (i dati sono generati fino all'ora di avvio; se l'ora scatta prima della richiesta il programma conta correttamente 157 ore usate su 158). Da correggere nella prova.

## Riserve aperte (tutte basse)
- R-1: se accanto a un archivio guasto c'è un file `-wal`, il ripristino lo riversa nel file prima di metterlo da parte: il `.guasto` non è identico byte per byte (i dati non vanno persi). La frase «com'è» è quindi falsa in questo caso.
- R-2: con il `.lock` cancellato a mano, un secondo programma parte ancora se il primo gira senza configurazione; un altro processo che tiene aperto un archivio in modo DELETE non è rilevato.
- R-4: la pulizia dei residui toglie anche un nome che finisce con un a-capo.
- Limiti con SwissFM Geo dopo il ripristino di una copia più vecchia dell'ultimo prelievo: letture «fantasma» in Geo; letture più vecchie di 7 giorni mai ricevute non arrivano; stesso istante con valore diverso non aggiornato.
- Il riferimento della copia protegge da guasti, non da chi altera copia e riferimento insieme (nessuna firma).
- Con il registro degli scarti pieno, la pulizia giornaliera invalida le istantanee più vecchie.

## Scelte da confermare dal proprietario (25.10)
Formato dell'istantanea e tolleranza di 5 minuti; nuova identità al ripristino; copie `prima-del-ripristino` e `.guasto` cancellate solo a mano; sensori finti esclusi dalle copie; i 20 controlli saltati classificati non critici; firma con chiave sì/no.
