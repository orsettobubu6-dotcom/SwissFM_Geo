# Rapporto sulla Continuous Integration (v0.4.43.2, fase D; sezioni 1-5 aggiornate alla 0.4.43.3)

Documento scritto a mano. Fatti, comandi, risultati. Nessuna percentuale di successo. Dove una sezione dice «dalla 0.4.43.3» vale quella; la storia delle correzioni e' nelle sezioni 6a e 6b.

## 1. Stato in una frase

Il workflow `.github/workflows/build-net10.yml` e' **reale** (non piu' una proposta in `docs/`), ma **mai eseguito su GitHub**: non c'e' GitHub Actions in questo ambiente e nessun runner e' stato usato.
Cio' che e' stato fatto e' una **verifica statica**: il file e' YAML valido e il suo testo rispetta le venti regole CI-001..CI-020 (`tools/test_ci_v04432.py`); dalla 0.4.43.3 una corsa vera lascia anche una **provenienza** (`ci/`) che il verificatore confronta con i log dell'albero (sezioni 7 e 8) ma che nessuno strumento puo' provare autentica. Non e' una prova che un'esecuzione su GitHub riesca:
tutto cio' che dipende dal runner (immagini, versioni di `actions/*`, disponibilita' di Chrome, `sudo`, rete, nomi degli artefatti, comportamento di `download-artifact` e `upload-artifact`, Git Bash su Windows) e' `NOT_RUN`.
Anche il lavoro Windows non e' mai stato eseguito: non c'e' nessuna evidenza Windows (vedi `docs/RAPPORTO_WINDOWS_LINUX.md`).

## 2. Due cose distinte nello stesso file

| | CI ordinaria | Qualificazione di rilascio |
|---|---|---|
| Quando | a ogni `push` e `pull_request`, e a mano | solo a mano (`workflow_dispatch`, `qualifica=true`) o con un tag `v*` |
| Scopo | un checkout pulito compila e le suite autonome passano | produrre le **evidenze portabili di G00** da log veri e decidere con il verificatore severo |
| Job | `strumenti`, `autonomous`, `windows`, `collector-linux`, `collector-windows`, `geodata` (a mano) | `qualifica-linux`, `qualifica-windows`, `qualifica-evidenze`, `verifica-indipendente`, `qualifica-finale`, `rilascio-candidato` |
| Che cosa significa il verde | solo quello che dice: il codice compila e quelle prove passano | G00 e' **GO**: il verificatore severo di `qualifica-finale` ha dato uscita 0 |

Una CI ordinaria verde **non** qualifica un rilascio. Nessun job pubblica un rilascio, un pacchetto o un tag: `rilascio-candidato` conserva soltanto i file candidati come artefatto, ed e' eseguito solo se il verificatore
ha detto GO.

```
qualifica-linux  ---+
                    +--> qualifica-evidenze --> verifica-indipendente --+
qualifica-windows --+     pacchetto, collettore,   (runner nuovo, due zip)  +--> qualifica-finale --(solo con GO)--> rilascio-candidato
                          albero portabile                                     ci/ + verificatore SEVERO (giudica G00)
```

## 3. Che cosa fa ogni job della qualificazione

- **`qualifica-linux`** (Ubuntu 24.04, timeout 180 minuti). Controlla che `HEAD` sia `GITHUB_SHA`; registra `dotnet --info`; installa le dipendenze con versioni fissate (`tools/requirements-*.txt`) e `puppeteer-core`;
  esegue `bash tools/baseline_g00.sh "$PWD" "$RUNNER_TEMP/g00"` da una copia pulita; **conserva e propaga** il codice di uscita; la baseline scrive in **ogni sezione** di `log.txt` la riga `CI_ENV` (`GITHUB_RUN_ID`, `GITHUB_RUN_ATTEMPT`, `GITHUB_SHA`, `GITHUB_WORKFLOW_REF`, `RUNNER_OS`, `RUNNER_NAME`) e il flusso scrive `ci_sessione.txt` (sessione, commit, repository, riferimento del flusso, runner, immagine) dentro la
  cartella dei log (il verificatore li legge entrambi: sezione 8); con `stress=true` esegue anche `tools/stress_v04431.py`; carica **sempre** i log (`if: always()`).
