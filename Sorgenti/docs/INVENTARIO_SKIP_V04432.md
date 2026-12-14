# Inventario dei 21 controlli saltati (contract checks) - v0.4.43.2 (riportati INVARIATI dalla v0.4.43.1)

> v0.4.43.2: i 21 skip (20 critici, 1 non critico SK12) sono **riportati invariati**: nessuna classe e' stata cambiata, nessuno e' stato declassato, nessuno e' stato approvato. Sono ancora tutti NOT_RUN per la stessa causa (GeoPackage assente). Il registro e' `tools/roadmap/skip_classificati.json`. Il testo qui sotto e' quello della 0.4.43.1.


Fonte: output dei ContractChecks della 0.4.43.1 (`TOTAL PASSED=455 FAILED=0 SKIPPED=21`, 21 righe `SKIP`); la baseline della v0.4.43 (`g00_20261206_144049_yKE7pW`) dava `404/0/20`. I 20 originali sono invariati; il 21° (SK21) e' il salto parziale che prima era silenzioso (vedi in fondo). Elenco ricavato dalle righe `SKIP ...`: nessun salto silenzioso (21 righe = 21 saltati).

**Causa unica per tutti e 21:** `trusted GeoPackage absent (source-only build)`.
- Componente: Geo (cartografia, ricerca REA, fascicolo edificio), `tests/SwissFm.ContractChecks/Program.cs`.
- Dipendenza mancante: il GeoPackage ufficiale REA/RegBL (197857 edifici), che non e' nel pacchetto sorgenti.
- Ambiente: qualsiasi, purche' il GeoPackage attendibile sia presente; nessun hardware.
- Automatizzabile: si', appena il file e' disponibile in un percorso noto (con hash fissato).
- Condizione per l'esecuzione futura: GeoPackage presente, hash verificato, 0 saltati su queste 20 voci.
- Approvazione: **in attesa del proprietario** per tutti (nessuna approvazione e' stata data o assunta).

## Classificazione onesta

Il rischio non e' uniforme. Questi 20 controlli sono gli **unici** che provano la correttezza dei dati reali di Geo (conteggi, ricerca per indirizzo/EGID, fascicolo). Senza il GeoPackage la logica e' provata solo su dati sintetici. Per questo la maggior parte e' **critica per Geo**; sono "non critici" solo i controlli che ripetono un invariante gia' coperto altrove. **Fonte unica (correzione 1, F-1):** la classificazione e' un DATO, `tools/roadmap/skip_classificati.json` (nome esatto del controllo -> id SKxx, classe, motivo, chi l'ha proposta). Lo leggono il convertitore, il verificatore e `tools/inventario_skip.py`; la tabella qui sotto ne e' la copia e una prova (`tools/test_strumenti_v04432.py`) la tiene uguale al file. Uno skip che il registro non conosce e' **non classificato** e blocca G00-C04 come un critico. Uno skip critico non si approva mai.

