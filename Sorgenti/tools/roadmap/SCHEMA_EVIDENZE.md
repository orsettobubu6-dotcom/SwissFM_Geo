# Schema delle evidenze e regole del verificatore della roadmap

Versione 1 (v0.4.43.1). Definito da noi: **il `verifica_roadmap.py` annunciato nel pacchetto della roadmap e il suo `evidence.json` non sono mai stati forniti.** `tools/verifica_roadmap.py` e questo schema sono nuovi, scritti dal testo della roadmap (`tools/roadmap/ROADMAP.md`) e dalla specifica della v0.4.43.1. Dove il testo lascia margine, la scelta è scritta in «Decisioni di interpretazione» in fondo.

Il verificatore **non esegue** i controlli applicativi: legge file di evidenza prodotti da esecuzioni vere e applica la politica dei gate.

## 1. Dati della roadmap: `tools/roadmap/roadmap.json`

Generato da `tools/roadmap/genera_roadmap.py` dal testo di `ROADMAP.md` (gate, dipendenze e id dei controlli sono copiati, non rinumerati) e, per i controlli supplementari di G00, dalla specifica del proprietario. Contiene `gate[]` (id, titolo, dipendenze, criterio, controlli con `obbligatorio` e `piattaforme_richieste`), `supplementari[]` (ENG, DET, MAT, DB, REG, tutti di G00), `regressioni[]` (E01-E12 con i gate), `politica` (testo originale e regole eseguibili). `piattaforme_richieste` è l'unica annotazione aggiunta: viene dalle parole «Windows e Linux» / «Windows» del testo (G00-C02, G00-C06: Linux e Windows; G11-C10: Windows).

Il verificatore valida la roadmap prima di tutto (uscita 3): id duplicati (anche tra controlli ufficiali, supplementari e regressioni), dipendenze inesistenti, dipendenze circolari, un controllo il cui id non comincia con quello del gate.

## 2. File di evidenza: `evidence/<nome>.json`

`roadmap_status.json` e `gate_*.json` sono **uscite** del verificatore, non evidenze, e non si rileggono.

| Campo | Obbligo | Significato |
|---|---|---|
| `schema` | sempre | `swissfm-evidenza/1` |
| `id` | consigliato | nome dell'evidenza |
| `data` | sempre | ISO 8601 **con fuso orario** (`2026-12-06T14:40:50+01:00` o `...Z`); nel futuro rispetto a «adesso» = rifiutata |
| `versione` | sempre | versione del prodotto provata (`0.4.43.1`) |
| `ambiente` | sempre | oggetto con almeno `piattaforma` (`linux`, `windows`, ...); altro libero (sistema, .NET, Python...) |
| `comando` | sempre | il comando eseguito; per un NOT_RUN, quello previsto |
| `id_corsa` | con i log | identificativo della corsa che ha prodotto i log (lo stesso scritto nei log, vedi 2.5); obbligatorio per ogni evidenza con passi eseguiti |
| `hash_sorgente` | sempre | hash di valutazione dei sorgenti provati (64 cifre esadecimali minuscole). `null` ammesso solo se **nessun** passo è stato eseguito |
| `risultato` | sempre | `PASS`, `FAIL`, `SKIP`, `NOT_RUN`: deve essere il peggiore dei passi (vedi sotto) |
| `limitazioni` | sempre | lista di frasi (anche vuota): che cosa questa prova NON dimostra |
| `passi` | sì (oppure `esecuzione`) | le unità eseguite: vedi 2.1 |
| `controlli` | sempre | quali controlli della roadmap l'evidenza copre: vedi 2.2 |
| `componenti` | facoltativo | `{nome: hash}` per dire QUALI componenti sono cambiati quando l'evidenza è obsoleta |
| `origine` | facoltativo | da dove viene (cartella della baseline, ecc.) |

Senza `passi`, il file è un unico passo descritto da `esecuzione` (stessi campi del passo, tranne `nome`, `comando`, `risultato`).

### 2.1 Passo (`passi[]`)

`nome` (unico nel file), `comando`, `eseguito` (true/false), `risultato` dichiarato, `codice_uscita` (intero, oppure la stringa `diverso_da_zero` quando il codice esatto non è stato registrato), `prove` `{totale, passate, fallite, saltate}`, `saltati[]`, `motivo` (obbligatorio per un NOT_RUN), `secondi`, `ultime_righe`.

**Il risultato dichiarato non conta: conta quello eseguito** (ENG-010). Il verificatore lo ricalcola dalla registrazione dell'esecuzione:

- `eseguito: false` → NOT_RUN (o SKIP se dichiarato SKIP, con l'elenco di ciò che è stato saltato);
- `eseguito: true` richiede il codice di uscita **o** i conteggi (altrimenti «non verificabile»);
- `fallite > 0` o codice ≠ 0 → FAIL;
- zero prove passate e zero saltate (anche con codice 0) → NOT_RUN: una suite che non ha eseguito nulla non prova nulla;
- tutte saltate → SKIP; altrimenti PASS;
- i conteggi devono tornare (`passate + fallite + saltate = totale`) e **ogni** prova saltata deve essere descritta in `saltati` (nessuno skip silenzioso).

Se il dichiarato è diverso dall'eseguito (per esempio PASS con `eseguito: false`, PASS con codice 1, NOT_RUN su un passo fallito) **l'intera evidenza è rifiutata** (uscita 4) e i suoi controlli contano NOT_RUN.

### 2.2 Controllo (`controlli[]`)

`id` (della roadmap: `G00-C02`, `ENG-006`, `E01`, ...; un id inesistente rifiuta il file), `risultato`, `piattaforma` (facoltativa: sostituisce `ambiente.piattaforma`), `passi` (nomi dei passi che lo provano; senza, tutti), `note`. Il `risultato` del controllo deve essere il peggiore dei passi citati. Si ammette `PASS_<PIATTAFORMA>_ONLY` (per esempio `PASS_LINUX_ONLY`): vale PASS per quella piattaforma soltanto e deve coincidere con la piattaforma dell'evidenza. Qualunque altro stato qualificato (`PASS_CON_RISERVA`, ...) è **rifiutato**: non si promuove in silenzio.

### 2.3 Skip (`saltati[]`) · correzione 1 (F-1)

Ogni skip ha `nome` (il nome ESATTO del controllo nella riga `SKIP <nome>: <motivo>`) e `motivo` (non vuoto). **La classificazione NON sta nell'evidenza: e' un dato del registro `tools/roadmap/skip_classificati.json`** (schema `swissfm-skip-classificati/1`: nome -> `id` SKxx, `classificazione`, `motivo`, `proposto_da`), letto dal convertitore, dal verificatore e da `tools/inventario_skip.py`. Il registro vince sempre su quello che dice l'evidenza (`classificazione` e `id` scritti nell'evidenza sono sovrascritti). Classi: `critico`, `non_critico`, `dipendente_ambiente`, `dipendente_hardware`, `obsoleto`, `da_correggere` e **`non_classificato`** (uno skip che il registro non conosce: blocca come un critico).

**Un'evidenza non porta approvazioni:** una chiave `approvazione` dentro `saltati[]` rende l'evidenza non valida («non puo' stare nell'evidenza»). Le approvazioni sono SOLO il file firmato `approvazioni_proprietario.json` (sezione 2.4).

Effetto sul controllo: `critico`, `da_correggere` e `non_classificato` → SKIP, **non chiude mai il gate e non si approva mai**; gli altri non approvati → SKIP non soddisfatto; approvati (per id, per questo hash, con firma valida) e non critici → soddisfatto. Un SKIP di un intero controllo sulla piattaforma **obbligatoria** non e' ammesso. Il verificatore e il convertitore **non possono approvare**. Le approvazioni sono **per id di skip**: nessun jolly, mai «per testo del motivo».

### 2.4 Log, piattaforma, comandi, approvazioni · correzione 1 (F-2)

- **Ogni passo eseguito che non e' FAIL punta ai suoi log** (`passi[].log`: `[{ruolo: log|esiti|piattaforma, file, sha256}]`, `passi[].sezione`; l'evidenza ha `cartella_log`, o si passa `--cartella-log`): file DENTRO la cartella dei log, con sha256. Formato del log: `== HH:MM:SS nome`, le righe, `   -> PASS|FAIL|NOT_RUN (Ns)`; `esiti.tsv`: `nome<TAB>codice` (0 PASS, 2 NOT_RUN, altro FAIL). Il verificatore RICALCOLA conteggi, riga di stato, codice di uscita, skip (`tools/derivazione_log.py`) e rifiuta l'evidenza (uscita 4) se il dichiarato non e' il derivato, se manca il log o se lo sha256 non torna.
- **Comando registrato:** `roadmap.json` ha `comandi_registrati` (controllo -> espressioni regolari); il comando di un passo che prova un controllo deve combaciare (`re.fullmatch`); chiave esatta o `PREFISSO-*`; un controllo senza comando registrato non e' provabile.
- **Piattaforma provata dal log:** `ambiente.prova_piattaforma` indica una sezione `piattaforma` del log il cui contenuto la mostra (`uname`, `ver`, la riga `RID:` di `dotnet --info`); una piattaforma solo dichiarata e' NOT_RUN per quel controllo. `tools/baseline_g00.sh` e `tools/smoke_collector_windows.ps1 -LogDir` scrivono quella sezione.
- **Hash dei sorgenti:** il verificatore lo RICALCOLA sempre (`--albero`, di norma la radice; o `--pacchetto`); `--hash-sorgente` puo' solo confermarlo (se diverso: uscita 5). Dalla correzione 2 l'hash e' anche LEGATO ai log (sezione 2.5).
- **Approvazioni del proprietario** (`approvazioni_proprietario.json`, schema `swissfm-approvazioni/1`): ogni voce `{id_skip, classificazione, hash_sorgente, data, da, riferimento, hmac}`; l'HMAC-SHA256 (correzione 2, G-7) e' calcolato sul JSON CANONICO (chiavi ordinate, senza spazi, UTF-8, prefisso `swissfm-approvazione/2`) dell'INTERA voce meno `hmac`: id dello skip, classe, hash dei sorgenti, data, **chi approva (`da`)**, **riferimento** e ogni altro campo; cambiare o aggiungere qualunque cosa dopo la firma la rende non valida. La chiave e' quella contenuta nel FILE indicato dalla variabile d'ambiente `SWISSFM_CHIAVE_PROPRIETARIO` (almeno 16 byte, mai nel repository); si firma con `tools/firma_approvazione.py` (rifiuta gli skip critici o non classificati). Senza la chiave le approvazioni sono ASSENTI; un'approvazione per un altro hash e' OBSOLETA; una voce con HMAC sbagliato e' ignorata e segnalata. Un'approvazione e' solo di un id, mai di un testo o di un jolly.
- **Politica:** `supplementari_non_eseguiti_bloccano_go: true` (i controlli ENG, DET, MAT, DB, REG NOT_RUN o FAIL bloccano il GO di G00; il loro stato e' derivato dalle righe dei log che ne nominano l'id: `derivazione_log.stato_id`; nessuna riga = NOT_RUN) e `pass_richiede_log_verificabile: true`.
- **Limite dichiarato:** tutto questo dimostra che le evidenze sono COERENTI con i log a cui puntano, NON che i log siano autentici: l'autorita' e' la corsa della CI. La firma HMAC distingue solo chi possiede la chiave. Un passo puo' riportare `limite_noto` (numero dei «LIMITE_NOTO» del suo log): limiti documentati e non risolti, ne' PASS ne' FAIL, contati a parte.