- **`qualifica-windows`** (Windows Server 2022, timeout 90 minuti). Prima di `checkout` imposta `core.autocrlf false`; calcola l'identificativo della corsa e l'**hash sorgente prima di qualsiasi compilazione**
  (`tools/manifest_sorgente.py`); scrive la sezione «piattaforma» (`tools/windows_log.py piattaforma`); compila `SwissFm.sln` in Release con `-warnaserror` (passo «build Release -warnaserror»); pubblica il Collector
  win-x64; esegue `tools/smoke_collector_windows.ps1 -LogDir` e aggiunge il suo log con `windows_log.py aggiungi-ps1` (l'originale e' conservato); esegue `tools/windows_ntfs_sonda.py` (passo «NTFS sonda»); carica
  **sempre** i log; il passo `Evidenze Windows` esegue la verifica EVD-014 reale (`--solo-windows`: percorsi, junction, permessi NTFS, verificatore severo; `docs/RAPPORTO_WINDOWS_LINUX.md`). Ogni sezione del log Windows ha la riga `CI_ENV` con `RUNNER_OS=Windows`. I passi successivi al primo girano con `if: !cancelled()`: un errore resta nel log e non nasconde i passi dopo.
- **`qualifica-evidenze`** (dopo i due; anche se uno e' fallito, perche' i suoi log mostrano il fallimento). Controlla `HEAD`; legge la versione da `SwissFm.Collector.csproj` (e, con un tag, che il tag la
  riproduca); crea il pacchetto dei sorgenti con `verifica_pacchetto.py --crea` e **poi lo verifica**; raccoglie l'albero portabile con `raccogli_evidenze.py` (`--git-commit "$GITHUB_SHA"`, `--sessione ci-<run>-<tentativo>`);
  carica l'albero **senza** la provenienza della CI.
- **`verifica-indipendente`** (runner nuovo): scarica i due zip, li verifica da zero (`ci_provenienza.py prova indipendente`) e scrive il **proprio log** (`verifica/log.txt`: la riga `CI_ENV` e `HOST_HASH`, l'impronta della macchina calcolata li').
- **`qualifica-finale`**: scarica ogni artefatto, aggiunge `ci/` all'albero (`ci_provenienza.py assembla`, che copia anche il log del job indipendente), se il repository ha il segreto della chiave del proprietario lo scrive in un file privato (`umask 077`) ed esporta **solo il percorso**; esegue il comando di G00.
- **`rilascio-candidato`**: `needs: qualifica-finale`, `if: needs.qualifica-finale.result == 'success'`. Solo copia di artefatti.

**Il comando di G00.** `python3 -I tools/verifica_roadmap.py --strict --gate G00 --versione "$VERSION" --evidenze "$RUNNER_TEMP/evidence"`. Un solo argomento oltre al comando del coordinatore: `--evidenze`, perche'
la raccolta e' scritta in una cartella temporanea del runner (e non in `evidence/` del repository, che puo' contenere file committati e che il collettore non sovrascrive). Il verificatore esce con 0 solo se ogni gate
richiesto e' GO; 2 con un NO-GO (il job `qualifica-finale` fallisce e `rilascio-candidato` non parte). **Finche' Windows non gira e i 20 skip critici non sono risolti G00 resta NO-GO: un'uscita 2 e' il comportamento voluto.**

## 4. Le venti regole, dove sono nel file, come sono verificate

Esito = esito della **verifica statica** (`python3 -I tools/test_ci_v04432.py`). Nessuna e' stata verificata con un'esecuzione su GitHub.

