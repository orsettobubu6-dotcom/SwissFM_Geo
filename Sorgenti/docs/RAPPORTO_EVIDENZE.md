# Rapporto sulle evidenze portabili (v0.4.43.2, fase B)

Documento scritto a mano. Fatti, comandi, risultati. Dove una prova non e' stata eseguita c'e' `NOT_RUN`. Nessuna percentuale di successo.

## 1. Che cosa e' cambiato

Nella 0.4.43.1 le evidenze puntavano a cartelle di log con **percorsi assoluti della macchina che le aveva prodotte** (9 file su 10, vedi `docs/BASELINE_V04431.md`, punto 8): su un'altra macchina
il verificatore rifiutava quasi tutto (uscita 4). Dalla 0.4.43.2 la cartella `evidence/` e' un **albero portabile**: ogni file di cui una verifica ha bisogno e' *dentro* l'albero, citato con un percorso relativo
e con il suo SHA-256 nel manifest. Lo scrive `tools/raccogli_evidenze.py`, lo controlla `tools/evidenze_portabili.py`, lo giudica `tools/verifica_roadmap.py`. Lo schema e' in `tools/roadmap/SCHEMA_EVIDENZE.md`, sezione 9.

```
evidence/
  manifest_sha256.json  index.json  provenance.json
  linux/ windows/ contract_checks/ sql_checks/ browser_checks/ api_security/ backup_restore/
  regression_checks/ stress_tests/ mathematical_checks/ roadmap/
  gate_g00.json  roadmap/roadmap_status.json  roadmap/gate_g01.json ... gate_g11.json     <- uscite del verificatore
```

I log stanno in `<categoria>/log/` (per esempio `linux/log/log.txt`, `windows/log/log.txt`, `stress_tests/log/stress_log.txt`). Nessun valore mancante e' inventato: un campo che non si puo' recuperare e' `null`
**con il motivo** in `motivi_null`; un passo di cui non c'e' il log e' `NOT_RUN`.

## 2. Integrita' e autenticita' non sono la stessa cosa

| | Che cosa dimostra | Che cosa NON dimostra |
|---|---|---|
| **Integrita'** (`manifest_sha256.json`) | nessun byte di nessun file dell'albero e' cambiato dopo la raccolta, rispetto all'elenco | chi ha scritto l'elenco |
| **Coerenza** (verificatore) | le evidenze sono coerenti con i log a cui puntano (conteggi, righe di esito, uscite, piattaforma, skip, hash dei sorgenti e identificativo della corsa scritti nel log stesso) | che i log siano veri |
| **Autenticita'** | **non e' dimostrata da questo strumento** | - |

Chi puo' scrivere l'intero albero (log e manifest) li scrive coerenti: la prova **EVD-020** lo mostra riscrivendo ovunque l'identificativo di sessione e rigenerando il manifest: l'albero risulta valido. L'autorita' e' la
**corsa** che ha prodotto i log (la CI, o la macchina del coordinatore); nessuna firma e' apposta (RR-17, RR-19). `provenance.json` contiene la frase `limite_autenticita` e il manifest la frase che lo dice.

## 3. Procedura esatta per un secondo revisore (offline, due soli file)

Si ricevono **due** archivi: `SwissFM_Geo_v<V>_SORGENTI.zip` e `SwissFM_Geo_v<V>_EVIDENZE.zip` (dentro: `SwissFM_Geo_v<V>_EVIDENZE/evidence/` e `docs/`), dove `<V>` e' la versione (qui sotto la variabile `V`; la procedura vale per ogni versione dalla 0.4.43.3). Serve Python 3.10 o piu' recente. Nessuna rete,
nessuna porta, nessun programma da avviare, nessun accesso alla macchina che ha prodotto le evidenze. I percorsi sono tra virgolette: la procedura funziona anche in una cartella con spazi e caratteri Unicode.

```
V=0.4.43.3
Z="SwissFM_Geo_v${V}"
mkdir audit && cd audit
cp "<percorso>/${Z}_SORGENTI.zip" "<percorso>/${Z}_EVIDENZE.zip" .

# 1. gli SHA-256 dei due file contro quelli scritti nel messaggio di consegna (un canale diverso dagli zip)
sha256sum "${Z}_SORGENTI.zip" "${Z}_EVIDENZE.zip"

# 2. estrarre in cartelle NUOVE e vuote
unzip -q "${Z}_SORGENTI.zip" -d sorgenti
unzip -q "${Z}_EVIDENZE.zip" -d evidenze

# 3. il pacchetto dei sorgenti: CRC, manifest, hash sorgente (stampa «ESITO: pacchetto verificato» e l'hash)
python3 -I sorgenti/tools/verifica_pacchetto.py "${Z}_SORGENTI.zip" --versione "$V"

# 4. l'albero delle evidenze: struttura, manifest, indice, provenienza, record, log (exit 0 valido, 1 non valido)
python3 -I sorgenti/tools/evidenze_portabili.py "evidenze/${Z}_EVIDENZE/evidence" --versione "$V"

# 5. il giudizio sui gate, in modo severo, sul PACCHETTO (la roadmap e il registro degli skip sono quelli dentro il pacchetto)
python3 -I sorgenti/tools/verifica_roadmap.py --strict --gate G00 --versione "$V" \
    --pacchetto "${Z}_SORGENTI.zip" \
    --evidenze "evidenze/${Z}_EVIDENZE/evidence" --radice "$PWD/radice_vuota" --no-scrivi
echo "uscita del verificatore: $?"
```