### 2.5 Legame fra evidenza, log e sorgenti · correzione 2 (G-1, G-2, G-3)

**G-1 · in `--strict` / `--release` la politica non si sceglie dalla riga di comando.** La roadmap e il registro degli skip sono quelli DENTRO l'albero valutato (`<albero>/tools/roadmap/roadmap.json` e `skip_classificati.json`) o, con `--pacchetto`, quelli dentro il pacchetto verificato (letti dallo zip e controllati sullo sha256 del manifesto). `--roadmap` o `--skip-classificati` che indicano un altro file (con `--pacchetto`, qualunque) sono un uso errato: **uscita 64**, niente scritto. Le regole `pass_richiede_log_verificabile`, `supplementari_non_eseguiti_bloccano_go`, `supplementari_fail_bloccano`, `skip_critico_non_chiude_mai_il_gate` e `regressioni_end_to_end_obbligatorie_per_i_gate_indicati` devono essere `true` nella roadmap (altrimenti roadmap non valida, **uscita 3**) e il verificatore le applica come vere comunque. Le due file fanno parte dell'hash dei sorgenti. Percorso e sha256 della roadmap e del registro usati sono scritti in `roadmap_status.json`, `gate_<id>.json` (`roadmap`, `registro_skip`, `modo`), `docs/STATO_ROADMAP.md` e `docs/GATE_<id>_DECISION.md` (che dice anche se erano DENTRO o FUORI dall'albero valutato; nel modo normale il risultato non autorizza un rilascio e il documento lo dice).

**G-2 · l'hash dell'evidenza e' scritto nei log.** `tools/baseline_g00.sh` scrive in ogni sezione del suo `log.txt` (la sezione `piattaforma` compresa) le righe `RUN_ID <identificativo della corsa>` e `HASH_SORGENTE <sha256>` (il contenuto di `tree.hash`, calcolato sulla copia pulita), e `run.id`. `tools/stress_evidenza.py` e il log del pacchetto (`pacchetto_log.txt`, hash di valutazione del PACCHETTO) fanno lo stesso (`derivazione_log.scrivi_sezione(..., id_corsa, hash_sorgente)`). Il verificatore richiede in ogni sezione di un passo eseguito UNA riga `RUN_ID` e UNA `HASH_SORGENTE` e che l'`hash_sorgente` dell'evidenza sia quello scritto nel log: cambiare il solo campo JSON rende l'evidenza non valida (uscita 4). Un log vero di un albero vecchio resta valido solo per quell'albero (con il suo hash e' INVALIDATED sul nuovo). Il convertitore registra anche `id_corsa` e `ambiente.prova_hash` (`{ruolo: "hash", file: "tree.hash", sha256}`: se c'e', il verificatore rilegge `tree.hash` dalla cartella dei log e ne confronta l'ultima riga); un passo la cui sezione non porta l'`RUN_ID` di `run.id` e l'hash di `tree.hash` e' NOT_RUN. L'`id_corsa` dell'evidenza deve essere quello dei log; i passi di un'evidenza sono di una sola corsa.

**G-3 · la piattaforma viene dalla stessa corsa dei passi.** La sezione `piattaforma` e' catturata UNA volta da `baseline_g00.sh`, nello stesso `log.txt` dei passi, con l'`RUN_ID`. Il verificatore richiede che sia presente una volta sola (una sezione ripetuta, anche identica, rende l'evidenza non valida), che stia nello stesso file (stesso sha256) del log dei passi che prova, con lo stesso `RUN_ID` e lo stesso hash. Lo stesso log non puo' provare due piattaforme: mostra una sola piattaforma e deve essere quella dichiarata.

**Che cosa NON si rileva (dichiarato).** Una cartella di log scritta a mano per intero, coerente in ogni sua parte (righe, sha256, identificativo della corsa, hash dei sorgenti, piattaforma), non e' distinguibile da una vera: chi puo' scrivere l'evidenza puo' scrivere anche il log. Il legame descritto qui chiude le vie in cui si cambia una parte sola; l'autorita' resta la corsa della CI e la sua cartella dei log.

## 3. Stati

`PASS`, `FAIL`, `SKIP`, `NOT_RUN`, `BLOCKED`, `INVALIDATED`.

- **Controllo**: il peggiore, tra le piattaforme richieste, di FAIL > INVALIDATED > NOT_RUN > SKIP non soddisfatto > SKIP soddisfatto > PASS. Una piattaforma richiesta senza evidenza valida è NOT_RUN (`PASS_LINUX_ONLY` non è PASS per Windows). Più evidenze per lo stesso controllo: vince la peggiore. Nessuna evidenza: NOT_RUN.
- **Obsoleta** (ENG-006, ENG-008): `hash_sorgente` ≠ hash valutato, oppure `versione` ≠ versione valutata → INVALIDATED. Un'evidenza interamente NOT_RUN non ha nulla da invalidare.
- **Gate, esito tecnico**: dai suoi controlli ufficiali e dalle regressioni E-xx dei suoi gate: FAIL se uno fallisce, poi INVALIDATED, NOT_RUN, SKIP; PASS solo se tutti sono soddisfatti. Un controllo **supplementare** FAIL/INVALIDATED rende il gate FAIL/INVALIDATED.
- **Gate, stato**: come l'esito tecnico, ma un gate con l'esito PASS (o NOT_RUN, ...) il cui predecessore non è PASS è **BLOCKED** (`bloccato_da` nomina la radice). Un FAIL del gate stesso resta FAIL. I rami indipendenti non si toccano: se B fallisce, C (che dipende solo da A) conserva il suo risultato; solo D (che dipende da B e C) è BLOCKED (ENG-004, ENG-005, ENG-007).
- **Autorizzazione**: `GO` solo se lo stato è PASS, tutti i predecessori sono GO, non ci sono evidenze non valide che toccano il gate e non ci sono motivi di NO-GO; altrimenti `NO-GO` con i motivi (ENG-011). **Non è l'approvazione formale del proprietario**: è il calcolo ingegneristico; l'approvazione sta nel documento di decisione.

Esito tecnico e autorizzazione sono due uscite distinte (`esito_tecnico`, `autorizzazione`).

## 4. Hash di valutazione (a che cosa si legano le evidenze)

`python3 tools/manifest_sorgente.py <albero>` = SHA-256 delle righe `<sha256>  <percorso>` dei file, ordinate per byte del percorso, **senza** `*.sqlite*`, `*.pyc`, `bin/ obj/ node_modules/ .git/ dist/ __pycache__/`, **senza** i file generati (`evidence/`, `docs/STATO_ROADMAP.md`, `docs/GATE_G00_DECISION.md`) e **senza** il manifest della versione in costruzione (`MANIFEST_V<cifre della versione>.txt`: un pacchetto non elenca il proprio). Un file non può contenere il proprio hash: per questo ciò che il programma scrive dopo le prove non lo cambia. I documenti scritti a mano che citano l'hash (`EVIDENZE_G00.md`, `VERIFICA_V04431.md`, ...) **sono** nel conto: chi li scrive deve calcolare l'hash senza di sé, come già per `EVIDENZE_G00.md`.

Il verificatore lo ottiene da `--hash-sorgente`, da `--pacchetto <zip>` (dopo averlo verificato: CRC, manifest, SHA-256; stessa regola applicata alle righe del manifest) o da `--albero` (predefinito: la radice).

Nota sul pacchetto v0.4.43 consegnato: il suo manifest elenca anche le tre fixture `fixtures/management_synthetic_2025.sqlite[-shm|-wal]`, che gli strumenti escludono; l'hash completo del pacchetto (`ef6df3ac…`) e l'hash di valutazione (`41c4532c…`) differiscono esattamente per quelle righe.

**Correzione dopo l'audit (G-10): niente viene eseguito fuori dall'hash.** (1) Un pacchetto con `__pycache__`, `*.pyc`/`*.pyo`, file sotto `bin`, `obj`, `node_modules`, `dist`, `.git` o un database (salvo `fixtures/management_synthetic_2025.sqlite`) e' **rifiutato** da `verifica_pacchetto.py` («non ammesso nel pacchetto»), e `--crea` non li mette. (2) `verifica_roadmap.py --strict` (uscita 5) e gli altri programmi di `tools/` (uscita 2) **rifiutano di partire** se sotto `tools/` c'e' bytecode Python, e il calcolo dell'hash di un albero con bytecode e' rifiutato: nessun `.pyc` e' eseguito senza che il suo sorgente sia nell'hash; i programmi non scrivono bytecode (`sys.dont_write_bytecode`, `python3 -B`). (3) Il database `fixtures/management_synthetic_2025.sqlite` e' un **sorgente**: e' nell'hash, nel pacchetto, e il suo SHA-256 e' scritto nel log della baseline (`FIXTURE_SHA256`, sezione «piattaforma»).

## 5. Uscite

`0` (modo normale: struttura coerente, **non** autorizza nulla; `--strict`/`--release`: ogni gate richiesto è GO), `2` (solo `--strict`/`--release`: almeno un gate richiesto è NO-GO; è l'uscita 2 di `--release` del testo della roadmap), `3` roadmap non valida, `4` evidenza non valida, `5` hash sorgente non determinabile o diverso da `--hash-sorgente`, `64` uso errato. Precedenza: 3, 5, 4, 2.

Scrive (salvo `--no-scrivi`): `evidence/roadmap_status.json`, `evidence/gate_<id>.json` e `docs/GATE_<id>_DECISION.md` (con la sezione della firma del proprietario VUOTA) per ogni `--gate` E SEMPRE per G00 (se c'e'), `docs/STATO_ROADMAP.md`. Correzione 2 (G-4): ogni corsa che scrive riscrive o cancella ogni `gate_*.json` e ogni `GATE_*_DECISION.md` lasciato da una corsa precedente (un documento di decisione non puo' sopravvivere con un contenuto diverso dal JSON scritto adesso); il `.md` riporta lo sha256 del `roadmap_status.json` della stessa corsa; con `--evidenze <altra cartella>` i `.md` vanno nella cartella `docs` accanto a quella delle evidenze (la stessa radice del JSON). Tutti i `docs/GATE_*_DECISION.md` sono file generati e fuori dall'hash dei sorgenti.

## 6. Esempio minimo

```json
{
 "schema": "swissfm-evidenza/1", "id": "sql_checks", "data": "2026-12-06T14:47:06+01:00", "versione": "0.4.43.1",
 "ambiente": {"piattaforma": "linux"}, "comando": "python3 tools/test_fm_v030_sql.py",
 "hash_sorgente": "<64 cifre>", "risultato": "PASS", "limitazioni": ["solo Linux"],
 "passi": [{"nome": "SQL fm", "comando": "python3 tools/test_fm_v030_sql.py", "eseguito": true, "risultato": "PASS", "codice_uscita": 0,
            "prove": {"totale": 23, "passate": 23, "fallite": 0, "saltate": 0}}],
 "controlli": [{"id": "G00-C03", "risultato": "PASS", "passi": ["SQL fm"]}]
}
```

## 7. Convertitore della baseline: `tools/evidenze_da_baseline.py`

Legge la cartella di `tools/baseline_g00.sh` (`evidenze.json`/`.jsonl`, `log.txt`, `esiti.tsv`, `contract.txt`, `tree.hash`) e scrive le evidenze. Mai un risultato inventato: un passo PASS/FAIL deve ritrovarsi nel log (intestazione `== HH:MM:SS nome` e riga `-> STATO`), altrimenti è NOT_RUN; senza `log.txt` o senza `tree.hash` valido nessun passo è eseguito; il codice di uscita di un passo fallito si scrive `diverso_da_zero` (lo script non lo registra).

| Evidenza | Passi della baseline | Controlli |
|---|---|---|
| `build_linux` | `build Debug/Release -warnaserror`; `Smoke Linux` | G00-C02 (Linux), G00-C06 (Linux) |
| `build_windows` | nessuno: sempre NOT_RUN con il motivo | G00-C02, G00-C06 (Windows) |
| `contract_checks` | `ContractChecks`; `inventario dei controlli saltati` | G00-C04 (i 21 saltati classificati dal registro: 20 critici bloccano sempre; non critico solo SK12) |
| `sql_checks` | `SQL ...` (esattamente 23, 16, 21 prove) | G00-C03 |
| `browser_checks` | `Browser ...` | G00-C07 |
| `regression_checks` | `Python ...`; `Geo + archivio ripristinato`; `test_api_security...` | G00-C07; G00-C05 (`test_correzioni_v0443`, `test_analisi_v0439`) |
| `backup_restore` | `test_base_v0443`, `test_correzioni_v0443`, `Geo + archivio ripristinato`, `Smoke Linux` | G00-C08 |
| `stress_tests` | nessuno: la scrive `tools/stress_v04431.py` (log propri; NOT_RUN complessivo se manca un profilo richiesto, in particolare quello da 10000) | - |
| `pacchetto` | `--pacchetto <zip>` (`verifica_pacchetto.py` eseguito ORA, il suo output tenuto come log nella cartella della baseline) | G00-C01 |

## 8. Decisioni di interpretazione (dove il testo non dice)

1. **Tutti i controlli `Gxx-Cnn` sono obbligatori** («PASS richiede evidenza e tutti i check del gate PASS»). Le regressioni E01-E12 sono richieste dai gate che il testo indica (conservativo; per le regressioni con più gate (E07, E08, E09, E10, E12) valgono per tutti).
2. **I controlli supplementari** (ENG, DET, MAT, DB, REG) non sostituiscono mai G00-C01..C08 (specifica, 16): un loro FAIL/INVALIDATED blocca il gate; un loro NOT_RUN è riportato ma non blocca, salvo `supplementari_non_eseguiti_bloccano_go: true` nella politica.
3. **Un gate con il predecessore non PASS è BLOCKED anche se non ha FAIL propri**; un FAIL proprio resta FAIL. Le sue evidenze con hash corrente non sono INVALIDATED (INVALIDATED = evidenza obsoleta).
4. **«Ogni cambio invalida il gate interessato e i discendenti»**: con un hash sorgente diverso ogni evidenza obsoleta è INVALIDATED; i gate discendenti sono BLOCKED dal predecessore invalidato. Il dettaglio per componente (`componenti`, `--componenti`) serve a dire *che cosa* è cambiato, non a conservare evidenze con un altro hash.
5. **Skip approvato e non critico = controllo soddisfatto** (la politica dice «SKIP non approvato non è PASS»); critico o da correggere mai; sulla piattaforma obbligatoria mai.
6. `PASS_CON_RISERVA` e simili sono rifiutati; `PASS_<PIATTAFORMA>_ONLY` è accettato.
7. Il modo normale esce 0 anche con NO-GO (la roadmap: «Exit 0 indica struttura e simulazioni coerenti, non rilascio autorizzato»); `--strict`/`--release` esce 2 con un NO-GO (la roadmap: «`--release` restituisce exit 2 finché tutti i gate non sono PASS»). `--release` è `--strict` su tutti i gate.

## 9. Evidenze PORTABILI (schema 2) · v0.4.43.2

Una cartella di evidenze che viaggia: si copia su un'altra macchina, si estrae altrove, si verifica OFFLINE con i soli suoi file. La produce `tools/raccogli_evidenze.py` (dalla cartella della baseline, dal log di
stress, dal log Windows, dal pacchetto); la controlla `tools/evidenze_portabili.py`; la legge `tools/verifica_roadmap.py` (si accorge dell'albero portabile da `manifest_sha256.json`).

```
evidence/
  manifest_sha256.json   sha256 di OGNI file dell'albero (percorsi relativi POSIX), tranne se stesso e le uscite del verificatore (elencate per nome, senza hash)
  index.json             un record per riga: id, file, categoria, dipende_da, le tre dimensioni
  provenance.json        versione, hash sorgente, id sessione, commit Git (o null CON il motivo), generatore, ambiente, pacchetto, sha256 della roadmap, limite_autenticita
  linux/ windows/ contract_checks/ sql_checks/ browser_checks/ api_security/ backup_restore/ regression_checks/ stress_tests/ mathematical_checks/ roadmap/
                         un record JSON per file (profondita' 1); i log stanno in <categoria>/log/ (profondita' 2: non sono record)
  gate_g00.json          uscita del verificatore (e roadmap/roadmap_status.json, roadmap/gate_g01..g11.json): non sono evidenza, non hanno hash nel manifest
```

**Record (`swissfm-evidenza/2`).** Campi obbligatori: `schema`, `schema_versione` (2), `id` (unico), `versione`, `git_commit`, `hash_sorgente`, `id_sessione`, `ambiente` {`piattaforma`, `sistema_operativo`, `architettura`,
`versione_sdk`, `dipendenze`}, `comando`, `codice_uscita`, `execution_status`, `test_status`, `requirement_status`, `data` (UTC con `Z`), `durata_secondi`, `cartella_log`, `percorso_log`, `hash_log`, `limitazioni`,
`condizioni_non_applicabilita`, `passi`, `controlli`. Un valore puo' essere `null` SOLO dove manca davvero (`git_commit`, `hash_sorgente`, `codice_uscita`, `durata_secondi`, `cartella_log`, `percorso_log`, `hash_log`,
`ambiente.sistema_operativo|architettura|versione_sdk`, `ambiente.dipendenze` vuote) e allora `motivi_null.<campo>` ne dice il motivo. Il record contiene anche i campi dello schema 1 (`risultato`, `passi`, `controlli`,
`cartella_log`, `id_corsa`): la verifica contro i log e' la stessa (sezione 2.4, 2.5). Ogni riferimento operativo (`cartella_log`, `percorso_log`, `file`, `dipende_da`, `riferimenti`, `percorso`) e' un percorso
RELATIVO, POSIX, dentro l'albero: assoluti (`/x`, `C:\x`, UNC), `..`, `.`, barre rovesciate, due punti, nomi riservati di Windows, spazi o punti finali, caratteri `" < > | ? *` sono rifiutati; i collegamenti simbolici non
si seguono (l'albero con un collegamento e' non valido).

**Le tre dimensioni (fasi C).** Sono tre fatti INDIPENDENTI, mai un solo «stato»:

| Dimensione | Valori |
|---|---|
| `execution_status` | `EXECUTED`, `NOT_RUN`, `SKIPPED`, `BLOCKED`, `ERROR` |
| `test_status` | `TEST_PASS`, `TEST_FAIL`, `NOT_EVALUATED` |
| `requirement_status` | `REQUIREMENT_PASS`, `REQUIREMENT_FAIL`, `REQUIREMENT_UNKNOWN`, `NOT_APPLICABLE` |

Un controllo ha tre valori; un record ha tre valori AGGREGATI (il peggiore). Regole di contraddizione (RES-011), rifiutate dal verificatore: cio' che non e' stato eseguito non ha esito di prova (NOT_EVALUATED) e il suo
requisito e' solo UNKNOWN o NOT_APPLICABLE; `TEST_FAIL` non e' mai `REQUIREMENT_PASS` ne' `NOT_APPLICABLE`; `REQUIREMENT_PASS` richiede EXECUTED + TEST_PASS; `NOT_APPLICABLE` richiede un motivo
(`motivo_non_applicabilita`) e nulla di eseguito. `REQUIREMENT_FAIL` richiede `risk_id` (RR-nn), `target_gate` (Gnn), `severity` (CRITICAL, HIGH, MEDIUM, LOW), `observations`; `risolto` non e' mai `true` in
un'evidenza (la chiusura di un difetto e' una prova `REQUIREMENT_PASS` successiva o una decisione del proprietario: RES-007).

**La conformita' del requisito non si dichiara: si DERIVA dai log.** Dati in `tools/roadmap/requisiti_diagnostici.json` (mai codice sul prodotto). Convenzione dei marcatori nel log di una prova diagnostica:

```
REQUISITO_NON_SODDISFATTO <id-controllo> <id-rischio> <json con le osservazioni misurate>
LIMITE_NOTO <id-prova>: <testo>
[misura] <nome> = <json>
```

La prova che stampa `REQUISITO_NON_SODDISFATTO` e' riuscita e documenta un difetto: TEST_PASS + REQUIREMENT_FAIL. `LIMITE_NOTO <id>:` (se `<id>` e' elencato nei dati) vale lo stesso. Forma delle suite 0.4.43.2: `LIMITE_NOTO <id> <rischio> <json>` (stesso significato di `REQUISITO_NON_SODDISFATTO`); `<rischio>` e' `RR-nn` o `NESSUNO`: con `NESSUNO` il rischio e' quello della chiave `rischio_per_nessuno` della voce dei dati di quell'id (MAT-020 -> RR-22 ... STRESS-10000 -> RR-26), senza voce il requisito e' UNKNOWN. Righe `NOT_APPLICABLE <id> <motivo>` accanto a una riga PASS sono ignorate, da sole valgono NOT_RUN; gli id `non_obbligatori` (REG-018b, REG431-, MAT431-) non sono mai richiesti. **Correzione dopo l'audit (G-8, G-9):** i due marcatori valgono con e senza i due punti dopo l'id (`LIMITE_NOTO MAT-020: NESSUNO {...}`), con JSON o con testo libero; **un limite noto non e' mai REQUIREMENT_PASS** (FAIL se il rischio e' noto e il controllo e' nei dati con il suo gate, altrimenti UNKNOWN con il motivo). **Un id e' provato solo dai passi registrati per lui** (`registro_passi` in `tools/roadmap/supplementari_v04433.json`: espressione regolare dell'id -> espressioni dei nomi dei passi ammessi e dei passi obbligatori; la stessa funzione `valuta_id` nel convertitore e nel verificatore): le righe di un passo non registrato sono ignorate e segnalate, un passo obbligatorio che manca o non stampa l'id rende il controllo NOT_RUN; i criteri G00-C01 ... G00-C08 hanno nei dati i loro passi obbligatori (G00-C08 con la sola baseline ridotta: NOT_RUN). Vedi `docs/RAPPORTO_EVIDENZE.md`, sezioni 7 e 8. Una regola `misura` dei dati (campo, operatore,
valore) o `riga` (espressione regolare) fa scattare REQUIREMENT_FAIL su log storici senza marcatore; con una `misura` presente che NON viola la condizione il requisito e' REQUIREMENT_PASS. **Senza marcatore ne' regola
che scatti il requisito di una prova diagnostica e' REQUIREMENT_UNKNOWN, mai REQUIREMENT_PASS.** Un controllo NON diagnostico che passa e' la propria prova (REQUIREMENT_PASS). Il verificatore RICALCOLA le tre
dimensioni dai log dei passi: un record che dichiara altro e' non valido; un difetto che il log documenta e il record non dichiara (`diagnostici[]`) e' non valido (un difetto noto non si omette).

**Propagazione.** Una non conformita' (REQUIREMENT_FAIL) e' un difetto del gate COMPETENTE (`target_gate`), anche se tutti i test sono passati: l'esito tecnico di quel gate diventa FAIL, l'autorizzazione NO-GO, i
successori BLOCKED dal grafo. Non rende FAIL il test. Una non conformita' di un'evidenza obsoleta (hash o versione diversi) non conta.

**Verifica offline dell'albero (`evidenze_portabili.verifica_albero`).** Controlla: radice e collegamenti simbolici; manifest (schema, percorsi sicuri, sha256 di ogni file, nessun file non elencato che non sia un'uscita, nessun
file elencato mancante); indice (id unici, file di ogni record, id coincidenti, dipendenze senza cicli); provenienza (versione, hash, sessione, commit o motivo); ogni record (campi, vocabolari, null con motivo,
riferimenti, dimensioni) e la sua coerenza con la provenienza (stessa versione, stesso hash, stessa sessione: un'evidenza di un'altra versione o di un altro albero e' rifiutata); i log nominati dal record esistono con lo sha256 del manifest.

**Integrita' e autenticita'.** Il manifest dimostra l'INTEGRITA': nessun byte e' cambiato dopo la raccolta rispetto all'elenco. NON dimostra l'AUTENTICITA': chi puo' scrivere tutto l'albero, log e manifest, li scrive
coerenti (EVD-020 lo mostra). L'autorita' e' la corsa che ha prodotto i log (CI o macchina del coordinatore); nessuna firma e' apposta (RR-17, RR-19).

**Modo severo.** In `--strict` / `--release` una cartella di evidenze piatta di schema 1 non e' ammessa (e' non valida, uscita 4); `--consenti-evidenze-v1` la riabilita SOLO per i test del verificatore. I file
`requisiti_diagnostici.json`, `supplementari_v04433.json`, `requisiti_g02.json`, `rischi_residui.json`, `attivita_premature.json` si leggono dall'albero (o dal pacchetto) valutato: se mancano, la roadmap e' non valida (uscita 3).
`--stato-precedente <roadmap_status.json>` abilita il confronto delle regressioni; senza, il confronto e' dichiarato ASSENTE (non «nessuna regressione»).

## 10. Uscite del verificatore aggiunte nella 0.4.43.2 (fasi M, N)

`roadmap_status.json` contiene, oltre a quanto della sezione 5: `criteri_originali` (117 criteri con stato), `dipendenze` (soddisfatte e mancanti per gate), `regressioni_rilevate`, `requisiti_non_conformi`,
`evidenze_obsolete`, `attivita_premature`, `rischi_bloccanti`, `rami_indipendenti_sviluppabili`, `decisione_fase_successiva`, `sei_fatti` (per gate: struttura della roadmap valida; evidenze formalmente valide; evidenze
effettivamente disponibili; requisiti conformi; gate approvato; avanzamento autorizzato: nessuno implica l'altro), `requisiti_g02` (G02-P01..P15) e `requisiti_stato`. Il documento `docs/MATRICE_TRACCIABILITA.md` e'
GENERATO dallo stesso verificatore (requisito - prova - evidenza - log, con le tre dimensioni) ed e' escluso dall'hash dei sorgenti come gli altri file generati.

## Provenienza della CI (v0.4.43.3)
`ci/ci_run.json` (`swissfm-ci-run/1`), `ci/<job>/ci_job.json` (`swissfm-ci-job/1`), `ci/<job>/ci_prove.txt` (righe `CI_PROVA <id> <job> PASS|FAIL k=v`), `ci/<job>/artefatto_elenco.txt`, `ci/manifest_albero_verificato.json`. Esiti: PASS, FAIL, NOT_RUN, INVALIDATED. Dodici id si valutano dalla provenienza (`metodo: ci_dinamico` in `requisiti_diagnostici.json`: CI-006, 007, 009..015, 018..020); «altra macchina» (EVD-001, REG-020) passa solo se il job indipendente gira su un host diverso. Si controlla la **coerenza**, non l'autenticita' (si veda `docs/RAPPORTO_CI.md`, sezione 8). I record `sintetico: true` sono rifiutati da ogni programma; solo i test li ammettono. Blocchi permanenti rimossi nella 0.4.43.3: id del registro senza riga corrispondente nell'output reale (MAT-010/012/013, id DB), righe NOT_RUN fisse (DB-019, EVD-014, SEC-015), passi Linux senza riga, ripristino Geo senza privilegi, CI e «altra macchina» sempre sconosciuti. `prerequisiti_esterni` elenca cio' che resta (EXT-GITHUB, EXT-WINDOWS, EXT-GEOPACKAGE, EXT-REL-BASE).

Correzione 1: `passi_non_bloccanti` (nei dati: `passo` come espressione regolare e `motivo` non vuoto) e' l'unico modo di non far fallire un criterio per un passo con uscita diversa da 0 e 2; un passo fallito non reclamato rende G00 non GO. I log della baseline e di Windows portano in ogni sezione la riga `CI_ENV K=V ...` (GITHUB_RUN_ID, GITHUB_RUN_ATTEMPT, GITHUB_SHA, GITHUB_WORKFLOW_REF, RUNNER_OS, RUNNER_NAME) che il verificatore confronta con `ci/`; il job indipendente scrive il proprio log (`ci/verifica-indipendente/log.txt`, riga `HOST_HASH`). Una `ci_run.json` con `sintetico: true` e' rifiutata fuori dai test.
