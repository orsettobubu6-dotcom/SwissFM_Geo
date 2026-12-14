# Rapporto matematico - v0.4.43.3 (fase H: regola G-16)

Regole e fonti: `docs/designs/analisi-telemetria.md`, sezione **28** (qualificazione v1/v2, i quattro concetti), 27 e 26.3. Questo rapporto **continua** quello della 0.4.43.2 (sotto, storia intatta). Tutte le cifre dei casi sono ricalcolate dalle letture grezze cumulative con `tools/ricalcolo_grezzo.py` (nulla del programma; parametro `regola`, predefinito `v1`: i chiamanti precedenti non cambiano).

## Che cosa e' cambiato (e che cosa no)
- **Cambia una sola cosa: il limite della classe finale della qualificazione.** Due regole selezionabili: `qualificazione=v1` (la regola della 0.4.43.2, riproducibile: stesse classi, stessi elenchi, stessa frase, stesso CSV byte per byte) e `qualificazione=v2` (**predefinita**). **DA CONFERMARE DAL PROPRIETARIO.**
- **Non cambia nessun numero e nessuna parola del verdetto** (`verdetto v1`, `verdetto v2`): NMBE, CV(RMSE), RMSE, MAE, bias, contati, base, parola, frase, copertura, classi dei mesi/giorni/ore e buchi sono uguali con le due regole (G16-010, G16-011, e `test_matematica_v04433.py` confronta il JSON intero salvo `qualificazione_copertura`).
- Nessuna soglia nuova: la regola v2 usa il 50 % gia' esistente e la lunghezza vera del mese in ore svizzere.