| Id | Regola | Dove nel workflow | Verifica statica |
|---|---|---|---|
| CI-001 | checkout pulito | `actions/checkout` (fissato per SHA, v4.2.2) con `clean: true`, `persist-credentials: false`; nessun `actions/cache` | PASS |
| CI-002 | dipendenze riproducibili | `pip install -r tools/requirements-*.txt` con versioni esatte (`==`), `npm ci` dal file di blocco | PASS, **con due limiti** (sotto) |
| CI-003 | SDK identificato | `setup-dotnet` con `global-json-file: global.json` (SDK 10.0.100, `rollForward latestFeature`); `dotnet --info` nel log | PASS |
| CI-004 | compilazione con `-warnaserror` | ogni `dotnet build` (anche dentro `windows_log.py passo ... -- dotnet build`) | PASS |
| CI-005 | errori non nascosti da pipe o `tee` | `defaults.run.shell: bash` esplicito (= `bash -eo pipefail`); nessun `|| true`, nessun `continue-on-error`, nessun `set +e` | PASS |
| CI-006 | propagazione degli exit code | baseline: `... || rc=$?` e `exit "$rc"`; cicli con `fail=1` e `exit $fail`; smoke Windows: `$rc = $LASTEXITCODE` e `exit $rc`; il passo del verificatore non ha `||` | PASS |
| CI-007 | log pubblicati anche in errore | `upload-artifact` con `if: always()` in ogni job della qualificazione; `if-no-files-found: error` per i log delle piattaforme | PASS |
| CI-008 | timeout controllati | `timeout-minutes` in ogni job (massimo 180) e nei passi lunghi (baseline 150, stress 40, suite 15) | PASS |
| CI-009 | verifica dei test saltati | `inventario_skip.py` dopo i ContractChecks (CI ordinaria e baseline); il verificatore severo classifica ogni skip con il registro dell'albero | PASS |
| CI-010 | evidenze Linux | `tools/baseline_g00.sh` e caricamento della sua cartella `g00/` | PASS |
| CI-011 | evidenze Windows | `tools/windows_log.py` (piattaforma, passi, log dello script PowerShell), `tools/windows_ntfs_sonda.py`; nomi dei passi uguali a quelli che il collettore legge | PASS |
| CI-012 | corrispondenza del commit | `git rev-parse HEAD` contro `GITHUB_SHA` in ogni job della qualificazione; `--git-commit "$GITHUB_SHA"` al collettore | PASS |
| CI-013 | aggregazione | `qualifica-evidenze` dipende dai due job, scarica gli artefatti (un artefatto mancante fa fallire il job), esegue il collettore con argomenti che esistono davvero | PASS |
| CI-014 | blocco del rilascio con NO-GO | passo del verificatore severo di `qualifica-finale` senza `||`; `rilascio-candidato` solo con `qualifica-finale` = `success`; nessun comando che pubblichi (`gh release`, `git push`, `git tag`, `docker push`, ...) | PASS |
| CI-015 | evidenze di altre versioni rifiutate | versione dal `.csproj` passata a `--versione`; controllo del tag; il verificatore rifiuta un albero di un'altra versione | PASS |
| CI-016 | credenziali protette | niente `pull_request_target`; niente `set -x`; il segreto sta solo in `env:` di un passo, scritto in un file `umask 077`, esportato solo il percorso | PASS |
| CI-017 | permessi minimi | `permissions: contents: read` per tutto il workflow, nessun `write` | PASS |
| CI-018 | pacchetto verificato | `verifica_pacchetto.py --crea` poi `verifica_pacchetto.py <zip> --versione`; il collettore riceve `--pacchetto` | PASS |
| CI-019 | tracciabilita' della sessione | `ci-${GITHUB_RUN_ID}-${GITHUB_RUN_ATTEMPT}` come sessione; `ci_sessione.txt` con repository, workflow, riferimento, commit, runner, immagine e la riga `CI_ENV` in ogni sezione del log; sintesi in `GITHUB_STEP_SUMMARY` | PASS |
| CI-020 | ambiente pulito | immagini del runner fissate (`ubuntu-24.04`, `windows-2022`), nessun `self-hosted`, nessuna cache; la qualificazione scrive in `RUNNER_TEMP`, non nel repository | PASS |

Le prove statiche leggono il file; **non** dimostrano che il passo faccia davvero quello che dice quando gira.

**Dal ciclo di correzione 2 (H-3) la colonna «PASS» di questa tabella e' il risultato del TEST (il file dice quello che la regola chiede), non del REQUISITO:** solo 8 requisiti su 20 restano `REQUIREMENT_PASS`, gli altri 12 sono `REQUIREMENT_UNKNOWN` (sezione 6b).

## 5. Limiti noti (non nascosti)

1. **Mai eseguito su GitHub** (RR-18). Il primo giro vero puo' rivelare errori che qui non si vedono: nomi degli artefatti e struttura delle cartelle scaricate (`download-artifact` senza nome mette ogni artefatto in una cartella col suo nome;
   il collettore cerca `g00_*` con `find`, non per percorso fisso), Git Bash su Windows, percorsi con barre rovesciate, `ImageOS` assente.
