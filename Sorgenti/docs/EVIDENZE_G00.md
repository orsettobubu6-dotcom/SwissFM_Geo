# Evidenze del gate G00 «Baseline e riproducibilità» (v0.4.43), dopo la correzione 2 dell'audit (ciclo 2, l'ultimo)

Stati: **PASS** (eseguito qui, comando e risultato), **PASS_LINUX_ONLY** (eseguito qui, solo Linux), **PASS_CON_RISERVA** (eseguito, con una riserva scritta), **DA ESEGUIRE DAL COORDINATORE**, **NOT_RUN** (non eseguito: motivo). Nessun PASS per ciò che non è stato eseguito. Ambiente: Linux, .NET 10, Python 3.13, Chromium con puppeteer-core. Giro finale dopo l'ultima modifica del prodotto: 06.12.2026, ore locali del computer, **13:06-13:45** (`bash tools/baseline_g00.sh . /tmp/g00out`, da una copia pulita dell'albero: 0 passi falliti, un solo passo NOT_RUN: `test_api_security_v0443`) più le ripetizioni 13:47-13:50 (analisi ×4, verdetto ×2, collegare ×2). Hash sorgente: vedi «Hash sorgente» in fondo. Nota: il fixture sintetico non si è potuto generare in copia pulita (manca `pyproj`) ed è stato copiato dall'albero; la CI lo rigenera e lo confronta.

I controlli sono quelli della tabella di marcia (come citati dall'audit; **il testo della tabella di marcia non è nell'area di lavoro**).

