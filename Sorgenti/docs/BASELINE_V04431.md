# Baseline della v0.4.43.1 (audit di ingresso della v0.4.43.2)

Fase A. Documento scritto a mano dal lavoro sugli strumenti, **prima** di modificare qualsiasi componente consegnato. Riporta fatti, comandi e risultati; dove non si e' potuto eseguire c'e' `NOT_RUN`.
I risultati dichiarati dalla versione precedente sono usati come **riferimento**, non come prova: ogni riga dice se e' stata ricalcolata qui.

Archivi esaminati (cartella `rel04431/` del coordinatore):

| File | SHA-256 |
|---|---|
| `SwissFM_Geo_v0.4.43.1_SORGENTI.zip` | `e23af7f558adc44a058c175b12a5c360216d7855464dbd6b660256c082e0086f` |
| `SwissFM_Geo_v0.4.43.1_EVIDENZE.zip` | `1135ac65125c5dc047c76405bba73b44245cf58cbc035fe23c1e766e2c275b6a` |

## I 15 punti

| # | Punto | Comando | Risultato |
|---|---|---|---|
| 1 | Integrita' dell'archivio ZIP | `python3 -I tools/verifica_pacchetto.py SwissFM_Geo_v0.4.43.1_SORGENTI.zip --versione 0.4.43.1` | CRC-32 validi su 642 file su 642 |
| 2 | Manifest SHA-256 | stesso comando | `MANIFEST_V04431.txt`: 641 file elencati, SHA-256 uguali per tutti i 641 (il 642 e' il manifest stesso) |
| 3 | Impronta della baseline | stesso comando | **hash sorgente** `9c6434ad7573f05f56673a9f3f1382a595812cb0694aab44b614d7fe01971165`; **impronta del manifesto** `68211df2f46bbb8e7c1edeb37c41fcf46b929808db74b9b4c9a77471fffb898b` (e' un'altra cosa: vedi sotto) |
| 4 | Inventario dei sorgenti | elenco dello zip | 642 file: `tools` 134, `src` 111, `docs` 105, `.claude` 81, `web` 72, `tests` 41, `.scratch` 38, `db` 17, `packaging` 11, `fixtures` 7, radice 20, altri 5. Per tipo: `.md` 211, `.cs` 127, `.py` 59, `.ts` 59, `.mjs` 53, `.json` 21, `.txt` 20, `.sql` 17 |
| 5 | File modificati rispetto alla v0.4.43 | confronto dei due alberi estratti (`rel0443` contro `rel04431`) | 63 modificati (`tools` 28, `src` 17, `tests` 11, `packaging` 4, `docs` 2, `README.md` 1), 41 aggiunti (`tools` 21, `docs` 12, `src` 4, `tests` 3, `evidence` 1), 3 tolti (`fixtures/management_synthetic_2025.sqlite` e i suoi `-shm`, `-wal`: file generati, non sorgenti) |
| 6 | Verificatore della roadmap in modo strict | `python3 -I tools/verifica_roadmap.py --strict --gate G00 --versione 0.4.43.1 --pacchetto <zip> --evidenze <vuota>` (il verificatore **del pacchetto**) | uscita **2**: G00 `NOT_RUN`, G01-G11 `BLOCKED`, tutti `NO-GO`. Con le evidenze consegnate e le cartelle originali dei log non raggiungibili: uscita **4**, 9 file su 10 non validi (vedi punto 8) |
| 7 | Presenza effettiva delle evidenze | elenco dello zip `EVIDENZE` | `evidence/`: 12 file JSON (`build_linux`, `contract_checks`, `sql_checks`, `browser_checks`, `regression_checks`, `backup_restore`, `supplementari`, `stress_tests`, `build_windows`, `pacchetto`, `roadmap_status`, `gate_g00`) e `log_baseline/` (log, esiti, contract.txt, tree.hash, run.id), `log_stress/`. Il log della corsa di stress e il log del pacchetto ci sono. **Non c'e' nessun log Windows** |
| 8 | Riferimenti a percorsi assoluti | `grep -rIn "${HOME_SVILUPPO}" ...` sull'albero estratto e sulle evidenze | **9 file di evidenza su 10 con `cartella_log` assoluta** (il decimo, `build_windows.json`, e' `NOT_RUN` e non ha log) (`${HOME_SVILUPPO}/g00fin2/g00_20261207_084404_N1VcoM`, `${HOME_SVILUPPO}/stress_log`): senza quelle cartelle l'evidenza non si verifica. Nei sorgenti: `tools/test_compat_v04431.py` e `tools/test_regressioni_v04431.py` (predefinito `SWISSFM_REL_BASE=${HOME_SVILUPPO}/swissfm`), `tools/smoke_collector_linux.sh` (predefinito `$DOTNET_ROOT`), `tools/browser_disdetta_v0429.mjs` (copione di Geo, 5 percorsi), `tools/test_strumenti_v04431.py` (2 percorsi, in test saltati se assenti). Altri riferimenti sono in documenti e commenti |
| 9 | Configurazione GitHub Actions | lettura di `.github/workflows/build-net10.yml` | 5 job: `autonomous`, `windows`, `collector-linux`, `collector-windows`, `geodata` (a mano). Nessun job esegue il verificatore ne' raccoglie evidenze: la proposta `docs/patch_ci_verifica_roadmap.yml.txt` **non e' stata applicata**. Timeout solo su 2 job su 5; `ubuntu-latest` / `windows-latest`; `pip install amqtt paho-mqtt` senza versioni; nessun permesso dichiarato; i job Windows non scrivono un log leggibile dal collettore. Il workflow **non e' mai stato eseguito** |
| 10 | Risultati dichiarati in precedenza | ricalcolo dai log consegnati (vedi sotto) | tutti confermati, con **una differenza**: ContractChecks 457 PASS (dichiarato 455) |
| 11 | Test non eseguiti | `docs/INVENTARIO_SKIP_V04431.md`, `contract.txt` | 21 controlli `SKIP` (la riga `TOTAL` dice `SKIPPED=21` e le righe `SKIP` sono 21); 20 critici, 1 non critico (SK12). Inoltre `NOT_RUN`: tutto Windows; `test_api_security_v0443` (porta fissa di Geo); stress del profilo da 10'000 punti; `DB-019` (NTFS) |
| 12 | 17 rischi residui | `docs/RISCHI_RESIDUI.md` | RR-01..RR-17 letti uno per uno; 6 aperti bloccano G00 (RR-04, RR-07, RR-17 gia' presenti; la 0.4.43.2 ne aggiunge RR-18, RR-19, RR-21); gli altri sono assegnati a G02 (RR-01, 02, 03, 05, 09, 11, 14), G09 (RR-10, 12, 13), G11 (RR-06, 08, 15, 16) |
| 13 | Difetti preesistenti e regressioni | confronto 0.4.43 -> 0.4.43.1 e log consegnati | Nei log consegnati falliscono **2 passi**: `Browser browser_uso_v0438` (137 controlli ok, **1 FAIL**: «20.I (largo) sotto "da verificare" il motivo "ora incerta: ...", su una riga sua sotto la parola, allineato a sinistra») e, di conseguenza, `REG-020 baseline completa`. Non sono stati ne' corretti ne' declassati qui: sono il punto di partenza. `test_analisi_v0433` e' un test con una corsa a cavallo dell'ora gia' noto (docs v0.4.43): in questa corsa passa (204/204). Non si dichiara nessuna regressione nuova senza un confronto con una corsa della 0.4.43.2 |
| 14 | Procedura di rollback | sotto | scritta |
| 15 | Baseline congelata | sotto | congelata |

### Differenza fra le due «impronte» (punto 3)

La 0.4.43.1 usava due cifre diverse e il documento le chiamava entrambe «hash». Dalla 0.4.43.2 c'e' **una sola definizione dell'hash sorgente** (`tools/verifica_pacchetto.py: hash_valutazione`): esclude `*.sqlite*`,
`*.pyc`, le cartelle di compilazione (`bin`, `obj`, `node_modules`, `.git`, `dist`, `__pycache__`), `evidence/`, i documenti generati (`docs/STATO_ROADMAP.md`, `docs/GATE_G00_DECISION.md`,
`docs/MATRICE_TRACCIABILITA.md`), `approvazioni_proprietario.json` e il manifest della versione corrente. Cartella, pacchetto e `tools/manifest_sorgente.py` danno la stessa cifra. La cifra su **tutte** le righe del
manifesto si chiama ora «impronta del manifesto» e serve solo a confrontare documenti vecchi. Verificato sul pacchetto consegnato: hash sorgente `9c6434ad...` (identico a quello nei log consegnati) e impronta del manifesto `68211df2...`.

### Risultati dichiarati e ricalcolati (punto 10)

| Controllo | Dichiarato | Ricalcolato qui | Come |
|---|---|---|---|
| Integrita' archivio | 642/642 | 642/642 | punto 1 |
| Manifest SHA-256 | 641/641 | 641/641 | punto 2 |
| Regressioni SQL | 60/60 | 23 + 16 + 21 = 60, nessun fallimento | **lette** nel `log.txt` consegnato (righe `PASS` e `Ran 21 tests ... OK`); le tre suite SQL **non** sono state rieseguite su questo albero in questa fase (il fixture della v0.4.43.1 e' stato usato com'e', `pyproj` manca) |
| Test del verificatore della roadmap | 42/42 | 42/42 | riga `TOTALE: 42 prove, 0 fallite, 0 errori` del log consegnato; rieseguiti qui sul verificatore **nuovo**: ora le prove sono di piu' (vedi `docs/RAPPORTO_EVIDENZE.md`) |
| ContractChecks | 455 PASS | **457 PASS**, 0 FAIL, 21 SKIP | riga `TOTAL PASSED=457 FAILED=0 SKIPPED=21` di `contract.txt` consegnato; il 455 non compare in nessun log consegnato |
| Test saltati | 21 | 21 | punto 11 |

Il dotnet non e' stato rieseguito in questa fase: i ContractChecks, i browser e la build sono **letti dai log consegnati**, non ricalcolati. `NOT_RUN` per ricalcolo.

## Procedura di rollback (punto 14)

Se la 0.4.43.2 non si puo' consegnare, la v0.4.43.1 si riprende cosi':

1. conservare i due archivi della tabella iniziale con i loro SHA-256 (non si modificano mai);
2. `sha256sum -c` sui due file contro la tabella; `python3 -I tools/verifica_pacchetto.py SwissFM_Geo_v0.4.43.1_SORGENTI.zip --versione 0.4.43.1` deve dire «pacchetto verificato» con hash sorgente `9c6434ad...`;
3. estrarre in una cartella **nuova** e vuota (mai sopra un albero di lavoro): `unzip -q SwissFM_Geo_v0.4.43.1_SORGENTI.zip -d <cartella nuova>`;
4. il lavoro della 0.4.43.2 sta in una cartella separata (`work35`), che non si tocca per tornare indietro: il rollback e' scegliere l'archivio precedente, non rifare modifiche;
5. i dati degli utenti non sono nei sorgenti: l'archivio SQLite del Raccoglitore si ripristina con `--ripristina` da una copia fatta con `--copia-sicurezza` (la 0.4.43.2 non cambia il formato dell'archivio: nessuna migrazione da annullare).

## Baseline di riferimento congelata (punto 15)

| Cosa | Valore |
|---|---|
| Versione | 0.4.43.1 |
| Hash sorgente | `9c6434ad7573f05f56673a9f3f1382a595812cb0694aab44b614d7fe01971165` |
| Impronta del manifesto | `68211df2f46bbb8e7c1edeb37c41fcf46b929808db74b9b4c9a77471fffb898b` |
| SORGENTI.zip | `e23af7f558adc44a058c175b12a5c360216d7855464dbd6b660256c082e0086f` |
| EVIDENZE.zip | `1135ac65125c5dc047c76405bba73b44245cf58cbc035fe23c1e766e2c275b6a` |
| Passi falliti nei log consegnati | 2 (`Browser browser_uso_v0438`, `REG-020`) |
| Skip | 21 (20 critici, 1 non critico) |
| Gate G00 | NO-GO (nessuna evidenza Windows, 20 skip critici) |

Ogni confronto della 0.4.43.2 con la 0.4.43.1 si fa contro questi valori, non contro la memoria di una corsa.

## Limiti di questo audit

- Eseguito in un ambiente Linux senza Windows, senza il GeoPackage ufficiale, senza `pyproj`, senza GitHub Actions.
- Non si e' avviato il Collector ne' si e' aperta nessuna porta.
- I fatti dei punti 10, 11 e 13 sono **letti dai log consegnati**: dimostrano cosa e' stato consegnato, non rieseguono la prova.