Argomenti del punto 5 oltre al comando del coordinatore (`python3 -I tools/verifica_roadmap.py --strict --gate G00 --versione "$V"`): `--pacchetto` (qui non c'e' un repository: l'albero valutato e' il pacchetto),
`--evidenze` (il predefinito e' `evidence/` del repository), `--radice` (cartella vuota: nessuna approvazione del proprietario e nessuna chiave) e `--no-scrivi` (non scrive nulla).

**Che cosa ci si aspetta di vedere.**

- Punto 3: `ESITO: pacchetto verificato`, con l'hash sorgente che e' anche in `evidence/provenance.json` (`hash_sorgente`). Se sono diversi le evidenze sono di un altro albero: il verificatore le dichiara obsolete.
- Punto 4: `ESITO: albero valido (integrita' e coerenza: NON l'autenticita')`. Un byte cambiato in un log, un file mancante, un file in piu', un percorso assoluto o con `..`, un collegamento simbolico, un
  identificativo doppio, una dipendenza circolare, un'evidenza di un'altra versione: ognuno e' una riga di errore e l'uscita e' 1.
- Punto 5: **uscita 2 (NO-GO) e' il risultato atteso finche' la corsa vera su GitHub (con Windows e la verifica indipendente) non c'e' e i prerequisiti esterni non sono risolti**; il testo della decisione ha quattro parti (PASS, FAIL, BLOCKED, NOT_RUN) e attribuisce a prerequisiti esterni solo cio' che non e' un FAIL (`docs/RAPPORTO_WINDOWS_LINUX.md`, `docs/INVENTARIO_SKIP_V04432.md`). Uscita 0 = ogni gate richiesto
  e' GO; 3 = roadmap non valida; 4 = evidenza non valida; 5 = hash non determinabile; 64 = uso errato. Il revisore **non** deve fidarsi di `gate_g00.json` o di `docs/GATE_G00_DECISION.md` dentro l'archivio: sono uscite
  del verificatore, non evidenza; si ricalcolano con il punto 5.

**Limiti della procedura.** Gli strumenti che verificano arrivano dentro lo stesso archivio che verificano: chi consegna un archivio manomesso puo' consegnare anche strumenti manomessi. La difesa e' leggere
`verifica_pacchetto.py` (un file, senza dipendenze) o usarne una copia gia' fidata, e confrontare gli SHA-256 dei due zip con quelli del messaggio di consegna. Questo e' il limite di integrita' senza autenticita'.

## 4. Che cosa controlla la verifica dell'albero (`tools/evidenze_portabili.py`)

Radice e collegamenti simbolici (rifiutati, anche la radice); manifest (schema, percorsi sicuri, sha256 di ogni file, nessun file non elencato che non sia un'uscita del verificatore, nessun file elencato mancante);
indice (id unici, il file di ogni record, id coincidenti, dipendenze senza cicli); provenienza (versione, hash sorgente, sessione, commit Git oppure `null` con il motivo); ogni record (campi, vocabolari delle tre
dimensioni, `null` con motivo, riferimenti operativi relativi) e la sua coerenza con la provenienza (stessa versione, stesso hash, stessa sessione); i log nominati dai record esistono con lo sha256 del manifest.
Poi `tools/verifica_roadmap.py` rilegge i log di ogni passo e ricalcola l'esito, i conteggi, la piattaforma, gli skip e le **tre dimensioni** (sono descritte in `tools/roadmap/SCHEMA_EVIDENZE.md`, sezione 9).

Regole dei percorsi (uguali su Linux e su Windows, EVD-005, EVD-006): niente assoluti (`/x`, `C:\x`, `//server/x`), niente `..` o `.`, niente barre rovesciate, niente due punti, niente nomi riservati di
Windows (`CON`, `NUL`, `COM1`...), niente spazi o punti finali, niente `" < > | ? *`. Spazi e caratteri Unicode **dentro** un nome sono ammessi (EVD-003, EVD-004).

## 5. Prove (`tools/test_evidenze_v04432.py`)

Ogni albero e' costruito dal collettore vero a partire da una cartella di baseline sintetica (nessun programma, nessuna porta). Ultima esecuzione di questo lavoro:

| Id | Che cosa prova | Esito |
|---|---|---|
| EVD-001 | pacchetto trasferito su un'altra macchina (copia, originale cancellato) | PASS |
| EVD-002 | estrazione in una cartella differente (zip estratto in due posti) | PASS |
| EVD-003 | percorsi con spazi | PASS |
| EVD-004 | percorsi Unicode | PASS |
| EVD-005 | percorsi assoluti come riferimenti rifiutati (6 forme) | PASS |
| EVD-006 | path traversal rifiutato (nei riferimenti e nel manifest) | PASS |
| EVD-007 | log mancanti rifiutati (anche con manifest riscritto) | PASS |
| EVD-008 | log alterati rifiutati (anche con manifest riscritto) | PASS |
| EVD-009 | hash non corrispondenti rifiutati; evidenza di un altro albero obsoleta | PASS |
| EVD-010 | evidenze di versioni precedenti rifiutate | PASS |
| EVD-011 | identificativi duplicati rifiutati | PASS |
| EVD-012 | riferimenti circolari rifiutati | PASS |
| EVD-013 | collegamenti simbolici mai seguiti (nell'albero, nella radice, nella cartella dei log del collettore) | PASS |
| EVD-014 | verifica su Windows | **NOT_RUN** (serve una macchina Windows: mai eseguita) |
| EVD-015 | verifica su Linux | PASS |
| EVD-016 | verifica offline (rete vietata nel processo; nessun modulo di rete importato) | PASS |
| EVD-017 | verifica senza l'ambiente originario (ambiente vuoto, cartella di lavoro vuota, originale cancellato) | PASS |
| EVD-018 | verifica indipendente del pacchetto finale (pacchetto manomesso rifiutato; stesso hash della cartella) | PASS |
| EVD-019 | evidenze incomplete non approvate | PASS |
| EVD-020 | integrita' distinta da autenticita' (controesempio incluso) | PASS |

Le regole dei nomi di Windows sono verificate anche su Linux (`test_regole_dei_nomi_di_windows_valgono_anche_su_linux`), ma **non** sono contate come EVD-014.

## 6. Che cosa resta aperto

- **Windows non e' mai stato eseguito** (EVD-014 `NOT_RUN`; il record `windows/build_windows.json` e' `NOT_RUN` finche' non c'e' un log Windows vero).
- **Autenticita'**: nessuna firma. Un'evidenza prodotta dalla CI e' autentica quanto la CI; una prodotta a mano dal coordinatore quanto il coordinatore (RR-17, RR-19).
- Il log Windows e' **normalizzato dopo la prova** (`tools/windows_log.py` aggiunge i marcatori della corsa al log dello script PowerShell); l'originale e' conservato in `windows/log/originali_ps1/` (RR-21).
- I log senza marcatori `REQUISITO_NON_SODDISFATTO` danno `REQUIREMENT_UNKNOWN`, mai una conformita' (RR-20): vale per tutti i log storici.
- Il commit Git e' `null` con il motivo («sorgenti consegnati come ZIP senza `.git`») finche' la raccolta non gira in CI con `--git-commit "$GITHUB_SHA"`.

## 7. Integrazione delle suite del prodotto 0.4.43.2: righe dei log, rischi, sorgenti precedenti

**Righe di controllo che la derivazione dai log riconosce** (`tools/derivazione_log.py`, `stato_id`; il peggiore fra le righe che nominano l'id: FAIL > NOT_RUN > SKIP > PASS):
`  PASS SEC-001 [Geo] ...`, `PASS REG-001 ...`, `MAT-`, `DET-`, `DB-`, `VIS-`, i riepiloghi `REG-007 PASS (21/21 controlli, 52 s)`, `NOT_RUN <id> <motivo>` e `NOT_APPLICABLE <id> <motivo>`.
`NOT_APPLICABLE` (il Raccoglitore non ha utenti ne' portafogli) accanto a una riga PASS dello stesso id (le righe `[Geo]`) e' ignorato; da solo vale NOT_RUN: un'affermazione di non applicabilita' non chiude mai un controllo obbligatorio.
Un id con una lettera minuscola (`REG-009b`) vale per l'id base, ECCETTO gli id di `tools/roadmap/supplementari_v04433.json`, chiave `non_obbligatori`: `REG-018b` (non vale per `REG-018`), i prefissi `REG431-` e `MAT431-`
(i controlli della 0.4.43.1 rimasti con il loro numero). Sono tenuti e riportati (nelle `limitazioni` dell'evidenza dei supplementari, per esempio «REG-018b PASS»), mai richiesti, mai NOT_RUN se mancano.
`VIS-001 ... VIS-016` (`tools/browser_visiva_v04432.mjs`) sono supplementari mappati su G00-C07. Gli id obbligatori che nessuna suite stampa escono NOT_RUN (non vengono tolti). **Un id non ha mai due significati** (correzione dopo l'audit, G-8): ogni id e' provato **solo** dai passi che i dati registrano per lui (`registro_passi` in `tools/roadmap/supplementari_v04433.json`, la stessa funzione `valuta_id` nel convertitore e nel verificatore severo); una riga con lo stesso id stampata da un altro passo e' ignorata e segnalata. In particolare: `REG-001 ... REG-019` solo da `Python test_regressioni_v04432` (e REG-002 ... REG-005, REG-017, REG-018 anche da `Python test_compat_v04432`), `REG-020 ... REG-025` dal passo obbligatorio `Puro test_evidenze_v04432` (gli altri due passi puri sono ammessi ma non obbligatori; la verifica da una seconda macchina, evidenze alterate, mancanti, Windows assente, test critico saltato, pacchetto modificato), `EVD-nnn` dalla stessa suite, `CI-nnn` da `Puro test_ci_v04432`, `ENG-` e `RES-` da `Puro test_verifica_roadmap`, `SEC-` da `Python test_cybersecurity_v04432`, `MAT-` da `Python test_matematica_v04432` e dai ContractChecks. Gli scenari della 0.4.43.1 si chiamano **`REG431-nnn`** (suite `test_regressioni_v04431`) e l'ultimo passo della baseline «REG431-020 baseline completa»: nessuno di loro puo' piu' provare ne' far fallire un `REG-nnn` della 0.4.43.2.
Gli id ancora NOT_RUN in una corsa completa sono quelli che nessuna suite puo' stampare qui: SEC-015 ed EVD-014 (Windows), DB-019 (NTFS, serve Windows). I controlli DET-001 ... 015, MAT-010/012/013 e DB-001/002/010 ... 014/016 ... 018/020 sono stampati da ContractChecks (`PASS CONTRACT v0.4.43.2 <id> ...`: letto nel sorgente di `tests/SwissFm.ContractChecks` e, dalla correzione dopo l'audit, anche nel log del passo `ContractChecks` della baseline); ENG-001 ... 012 da `tools/test_verifica_roadmap.py`; DB-003 ... 009 da `tools/test_sqlite_v04431.py`; DB-015 e DET-002/011/013 da `tools/test_regressioni_v04431.py` (con i loro nomi registrati).

**La suite di Geo dentro la suite di sicurezza.** `tools/test_api_security_v0443.py` non ha piu' un passo proprio (ne' un passo NOT_RUN) in `tools/baseline_g00.sh`: `tools/test_cybersecurity_v04432.py` la esegue davvero con `--rete-privata`
(spazio di rete privato, serve root e `unshare`; la porta di Geo del computer non si tocca) e stampa `(suite di Geo: uscita N in S s ...)` e le righe `  PASS|FAIL SEC-nnn [Geo] ...`.
`derivazione_log.suite_geo` le attribuisce dal log di quel passo (uscita, secondi, righe PASS e FAIL, SEC coperti) e il convertitore le scrive nelle `limitazioni`; senza la riga «(suite di Geo: ...)» la suite di Geo risulta NOT_RUN.

**Marcatori dei limiti noti e rischio `NESSUNO`.** Le suite stampano `REQUISITO_NON_SODDISFATTO <id> <rischio> <json>` e `LIMITE_NOTO <id> <rischio> <json>` (e, la forma piu' vecchia, `LIMITE_NOTO <id>: <testo>`). Il rischio e' `RR-nn` oppure `NESSUNO`. **Regola decisa e documentata (correzione dopo l'audit, G-9, DA CONFERMARE DAL PROPRIETARIO):** i due marcatori valgono con e senza i due punti dopo l'id (`LIMITE_NOTO MAT-020 NESSUNO {...}` e `LIMITE_NOTO MAT-020: NESSUNO {...}`), con il JSON o con testo libero; un limite noto **non e' mai REQUIREMENT_PASS**: e' REQUIREMENT_FAIL quando il rischio e' noto (un `RR-nn` scritto nella riga, la mappatura `rischio_per_nessuno` dei dati, o il rischio della voce del controllo) e il controllo e' nei dati con il gate competente; altrimenti REQUIREMENT_UNKNOWN con il motivo. Un controllo che stampa il marcatore e non e' in `requisiti_diagnostici.json` non ha un gate che possa possedere un FAIL: REQUIREMENT_UNKNOWN.
Per `NESSUNO` il rischio vero viene dai DATI (`tools/roadmap/requisiti_diagnostici.json`, chiave `rischio_per_nessuno` della voce): MAT-020 -> RR-22, SEC-005 -> RR-23, SEC-016 -> RR-24, SEC-020 -> RR-25, STRESS-10000 -> RR-26;
una voce senza mappatura da' REQUIREMENT_UNKNOWN (nessun rischio inventato). Il profilo STRESS-10000 e' un passo NOT_RUN: il suo requisito non e' valutato, la mappatura resta nei dati. RR-27 («Impostazioni» sovrascrive quanto si scrive) non ha marcatore:
nessuna suite lo stampa. Un requisito non soddisfatto e' un difetto del gate competente (G10, G11, G09, G08 per RR-22 ... RR-27): `docs/RISCHI_RESIDUI.md`.

**Sorgenti delle versioni precedenti: `SWISSFM_REL_BASE`.** Le prove di aggiornamento (REG-002 ... REG-006, REG-017, REG-018 in `tools/test_compat_v04431.py`, `test_compat_v04432.py`, `test_compat_v04433.py`, `test_regressioni_v04431.py`, `test_regressioni_v04432.py`)
costruiscono le versioni consegnate e non hanno piu' un percorso predefinito. Un secondo revisore che vuole eseguirle (non servono per la verifica offline del punto 3) ha bisogno dei **cinque zip SORGENTI precedenti**
(0.4.41, 0.4.42, 0.4.43, 0.4.43.1, 0.4.43.2: l'ultimo serve a `test_compat_v04433.py`, REG-006), di .NET 10 nel `PATH` e di questa struttura, con la variabile che punta alla cartella che li contiene:

```
mkdir rel && cd rel && mkdir rel0441 rel0442 rel0443 rel04431 rel04432
unzip -q <percorso>/SwissFM_Geo_v0.4.41_SORGENTI.zip -d rel0441     # deve dare rel0441/SwissFM_Geo_v0.4.41/src/SwissFm.Collector
unzip -q <percorso>/SwissFM_Geo_v0.4.42_SORGENTI.zip -d rel0442     # rel0442/SwissFM_Geo_v0.4.42/src/SwissFm.Collector
unzip -q <percorso>/SwissFM_Geo_v0.4.43_SORGENTI.zip -d rel0443     # rel0443/SwissFM_Geo_v0.4.43/src/SwissFm.Collector
cp <percorso>/SwissFM_Geo_v0.4.43.1_SORGENTI.zip rel04431/           # lo zip, NON estratto: la prova lo estrae da se'
cp <percorso>/SwissFM_Geo_v0.4.43.2_SORGENTI.zip rel04432/           # idem (0.4.43.3: test_compat_v04433)
export SWISSFM_REL_BASE="$PWD"
bash tools/baseline_g00.sh <radice> <cartella d'uscita>              # la baseline passa la variabile (resa assoluta) alle suite
```

Se lo zip estratto ha un nome di cartella diverso, rinominarla. Senza la variabile (o con le cartelle mancanti) le suite di aggiornamento (test_compat_v04431/32/33, test_regressioni_v04431/32) stampano `NOT_RUN <id> SWISSFM_REL_BASE non impostata ...` per ogni id di aggiornamento, escono con 2 e la baseline le
registra come passi NOT_RUN: con loro NON girano nemmeno gli altri scenari REG di `test_regressioni_v04431.py` / `test_regressioni_v04432.py` (REG_ONLY=<id>,... esegue un sottoinsieme senza bisogno delle sorgenti, se non sono di aggiornamento).
`tools/smoke_collector_linux.sh` prende `dotnet` dal `PATH` (`DOTNET_ROOT_DIR`, facoltativa, e' una cartella messa davanti al `PATH`); senza `dotnet` stampa `NOT_RUN G00-C06 ...` e esce con 2.

## 8. Correzioni dopo l'audit (ciclo 1): che cosa e' provato su log veri
Una corsa ridotta **vera** (non sintetica: `tools/baseline_g00.sh` con le liste delle suite ridotte, passi: piattaforma, build Release, le quattro suite pure, `test_matematica_v04432`, `test_cybersecurity_v04432`, `test_compat_v04432`, `test_regressioni_v04431` con `REG_ONLY=REG431-005,REG431-010,REG431-012`, `test_regressioni_v04432` con `REG_ONLY=REG-005,REG-010,REG-012,REG-018`, smoke) e poi `raccogli_evidenze.py`, il controllo dell'albero e il verificatore severo estratto in una cartella con spazi e lettere non ASCII ha mostrato, dai log:
- `REG-005`, `REG-010`, `REG-012`, `REG-018` e `MAT-001 ... MAT-020` sono attribuiti **solo** ai passi della 0.4.43.2 (`Python test_regressioni_v04432`, `Python test_compat_v04432`, `Python test_matematica_v04432`); le righe `REG431-005/010/012` della suite vecchia non toccano nessun `REG-nnn`.
- `REG-010` «Disco pieno»: `TEST_PASS` e `REQUIREMENT_FAIL` con rischio `RR-01` e gate `G02`; `MAT-020` -> `RR-22` (`G10`); `SEC-005/016/020` -> `RR-23/24/25` e `SEC-014`, `SEC-018` (`G11`).
- Le righe `EVD-nnn`, `RES-nnn`, `CI-nnn`, `SEC-nnn` e `REG-020 ... REG-025` sono raccolte dai loro passi; i passi che la corsa ridotta non ha eseguito (ContractChecks, SQL, browser, ...) restano NOT_RUN e **G00-C08 con la sola baseline ridotta e' NOT_RUN** (non PASS).
- G00 non e' GO (la corsa e' ridotta, Windows non e' mai stato eseguito). **Con evidenza completa costruita** (la baseline completa di tutti i passi dell'elenco, senza test saltati, piu' l'evidenza del pacchetto, della build Windows e di DB-019) G00 arriva a **GO**, e **togliendo un solo elemento** (il pacchetto, la build Windows, un id supplementare, un passo obbligatorio di G00-C07) torna **NO-GO**: `test_G8_G00_puo_arrivare_a_GO_...` in `tools/test_strumenti_v04432.py`.
Questo e' coerenza con i log, non autenticita' (sezione 2). I totali, i comandi e le uscite della corsa sono nel rapporto finale del ciclo, non qui: questo documento descrive il metodo.


## 9. Correzioni dopo l'audit (ciclo 2): che cosa e' cambiato negli strumenti

**H-1 · gli obblighi si valutano sull'UNIONE dei record.** Prima un obbligo di `registro_passi` valeva per un record solo se quel record citava almeno uno dei passi dell'obbligo: togliendo dall'albero `browser_checks/browser_checks.json` (con indice e manifest riscritti, nessun log toccato) G00-C07
perdeva i 10 passi Browser e G00 poteva arrivare a GO. Ora (a) **ogni voce del criterio vale per l'unione dei passi citati da tutti i record** (`derivazione_log.passi_mancanti(..., tutte=True)`); (b) i dati elencano i **record attesi**, per criterio e per piattaforma
(`record_attesi` in `tools/roadmap/supplementari_v04433.json`: 16 file, quelli che il collettore scrive sempre): un albero senza uno di essi e' **incompleto** (`evidenze_portabili.py` esce 1: «albero incompleto: manca il record atteso ...»), il record e' una «evidenza mancante» nel rapporto del verificatore e i criteri che
serviva sono **NOT_RUN**, mai «non richiesti»; (c) il file dei codici di uscita della baseline (`esiti_baseline`: `linux/log/esiti.tsv`, copiato nell'albero) deve esserci, il suo sha256 e' nel manifest, e **ogni passo obbligatorio del registro deve comparirvi**: un passo che la baseline non ha eseguito
(per esempio i Browser senza `SWISSFM_PUPPETEER`) lascia NOT_RUN i controlli che lo esigono, anche se il record che lo citava e' stato tolto. Prove: `TestH1UnioneEObblighi` in `tools/test_evidenze_v04432.py` (le sonde QA s10 e s11, e **ogni record atteso tolto a turno**, e ogni passo obbligatorio tolto a turno da `esiti.tsv`).
Resta il limite di sempre: chi puo' scrivere log, indice e manifest coerenti puo' scrivere anche `esiti.tsv`: e' integrita' e coerenza, non autenticita' (sezione 2).

**H-2 · il registro dei passi contro lo script vero.** `bash tools/baseline_g00.sh --elenca-passi` stampa i 49 nomi dei passi (uno per riga, nell'ordine di esecuzione) senza eseguire nulla e senza scrivere nulla; i nomi stanno in un posto solo (variabili `N_*` e liste delle suite all'inizio dello script) e le chiamate `step` usano le variabili.
`TestCorrezioniDopoAudit.test_G8_...` confronta il registro con **quei nomi** (e `TestCicloDue.test_H2_...` prova che rinominare un passo nello script fa fallire il confronto); il collettore fa lo stesso controllo all'avvio e **rifiuta** (uscita 2) un registro che esige un passo che lo script non esegue.

**H-3 · «altra macchina» (EVD-001, REG-020).** La baseline scrive in `ambiente.txt` `host_hash` (sha256 di «nome host + machine-id»), il collettore calcola il proprio e li scrive in `provenance.json` (`host`: `hash_baseline`, `hash_raccolta`). **Due valori diversi = due macchine**: EVD-001 e REG-020 sono `REQUIREMENT_PASS` (metodo `altra_macchina`).
Uguali o assenti: `REQUIREMENT_UNKNOWN` con la limitazione «provato sulla stessa macchina in un'altra cartella». Il verificatore **ricalcola** la differenza dai due hash (non si fida di un campo dichiarato) e rifiuta un record che dichiara altro. E' registrato, non autenticato (RR-17, RR-19): chi scrive la provenienza puo' scrivere due hash diversi.
Per ottenere il PASS: eseguire la baseline su una macchina e **raccogliere** (`raccogli_evidenze.py`) su un'altra, con la cartella della baseline copiata. Le CI-001 ... CI-020 (8 PASS, 12 UNKNOWN) sono in `docs/RAPPORTO_CI.md`, sezione 6b. **Effetto: questi id supplementari UNKNOWN bloccano il GO di G00 come un NOT_RUN obbligatorio (DA CONFERMARE DAL PROPRIETARIO).**

**H-6 · stati coerenti nei record.** Un record NOT_RUN non ha risultato PASS ne' `test_status` TEST_FAIL (il risultato di un record e' il peggiore dei suoi passi e dei suoi controlli derivati dai log; un test fallito vuol dire che qualcosa e' girato); `REQUIREMENT_FAIL` non e' mai «soddisfatto» o «risolto»;
`gate.G00.supplementari[<id>].soddisfatto` e' falso per ogni requisito non soddisfatto (MAT-020, SEC-018, ...), con `requisito: REQUIREMENT_FAIL`: il difetto resta del gate competente e **non** blocca G00 come «non eseguito». `evidenze_portabili.contraddizioni_di_stato` lo controlla, il verificatore lo applica.

**H-7 · bytecode.** Ogni programma sotto `tools/` imposta `sys.dont_write_bytecode = True` **prima** di importare un modulo fratello: **`-B` non e' piu' necessario** (resta consigliato, e la baseline lo usa). Una suite lanciata a mano senza `-B` non crea `__pycache__`. Il rifiuto di partire per bytecode scrive il **percorso** del `__pycache__` o del `.pyc` trovato.

**H-8 · porte vietate durante il passo.** Oltre alla lettura all'inizio e alla fine di ogni passo, un campionatore in secondo piano (`python3 tools/porte_vietate.py --campiona`) legge `/proc/net/tcp` e `tcp6` circa ogni 2 secondi **durante** il passo e si ferma alla sua fine: una porta vietata vista in ascolto mette il passo in FAIL e il log dice l'ora e la porta.
**E' un campionamento:** un socket aperto e chiuso in meno di 2 secondi puo' ancora sfuggire; e il campionatore guarda il computer, non lo spazio di rete privato delle suite che lo usano (per costruzione).

**H-9 · processi dotnet.** `tools/baseline_g00.sh` esegue `dotnet build-server shutdown` alla fine (e nel `trap` di uscita) e scrive in `processi_dotnet.txt` (nella cartella della corsa) quali processi dotnet avviati dalla corsa sono ancora vivi (non ne uccide nessuno).

## 10. GeoPackage: i sei punti (v0.4.43.3, fase E; `tools/verifica_geopackage.py`)

I **21 controlli** (20 critici, 1 non critico) di G00-C04 restano **SKIPPED** finche' `data/gestionale_fm_ticino.gpkg` manca: nessuno strumento li approva. Il programma controlla, **in sola lettura** (apertura `mode=ro`, `PRAGMA query_only`; non scrive, non ripara, nessuna rete, nessuna porta, non avvia il prodotto), che il file che il proprietario sta per fornire sia quello che i controlli si aspettano, cosi' che la corsa su GitHub non fallisca per un file sbagliato:

```
python3 tools/verifica_geopackage.py data/gestionale_fm_ticino.gpkg [--sha256 <64 cifre esadecimali>]
```
Uscita 0 = i sei punti sono passati; 1 = un punto e' fallito (non fornire il file); 2 = file assente o uso sbagliato (NOT_RUN, mai PASS).

| Punto | Che cosa si controlla | Dove la fonte lo richiede |
|---|---|---|
| 1 | il file esiste, e' regolare, non e' vuoto, ha l'intestazione `SQLite format 3` | `src/SwissFm.Api/Program.cs:16` (percorso, `SWISSFM_GPKG`); `tests/SwissFm.ContractChecks/Program.cs:31-45` (assente = SKIP, o FAIL con `SWISSFM_REQUIRE_GPKG=1`) |
| 2 | `PRAGMA quick_check` = `ok` | `tools/test_filters_sql_v018.py:13` |
| 3 | le tabelle `edificio`, `sintesi_edificio`, `territorio`, `ingresso`, `abitazione`, `tipo_superficie`, `superficie`, `fonte`, `impronta`, `codice`, `meta` e le colonne che il prodotto legge (il programma stampa per ogni tabella la riga di `src/SwissFm.Geo/*.cs` che la legge; un test li confronta con il sorgente) | `CartographyService.cs:76-77`, `BuildingDossierService.cs:42,47,82,97-100,120,149-150`, `GeoCatalogue.cs:75,84,135,166`, `GeoSearchService.cs:59,110` |
| 4 | `edificio` = 197857; `count(sup_m2)` di `sintesi_edificio` = 97855; 85000 < `count(anno_costruzione)` < 100000 | `tools/test_filters_sql_v018.py:15-18`; `tests/SwissFm.ContractChecks/Program.cs:229-234` |
| 5 | esistono edifici nella casella LV95 dei filtri (E 2700000-2750000, N 1070000-1130000) e nessun edificio ha coordinate mancanti o fuori da LV95 (E 2,4-2,9 milioni, N 1,0-1,4 milioni) | `tools/test_filters_sql_v018.py:19-20` |
| 6 | l'SHA-256 **di questo file** (riga da copiare nella propria registrazione; con `--sha256` e' confrontato) e i due comandi che fanno girare davvero i 21 controlli | sotto |

I due comandi del punto 6 (sul computer del proprietario, dopo il passaggio dei sei punti):
```
SWISSFM_REQUIRE_GPKG=1 dotnet run --project tests/SwissFm.ContractChecks -c Release     # senza il file i 21 controlli sono FAIL, non SKIP
SWISSFM_GPKG=data/gestionale_fm_ticino.gpkg python3 tools/test_filters_sql_v018.py       # profilo indipendente, sola lettura
```
**Che cosa prova un PASS e che cosa no:** la struttura e i conteggi noti sono quelli attesi. **Non** prova che i dati siano giusti, ne' da dove venga il file, ne' che i 21 controlli passino. Il programma e' provato solo su un file SQLite minuscolo costruito dal test (`TestVerificaGeopackage` in `tools/test_strumenti_v04432.py`), mai sul file vero (assente qui). Nel flusso il passo «The trusted GeoPackage» lo esegue sul file scaricato dalla release `gpkg-base` (docs/RAPPORTO_CI.md, sezione 7).

## 11. Piano di ingresso in G01

G01 («Contratti dati e metrologia») dipende da G00 (`tools/roadmap/roadmap.json`). Non si entra in G01 con un G00 NO-GO. Condizioni, nell'ordine, e chi le soddisfa:

1. **Prerequisiti esterni** (soli ostacoli rimasti a G00: `prerequisiti_esterni` in `tools/roadmap/supplementari_v04433.json`): `EXT-CORSA` (una corsa completa della baseline con il suo ambiente e il pacchetto dei sorgenti: G00-C01, G00-C07, G00-C08; locale o CI, **non richiede GitHub**), `EXT-GITHUB` (la provenienza di una corsa vera, per i soli 12 CI-nnn dinamici: **nessun criterio ufficiale G00-C01 ... C08 dipende da essa**), `EXT-ALTRA-MACCHINA` (EVD-001 e REG-020: un secondo computer, oppure il job `verifica-indipendente`), `EXT-WINDOWS` (G00-C02, G00-C06, DB-018, DB-019, EVD-014: il job `qualifica-windows`), `EXT-GEOPACKAGE` (G00-C04), `EXT-REL-BASE` (REG-001 ... REG-019: le prove di aggiornamento; **G00-C05 non ne dipende**).
   I criteri ufficiali si giudicano sull'evidenza della corsa **qualunque ne sia l'origine** (locale o CI), con le parti Windows NOT_RUN senza un log Windows: una corsa locale completa su Linux, con pacchetto, da' G00-C01, C03, C05, C07, C08 PASS, G00-C02 e C06 NOT_RUN (Windows), G00-C04 SKIP (skip critici) e G00 NO-GO per motivi soli esterni (`tools/test_ci_v04433.py`, `TestQualificazioneLocale`). Come: `docs/RAPPORTO_CI.md`, sezione 7.
2. **Esito**: `python3 -I tools/verifica_roadmap.py --strict --gate G00 --versione 0.4.43.3 --evidenze <albero>` esce con 0 (G00 GO) sull'albero vero finale, e il revisore ha eseguito «Come verificare che la corsa sia vera» (`docs/RAPPORTO_CI.md`, sezione 8).
3. **Decisioni del proprietario** da registrare prima di G01: approvazione degli skip non critici (file firmato), conferma dei valori proposti (RR-14), conferma del trattamento dei limiti dichiarati.
4. **Che cosa non cambia**: RR-01, RR-02, RR-03, RR-09, RR-10, RR-11 restano come scritti in `docs/RISCHI_RESIDUI.md` (non sono ostacoli a G00 e nessuno li chiude qui). I requisiti di G02 (`docs/REQUISITI_G02.md`) sono solo richiamati: la qualificazione non li soddisfa.
5. **Stato oggi**: G00 e' **NO-GO** (nessuna corsa su GitHub, nessuna evidenza Windows, nessun GeoPackage): non per un difetto dei programmi (QUA-012 prova che con l'evidenza completa G00 e' PASS/GO) ma perche' le tre condizioni esterne non esistono ancora.