2. **Quattro `actions/*` sono fissate per SHA** (`checkout`, `setup-node`, `setup-dotnet`, `upload-artifact`); **`setup-python@v5` e `download-artifact@v4` restano per etichetta** (lo SHA non e' stato verificato: non inventato; tabella nella sezione 8). Un'etichetta puo' essere spostata dal proprietario dell'azione.
3. **`puppeteer-core` non e' fissato** (`npm install --prefix ... puppeteer-core`): e' l'unica dipendenza non fissata che resta (la prova CI-002 la elenca perche' una seconda non si aggiunga di nascosto). I copioni del browser potrebbero
   comportarsi diversamente con un'altra versione.
4. **Python 3.13 e Node 22** sono fissati solo per versione maggiore.
5. **La prova del ripristino con namespace di rete privato (`test_geo_ripristino_v0443.py`) richiede root**: dalla 0.4.43.3 i passi della qualificazione la eseguono con `sudo -n -E` (il runner ospitato ha sudo senza password); senza root ne' sudo il passo esce con 2 (`NOT_RUN`, con una riga `PREREQUISITO` nel log) e i controlli che ne dipendono restano `NOT_RUN`, mai PASS. Nella CI ordinaria (`collector-linux`) si esegue con `sudo` ma **non** produce evidenza per il collettore.
6. **L'uguaglianza dell'hash sorgente fra Linux e Windows** dipende dalla fine riga: il lavoro Windows imposta `core.autocrlf false` prima del checkout. Se i due hash differiscono il collettore **rifiuta** il log Windows
   (non mescola prove di due alberi).
7. **Il segreto della chiave del proprietario** non esiste in nessun repository qui: senza di esso non c'e' nessuna approvazione degli skip e G00 non puo' avere skip non critici approvati.
8. La CI ordinaria `collector-linux` ha un passo `inventario_skip.py` che **fallisce** finche' ci sono skip critici (e' voluto: «nessuno puo' essere critico»): la CI ordinaria resta rossa su quel passo fino a quando i 20 skip non sono risolti.

## 6a. Correzione dopo l'audit: l'evidenza delle regole CI e i programmi senza bytecode (G-8, G-10)
- **Le regole CI-001 ... CI-020 non erano mai raccolte.** `tools/test_ci_v04432.py` le stampava (`CI-nnn PASS (1 test)`), ma nessun passo della baseline lo eseguiva e i dati non dicevano quale passo le prova: nell'evidenza i venti id restavano NOT_RUN. Ora la baseline ha il passo **«Puro test_ci_v04432»**, il registro (`registro_passi`, `tools/roadmap/supplementari_v04433.json`) lo indica come l'unico passo che prova `CI-nnn` e come passo obbligatorio, e la raccolta di una corsa vera mette le venti righe nel log del passo e nell'evidenza. La prova resta **statica**: CI-nnn PASS non dice che il workflow giri su GitHub.
- Il passo del verificatore (`python3 -I tools/verifica_roadmap.py --strict ...`) e il collettore **rifiutano di partire** se sotto `tools/` c'e' bytecode Python (uscita 5 e 2) e non ne scrivono: i job della qualificazione partono da un checkout pulito e usano programmi che non scrivono `__pycache__`; la baseline lancia ogni programma Python con `-B` e `PYTHONDONTWRITEBYTECODE=1`.
- La baseline rifiuta di partire (uscita 2) se e' impostata una variabile che cambia che cosa si prova o ripete un risultato salvato (`SEC_GEO_REGISTRO`, `SWISSFM_DLL`, `SWISSFM_BASELINE_OUT`, `REG_ONLY`, `SWISSFM_OLD_CACHE`, `SWISSFM_SALVA_CONFRONTO`, `SWISSFM_PORTA_GEO`, `SWISSFM_TEST_COLLECTOR_PORT`, `SWISSFM_BROKER_PORT`, `SWISSFM_CORSA_PRECEDENTE`, `SWISSFM_RILASCIO_PRECEDENTE`); le prime tre non esistono piu' nelle suite. Il workflow non le imposta.