| Controllo | Stato | Comando e risultato |
|---|---|---|
| G00-C01 verifica del pacchetto | **DA ESEGUIRE DAL COORDINATORE** | Sul pacchetto vero (non esiste ancora): `python3 tools/verifica_pacchetto.py <SwissFM_Geo_v0.4.43_….zip> --versione 0.4.43`. Il verificatore è provato in `test_base_v0443.py` (122/122): nomi doppi, collisioni di maiuscole, zip-slip, voci del manifest fuori radice, file fuori manifest, manifest della versione richiesta mancante; e sui pacchetti reali 0.4.41 e 0.4.42 (stessi hash di prima). |
| G00-C02 CI | PASS_LINUX_ONLY | `.github/workflows/build-net10.yml` (YAML valido). Non eseguito su GitHub: i passi di `collector-linux` sono stati eseguiti qui a mano. Passi con `| tee` ora con `shell: bash` e `pipefail`. Lavoro Windows: NOT_RUN. |
| G00-C03 tre prove SQL | PASS | 23/23, 16/16, 21/21 (`baseline_g00.sh`, 11:00). |
| G00-C04 inventario dei 20 saltati | **PASS_CON_RISERVA** | `tools/inventario_skip.py` → «saltati 20, critici 0», e ora esce ≠ 0 se ci sono controlli falliti (provato in `test_base_v0443.py`). Riserva: i 20 sono tutti di SwissFM Geo (GeoPackage assente) e la classificazione «non critici» è **DA CONFERMARE DAL PROPRIETARIO**; con `SWISSFM_CHECK_FILTER` ogni controllo filtrato stampa ora una riga `SKIP` (ST-6). |
| G00-C05 un rapporto, una istantanea | PASS | `V0443Checks1/2` (404 passati, 0 falliti, 20 saltati), `test_correzioni_v0443.py` 168/168, `test_analisi_v0439.py` 110/110 ×5 (più il confronto fra due rapporti indipendenti, ripristinato). Istantanea ora con configurazione e modelli (design 25.2). |
| G00-C06 avvio del programma pubblicato | PASS_LINUX_ONLY | `smoke_collector_linux.sh` FALLITI=0 (`curl -f`; copia, verifica, rifiuto senza riferimento e ripristino su un archivio con 5 letture). Windows: `smoke_collector_windows.ps1` (timeout su ogni comando, controllo vero dell'arresto) **NOT_RUN**. |
| G00-C07 prove nel browser e dell'API | PASS_LINUX_ONLY, con una prova NOT_RUN | **Browser del Raccoglitore eseguiti**: verdetto 86 ×3, collegare 76 ×3, grafici 90, analisi 67, uso_v0438, correzioni_v0437 9, uso_v0436, uso_v0435, raccoglitore_v0434 32: tutti 0 FAIL. **API**: suite Python del Raccoglitore (13 più `test_correzioni_v0443` 136 e `test_geo_ripristino_v0443` 13): tutte 0 FAIL. **`tools/test_api_security_v0443.py` (API di SwissFM Geo): NOT_RUN** perché chiede la porta 8765, vietata qui (si lancia nella CI o dal proprietario). Costruzione e pubblicazione su Windows: NOT_RUN. |
| G00-C08 copia, ripristino, impronta logica | **PASS_LINUX_ONLY** | `test_base_v0443.py` 122/122, `test_correzioni_v0443.py` 168/168, `V0443Checks2` (13). Windows: blocco, rinomina su NTFS e smoke NOT_RUN. Le riserve del ciclo 1 (N-1, ripristino sopra un archivio guasto) sono corrette e provate; restano il limite sul riferimento e la pulizia a mano delle copie (DA CONFERMARE DAL PROPRIETARIO). Nuovo comportamento: riferimento obbligatorio, rifiuto di copie vuote/estranee/alterate/con impronta diversa, identità nuova al ripristino, blocco sull'archivio, ripristino atomico, destinazioni vietate, una frase per ogni errore. Limite: chi cambia copia e riferimento insieme non è fermato (dichiarato, 25.3). |

## Altre prove (giro finale)
| Prova | Risultato | Ora |
|---|---|---|
| Build Debug / Release `-warnaserror` | 0 avvisi, 0 errori | 13:06-13:07 |
| ContractChecks | 404 passati, 0 falliti, 20 saltati | 13:07-13:12 |
| SQL | 23/23, 16/16, 21/21 | 13:12 |
| Python | base 122, correzioni_v0443 168, verdetto 59, collegare 145, grafici 165, analisi_v0439 110, uso_v0438 159, correzioni_v0437 11, uso_v0436 96, uso_v0435 133, correzioni_v0434 74, analisi_v0433 204, analisi_v0432 134, raccoglitore_v0431 111; 0 FAIL | 13:12-13:34 |
| `test_geo_ripristino_v0443` (Geo vero, spazio di rete privato) | 13/13 | 13:34 |
| `test_analisi_v0439` ×5 | 5 su 5 con 110/110 | 13:16, 13:47-13:48 |
| Browser | verdetto 86 ×3, collegare 76 ×3, grafici 90, analisi 67, correzioni_v0437 9, raccoglitore_v0434 32, uso_v0438/0436/0435 senza FAIL | 13:35-13:50 |
| Smoke Linux | FALLITI=0 | 13:45 |
| `tools/baseline_g00.sh` corretto (un giro completo) | 0 passi falliti | 13:06-13:45 |

## MANIFEST_V0434 non si verifica più
`python3 tools/manifest_sorgente.py . --verifica MANIFEST_V0434.txt`: 510 file nel manifesto, 595 nella cartella; **36 DIVERSI**, 1 mancante, 86 in più. **Niente è stato ripristinato.** I 36 file diversi:

- `.github/workflows/build-net10.yml`
- `README.md`
- `docs/RACCOGLITORE_V0431.md`
- `docs/VERIFICA_V0441.md`
- `docs/VERIFICA_V0442.md`
- `docs/designs/analisi-telemetria.md`
- `packaging/raccoglitore/Avvia_Raccoglitore.cmd`
- `packaging/raccoglitore/LEGGIMI.txt`
- `src/SwissFm.Analisi/ConfrontoModello.cs`
- `src/SwissFm.Analisi/Raffronto.cs`
- `src/SwissFm.Analisi/Regole.cs`
- `src/SwissFm.Analisi/SwissFm.Analisi.csproj`
- `src/SwissFm.Collector/Acquisizione/Servizi.cs`
- `src/SwissFm.Collector/Acquisizione/StatoCollegamento.cs`
- `src/SwissFm.Collector/Archivio/Archivio.cs`
- `src/SwissFm.Collector/Configurazione.cs`
- `src/SwissFm.Collector/Modelli/LettoreModello.cs`
- `src/SwissFm.Collector/Presentazione/Pagina/analisi.css`
- `src/SwissFm.Collector/Presentazione/Pagina/analisi.js`
- `src/SwissFm.Collector/Presentazione/Pagina/index.html`
- `src/SwissFm.Collector/Presentazione/Pagina/pagina.css`
- `src/SwissFm.Collector/Presentazione/Pagina/pagina.js`
- `src/SwissFm.Collector/Presentazione/Rapporto.cs`
- `src/SwissFm.Collector/Presentazione/RispostaAnalisi.cs`
- `src/SwissFm.Collector/Presentazione/RotteAnalisi.cs`
- `src/SwissFm.Collector/Presentazione/ServizioAnalisi.cs`
- `src/SwissFm.Collector/Presentazione/Web.cs`
- `src/SwissFm.Collector/Program.cs`
- `src/SwissFm.Collector/SwissFm.Collector.csproj`
- `tests/SwissFm.ContractChecks/Program.cs`
- `tests/SwissFm.ContractChecks/V0434Checks1.cs`
- `tools/browser_raccoglitore_v0434.mjs`
- `tools/test_analisi_v0432.py`
- `tools/test_analisi_v0433.py`
- `tools/test_correzioni_v0434.py`
- `tools/test_raccoglitore_v0431.py`

Causa: dal 0.4.34 il Raccoglitore ha cambiato molti file suoi (previsto). **Due però erano documenti di SwissFM Geo sovrascritti** nelle consegne 0.4.41 e 0.4.42: `docs/VERIFICA_V0441.md` (hash 35624e5c…) e `docs/VERIFICA_V0442.md` (hash f7a05e91…); **sono stati rimessi** (vedi l'aggiornamento del coordinatore in fondo) e le note del Raccoglitore sono in `docs/VERIFICA_RACCOGLITORE_V0441/0442.md`. Gli originali Geo sono in `${HOME_SVILUPPO}/swissfm/rel0437/SwissFM_Geo_v0.4.37/docs/` (stessi hash del manifesto). Il «mancante» `fixtures/management_synthetic_2025.sqlite` è generato (le regole del manifesto escludono i `.sqlite`). `docs/VERIFICA_V0443.md` è un documento **esistente di Geo** («Sicurezza dell'API», hash invariato nel manifesto): **la nota di verifica del Raccoglitore non deve usare quel nome; si propone `docs/VERIFICA_RACCOGLITORE_V0443.md`.** Decisione su come sistemare V0441/V0442: del coordinatore.

## ST-4: strumenti
`tools/baseline_g00.sh` (tutta la base in un comando, da una copia pulita, con `evidenze.json`, `contract.txt`, `skip_inventario.txt`, uscita ≠ 0 se un passo fallisce) e `tools/manifest_sorgente.py` (`--scrivi`, `--verifica`, hash aggregato) sono stati aggiunti ed eseguiti.

## Osservazioni della 0.4.42
O-1, O-2, O-3/O-4: PASS (come prima). **O-5**: le due prove ora calcolano l'atteso dall'ora (design 25.8); la finestra a cavallo del buco non è stata eseguita con un orologio vero. O-6: non riprodotto; efficacia non provata.

## Aggiornamento del coordinatore (06.12.2026)
I due documenti di SwissFM Geo sovrascritti per errore dal coordinatore nelle consegne 0.4.41 e 0.4.42 sono stati rimessi com'erano (hash uguali a `MANIFEST_V0434.txt`: `docs/VERIFICA_V0441.md` 35624e5c…, `docs/VERIFICA_V0442.md` f7a05e91…). Le note del Raccoglitore sono ora `docs/VERIFICA_RACCOGLITORE_V0441.md` e `docs/VERIFICA_RACCOGLITORE_V0442.md`. I file diversi rispetto a `MANIFEST_V0434.txt` scendono quindi da 36 a 34.

## Hash sorgente
`27aa6467ab3815751215ccbefb51955b54d13d5e90bbe02c19a4007bfc960b0f` (598 file)
Calcolato dopo l'ultima modifica di questo ciclo con `tools/manifest_sorgente.py` (funzione `scan(albero, skip_rel=('docs/EVIDENZE_G00.md',))` e `source_hash`): **l'albero senza questo stesso file**, perché un file non può contenere il proprio hash. Il valore di `python3 tools/manifest_sorgente.py <albero>` (con questo file) è un altro. **Il coordinatore ricalcola l'hash al momento del pacchetto**: questo valore è un'indicazione, non la prova del pacchetto.

## Corsa del coordinatore e audit finale (06.12.2026)
- `tools/baseline_g00.sh` 14:40–15:20: tutto PASS tranne `test_analisi_v0433` (1 FAIL alle 14:59:52 a cavallo dell'ora; 204/204 due volte alle 15:22; giudicato corsa della sola prova).
- Audit finale: APPROVATO CON RISERVE. N-1 è corretto tranne il caso con un file `-wal` accanto all'archivio guasto (R-1).
- G00-C01: eseguito dal coordinatore sul pacchetto v0.4.43 (esito nella nota `docs/VERIFICA_RACCOGLITORE_V0443.md` e nel messaggio di consegna; l'hash sorgente non può stare nel pacchetto che descrive).