| Id | Controllo | Classe | Gravita' | Rischio se non eseguito |
|---|---|---|---|---|
| SK01 | Cartography bbox category totals conserve REA point population | critico | alta | totali per categoria incoerenti con la popolazione reale |
| SK02 | REA viewport filter count matches area summary after construction/SUP/category filtering | critico | alta | filtri che cambiano i conteggi |
| SK03 | REA points include real construction year and null-safe SUP metadata | critico | media | anno/SUP nulli gestiti male su dati reali |
| SK04 | GeoPackage read-only status / 197857 buildings | critico | alta | e' il controllo di esistenza e integrita' del dato stesso |
| SK05 | Geo viewport GRID covers all visible buildings | critico | alta | edifici nascosti nella vista a griglia |
| SK06 | Geo viewport and area summary use identical WGS84 membership | critico | alta | appartenenza spaziale diversa tra vista e riepilogo |
| SK07 | Small cluster limit never hides visible REA buildings | critico | media | cluster che nascondono edifici |
| SK08 | Geo viewport BUILDINGS returns EGIDs at high zoom | critico | media | EGID mancanti a zoom alto; gemella di SK05 (critico): e' l'unica prova su dati reali che l'EGID scelto sia nella vista |
| SK09 | REA professional search Via Casoro 14 -> EGID 728736 | critico | media | ricerca indirizzo errata (caso nominato): unica prova su dati reali della ricerca per indirizzo |
| SK10 | REA professional search Via Campagna 15 Camorino | critico | media | idem (indirizzo con localita', EGID 690099) |
| SK11 | REA EGID exact search returns street and house number | critico | media | ricerca per EGID incompleta: unica prova su dati reali della ricerca per EGID |
| SK12 | REA fuzzy Lugao proposes Lugano | non critico (se approvato) | bassa | suggerimento ortografico; la logica fuzzy ha prove sintetiche |
| SK13 | REA address pagination and count invariants | critico | media | paginazione/conteggi errati su dati reali |
| SK14 | Building dossier: EGID, official Casoro 14 and municipal identity | critico | alta | identita' ufficiale dell'edificio |
| SK15 | Building dossier: category/status translated from official REA codes | critico | media | codici REA tradotti male |
| SK16 | Building dossier: estimated SUP/SP and registered SAB are not certified | critico | alta | un dato stimato presentato come certificato (rischio di fiducia) |
| SK17 | Building dossier: dwelling aggregation does not expose unit identities | critico | alta | rischio privacy: identita' di unita' abitative |
| SK18 | Building dossier: energy codes, origin and date | critico | media | codici energetici/provenienza errati |
| SK19 | Building dossier: data quality, geometry and source provenance | critico | media | provenienza e qualita' dichiarate male |
| SK20 | Building dossier: idempotent GET and coherent address membership | critico | bassa | due prove: GET del fascicolo identico alla seconda lettura e conteggio degli ingressi collegati all'edificio (coerenza dell'indirizzo). Nelle ContractChecks e nelle prove di `tools/` non c'e' nessun'altra prova di idempotenza del fascicolo ne' di questo conteggio: per il criterio sopra non e' «gia' coperto altrove» |
| SK21 | Building dossier: missing EGID rejected | critico | media | un EGID inesistente (9'999'999'999) deve dare «non trovato» sul dato vero; senza il GeoPackage e' provato solo il rifiuto dei numeri non validi (controllo gemello `bad EGID rejected`, PASS) |

Riepilogo (una classe primaria per voce): **critico 20** (SK01-SK11, SK13-SK21), **dipendente dall'ambiente 0**, **non critico se approvato 1** (SK12), **obsoleto 0**, **da correggere 0** (il difetto «salto silenzioso» e' corretto, sotto), **dipendente dall'hardware 0**. Totale 21. SK01 (totali per categoria della cartografia) e' stato riclassificato da «dipendente dall'ambiente» a **critico** nella correzione 1, su rilievo dell'audit: le sue gemelle SK02 e SK06 sono critiche e la gravita' e' alta. Nella correzione 2 (rilievo G-5 del QA indipendente) sono diventati **critici** anche SK08-SK11 (applicando il criterio scritto sopra: sono gli unici controlli che provano la ricerca per indirizzo e per EGID sui dati reali, e SK08 e' la gemella di SK05) e SK20 (la frase «idempotenza gia' provata altrove» non era sostenuta da nessuna prova che si possa nominare). «Dipendente dall'ambiente» non e' una gravita': tutti e 21 dipendono dallo stesso GeoPackage. Le classi sono PROPOSTE di chi ha scritto l'inventario, non approvazioni del proprietario.

Nota di onesta': solo SK12 e' un candidato credibile all'approvazione come "non critico". Gli altri 20 non devono essere approvati come saltati se G00-C04 deve valere come prova di baseline: la strada corretta e' eseguirli con il GeoPackage. Un salto approvato non rende il G00 piu' verde di quanto sia.

## Salto parziale silenzioso: corretto nella 0.4.43.1

`Building dossier: bad and missing EGID rejected` risultava **PASS** ma la parte che richiede il GeoPackage (`Throws<KeyNotFoundException>` su un EGID inesistente) era saltata senza una riga `SKIP`. Correzione (solo `tests/SwissFm.ContractChecks/Program.cs`, nessun codice di prodotto di Geo, asserzioni invariate): il controllo e' diviso in due.
- `Building dossier: bad EGID rejected` (0 e fuori intervallo): non richiede dati, **PASS**.
- `Building dossier: missing EGID rejected` (EGID inesistente): `GeoCheck`, stampa `SKIP ...: trusted GeoPackage absent (source-only build)` senza GeoPackage (con `SWISSFM_REQUIRE_GPKG=1` diventa FAIL). E' lo skip SK21.
Effetto sui conteggi: 20 -> 21 saltati. Il nome del controllo e' cambiato (da uno a due): chi cita il vecchio nome in un documento va aggiornato.

## Altri controlli NOT_RUN (non sono fra i 20)

| Controllo | Motivo | Classe | Condizione futura |
|---|---|---|---|
| `tools/test_api_security_v0443.py` | chiede la porta 8765, non usabile nell'ambiente di baseline | dipendente dall'ambiente, critico (sicurezza API) | eseguire dal coordinatore con porta libera |
| `tools/test_filters_sql_v018.py` | richiede il GeoPackage | dipendente dall'ambiente | GeoPackage presente |
| Smoke Windows (`smoke_*_windows.ps1`) e build Windows | nessuna macchina Windows | dipendente dall'ambiente, critico per G00 (piattaforma richiesta) | corsa su Windows; `build_windows.json` resta NOT_RUN |