## 6b. Correzione 2 (H-3): quali requisiti CI sono provati staticamente
Il revisore ha notato che CI-001 ... CI-020 erano `REQUIREMENT_PASS` da un controllo statico del file YAML, anche CI-011 («raccolta delle evidenze Windows»), con una CI mai eseguita su GitHub. Ora l'evidenza dice **in tutte e tre le dimensioni** che cosa e' stato provato
(i dati sono in `tools/roadmap/requisiti_diagnostici.json`, chiave `prova_limitata` di ogni voce CI; la regola e' in `evidenze_portabili.deriva_requisito`):

| | execution_status | test_status | requirement_status | limitazione scritta nell'evidenza |
|---|---|---|---|---|
| i **8** requisiti che il testo del file prova per intero | EXECUTED | TEST_PASS | **REQUIREMENT_PASS** | «prova statica del file YAML del flusso: il flusso non e' mai stato eseguito su GitHub; per questo requisito basta il contenuto del file» (metodo `statico`) |
| i **12** requisiti che solo una corsa vera prova | EXECUTED | TEST_PASS | **REQUIREMENT_UNKNOWN** | «flusso mai eseguito su GitHub» (metodo `statico`) |

**Restano REQUIREMENT_PASS (provabili dal solo testo):**
- **CI-001** checkout pulito: `actions/checkout@v4` con `clean: true` e `persist-credentials: false` e nessun `actions/cache` sono scritti nel file;
- **CI-002** dipendenze riproducibili: versioni esatte (`==`) nei `requirements-*.txt` e `npm ci` dal file di blocco, scritti nel file (con i due limiti della sezione 4);
- **CI-003** SDK identificato: `setup-dotnet` con `global-json-file: global.json`, scritto nel file;
- **CI-004** compilazione con `-warnaserror`: il comando e' scritto nel file;
- **CI-005** errori non nascosti da pipe o `tee`: `defaults.run.shell: bash` (= `bash -eo pipefail`) e l'assenza di `|| true`, `continue-on-error`, `set +e`, scritti nel file;
- **CI-008** timeout controllati: `timeout-minutes` in ogni job e nei passi lunghi, scritti nel file;
- **CI-016** credenziali protette: niente `pull_request_target`, niente `set -x`, il segreto solo in `env:` di un passo; sono assenze/presenze nel testo;
- **CI-017** permessi minimi: `permissions: contents: read`, nessun `write`, scritto nel file.

**Diventano REQUIREMENT_UNKNOWN (il requisito e' un COMPORTAMENTO che solo una corsa vera mostra):**
- **CI-006** propagazione degli exit code (dipende da come la shell del runner, Git Bash su Windows compreso, passa i codici fra passi e job);
- **CI-007** log pubblicati anche in errore (`if: always()` e' nel file, ma che l'artefatto esista dopo un guasto vero si vede solo con un guasto vero);
- **CI-009** verifica dei test saltati, **CI-010** raccolta delle evidenze Linux, **CI-011** raccolta delle evidenze Windows, **CI-013** aggregazione, **CI-018** pacchetto verificato, **CI-019** tracciabilita' della sessione: dipendono dall'esecuzione dei passi e dagli artefatti veri;
- **CI-012** corrispondenza del commit (`GITHUB_SHA` vero), **CI-014** blocco del rilascio con NO-GO, **CI-015** rifiuto delle evidenze di altre versioni, **CI-020** esecuzione da ambiente pulito: il comportamento del runner non si legge dal file.

**Effetto su G00 (decisione DA CONFERMARE DAL PROPRIETARIO).** Un id supplementare **eseguito e superato ma con requisito UNKNOWN per una limitazione dichiarata nei dati** (i 12 CI, e EVD-001 e REG-020, sezione «altra macchina» di `docs/RAPPORTO_EVIDENZE.md`) **blocca il GO di G00 esattamente come un
supplementare obbligatorio NOT_RUN**: `soddisfatto` e' falso, il gate ha come motivo «<id> (supplementare obbligatorio): PASS con REQUIREMENT_UNKNOWN (eseguito, requisito non provato)» e il suo esito tecnico non e' PASS. Per sbloccarli serve una corsa vera della CI e la sua provenienza (`ci/`, dalla 0.4.43.3: sezioni 7 e 8) e una decisione del proprietario; non si sbloccano cambiando un'etichetta. Gli altri UNKNOWN che i dati non dichiarano come prova limitata (una prova diagnostica senza marcatore ne' misura) mantengono il trattamento di prima (riportati come «sconosciuti eseguiti», non bloccanti).

## 6. Che cosa non e' stato fatto

- Nessuna esecuzione su GitHub Actions. Nessuna esecuzione su Windows. Nessun rilascio, tag o pubblicazione. `NOT_RUN`: tutto il comportamento dei job.
- Nessuna modifica ai permessi o ai segreti del repository (non accessibili da qui).
- `docs/patch_ci_verifica_roadmap.yml.txt` (proposta della 0.4.43.1) e' dichiarata **superata** in testa al file.

## 7. Come eseguire la qualificazione (v0.4.43.3, fase D: la sola procedura del proprietario)

Dalla 0.4.43.3 la qualificazione ha **sei** job (le sezioni 2 e 3 descrivono i primi quattro e restano valide per quelli): `qualifica-linux`, `qualifica-windows`, `qualifica-evidenze`, **`verifica-indipendente`**, **`qualifica-finale`**, `rilascio-candidato`. Il flusso e' in due stadi: `qualifica-evidenze` costruisce l'albero portabile senza la provenienza della CI; `verifica-indipendente` (un runner nuovo) scarica i due zip e li verifica da zero; `qualifica-finale` aggiunge `ci/` (provenienza: `tools/ci_provenienza.py`), poi esegue il verificatore severo: **solo questo giudica G00**. Nulla di cio' che segue richiede una modifica del codice: restano solo i tre prerequisiti esterni (GitHub, Windows, GeoPackage) e le sorgenti precedenti.

**Passi esatti del proprietario (nell'ordine):**
1. **GeoPackage.** Sul proprio computer: `python3 tools/verifica_geopackage.py data/gestionale_fm_ticino.gpkg` (i sei punti: `docs/RAPPORTO_EVIDENZE.md`, «GeoPackage: i sei punti»; uscita 0 = il file e' quello atteso). Poi `gh release create gpkg-base --repo <proprietario>/<repo> --title gpkg-base --notes "GeoPackage fiduciario" data/gestionale_fm_ticino.gpkg` e, se si vuole fissare l'identita', un file `gestionale_fm_ticino.gpkg.sha256` (prima colonna = l'hash che il programma stampa al punto 6) come secondo asset. Il job lo scarica, lo **ricontrolla con lo stesso programma** (un file diverso fa fallire il passo) ed esporta `SWISSFM_GPKG`. Il file non e' mai nel repository.
2. **Sorgenti precedenti.** Una release `rel-base` con **cinque asset**: `SwissFM_Geo_v0.4.41_SORGENTI.zip`, `SwissFM_Geo_v0.4.42_SORGENTI.zip`, `SwissFM_Geo_v0.4.43_SORGENTI.zip`, `SwissFM_Geo_v0.4.43.1_SORGENTI.zip`, `SwissFM_Geo_v0.4.43.2_SORGENTI.zip` (l'ultimo serve a `test_compat_v04433.py`, REG-006) (i pacchetti dei sorgenti delle release gia' consegnate). Il job li scompone e imposta `SWISSFM_REL_BASE`. Senza di essi le prove di aggiornamento (REG-001 ... REG-019, e con loro G00-C07) restano non eseguite: `EXT-REL-BASE` (G00-C05 non ne dipende). La stessa cartella puo' essere una cartella locale in `SWISSFM_REL_BASE`: GitHub non e' necessario.
3. **Segreto della chiave** (facoltativo per il GO; serve solo per approvare skip non critici): il segreto del repository con la chiave del proprietario (sezione 3, `qualifica-evidenze`); non e' mai stampato.
4. **Avviare** (Actions, «Run workflow», ramo con il commit da qualificare): `qualifica = true` (e, per i profili di carico, `stress = true`). Oppure `gh workflow run build-net10.yml --ref <ramo> -f qualifica=true`. Windows gira nello stesso flusso (`qualifica-windows`, Windows Server 2022): non serve nessuna macchina Windows propria.
5. **Leggere l'esito.** `qualifica-finale` e' verde se e solo se G00 e' GO. Se e' rosso il suo log e l'artefatto `verifica` dicono quali id restano aperti e a quale prerequisito esterno appartengono (`prerequisiti_esterni`). Il primo giro vero puo' rivelare errori di percorso o di nome che l'analisi statica non vede: si correggono e si riesegue; non si abbassa nessun controllo.
6. **Verificare che la corsa sia vera** (sezione 8) prima di fidarsi dell'albero.

**Nota sui prerequisiti.** Se una delle release (`rel-base`, `gpkg-base`) manca, il job scrive un avviso `::warning` e prosegue: i controlli relativi restano NOT_RUN/SKIPPED e G00 resta NO-GO, mai PASS.

## 8. Come verificare che la corsa sia vera (limite onesto)

La provenienza della CI (`ci/ci_run.json`, `ci/<job>/ci_job.json`, righe `CI_PROVA <id> <job> PASS|FAIL`) e' controllata per **coerenza** (stessi commit, versione e hash in ogni job; i quattro job richiesti presenti; l'esito di ogni job e' quello che GitHub riporta; un valore alterato fa NO-GO). **Non e' una prova di autenticita'**: chi puo' scrivere file puo' scrivere una provenienza coerente. **Dalla correzione 1 della 0.4.43.3 la provenienza e' legata ai log dell'albero** (per escludere che una provenienza scritta a mano passi su log locali veri): la corsa, il tentativo, il commit e il flusso di `ci_run.json` devono essere nelle righe `CI_ENV` di OGNI sezione del log della baseline (`linux/log/log.txt`) e del log Windows (`windows/log/log.txt`, con `RUNNER_OS=Windows`) e in `ci_sessione.txt`, l'hash dei sorgenti nelle righe `HASH_SORGENTE`, e il log dell'albero deve essere tra i file che il job ha caricato (`ci/<job>/artefatto_elenco.txt`); un job dichiarato `success` deve avere il suo `esiti.tsv` nell'albero senza passi falliti e con tutti i passi obbligatori superati; un requisito che chiede Windows chiede il log Windows; l'«altra macchina» chiede il log del job indipendente (`ci/verifica-indipendente/log.txt`) con l'impronta calcolata li' (`HOST_HASH`), uguale a quella del record del job e diversa da quella della baseline. Un log senza righe `CI_ENV` (una corsa locale) lascia i requisiti CI `NOT_RUN`; un log di un'altra corsa o di un altro commit rompe l'albero. Il collettore rifiuta una baseline di un'altra sessione o commit. **Tutto questo e' ancora coerenza, non autenticita'**: chi scrive anche i log puo' scrivere righe `CI_ENV` giuste. L'autenticita' si ottiene confrontando con GitHub, fuori dall'albero:
- `gh run view <run_id> --repo <proprietario>/<repo> --json conclusion,headSha,jobs,workflowName` (il `headSha` deve essere il commit dell'albero, ogni job `success`);
- `gh run download <run_id> --repo <proprietario>/<repo>` e confronto dell'hash dell'artefatto con quello riportato da `gh api repos/<proprietario>/<repo>/actions/runs/<run_id>/artifacts` (campo `digest`);
- l'«altra macchina» (EVD-001, REG-020) passa a PASS solo se il job `verifica-indipendente` e' girato su un host **diverso** da quelli della baseline e del collettore; su una sola macchina resta non provata.

**Revisione del 14 dicembre 2026.** I tre flussi contengono 60 riferimenti ad azioni tramite SHA completo. I 22 riferimenti prima mobili sono stati risolti tramite l’API di GitHub.

| Azione di origine | Commit |
|---|---|
| `actions/checkout@v4` | `11d5960a326750d5838078e36cf38b85af677262` |
| `actions/download-artifact@v4` | `d3f86a106a0bac45b974a628896c90dbdf5c8093` |
| `actions/setup-dotnet@v4` | `67a3573c9a986a3f9c594539f4ab511d57bb3ce9` |
| `actions/setup-python@v5` | `a26af69be951a213d495a4c3e4e4022e16d87065` |
| `actions/upload-artifact@v4` | `ea165f8d65b6e75b540449e92b4886f43607fa02` |

I 38 riferimenti già fissati sono rimasti invariati. Le sette dichiarazioni della versione di Node usano 24.22.3. Le sezioni storiche riguardano la configurazione precedente.

**Che cosa e' cambiato rispetto alla sezione 5.** Il punto 5 (prova con namespace di rete richiede root) e' risolto per il flusso: i passi usano `sudo -n -E` (il runner ospitato ha sudo senza password). Il punto 1 (mai eseguito su GitHub) **resta vero** (RR-18): non c'e' GitHub qui.
