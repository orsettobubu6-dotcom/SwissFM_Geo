# Copioni del browser della baseline su Windows · R0 REV10 · prima esecuzione

Prova di sviluppo, non evidenza di gate. Runner GitHub `windows-2022`, Chrome 158 del runner, `puppeteer-core` 26.1.0 (non fissato dal kit), commit `10f8a3e`, sorgenti REV10 (`da30039a8878edfd52fafb4fcb8cb674e542bb727d747ff07a75932d5e82aad4`). Flusso `.github/workflows/windows-browser.yml`, script `QA/browser_windows.py`: gli 11 copioni che `tools/baseline_g00.sh` esegue su Linux, uno per uno, sulla copia dei sorgenti compilata Debug e Release. Nessun file del kit è stato cambiato; la regressione visiva è eseguita così com'è, mai con `--aggiorna`.

## Esito · run 49620155676

9 PASS, 2 FAIL su 11.

| Copione | Esito | Ultima riga |
|---|---|---|
| `browser_impostazioni_v04433` | PASS | 85 riusciti, 0 falliti |
| `browser_visiva_v04432` | FAIL | ok=30 FAIL=12 |
| `browser_verdetto_v0442` | PASS | ok=87 FAIL=0 |
| `browser_collegare_v0441` | PASS | ok=76 FAIL=0 |
| `browser_grafici_v0440` | PASS | ok=90 FAIL=0 |
| `browser_analisi_v0439` | PASS | ok=67 FAIL=0 |
| `browser_uso_v0438` | FAIL | 1 controllo |
| `browser_correzioni_v0437` | PASS | ok=9 FAIL=0 |
| `browser_uso_v0436` | PASS | |
| `browser_uso_v0435` | PASS | |
| `browser_raccoglitore_v0434` | PASS | ok=32 FAIL=0 |

## I due FAIL

- **`browser_visiva_v04432`, 12 immagini su 12.** Differiscono dal riferimento dal 5 al 12 % dei pixel: i riferimenti sono fatti su Linux con altri caratteri e un altro Chromium. È la resa grafica, non il contenuto: gli altri 30 controlli del copione passano. Su Windows questo passo non può passare senza riferimenti propri, che solo il titolare può creare.
- **`browser_uso_v0438`, controllo 20.J.** Il copione pretende che «su questo computer (Linux)» l'interruttore «Avvia con Windows» non sia mostrato e che la pagina dica che c'è solo su Windows. Su Windows la pagina dice invece che l'avvio automatico non è disponibile perché il programma non è partito dal suo file `.exe`: è la frase prevista per Windows quando si avvia con `dotnet <dll>`. Attesa valida solo su Linux, come nella suite Python della stessa versione.

## Cosa dice e cosa no

- Le pagine di Geo e del Collector, guidate da un browser vero su Windows, passano tutti i controlli funzionali dei copioni storici tranne uno, che è un'attesa scritta per Linux.
- Chrome 158 non è il Chromium 156 dei riferimenti; un solo runner, una corsa.
- L'installatore e il file unico `.exe` non sono provati da questi copioni: partono da `dotnet <dll>`.

Log di ogni copione in `windows_rev10_browser/` (le schermate, 38 MB, restano nell'artefatto della corsa per 14 giorni).