## G-16: analisi del gradino a 24 ore
Difetti della regola v1 e regola v2: **design 28.4 e 28.5**. In breve: v1 declassava un mese vuoto con **almeno 24 ore** nel periodo (23 no): due classi per un'ora, con la stessa copertura al quarto decimale; una scheggia ai bordi pesava come un mese; fra 0 e 1 ora misurata c'era un secondo gradino; un mese al 30 % distribuito sui giorni non declassava mai. v2: un mese **giudicato** (contato, oppure con almeno meta' delle sue ore nel periodo) con copertura propria **sotto il 50 %** limita un totale alta/buona a «parziale, con riserva»; le schegge sono nominate (`mesi_marginali`), non giudicate.

## Tabella prima / dopo — DA CONFERMARE DAL PROPRIETARIO
Programma vero, 9 archivi di prova e 18 periodi (undici mesi completi + il mese indicato; i casi stagionale e bisestile come scritto); ogni riga: programma = ricalcolo dalle letture grezze, per **entrambe** le regole.

| caso | classe complessiva | finale v1 | finale v2 | mesi non contati insufficienti (v2) | mesi marginali (v2) |
|---|---|---|---|---|---|
| G16-002: dicembre con 23 ore vuote (scheggia al bordo) | alta | alta | alta | [] | ['2025-12'] |
| G16-002: dicembre con 24 ore vuote (scheggia al bordo) | alta | parziale | alta | [] | ['2025-12'] |
| G16-002: dicembre con 25 ore vuote (scheggia al bordo) | alta | parziale | alta | [] | ['2025-12'] |
| G16-002: dicembre con 48 ore vuote (scheggia al bordo) | alta | parziale | alta | [] | ['2025-12'] |
| G16-003: dicembre con 371 ore vuote (meno della meta') | alta | parziale | alta | [] | ['2025-12'] |
| G16-003: dicembre con 372 ore vuote (la meta') | alta | parziale | parziale | ['2025-12'] | [] |
| G16-003: dicembre intero vuoto (744 ore) | buona | parziale | parziale | ['2025-12'] | [] |
| G16-004: dicembre con 372 ore e UNA sola misurata | alta | alta | parziale | ['2025-12'] | [] |
| G16-005: dicembre con 7 ore al giorno misurate (distribuito) | buona | buona | parziale | ['2025-12'] | [] |
| G16-005: dicembre con i primi 20 giorni pieni e gli ultimi 11 vuoti (concentrato) | alta | alta | alta | [] | [] |
| G16-006: febbraio 2024 (bisestile) con 347 ore vuote | alta | parziale | alta | [] | ['2024-02'] |
| G16-006: febbraio 2024 (bisestile) con 348 ore vuote (la meta') | alta | parziale | parziale | ['2024-02'] | [] |
| G16-007: marzo 2026 con 371 ore vuote (743 ore: meno della meta') | alta | parziale | alta | [] | ['2026-03'] |
| G16-007: marzo 2026 con 372 ore vuote (la meta' di 743) | alta | parziale | parziale | ['2026-03'] | [] |
| G16-007: ottobre 2026 con 372 ore vuote (745 ore: meno della meta') | alta | parziale | alta | [] | ['2026-10'] |
| G16-007: ottobre 2026 con 373 ore vuote (la meta' di 745) | alta | parziale | parziale | ['2026-10'] | [] |
| G16-008: settembre 2025 - marzo 2026, tutti i mesi misurati | alta | alta | alta | [] | [] |
| G16-008: lo stesso con gennaio 2026 morto | buona | parziale | parziale | ['2026-01'] | [] |

Esempio svolto (era il «confine delle 24 ore», H-5, qui sotto): letture complete dal 1.1.2025 al 31.3.2025, periodo dal 31.12.2024 alle 00:00 (24 ore di dicembre senza misure su 744 = 3.2 % del mese). v1: finale «parziale, con riserva». v2: finale **«alta»**; dicembre 2024 e' un mese marginale, nominato nel campo e nella frase, non giudicato. Con la copertura a 98.9 % e tre mesi completi, la nuova risposta e' quella che la persona si aspetta.

## I quattro concetti, separati (design 28.6)
Qualita' della copertura (classi), affidabilita' statistica (mesi/giorni contati, minimi), coerenza energetica (parola del verdetto), disponibilita' dei dati (mesi senza misure, non contati, marginali, buchi): quattro gruppi di campi nel JSON e quattro righe distinte nella pagina; la regola G-16 limita solo la classe finale della prima.

## Comandi
```
SWISSFM_CHECK_FILTER="G16" dotnet run -c Release --no-build --project tests/SwissFm.ContractChecks      # G16-001 ... G16-011, PRE-L1, UX-T1
python3 tools/test_matematica_v04433.py <radice> <cartella vuota>          # porta 18766: 29 controlli sul programma vero (regole v1 e v2, ricalcolo grezzo, CSV, 400)
python3 tools/test_matematica_v04432.py <radice> <cartella vuota>          # 59 controlli: chiede «qualificazione=v1» (la regola che asseriva)
```
Esito (08.12.2026, Linux): ContractChecks 495 superati, 0 falliti, 21 saltati (di Geo; erano 482/0/21: i 13 in piu' sono i nuovi). `test_matematica_v04433.py` 29/0 (due esecuzioni), `test_matematica_v04432.py` 59/0.

## Controlli esistenti cambiati e perche' (0.4.43.3)
`V04432Checks1.cs` (MAT-008 e le altre che usano `Cal` e `Q`): i due aiuti chiamano ora `RegolaQualificazione.V1` in modo esplicito, perche' il valore predefinito della libreria e' v2; **tutte le asserzioni sono quelle di prima**. `test_matematica_v04432.py`: la funzione `q()` aggiunge `qualificazione=v1` a ogni richiesta di verdetto, per lo stesso motivo; nessuna asserzione cambiata. I controlli che leggono il testo della pagina Impostazioni (`V0436Checks1`, `V0437Checks1`, `V0438Checks1`: firma di `salvaPunto`, `invia(...)` con l'intestazione) seguono la nuova forma del codice, con lo stesso significato (il salvataggio manda i dati letti prima della prova; una sola richiesta per «Registra entrambi»).

## Non eseguito / limiti
- Il febbraio 2028 (bisestile) non si puo' provare sul programma vero: il programma taglia i periodi a «adesso». E' provato in libreria (G16-006) e sul febbraio 2024 (stesso calcolo, 696 ore) sul programma.
- Soglie 95/80/50, regola v2 come predefinita, nome delle classi e divisore dell'NMBE: **DA CONFERMARE DAL PROPRIETARIO**.
- Tutto il resto dei limiti della 0.4.43.2 (sotto) resta.

---
# Rapporto matematico - v0.4.43.2 (fase H, storia)

Regole e fonti: `docs/designs/analisi-telemetria.md`, sezioni 26.3 (verdetto v1/v2) e **27** (qualificazione della copertura, indicatori riportati). Tutte le cifre delle prove sono calcolate a mano nel codice delle prove o con un calcolo indipendente in Python dalle letture grezze (`tools/ricalcolo_grezzo.py`); mai ricopiate dal programma.

## Che cosa e' cambiato (e che cosa no)
- **Nessun «verdetto v3».** Parole, frasi, soglie e divisori di «verdetto v1» (soglie arrotondate, divisore n) e «verdetto v2» (soglie non arrotondate, CV(RMSE) con n-1, NMBE con n, copertura oraria minima 50 %) sono quelli della 0.4.43.1, riproducibili al bit: i testi `Limiti` e `LimitiV2` hanno lo stesso sha256 (v1 `d9af1580...bdbe2c`, v2 `aa237f56...bbc6c1`), e `MAT431-REGRESSIONE` prova su 6 serie (copertura da 0 % a 100 %) che la qualificazione non cambia nessun numero.
- **Copertura** per ora del giorno, per giorno, per mese, complessiva e per coppia di serie; **distribuzione dei buchi** per fascia (1 ora, 2-6, 7-24, 25-168, oltre 168 ore).
- **Classi** (proposta, **DA CONFERMARE DAL PROPRIETARIO**), intervalli che non si sovrappongono, decisi sugli interi (`100*comparabili >= limite*teoriche`): alta >= 95 %; buona >= 80 % e < 95 %; parziale, con riserva >= 50 % e < 80 %; insufficiente < 50 %. 49.99 % non diventa 50 % (MAT-003).
- **Regola del mese scoperto** (**DA CONFERMARE DAL PROPRIETARIO**): se la classe complessiva e' alta o buona ma un mese CONTATO ha copertura propria < 50 %, la classe finale e' limitata a «parziale, con riserva» e il mese e' nominato (MAT-008: gennaio e febbraio completi, marzo 43.1 %: complessiva 80.4 % «buona», finale «parziale»). La parola e la frase del verdetto non cambiano.
- **Indicatori solo riportati**, per mesi e giorni: RMSE = radice di somma(d^2)/df; MAE = somma|d|/n; bias = somma(d)/n; df = n - p; p = 0 (v1) o 1 (v2); residui = `differenza_kwh`; n. Assenti (mai zero) fuori dagli intervalli di validita' (n = 0, df <= 0, media zero o negativa, somma dei quadrati oltre 7.9e28). Nessuno decide il verdetto; le decisioni usano i valori non arrotondati.
- **Divisore, decisione invariata:** NMBE con n, CV(RMSE) con n-1 (MDPI Energies 10(10):1587 per v2; OSTI 1409253 e `verifica/logic.js` userebbero n-1 anche per NMBE, fattore n/(n-1)). **DA CONFERMARE DAL PROPRIETARIO.** Nessuna fonte primaria (ASHRAE G14, FEMP M&V 4.0) e' stata letta in questa versione.
- La versione del metodo («classi di copertura v1») e la classe si vedono nella pagina, nel CSV (righe `#`) e nel JSON, come testo e tabella; nessun grafico nuovo.

## Comandi
```
SWISSFM_CHECK_FILTER="MAT" dotnet run -c Release --no-build --project tests/SwissFm.ContractChecks     # MAT-001 ... MAT-020 e MAT431-*
python3 tools/test_matematica_v04432.py <radice> <cartella vuota>          # porta 18766: 59 controlli sul programma vero
python3 tools/test_verdetto_v04431.py <radice> <cartella vuota>            # MAT431-* sul programma vero (55)
node tools/browser_verdetto_v0442.mjs                                      # tabella «Copertura dei dati»
```
Esito (07.12.2026, Linux): ContractChecks 478 superati, 0 falliti, 21 saltati (di Geo, GeoPackage assente; erano 457/0/21: i 21 in piu' sono i nuovi). `test_matematica_v04432.py` 59 superati, 0 falliti.

## MAT-001 ... MAT-020 (numerazione nuova)
| ID | Caso | Esito |
|---|---|---|
| MAT-001 | copertura nulla (gennaio senza un'ora): insufficiente, 0.0 %, un buco di 744 ore | PASS |
| MAT-002 | copertura del 25 % (168 su 672): insufficiente; il mese conta ma la sua copertura propria e' sotto | PASS |
| MAT-003 | 49.99 % (4999 su 10000): insufficiente anche se mostrata 50.0; 5000 su 10000: parziale | PASS |
| MAT-004 | 50 % compreso (1 su 2, 5000 su 10000, 336 su 672): parziale; 49 su 100: insufficiente | PASS |
| MAT-005 | 80 % compreso: buona; 79.99 %: parziale; ogni percentuale cade in una sola classe | PASS |
| MAT-006 | 95 % compreso: alta; 94.99 %: buona | PASS |
| MAT-007 | copertura completa: alta, nessun buco, 24 ore del giorno al 100 % | PASS |
| MAT-008 | mesi con coperture differenti (la regola del mese scoperto) | PASS |
| MAT-009 | lacune concentrate: un buco di 24 ore nella fascia 7-24 | PASS |
| MAT-010 | lacune distribuite: stessa copertura, 24 buchi nella fascia «1 ora» | PASS |
| MAT-011 | intervalli incompatibili (periodo capovolto, nel futuro, prima dell'archivio): 0 ore, nessuna divisione per zero | PASS |
| MAT-012 | osservazioni insufficienti: 2 mesi non calcolabili; n = 1 con v2 senza CV(RMSE) | PASS |
| MAT-013 | media nulla: NMBE e CV(RMSE) assenti con la frase; MAE e RMSE riportati | PASS |
| MAT-014 | denominatore nullo: nessuna eccezione, nessun numero inventato | PASS |
| MAT-015 | valori non finiti (somme oltre 7.9e28): indicatori assenti, nessun NaN | PASS |
| MAT-016 | 40 serie (seme fisso) contro un ricalcolo indipendente in doppia precisione (0.001 kWh) | PASS |
| MAT-017 | compatibilita' di v1: stessi numeri, nomi, parole e testi dei limiti (sha256) | PASS |
| MAT-018 | riproducibilita' di v2: stesso input, stesso JSON campo per campo | PASS |
| MAT-019 | cambio dell'ora (29.03.2026 23 ore, 25.10.2026 25 ore): tutte comparabili | PASS |
| MAT-020 | anno climatico reale e anno tipo: un anno piu' freddo da' «da rivedere» (LIMITE NOTO: il modello e' un anno tipo) | PASS + `LIMITE_NOTO MAT-020 NESSUNO` |
| MAT431-* | i 20 controlli della 0.4.43.1, rinominati con il prefisso `MAT431-`, tutti presenti e superati | PASS |

## Correzione dopo l'audit: il mese senza nessuna misura (G-16)
Trovato dall'audit leggendo il codice: «un mese sotto il 50 % abbassa la classe» guardava solo i mesi **contati**, e un mese senza nessuna misura non e' contato. Dodici mesi con uno vuoto davano circa il 91,6 % «buona», senza declassamento e senza menzione nella frase. **Corretto in modo additivo**: la classe finale e' limitata a «parziale, con riserva» anche quando il periodo contiene un mese senza nessuna ora misurata (almeno 24 ore del mese nel periodo), il mese e' nominato nella frase e nel nuovo campo `mesi_senza_misure`. Nessun numero e nessuna parola di «verdetto v1» e «verdetto v2» cambia; la qualificazione di un periodo senza mesi vuoti e' identica a prima. La regola e la soglia delle 24 ore sono **DA CONFERMARE DAL PROPRIETARIO** (design 27.4). Prove: quattro controlli `MAT-008` in `V04432Checks1.cs` (anno con giugno vuoto: 91,8 % «buona» -> «parziale»; periodo senza mesi vuoti invariato; limiti di 24 ore, 23 ore, una sola ora misurata, totale gia' «parziale» o «insufficiente»; verdetto v1 e v2 invariato) e il ricalcolo indipendente dalle letture grezze. Resta fuori dalla regola un mese **non contato con poche misure** (per esempio il 5 %): e' nella tabella dei mesi, non nella classe.

**Esempio svolto: il confine delle 24 ore (ciclo di correzione 2, H-5) — la regola e' BRUSCA e attende la decisione del proprietario.**
Un archivio ha le letture orarie complete dal 1 gennaio 2025 alle 00:00 al 31 marzo 2025 (90 giorni = 2160 ore misurate). Si chiede un periodo che comincia **un giorno prima dei dati**, il 31 dicembre 2024 alle 00:00 (ora svizzera):

| periodo | ore teoriche | ore misurate | copertura complessiva | classe complessiva | ore di dicembre 2024 nel periodo | classe finale |
|---|---|---|---|---|---|---|
| comincia il 31.12.2024 alle 00:00 | 2184 | 2160 | 98.9 % | «alta» (95 % o piu') | **24**, tutte senza misura | **«parziale, con riserva»** (declassata) |
| comincia il 31.12.2024 alle 01:00 | 2183 | 2160 | 98.9 % | «alta» | **23**, tutte senza misura | «alta» (non declassata) |

La copertura e' la stessa (98.9 %, la differenza e' alla terza cifra) e i mesi di gennaio, febbraio e marzo sono completi: cambia un'**ora** del periodo richiesto. Con 24 ore di dicembre senza misure il mese entra nell'elenco `mesi_senza_misure` e la classe cade da «alta» a «parziale, con riserva»; con 23 no. La frase dice:
«... Copertura oraria complessiva 98.9 %: classe «alta» (95 % o piu'). Declassata a «parziale, con riserva» perche' un mese del periodo non ha nessuna misura: 2024-12 (0.0 %).» (provato con 23, 24 e 25 ore nella sonda QA del ciclo 1 e da `MAT-008`, controllo «limiti della regola del mese vuoto»).
**Questo passaggio e' brusco** (un salto di due classi per un'ora, da «alta» a «parziale», su un periodo coperto al 98.9 % da dati completi) e **non e' una decisione del proprietario**: la soglia di 24 ore e' stata scelta da chi ha realizzato (un giorno intero) perche' un pezzetto di mese ai bordi (un'ora, poche ore) non fosse un mese senza misure.
**DA CONFERMARE DAL PROPRIETARIO**: tenere le 24 ore, oppure una frazione del mese (per esempio un decimo delle sue ore, o un numero di giorni) per renderlo meno brusco. Finche' non decide, la regola resta com'e' e il verdetto (parola e numeri di v1 e v2) **non cambia**: cambia solo la qualificazione della copertura.

## Controlli esistenti cambiati e perche'
`V04431Checks2.cs`, `test_verdetto_v04431.py`, `browser_verdetto_v0442.mjs`: solo il prefisso `MAT-` -> `MAT431-` (un sed inverso riproduce i file di prima). Nessuna tolleranza allargata, nessun numero atteso cambiato.

## Non eseguito / limiti
- Soglie 95/80/50, nomi delle classi, regola del mese scoperto, soglia del 50 % di v2 e divisore dell'NMBE: **DA CONFERMARE DAL PROPRIETARIO**; sono proposte di chi ha realizzato.
- Anno climatico reale: non c'e' (il modello e' un anno tipo): MAT-020 lo mostra con numeri.
- ASHRAE G14 e FEMP M&V 4.0 non letti direttamente.
- Questo rapporto non dichiara l'idoneita' del verdetto per un uso normativo o di certificazione.

---
# Rapporto 0.4.43.1 (storia)

Regole, fonti e scelte: `docs/designs/analisi-telemetria.md`, sezione 26.3. Le cifre delle prove sono calcolate a mano nel codice delle prove (mai ricopiate dal programma); MAT-015 usa anche un secondo calcolo indipendente in Python (`tools/ricalcolo_verdetto.py`; 35 controlli in `tools/test_verdetto_v04431.py`).

## Comandi
```
SWISSFM_CHECK_FILTER="MAT-" dotnet run -c Release --no-build --project tests/SwissFm.ContractChecks
python3 tools/test_verdetto_v04431.py <radice> <cartella vuota>      # porta 18766: 35 superati
python3 tools/test_verdetto_v0442.py <radice> <cartella vuota>       # verdetto v1 invariato: 59 superati
node tools/browser_verdetto_v0442.mjs                                  # 87 ok
```

## Che cosa cambia e che cosa no
`verdetto v1` mantiene i suoi numeri (si sceglie con `metodo=v1`). `verdetto v2` (predefinito): soglie sui numeri non arrotondati; CV(RMSE) con divisore n-1; NMBE = 100 * somma(d) / somma(m) (p = 0); copertura oraria complessiva minima del 50 % (**DA CONFERMARE DAL PROPRIETARIO**), provata sugli interi: 100 * comparabili >= 50 * teoriche.

**Divisore.** MDPI Energies 10(10):1587: NMBE con p = 0, CV con p = 1. OSTI 1409253: p = 1 per entrambi. FEMP M&V 4.0 e ASHRAE G14: non leggibili in modo affidabile, non usati come fonte. `verifica/logic.js`: n-1 in entrambi (non modificato). Scelta: CV con n-1, NMBE con n. **DA CONFERMARE DAL PROPRIETARIO** (OSTI e logic.js userebbero n-1 anche per NMBE: cambia di un fattore n/(n-1)).

## Prove
| ID | Prova (nome) | Esito |
|---|---|---|
| MAT-001 | `CONTRACT v0.4.43.1 MAT-001 ...` in `tests/SwissFm.ContractChecks/V04431Checks2.cs` | PASS |
| MAT-002 | `CONTRACT v0.4.43.1 MAT-002 ...` in `tests/SwissFm.ContractChecks/V04431Checks2.cs` | PASS |
| MAT-003 | `CONTRACT v0.4.43.1 MAT-003 ...` in `tests/SwissFm.ContractChecks/V04431Checks2.cs` | PASS |
| MAT-004 | `CONTRACT v0.4.43.1 MAT-004 ...` in `tests/SwissFm.ContractChecks/V04431Checks2.cs` | PASS |
| MAT-005 | `CONTRACT v0.4.43.1 MAT-005 ...` in `tests/SwissFm.ContractChecks/V04431Checks2.cs` | PASS |
| MAT-006 | `CONTRACT v0.4.43.1 MAT-006 ...` in `tests/SwissFm.ContractChecks/V04431Checks2.cs` | PASS |
| MAT-007 | `CONTRACT v0.4.43.1 MAT-007 ...` in `tests/SwissFm.ContractChecks/V04431Checks2.cs` | PASS |
| MAT-008 | `CONTRACT v0.4.43.1 MAT-008 ...` in `tests/SwissFm.ContractChecks/V04431Checks2.cs` | PASS |
| MAT-009 | `CONTRACT v0.4.43.1 MAT-009 ...` in `tests/SwissFm.ContractChecks/V04431Checks2.cs` | PASS |
| MAT-010 | `CONTRACT v0.4.43.1 MAT-010 ...` in `tests/SwissFm.ContractChecks/V04431Checks2.cs` | PASS |
| MAT-011 | `CONTRACT v0.4.43.1 MAT-011 ...` in `tests/SwissFm.ContractChecks/V04431Checks2.cs` | PASS |
| MAT-012 | `CONTRACT v0.4.43.1 MAT-012 ...` in `tests/SwissFm.ContractChecks/V04431Checks2.cs` | PASS |
| MAT-013 | `CONTRACT v0.4.43.1 MAT-013 ...` in `tests/SwissFm.ContractChecks/V04431Checks2.cs` | PASS |
| MAT-014 | `CONTRACT v0.4.43.1 MAT-014 ...` in `tests/SwissFm.ContractChecks/V04431Checks2.cs` | PASS |
| MAT-015 | `CONTRACT v0.4.43.1 MAT-015 ...` in `tests/SwissFm.ContractChecks/V04431Checks2.cs` | PASS |
| MAT-016 | `CONTRACT v0.4.43.1 MAT-016 ...` in `tests/SwissFm.ContractChecks/V04431Checks2.cs` | PASS |
| MAT-017 | `CONTRACT v0.4.43.1 MAT-017 ...` in `tests/SwissFm.ContractChecks/V04431Checks2.cs` | PASS |
| MAT-018 | `CONTRACT v0.4.43.1 MAT-018 ...` in `tests/SwissFm.ContractChecks/V04431Checks2.cs` | PASS |
| MAT-019 | `CONTRACT v0.4.43.1 MAT-019 ...` in `tests/SwissFm.ContractChecks/V04431Checks2.cs` | PASS |
| MAT-020 | `CONTRACT v0.4.43.1 MAT-020 ...` in `tests/SwissFm.ContractChecks/V04431Checks2.cs` | PASS |

Percorso HTTP (processo vero): `tools/test_verdetto_v04431.py` copre predefinito v2, `metodo=v1`, 400 su un valore non valido, copertura in JSON e CSV, ricalcolo indipendente dal CSV (MAT-015), riproducibilita e assenza di regressioni (MAT-019/020), e un archivio con un buco di 20 giorni di gennaio.

## Controlli esistenti cambiati e perche
`tools/test_verdetto_v0442.py` chiede `metodo=v1` (il predefinito ora e v2; i numeri attesi non cambiano). `tools/browser_verdetto_v0442.mjs`: numeri di v2, indice della tabella, nuova frase «Non calcolabile» e un controllo nuovo sulla tabella «Copertura dei dati». Nessuna tolleranza allargata.

## Non eseguito / limiti
ASHRAE G14 e FEMP M&V 4.0 non letti direttamente. La soglia del 50 % e il divisore del NMBE attendono il proprietario.
