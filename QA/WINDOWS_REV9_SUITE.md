# Suite Python della baseline su Windows · R0 REV9 · prima esecuzione

Prova di sviluppo, non evidenza di gate. Runner GitHub `windows-2022`, Python 3.13, commit `4edeef6`, sorgenti REV9 (`839390502497b81a591f00fa7324f0faeb909eecd265bab6dd02b6e7c9d77bc8`). Flusso `.github/workflows/windows-suite.yml`, script `QA/suite_windows.py`: le 35 suite che `tools/baseline_g00.sh` esegue su Linux, una per una, su una copia dei sorgenti compilata Debug e Release. Lo script della baseline (bash, reti isolate Linux) non è eseguito. Nessun file del kit è stato cambiato.

## Esito · run 49600748161

14 PASS, 16 FAIL, 5 NOT_RUN. La prima corsa (run 49595781988) aveva dato 4 PASS, 26 FAIL: mancava il pacchetto `tzdata` (Europe/Zurich) e una suite interrotta lasciava il Collector acceso per le successive. Entrambe le cause erano dell'ambiente di prova e sono corrette nel job.

PASS: `test_ci_v04432`, le tre suite SQL, `test_verdetto_v04431`, `test_matematica_v04432`, `test_matematica_v04433`, `test_precondizione_v04433`, `test_verdetto_v0442`, `test_collegare_v0441`, `test_grafici_v0440`, `test_analisi_v0439`, `test_correzioni_v0437`, `test_uso_v0435`.

NOT_RUN: le tre `test_compat_*` e le due `test_regressioni_*` (mancano i sorgenti 0.4.41–0.4.43.2), come su Linux.

## I 16 FAIL, per causa

| Causa | Suite | Giudizio |
|---|---|---|
| La suite ferma il programma con SIGTERM e pretende uscita 0: su Windows Python termina il processo di forza (uscita 1) | `test_analisi_v0433` (3 controlli), `test_analisi_v0432` (2), `test_raccoglitore_v0431` (2), `test_correzioni_v0434` (1) | della suite: tutti gli altri controlli di queste suite passano (477 su 485) |
| La suite pretende la frase «non Windows» dell'avvio automatico | `test_uso_v0438` (4 su 159) | della suite: su Windows il prodotto risponde con la frase prevista per Windows |
| La suite legge `/proc` | `test_correzioni_v0443`, `test_cybersecurity_v04432` | della suite, si interrompe |
| La suite usa lo script bash della baseline o uno strumento che non trova | `test_base_v0443`, `test_cybersecurity_v04431`, `test_ci_v04433`, `test_strumenti_v04432` (22 prove su 115) | della suite |
| La suite cancella un file ancora aperto | `test_sqlite_v04431` | della suite, si interrompe subito |
| L'SQLite del Python di Windows non ha la tabella `dbstat` | `test_riserve_v04431` | dell'ambiente |
| Prove degli strumenti di qualifica | `test_evidenze_v04432` (4 su 77), `test_verifica_roadmap` (2 su 54) | da analizzare |
| **Annullare un ascolto chiudendo la richiesta: il posto si libera dopo 30,0 s invece che subito** | `test_uso_v0436` (1 su 96, punto 18.4) | della suite: la sonda mirata `SONDA_18_4.md` mostra che su Windows il prodotto libera il posto subito |

## Cosa dice e cosa no

- Dove le suite arrivano in fondo, il prodotto su Windows si comporta come su Linux in 1'522 controlli su 1'535; i 13 che falliscono sono 12 attese valide solo su Linux e il punto 18.4.
- Il punto 18.4 è stato riprodotto con una sonda mirata (`SONDA_18_4.md`): su Windows il prodotto annulla l'ascolto subito, come su Linux. Nessuno dei 13 controlli falliti indica quindi un difetto del prodotto.
- Otto suite si interrompono prima di provare il prodotto: su Windows quelle parti restano non provate.
- Rendere le suite eseguibili su Windows significa cambiare suite storiche: è una decisione del titolare.

Log di ogni suite in `windows_rev9_suite/run49600748161/`; log del job accanto.