Approvazione: **in attesa del proprietario**. Il convertitore non approva nulla e non ha un'opzione per farlo. Le approvazioni esistono solo come file firmato del proprietario (`approvazioni_proprietario.json`, `tools/firma_approvazione.py`, HMAC-SHA256 con la chiave del file indicato da `SWISSFM_CHIAVE_PROPRIETARIO`), per id di skip e per hash dei sorgenti, e solo per gli skip non critici (oggi solo SK12) e, se il proprietario lo decide, per quelli dipendenti dall'ambiente (oggi nessuno): **nessuno e' stato creato**. Nell'approvazione la firma copre anche `da` e `riferimento` (correzione 2, G-7). Anche con tutte le approvazioni possibili, i 20 skip critici bloccano G00-C04.


## Come eseguire i 21 controlli: istruzioni per il GeoPackage (NON ESEGUITO qui)

Il GeoPackage non e' disponibile in questo ambiente e non e' stato scaricato: **NOT_RUN**. Quanto segue e' la condizione che il proprietario deve soddisfare; i valori attesi sono quelli scritti nei controlli e nei documenti del prodotto, non misurati ora.

| Voce | Valore atteso | Fonte |
|---|---|---|
| File | `data/gestionale_fm_ticino.gpkg` (percorso di default), oppure un percorso qualsiasi indicato con `SWISSFM_GPKG` (per `tools/test_filters_sql_v018.py`) | `tests/SwissFm.ContractChecks/Program.cs` (`Path.Combine(root,"data","gestionale_fm_ticino.gpkg")`), `tools/test_filters_sql_v018.py` |
| Provenienza | archivio REA/RegBL ticinese del progetto (origine dichiarata: «GeoPackage Ticino originale» di `SwissFM_Geo_v0.9.3`, vedi `docs/ROADMAP_ORIGINALE.md`) | README.md, docs/ROADMAP_ORIGINALE.md |
| Versione | non dichiarata in un campo verificabile: **da fissare dal proprietario** | - |
| sha256 | **non registrato in nessun file del repository**: il proprietario lo calcola sul file che considera attendibile (`sha256sum data/gestionale_fm_ticino.gpkg`) e lo registra; senza un hash fissato la condizione «hash verificato» dell'inventario non e' soddisfatta | - |
| Licenza | **non dichiarata nel repository**: da confermare dal proprietario prima di ridistribuire il file (non e' nel pacchetto dei sorgenti) | - |
| CRS | coordinate svizzere LV95 (colonne `coord_e` 2'700'000-2'750'000, `coord_n` 1'070'000-1'130'000 nell'intervallo usato da `test_filters_sql_v018.py`); i controlli verificano anche l'appartenenza WGS84 (SK06) | `tools/test_filters_sql_v018.py`, SK06 |
| Tabelle | `edificio` e `sintesi_edificio` (lette da `test_filters_sql_v018.py`); altre tabelle lette dal Collector: da verificare con i ContractChecks | `tools/test_filters_sql_v018.py` |
| Conteggi | `PRAGMA quick_check` = `ok`; `COUNT(*) FROM edificio` = **197857**; `count(sup_m2) FROM sintesi_edificio` = **97855**; `count(anno_costruzione)` fra 85000 e 100000 (esclusi) | asserzioni di `tools/test_filters_sql_v018.py`; SK04 |

Comandi (nessuno eseguito qui):

```
# 1. i 21 controlli, obbligando la presenza del file (senza il file diventano FAIL, non SKIP)
SWISSFM_REQUIRE_GPKG=1 dotnet run --project tests/SwissFm.ContractChecks -c Release
# atteso per chiudere G00-C04: SKIPPED=0 (riga TOTAL ... SKIPPED=0)

# 2. profilo indipendente del GeoPackage (sola lettura), file in un percorso a scelta
SWISSFM_GPKG=/percorso/gestionale_fm_ticino.gpkg python3 tools/test_filters_sql_v018.py

# 3. l'inventario degli skip dall'output del passo 1
python3 tools/inventario_skip.py <log dei ContractChecks> docs/INVENTARIO_SKIP_G00.md
```

Dopo l'esecuzione con il file vero: se i 21 passano, il proprietario registra hash del file e data nella baseline; i critici si chiudono **solo cosi'**, non con un'approvazione. Con il GeoPackage assente nulla di questa sezione e' provato.

## 0.4.43.3: controllo preliminare del file
Prima di fornire il GeoPackage: `python3 tools/verifica_geopackage.py data/gestionale_fm_ticino.gpkg` (i sei punti, sola lettura: `docs/RAPPORTO_EVIDENZE.md`, sezione 10). I 21 skip (20 critici) **restano aperti**: il programma non li approva; si chiudono solo quando i controlli girano con il file.
