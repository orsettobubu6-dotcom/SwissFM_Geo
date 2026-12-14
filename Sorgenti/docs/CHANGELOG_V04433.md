# Registro delle modifiche 0.4.43.3 (qualificazione finale e sblocco dei cancelli)

Parte dalla 0.4.43.2 (sorgenti consegnati). Le righe sono contate dal confronto vero dei file; questo registro riguarda il lato PRODOTTO.

## In breve

- **RR-27 corretto alla radice, nel programma** (non piu' aggirato dalle prove): la pagina delle impostazioni ha una macchina a stati (caricamento iniziale, pronta, modificata, in salvataggio, salvata, errore, conflitto); ogni lettura ha un numero di sequenza e un AbortController, una risposta tardiva con moduli modificati viene scartata, un modulo aperto non viene chiuso da una lettura o da un altro salvataggio, il fuoco della tastiera sopravvive al ridisegno della lista, limite di 15 s con messaggi distinti (HTTP, tempo scaduto, rete caduta), avviso prima di lasciare la pagina con modifiche non salvate.
- **Precondizione facoltativa** `X-Impronta-Configurazione` sulle quattro scritture della configurazione: senza intestazione tutto resta come nella 0.4.43.2; con un'impronta diversa (anche vuota) 409 con `conflitto:true`, `impronta_attuale` e `configurazione`.
- **G-16** (qualificazione): nuova regola v2 (predefinita), v1 = 0.4.43.2 selezionabile con `qualificazione=v1`. Nessun numero e nessuna parola del verdetto cambia. DA CONFERMARE DAL PROPRIETARIO (RAPPORTO_MATEMATICO.md, design 28).
- UX-001 ... UX-012 provati nel browser vero (`browser_impostazioni_v04433.mjs`, 85 controlli).
- Immagini di riferimento: rigenerate solo le 4 `elenco_struttura_*` (testo dell'orologio mascherato); le altre 8 immagini e le loro maschere sono identiche alla 0.4.43.2.

## Non modificato (aperti come prima)

RR-01, RR-02, RR-03, RR-09, RR-10, RR-11. Nessuna funzione dei cancelli G01-G11. Nessuna prova indebolita (le uniche modifiche alle prove esistenti sono nella tabella, con il motivo).

## File del prodotto

| file | stato | righe aggiunte | righe tolte | perche' |
|---|---|---|---|---|
| `src/SwissFm.Collector/Impostazioni/ConfigurazioneViva.cs` | modificato | +31 | -4 | RR-27: impronta della configurazione (`ImprontaConfigurazione`, `ImprontaDi`), parametro `impronta` di `Modifica` controllato sotto lo stesso blocco della scrittura, esito `Conflitto`. |
| `src/SwissFm.Collector/Impostazioni/RotteConfigurazione.cs` | modificato | +22 | -10 | RR-27: intestazione facoltativa `X-Impronta-Configurazione` sulle quattro scritture, `impronta` nelle risposte, 409 con `conflitto`, `impronta_attuale`, `configurazione`. |
| `src/SwissFm.Collector/Presentazione/Pagina/impostazioni.js` | modificato | +348 | -52 | RR-27: macchina a stati, numeri di sequenza e AbortController delle letture, limite di 15 s, istantanee dei moduli, conflitto, `beforeunload`, nessuna perdita silenziosa. |
| `src/SwissFm.Collector/Presentazione/Pagina/impostazioni.css` | modificato | +10 | -0 | RR-27: stili dello stato della vista, del conflitto e del pulsante `aria-disabled`. |
| `src/SwissFm.Collector/Presentazione/Pagina/analisi.js` | modificato | +1 | -0 | RR-27: all'apertura di una vista la pagina aggiorna l'avviso delle modifiche non salvate. |
| `src/SwissFm.Collector/Presentazione/Pagina/index.html` | modificato | +1 | -0 | RR-27: `#avviso-modifiche` (regione di stato, nascosta di norma). |
| `src/SwissFm.Collector/Presentazione/Pagina/verdetto.js` | modificato | +5 | -1 | G-16: righe della regola, dei mesi non contati insufficienti e dei mesi marginali (solo quando servono). |
| `src/SwissFm.Analisi/Qualificazione.cs` | modificato | +43 | -7 | G-16: `RegolaQualificazione` (v1 = 0.4.43.2, v2 predefinita), `OreDelMese`, campi `Regola`, `MesiMarginali`, `MesiNonContatiInsufficienti`; il ramo v1 produce gli stessi risultati e la stessa frase. |
| `src/SwissFm.Analisi/Verdetto.cs` | modificato | +2 | -2 | G-16: parametro `regola` (predefinito v2) passato alla qualificazione; nessun numero del verdetto cambia. |
| `src/SwissFm.Collector/Presentazione/RotteAnalisi.cs` | modificato | +5 | -1 | G-16: parametro `qualificazione=v1|v2` (400 per altro). |
| `src/SwissFm.Collector/Presentazione/RispostaVerdetto.cs` | modificato | +2 | -1 | G-16: nuovi campi JSON; riga CSV `# Regola di qualificazione` solo con v2. |
| `src/SwissFm.Collector/Program.cs` | modificato | +2 | -2 | versione 0.4.43.3. |
| `src/SwissFm.Collector/SwissFm.Collector.csproj` | modificato | +1 | -1 | versione 0.4.43.3. |
| `src/SwissFm.Analisi/SwissFm.Analisi.csproj` | modificato | +1 | -1 | versione 0.4.43.3. |
| `packaging/raccoglitore/Avvia_Raccoglitore.cmd` | modificato | +1 | -1 | versione 0.4.43.3. |
| `packaging/raccoglitore/Avvio_automatico_SI.cmd` | modificato | +1 | -1 | versione 0.4.43.3. |
| `packaging/raccoglitore/Avvio_automatico_NO.cmd` | modificato | +1 | -1 | versione 0.4.43.3. |
| `packaging/raccoglitore/LEGGIMI.txt` | modificato | +18 | -1 | versione 0.4.43.3 e sezione NOVITA (ASCII, CRLF). |
| `README.md` | modificato | +8 | -3 | intestazione 0.4.43.3 e le due novita'. |
| `tests/SwissFm.ContractChecks/Program.cs` | modificato | +1 | -0 | registra `V04433Checks1`. |
| `tests/SwissFm.ContractChecks/V04433Checks1.cs` | nuovo | +192 | -0 | NUOVO: G16-001 ... G16-011, PRE-L1, UX-T1. |
| `tests/SwissFm.ContractChecks/V04432Checks1.cs` | modificato | +2 | -2 | `Cal` e `Q` chiamano `RegolaQualificazione.V1` in modo esplicito (le asserzioni della 0.4.43.2 sono invariate). |
| `tests/SwissFm.ContractChecks/V0435Checks1.cs` | modificato | +1 | -1 | versione 0.4.43.3 (letterale). |
| `tests/SwissFm.ContractChecks/V0436Checks1.cs` | modificato | +2 | -2 | versione 0.4.43.3; firma di `salvaPunto` (stesso significato). |
| `tests/SwissFm.ContractChecks/V0437Checks1.cs` | modificato | +2 | -2 | versione 0.4.43.3; `salvaPunto(provato, dati, ist, imp)` e `invia(P + '/punto', b, undefined, { impronta: imp })` al posto della forma di prima (stesso significato: il salvataggio manda i dati letti prima della prova). |
| `tests/SwissFm.ContractChecks/V0438Checks1.cs` | modificato | +2 | -2 | versione 0.4.43.3; `invia(P + '/sensori', body, undefined, { impronta: imp })` (una sola richiesta per «Registra entrambi»). |
| `tests/SwissFm.ContractChecks/V0439Checks1.cs` | modificato | +1 | -1 | versione 0.4.43.3 (letterale). |
| `tests/SwissFm.ContractChecks/V0440Checks1.cs` | modificato | +1 | -1 | versione 0.4.43.3 (letterale). |
| `tests/SwissFm.ContractChecks/V0441Checks1.cs` | modificato | +1 | -1 | versione 0.4.43.3 (letterale). |
| `tests/SwissFm.ContractChecks/V0442Checks1.cs` | modificato | +2 | -2 | versione 0.4.43.3 (letterale) e intestazione del README. |
| `tools/browser_impostazioni_v04433.mjs` | nuovo | +504 | -0 | NUOVO: UX-001 ... UX-012 (85 controlli) nel browser. |
| `tools/test_precondizione_v04433.py` | nuovo | +88 | -0 | NUOVO: PRE-000 ... PRE-014 sul programma vero (18 controlli). |
| `tools/test_matematica_v04433.py` | nuovo | +188 | -0 | NUOVO: G16-002 ... G16-011, MAT-015, MAT-019 con le due regole (29 controlli, ricalcolo dalle letture grezze). |
| `tools/test_compat_v04433.py` | nuovo | +125 | -0 | NUOVO: come `test_compat_v04432.py`, esteso alla 0.4.43.2 consegnata (REG-006). |
| `tools/ricalcolo_grezzo.py` | modificato | +26 | -6 | parametro `regola` (predefinito `v1`) e campi nuovi della qualificazione (regola v2 riscritta dalle definizioni). |
| `tools/test_matematica_v04432.py` | modificato | +3 | -1 | `q()` aggiunge `qualificazione=v1` (la regola che asseriva); nessuna asserzione cambiata. |
| `tools/browser_uso_v0435.mjs` | modificato | +2 | -0 | un gestore `dialog` accetta la domanda di `beforeunload` quando il cambio di viewport ricarica la pagina con un modulo modificato (la prova non cambia). |
| `tools/browser_uso_v0438.mjs` | modificato | +5 | -5 | versione 0.4.43.3 e tolta l'attesa della fine del caricamento in `pronta` (RR-27 e' corretto alla radice); nessuna asserzione tolta. |
| `tools/browser_visiva_v04432.mjs` | modificato | +1 | -1 | maschera `.freschezza-frase` (testo calcolato con l'orologio vero, cambia ogni giorno). |
| `tools/test_uso_v0436.py` | modificato | +1 | -1 | versione 0.4.43.3 (letterale). |
| `tools/test_uso_v0438.py` | modificato | +1 | -1 | versione 0.4.43.3 (letterale). |
| `tools/test_correzioni_v0437.py` | modificato | +1 | -1 | versione 0.4.43.3 (letterale). |
| `tools/test_grafici_v0440.py` | modificato | +8 | -2 | versione 0.4.43.3 (letterale). |
| `tools/test_collegare_v0441.py` | modificato | +1 | -1 | versione 0.4.43.3 (letterale). |
| `tools/test_analisi_v0439.py` | modificato | +1 | -1 | versione 0.4.43.3 (letterale). |
| `tools/test_analisi_v0433.py` | modificato | +1 | -1 | versione 0.4.43.3 (letterale). |
| `tools/test_analisi_v0432.py` | modificato | +1 | -1 | versione 0.4.43.3 (letterale). |
| `tools/test_base_v0443.py` | modificato | +1 | -1 | versione 0.4.43.3 (letterale, nel riferimento della copia). |
| `tools/test_raccoglitore_v0431.py` | modificato | +2 | -2 | versione 0.4.43.3 (letterale). |
| `tools/test_verdetto_v0442.py` | modificato | +2 | -2 | versione 0.4.43.3 (letterale, anche nella riga `# Metodo`). |
| `docs/designs/analisi-telemetria.md` | modificato | +76 | -0 | sezione 28 (RR-27 e G-16). |
| `docs/RAPPORTO_MATEMATICO.md` | modificato | +59 | -1 | sezione 0.4.43.3 sopra la storia: analisi G-16, tabella prima/dopo, comandi, esiti. |
| `docs/RAPPORTO_REGRESSIONE_VISIVA.md` | modificato | +20 | -2 | immagini rigenerate e perche' (sezione in testa). |
| `docs/VERIFICA_RACCOGLITORE_V04433.md` | nuovo | +60 | -0 | NUOVO: verifica del lato prodotto della 0.4.43.3 (continua la V04432, che resta com'e'). |
| `docs/CHANGELOG_V04433.md` | nuovo | +148 | -0 | NUOVO: questo file (le righe contano anche la sezione «Strumenti di qualificazione»). |
| `tests/riferimenti_visivi/elenco_struttura_largo_chiaro.maschere.json` | modificato | +2 | -2 | immagine/maschere di riferimento rigenerate (vedi RAPPORTO_REGRESSIONE_VISIVA.md). |
| `tests/riferimenti_visivi/elenco_struttura_largo_chiaro.png` | modificato (binario) | - | - | immagine/maschere di riferimento rigenerate (vedi RAPPORTO_REGRESSIONE_VISIVA.md). |
| `tests/riferimenti_visivi/elenco_struttura_largo_scuro.maschere.json` | modificato | +2 | -2 | immagine/maschere di riferimento rigenerate (vedi RAPPORTO_REGRESSIONE_VISIVA.md). |
| `tests/riferimenti_visivi/elenco_struttura_largo_scuro.png` | modificato (binario) | - | - | immagine/maschere di riferimento rigenerate (vedi RAPPORTO_REGRESSIONE_VISIVA.md). |
| `tests/riferimenti_visivi/elenco_struttura_stretto_chiaro.maschere.json` | modificato | +2 | -2 | immagine/maschere di riferimento rigenerate (vedi RAPPORTO_REGRESSIONE_VISIVA.md). |
| `tests/riferimenti_visivi/elenco_struttura_stretto_chiaro.png` | modificato (binario) | - | - | immagine/maschere di riferimento rigenerate (vedi RAPPORTO_REGRESSIONE_VISIVA.md). |
| `tests/riferimenti_visivi/elenco_struttura_stretto_scuro.maschere.json` | modificato | +2 | -2 | immagine/maschere di riferimento rigenerate (vedi RAPPORTO_REGRESSIONE_VISIVA.md). |
| `tests/riferimenti_visivi/elenco_struttura_stretto_scuro.png` | modificato (binario) | - | - | immagine/maschere di riferimento rigenerate (vedi RAPPORTO_REGRESSIONE_VISIVA.md). |


Totale: 63 file; +2043 -141.

Non elencati (della squadra degli strumenti, non toccati da questo lavoro): `.github/workflows/**`, `tools/verifica_roadmap.py`, `tools/evidenze_*`, `tools/raccogli_evidenze.py`, `tools/derivazione_log.py`, `tools/roadmap/**`, `tools/test_ci_*`, `tools/test_evidenze_*`, `tools/test_strumenti_*`, `tools/baseline_g00.sh`, `docs/RAPPORTO_CI.md`, `docs/RAPPORTO_EVIDENZE.md`, `docs/RAPPORTO_WINDOWS_LINUX.md`, `docs/INVENTARIO_SKIP_V04432.md`, `docs/RISCHI_RESIDUI.md`, `MANIFEST_V04432.txt` e gli altri strumenti di verifica. `docs/RISCHI_RESIDUI.md` non e' stato modificato da questo lavoro.

## Comandi da aggiungere alla baseline

- `python3 -B tools/test_precondizione_v04433.py <radice> <cartella>`
- `python3 -B tools/test_compat_v04433.py <radice> <cartella>`
- (gia' registrati: `Browser browser_impostazioni_v04433`, `Python test_matematica_v04433`)

Esiti e numeri: `docs/VERIFICA_RACCOGLITORE_V04433.md`.

## Strumenti di qualificazione

Il registro qui sopra elenca i file del PRODOTTO. Questa sezione elenca gli strumenti di qualificazione e i documenti che sono cambiati in questa versione rispetto alle sorgenti consegnate della 0.4.43.2 (`SwissFM_Geo_v0.4.43.2_SORGENTI.zip`, estratto in una cartella temporanea): il diff e' reale (`diff`, righe `>` aggiunte e `<` tolte; un file nuovo ha tutte le righe aggiunte). Niente sotto `src/` o `tests/`. I file generati dal verificatore (`docs/STATO_ROADMAP.md`, `docs/GATE_G00_DECISION.md`, `docs/MATRICE_TRACCIABILITA.md`) e `MANIFEST_V*.txt` (scritto dal pacchetto) non sono elencati.

| file | stato | righe aggiunte | righe tolte | perche' |
|---|---|---|---|---|
| `.github/workflows/build-net10.yml` | modificato | +246 | -69 | flusso di lavoro: job `qualifica-finale` e `verifica-indipendente`, provenienza della corsa (`ci_provenienza.py`), scarico di `gpkg-base` e `rel-base`; in questa integrazione `rel-base` porta anche lo zip 0.4.43.2 (`rel04432`, per `test_compat_v04433`). |
| `docs/INVENTARIO_SKIP_V04432.md` | modificato | +3 | -0 | controllo preliminare del GeoPackage con `verifica_geopackage.py` (gli skip restano aperti). |
| `docs/RAPPORTO_CI.md` | modificato | +60 | -24 | provenienza della corsa CI, passi esatti del proprietario; `rel-base` con cinque asset; G00-C05 non dipende da `rel-base`. |
| `docs/RAPPORTO_EVIDENZE.md` | modificato | +60 | -21 | sorgenti precedenti (cinque zip, `rel04432`), piano di ingresso in G01, prerequisiti esterni descritti per id, esito atteso di una corsa locale. |
| `docs/RAPPORTO_WINDOWS_LINUX.md` | modificato | +5 | -0 | la prova Windows reale (DB-018, DB-019, EVD-014). |
| `docs/RISCHI_RESIDUI.md` | modificato | +5 | -2 | RR-27 «corretto in 0.4.43.3 ... da ricontrollare dall'audit» (la riga tiene la sua storia); RR-01, RR-02, RR-03, RR-09, RR-10, RR-11 invariati. |
| `tools/analisi_roadmap.py` | modificato | +102 | -2 | testo di decisione: esito esplicito G00 PASS/FAIL/BLOCKED/NOT_RUN e le quattro voci (sviluppo software, qualificazione tecnica, prerequisiti esterni mancanti, azioni del proprietario); un FAIL non e' mai un prerequisito esterno; un id va a TUTTI i prerequisiti che lo nominano. |
| `tools/baseline_g00.sh` | modificato | +28 | -9 | i due passi nuovi del prodotto (`test_precondizione_v04433`, `test_compat_v04433`), passi con spazio di rete privato con `sudo -n` quando non si e' root (QUA-004), `rel04432` nella documentazione di `SWISSFM_REL_BASE`. |
| `tools/ci_provenienza.py` | nuovo | +491 | -0 | NUOVO: provenienza di una corsa CI (`ci/ci_run.json`, righe `CI_PROVA`, job, artefatti) per CI-006 ... CI-020 dinamici. |
| `tools/derivazione_log.py` | modificato | +24 | -4 | nome del file dei dati (`supplementari_v04433.json`). |
| `tools/evidenze_da_baseline.py` | modificato | +2 | -2 | nome del file dei dati (`supplementari_v04433.json`). |
| `tools/evidenze_portabili.py` | modificato | +489 | -10 | `valuta_ci` e la verifica della provenienza della corsa CI (coerenza, non autenticita'). |
| `tools/raccogli_evidenze.py` | modificato | +36 | -7 | gli id che un log Windows puo' provare vengono dai dati (`id_windows`); passo «Evidenze Windows». |
| `tools/roadmap/SCHEMA_EVIDENZE.md` | modificato | +7 | -2 | sezione «Provenienza della CI» e nome del file dei dati. |
| `tools/roadmap/osservato_reale_v04432.json` | nuovo | +579 | -0 | NUOVO: tabella di che cosa la baseline 0.4.43.2 vera ha stampato (modello dei test QUA-012). |
| `tools/roadmap/requisiti_diagnostici.json` | modificato | +15 | -14 | i dodici requisiti CI dinamici (`ci_dinamico`, `sblocco`) e i job Windows. |
| `tools/roadmap/rischi_residui.json` | modificato | +1 | -1 | RR-27: stato «corretto in 0.4.43.3 ... da ricontrollare dall'audit». |
| `tools/roadmap/supplementari_v04432.json` | tolto | +0 | -2482 | TOLTO: sostituito da `supplementari_v04433.json` (stesso schema, dati nuovi). |
| `tools/roadmap/supplementari_v04433.json` | nuovo | +2982 | -0 | NUOVO (sostituisce `supplementari_v04432.json`): QUA-001 ... QUA-012, UX-001 ... UX-012, registro dei passi allineato a cio' che le suite stampano (anche `test_precondizione_v04433` e `test_compat_v04433`, prefisso `PRE-` non obbligatorio), `id_windows`, `prerequisiti_esterni` riscritti per id (EXT-CORSA, EXT-GITHUB solo per i CI-nnn dinamici, EXT-ALTRA-MACCHINA, EXT-WINDOWS, EXT-GEOPACKAGE, EXT-REL-BASE). |
| `tools/stress_v04431.py` | modificato | +7 | -5 | un profilo rifiutato sotto il limite e' un FAIL del profilo (la corsa continua e scrive l'evidenza) invece di `sys.exit(2)`; costante `LIMITE_PRODOTTO`. |
| `tools/test_ci_v04432.py` | modificato | +23 | -17 | nomi dei job (`verifica-indipendente`, `qualifica-finale`). |
| `tools/test_ci_v04433.py` | nuovo | +1368 | -0 | NUOVO: QUA-001 ... QUA-012 (derivazione dinamica della conformita' CI, G00 a GO con evidenza sintetica solo nei test) e, per l'integrazione, `TestQualificazioneLocale` e `TestTestoDiDecisione` (corsa locale senza GitHub; testo di decisione). |
| `tools/test_evidenze_v04432.py` | modificato | +401 | -9 | EVD-014 reale su Windows (`--solo-windows`), SEC-015. |
| `tools/test_strumenti_v04432.py` | modificato | +210 | -54 | le due suite nuove del prodotto nelle liste, 54 passi, RR-27, maschera `.freschezza-frase`, conteggi di riga del registro delle modifiche contro le sorgenti consegnate 0.4.43.1/0.4.43.2. |
| `tools/test_verifica_roadmap.py` | modificato | +1 | -1 | nome del file dei dati. |
| `tools/verifica_geopackage.py` | nuovo | +200 | -0 | NUOVO: controllo in sola lettura del GeoPackage (sei punti). |
| `tools/verifica_roadmap.py` | modificato | +148 | -17 | provenienza CI (`valuta_ci`) e hash del flusso di lavoro, QUA-012 (id non applicabili), `prerequisiti_esterni`, sezione «Esito e stato» del documento di decisione. |

Totale degli strumenti e dei documenti: 27 file; +7493 -2752.

Non e' un cambio di prodotto: nessuna prova e' stata indebolita; i criteri ufficiali G00-C01 ... C08 non cambiano e si giudicano sull'evidenza della corsa qualunque ne sia l'origine (locale o CI); solo i CI-nnn dinamici richiedono la provenienza CI.

Conteggi del registro del PRODOTTO corretti in questa integrazione (erano diversi dal diff reale; la tabella sopra e la riga «Totale» ora lo sono): `src/SwissFm.Collector/Presentazione/Pagina/impostazioni.js` +351 -55 -> +348 -52; `README.md` +9 -4 -> +8 -3; `tests/SwissFm.ContractChecks/V04433Checks1.cs` +185 -0 -> +184 -0; `tools/browser_impostazioni_v04433.mjs` +505 -0 -> +504 -0; `tools/test_precondizione_v04433.py` +87 -0 -> +86 -0; `tools/test_matematica_v04433.py` +189 -0 -> +188 -0; `tools/test_compat_v04433.py` +126 -0 -> +125 -0; `docs/VERIFICA_RACCOGLITORE_V04433.md` +59 -0 -> +60 -0. La riga «Totale» sommava le righe senza il registro stesso.

## Correzione 1 dopo l'audit della 0.4.43.3 (H-1 ... H-9)

Ogni voce e' provata da un test; nessun documento nuovo. H-1 (maschera dei test visivi), H-4 (prerequisiti esterni per id) e H-9 (cinque zip, conteggi) erano gia' chiusi dall'integrazione.

- **H-2** passo fallito non nascosto: un passo di `esiti.tsv` con uscita diversa da 0 e da 2 e che non e' registrato come «diagnostico/non bloccante» (con il motivo, `passi_non_bloccanti` nei dati) fa FALLIRE i criteri che lo reclamano; se nessun controllo lo reclama la corsa e' «corsa con passi falliti» e G00 non puo' essere GO. Prova: `TestPassiFalliti` in `tools/test_ci_v04433.py`.
- **H-3** provenienza CI legata ai log: la baseline e il flusso scrivono la riga `CI_ENV` (corsa, tentativo, commit, flusso, sistema e nome del runner) in ogni sezione del log; collettore e verificatore la leggono con `ci_sessione.txt`; un job `success` chiede il suo `esiti.tsv` con i passi obbligatori superati; Windows chiede il log Windows con la stessa corsa; l'«altra macchina» chiede il log del job indipendente con la propria impronta, diversa da quella della baseline; una provenienza scritta a mano su log locali da' i requisiti CI NOT_RUN o l'albero non valido. La nota dice «coerente», non «corsa vera». Prova: `TestLegameConIlLog`.
- **H-5** EVD-014 copre cio' che `requisiti_diagnostici.json` dichiara: percorsi relativi, collisioni di maiuscole, verificatore severo sugli zip estratti (nuclei puri provati su Linux); giunzioni `mklink /J` e permessi `icacls` con i SID (solo Windows: su Linux `NOT_RUN`, uscita 2, mai PASS; **mai eseguiti su Windows**). Nulla e' stato tolto dalla dichiarazione.
- **H-6** `docs/RAPPORTO_EVIDENZE.md` §3 indipendente dalla versione e seguito alla lettera in una cartella con spazi e Unicode; `docs/RAPPORTO_CI.md` §1-§5 coerenti con §7-§8.
- **H-7** `evidenze_portabili.py` rifiuta (uscita 1) un albero con provenienza sintetica (ammessa solo nei test).
- **H-8** (prodotto, basso) l'impronta restituita dalle scritture della configurazione e' calcolata nella stessa sezione critica della scrittura (`FotografiaConfigurazione`); ContractChecks PRE-L2 e `test_precondizione_v04433` PRE-015.
- **Prova a tempo** `test_grafici_v0440`: il sensore finto di potenza e' muto 02:00-02:19 (ora solare) per costruzione; la prova non lo giudica «fermo» in quella finestra (causa e correzione in `docs/VERIFICA_RACCOGLITORE_V04433.md`).
