# SwissFM Geo — Roadmap di migrazione da Python a C# / .NET 10 LTS

**Data:** 14 novembre 2026  
**Baseline sorgente:** `SwissFM_Geo_v0.9.3_SOLO_CODICE.zip`, verificata direttamente.  
**Base geografica:** `SwissFM_Geo_v0.9.3_COMPLETO.zip`, con `data/gestionale_fm_ticino.gpkg` (archivio REA ticinese).  
**Stato:** piano di sviluppo; **non** rappresenta una migrazione già implementata.  
**Decisione:** **monolite modulare ASP.NET Core** in C# per business logic/API; **MapLibre GL JS + TypeScript** come unica interfaccia; **SQLite gestionale separato dal GeoPackage pubblico in sola lettura**; Python utilizzato per confronto, migrazione controllata e, se necessario, elaborazioni batch GIS non ancora sostituite.

## 1. Principi che non si devono perdere

1. **Fonte di verità:** il GeoPackage originale non si altera; l'identità geografica EGID non attribuisce proprietà sulle informazioni gestionali private. Il gestionale conserva uno scope di portafoglio esplicito.
2. **Niente valori economici inventati:** nessuna proiezione o benchmark considerato costo sostenuto. `NULL` e `0` hanno significati distinti. Nessun LCC prospettico nella dashboard principale.
3. **Contabilità in centesimi interi:** tutti gli importi persistiti sono `INTEGER`/`long` in rappen; `decimal` soltanto per acquisizione e presentazione; nessun `double` nei calcoli finanziari; segni, IVA documentata, note di credito, competenza e quadrature preservati.
4. **Chiusure verificabili:** verifica a quattro occhi, prova documentale, sigillo SHA-256 sullo stato completo, invalidazione delle chiusure se cambiano dati sottostanti, storico delle riattestazioni append-only.
5. **Scritture atomiche:** SQLite con `foreign_keys=ON`, `busy_timeout` adeguato, transazione **immediata prima** di ACL, validazioni, idempotenza, scritture, audit; nessuna sequenza check-then-insert non protetta.
6. **Accesso locale per il primo pilota:** nessuna esposizione su LAN/Internet senza threat model, TLS, gestione credenziali/chiavi, pen test, backup/ripristino e verifica LPD.
7. **Equivalenza funzionale misurata:** i 71 test Python e i 3 scenari DOM v0.9.3 sono un riferimento, **non** una prova automatica della nuova implementazione. Per ogni comportamento migrato esiste un test C# e un confronto con l'output corretto del sistema precedente.
8. **Sicurezza e data quality prima del design:** ogni nuova API privata verifica user, portafoglio, proprietà della risorsa e validità temporale lato server. Il frontend non determina i permessi.

## 2. Baseline effettivamente ispezionata

Il pacchetto sorgente v0.9.3 contiene circa **2'929 righe in 17 file Python al livello principale**, **414 righe di script schema SQL**, **378 righe JavaScript** e **1'401 righe in 10 file `tests/test_*.py`**. Sono misure di dimensione, non di complessità: la parte più impegnativa è migrare gli invarianti contabili e di sicurezza.

| Area attuale | File di riferimento | Responsabilità da preservare |
|---|---|---|
| HTTP/API | `server.py` | Routing, codici HTTP, limiti input, transazioni immediate, rate limit, idempotenza, gestione errori |
| Autenticazione | `auth_v09.py`, `admin_users.py` | Password scrypt, sessioni revocabili, ruoli ADMIN/MANAGER/ANALYST, CSRF, login e CLI |
| ACL/ownership | `security_v091.py`, `scope_review.py` | Scope portafoglio, regole temporali, quarantena legacy, quattro occhi, approvazioni |
| Economia | `accounting_v04.py`, `workspace.py`, `identity_v092.py` | Fatture, righe, allocazioni, identità Unicode, verifica e riconciliazione |
| FM | `workspace.py`, `metering_v04.py` | Asset, contratti, controlli, superfici SIA416_GF documentate, contatori e periodi non sovrapposti |
| Analisi | `analysis_v08.py` | Coorte al 31 dicembre, totalizzazioni solo complete, provenienza, annualità, contatori operativi |
| GIS | `geo_v07.py`, `geo_api_v07.py` | GeoPackage RO, EPSG:2056, bbox, EGID, GRID/BUILDINGS, layer federali, timeout/rate limit |
| Import/controllo | `import_fm_csv.py`, `import_rea.py`, `quality_audit.py`, `verify_sources.py`, `backup_db.py` | Import transazionali, dry-run, controllo qualità, origine, hash, backup SQLite |
| Web | `static/geo.js`, `static/workspace.js`, `static/auth.js` | MapLibre, cambio contesto, risposte fuori ordine, CSV coerente, fallback senza WebGL |
| Schemi | `schema*.sql` | Vincoli, indici, centesimi, FK, idempotenza, eventi di audit e revisioni |

**Dati da preservare:** GeoPackage con **197'857 edifici** e CRS **EPSG:2056** (hash dichiarato dal rapporto v0.9.3: `463df697c87552ed6bb1e8a5e4f0aceea6431be6cb58d1f3e778c93500cb71d8`; riverificare prima del cutover). Il rapporto v0.9.3 documenta **71/71 test Python** e **3/3 scenari browser DOM simulati**, non un collaudo WebGL live.

## 3. Architettura di destinazione

```text
SwissFm.sln
├── src/
│   ├── SwissFm.Api/                 ASP.NET Core 10; REST, middleware, OpenAPI
│   ├── SwissFm.Domain/              Entità, value object, invarianti puri
│   ├── SwissFm.Application/         Casi d'uso, ACL, contabilità, orchestrazione
│   ├── SwissFm.Infrastructure/      SQLite, repository, transazioni, backup
│   ├── SwissFm.Geo/                 GeoPackage RO, ricerca, viewport, CRS
│   ├── SwissFm.Integrations/        Connettori REA/GeoAdmin/UFE/UFAM
│   └── SwissFm.Web/                 Asset statici compilati da TypeScript/Vite
├── web/                             MapLibre GL JS, TypeScript, UI e test browser
├── tests/
│   ├── SwissFm.UnitTests/
│   ├── SwissFm.IntegrationTests/
│   ├── SwissFm.SecurityTests/
│   ├── SwissFm.ContractsTests/
│   └── SwissFm.GeoTests/
├── migrations/                      Migrazioni SQLite esplicite, reversibilità
├── fixtures/                        Dataset sintetici e golden master non sensibili
└── tools/                           Import, diagnostica, backup e migrazione
```

**Tecnologie:** .NET 10 LTS (C# 14), ASP.NET Core/Kestrel, `Microsoft.Data.Sqlite` per le scritture finanziarie sensibili, EF Core solo dove apporta valore senza nascondere transazioni e query SQL critiche; NetTopologySuite per geometrie quando adatto. Per il GeoPackage inizialmente usare query read-only sulle coordinate presenti; non imporre SpatiaLite dove non necessario. MapLibre via npm con build locale, worker e CSS inclusi; nessuna CDN runtime. OpenAPI come contratto documentato delle API.

**Regola GIS:** dati ufficiali nel CRS originario (LV95, EPSG:2056); GeoJSON in WGS84 EPSG:4326 soltanto per visualizzazione. Trasformazioni misurate su punti di riferimento e confrontate con `pyproj/PROJ` della baseline; non assumere che la sola etichetta SRID produca una trasformazione. Per geometrie future o precisione metrica elevata valutare una pipeline PROJ approvata; non considerare MapLibre uno strumento di misurazione catastale.

**Scelta database:** database gestionale SQLite locale (controlli ACID e backup); GeoPackage con URI in sola lettura. Evitare `ATTACH` scrivibili del GeoPackage. PostgreSQL/PostGIS è un'eventuale evoluzione **successiva** soltanto se concurrency, utenza remota o dati territoriali lo richiedono.

## 4. Roadmap a fasi con gate obbligatori

### Fase M0 — Baseline e contratto di compatibilità

**Obiettivo:** impedire regressioni durante il porting.

- Archiviare codice Python v0.9.3, schema e hash del GeoPackage; creare copia del DB gestionale, mai lavorare sull'originale.
- Inventariare endpoint, payload, codici HTTP, nullable, tipi e valori enum; generare esempi di contratto su **dataset sintetici**, non su dati privati.
- Definire golden master per: fatture a più righe, note di credito, IVA, idempotenza, duplicati Unicode, quarantena, coorti, SIGILLI annuali, consumi sovrapposti, accesso negato, trasformazioni LV95/WGS84, dashboard e CSV.
- Test di carico di riferimento con dataset 197'857 edifici; segnare hardware, durata, percentili e setup, senza usare misure isolate come SLA universale.
- Definire schema versionato `schema_version`, migrazioni avanti, rollback di prova, hash, log e report prima/dopo.

**Gate M0:** contratti di API congelati e riproducibili; scenario negativo per ciascuna delle sei vulnerabilità A-01…A-06 e dei rilievi medi corretti in v0.9.3.

### Fase M1 — Fondamenta C# / SQLite / CI

**Obiettivo:** nuovo backend avviabile senza toccare dati di business.

- Creare solution .NET 10, progetti modulari, dependency injection, health endpoint, OpenAPI, logging strutturato e configurazione per ambiente.
- Fissare SDK in `global.json`, versioni NuGet in gestione centralizzata e lockfile; scansioni dipendenze e build riproducibile.
- Collegare gestionale SQLite e GeoPackage RO. Inizializzazione `foreign_keys=ON`, busy timeout, WAL appropriato nel solo DB gestionale; migrazioni idempotenti su copia.
- Implementare `IClock` per test temporali; tipi `DateOnly`, `DateTimeOffset` UTC e centesimi `long`; DTO che distinguono `null` da `0`.
- Per operazioni critiche usare `Microsoft.Data.Sqlite` con transazioni non differite, verificando effettivamente l'equivalenza con `BEGIN IMMEDIATE`; retry bounded su lock e rollback dell'intera operazione.

**Gate M1:** un server C# risponde, legge la vista degli edifici senza modificarla, non espone API gestionali non protette e ripristina un backup di prova.

### Fase M2 — Identità, autorizzazioni e sicurezza

**Obiettivo:** stessa o maggiore protezione della v0.9.3 prima di accettare scritture.

- Portare account/ruoli, sessioni revocabili, CSRF, controlli Host/Origin, cookie protetti, rate limit per utente/IP, logging, policy ACL sul portafoglio e risorsa.
- **Compatibilità password:** gli hash `scrypt` già esistenti non sono direttamente verificabili dal password hasher standard di ASP.NET Core Identity. Implementare un verificatore legacy isolato e migrare l'hash solo dopo login riuscito, **oppure** reset obbligatorio delle password; non convertire l'hash matematicamente senza password. Invalidare tutte le sessioni al cutover.
- Tenere la stessa identità `user_id` dove vincoli e journal lo richiedono; script amministrativo autenticato/auditabile per grant/revoke/disable/reset.
- Mantenere la quarantena fail-closed dei record senza scope: nessuna adozione automatica per EGID.
- Usare policy di autorizzazione lato server per ogni endpoint; test che condividere un EGID **non** concede accesso a fatture e componenti altrui.

**Gate M2:** test di accesso negato, permessi scaduti/revocati, CSRF, account disabilitato, burst login, quattro occhi; nessun endpoint privato accessibile senza controllo coerente.

### Fase M3 — Contabilità e riconciliazione

**Obiettivo:** portare per prime le funzioni a maggior impatto economico.

- Migrare `fm_documents`, `fm_document_lines`, `fm_cost_allocations`, classificazione OPEX/CAPEX/FINANCING/OTHER, IVA documentata, note di credito, approvazioni e libro mastro.
- Preservare valore di `supplier_key` e `reference_key` canonicalizzati (Unicode NFKC + casefold secondo logica testata); esplicitare versione dell'algoritmo e migrazione conflitti. **Non** usare la semplice `ToLower()` come equivalente automatico di Python `casefold()`.
- Invarianti: somma delle righe = testata, somma delle allocazioni = righe, arrotondamenti e segni, nessun doppio documento e nessuna approvazione del creatore.
- Single-owner: righe ripartibili fra edifici **dello stesso portafoglio**; quelle tra portafogli diversi devono essere negate prima di qualunque commit. Modello cross-portafoglio rimandato a decisione architetturale autonoma.
- Import CSV: `dry-run` e commit con attore, portfolio, evidence, scoping e journal atomici; idempotenza su hash file/documenti.
- Implementare chiusura annuale e sigillo SHA-256 con **serializzazione byte-per-byte compatibile**, se le chiusure storiche devono essere validate in C#. Non ricreare sigilli con payload diverso senza una migrazione firmata e verificata.

**Gate M3:** import→visibilità→secondo revisore→reconciliation→totale identico; **zero differenze al centesimo** su fixture di confronto; sigilli storici verificabili e operazioni concorrenti senza duplicazione.

### Fase M4 — Facility Management e analisi strategica

**Obiettivo:** completare le operazioni private a parità di definizioni.

- Migrare edifici gestiti, portafogli, membership con date, superfici verificate `SIA416_GF`, contratti, asset, controlli e letture di contatori.
- Impedire intervalli sovrapposti per consumi e superfici con blocchi transazionali + controllo server/DB; gestire chiusure e correzioni documentate senza cancellare lo storico.
- Portare dashboard `PORTFOLIO`, coorte al 31 dicembre, filtro TI/CH, costo annuo OPEX, totale completo solo se tutti gli edifici riconciliati, CHF/m² solo con tutte le GF verificate.
- Distinguere **inventario corrente** da **ricostruzione storica** e costi effettivi da benchmark federali; `NULL != 0` in JSON, UI, export.
- Paginazione stabile di asset/contratti/controlli/documenti, metadati `total/returned/has_more`, export con snapshot immutabile dei filtri.

**Gate M4:** stessa coorte, numero edifici, stato di completezza, importi e denominatori del riferimento Python; i dati mancanti impediscono KPI completi e non diventano automaticamente zero.

### Fase M5 — Geografia e servizi federali

**Obiettivo:** sostituire il server geografico mantenendo la precisione e la provenienza.

- Implementare ricerca EGID, lookup edificio, Comuni, viewport, selezione edificio e `GeoJSON FeatureCollection` sullo stesso GPKG read-only.
- Bbox WGS84 validata e trasformata in LV95; controlli su lunghezza EGID e coordinate finite; evitare SQL non parametrizzato con input esterni.
- Preservare la regola attuale: se il viewport contiene più oggetti del limite, **aggregare l'intera popolazione coperta**, non mostrare i primi N come campione apparentemente completo. Documentare se `GRID` è troncato e non usare l'aggregazione per conti finanziari.
- Connettori puntuali alle fonti GeoAdmin/REA, UFE, UFAM, sfondi swisstopo; rate limit, timeout, validazione EGID esatta, taglia massima della risposta, cache con TTL e limite di dimensione.
- Catalogo fonti con URL, chiave, tipo (registro/modello/contesto), data di riferimento, provenienza, verifica licenze e restrizioni API; non inferire costi effettivi dai dataset federali.
- Per sincronizzazioni massive usare dataset/API bulk ufficiali (non loop di `identify`), con pipeline versionata separata dalla risposta HTTP.

**Gate M5:** hash GeoPackage invariato, 197'857 edifici attesi nel file di riferimento, EGID senza duplicazioni sul dataset caricato, trasformazioni confrontate con punti campione, regressioni bbox/viewports, errori upstream correttamente classificati.

### Fase M6 — MapLibre e TypeScript

**Obiettivo:** una sola UI, servita da ASP.NET Core, senza CDN runtime.

- Migrare `static/*.js` a moduli TypeScript piccoli (auth, map, workspace, charts/CSV) **senza** sostituire MapLibre né creare una seconda dashboard.
- Bundler locale (es. Vite), MapLibre npm con CSS/worker inclusi, file lock e checksum, CSP compatibile con worker/WebGL, cache degli asset versionata.
- Conservare ricerca, filtri, cambio cartografia swisstopo, livelli UFE/UFAM, pannello edificio, strategico e gestionale.
- Sequenza richieste, snapshot immutabile, abort delle chiamate obsolete e disabilitazione export mentre i filtri cambiano; idempotency key stabile sui retry, blocco doppio submit.
- Fallback accessibile senza WebGL e gestione errori stili/layer; non impedire uso di tabelle e contabilità se fallisce la mappa.
- Eseguire Playwright/Chromium/Firefox/Edge su **server locale reale**, WebGL disponibile, rete federale reale o mocks dichiarati; provare perdita rete e logout fallito.

**Gate M6:** nessuna attribuzione di dati al portafoglio/anno errato, esportazioni coerenti, mappa funzionante e fallback senza WebGL; zero CDN runtime inattese.

### Fase M7 — Migrazione, sicurezza e rilascio pilota

**Obiettivo:** dismettere il server Python senza perdere dati o controlli.

- Procedura di backup verificato → copia → verifica integrità → migrazioni additive → confronto pre/post → collaudo rollback → cutover.
- Conservare `sqlite` originali e snapshot firmati; migrazione di account/scope/audit con report delle quarantene; nessuna conversione muta dei dati legacy.
- Disattivare tutte le sessioni Python; passare le richieste al nuovo ASP.NET Core solo dopo test su ambiente Windows di destinazione.
- Self-contained publish per Windows se opportuno, firma del pacchetto/manifest hash, dipendenze native note, ACL NTFS, cifratura disco per protezione at-rest e backup protetti.
- Audit di sicurezza indipendente, scansione dipendenze, test di autorizzazione diretti, verifica TLS solo se la distribuzione oltre localhost viene successivamente autorizzata.
- Test con il GeoPackage reale, dati **gestionali sintetici o debitamente autorizzati**, browser e fonti federali online; conservare evidenze del risultato.
- Piano di rollback provato, monitoraggio log, aggiornamento .NET patch e manuale d'installazione.

**Gate M7:** verbale di accettazione firmabile con test/API comparativi, riconciliazioni uguali, sicurezza verificata, backup/ripristino riuscito, geo/UI collaudati, pen test eseguito e rischi residui approvati. Solo qui si parla di **v1.0 pilota**.

## 5. Matrice «vecchio → nuovo» e ordine delle dipendenze

| Sequenza | Python v0.9.3 | C# futuro | Contratto di confronto |
|---|---|---|---|
| 1 | `server.py` + `schema*.sql` | `Api`, `Infrastructure` | Status code, DTO, schema, migrazioni, transazioni |
| 2 | `auth_v09.py`, `security_v091.py` | `Application.Security` | ACL, sessioni revocate, CSRF, ruoli e ownership |
| 3 | `accounting_v04.py`, `identity_v092.py`, `import_fm_csv.py` | `Application.Accounting` | CHF centesimi, VAT, canonicalizzazione, 4 occhi, sigilli |
| 4 | `workspace.py`, `metering_v04.py` | `Application.FacilityManagement` | Membership, contratti, asset, periodi, evidenze |
| 5 | `analysis_v08.py`, `quality_audit.py` | `Application.Analytics`, `Diagnostics` | Coorti, NULL/0, KPI verificati, anomalie |
| 6 | `geo_v07.py`, `geo_api_v07.py`, `verify_sources.py` | `Geo`, `Integrations` | EGID, LV95/WGS84, viewport, provenance |
| 7 | `static/*.js`, `static/*.html` | `web/` TypeScript + MapLibre | UI, filtri, race, export, WebGL fallback |
| 8 | `backup_db.py`, `admin_users.py`, `scope_review.py` | `tools/`, CLI C# | Backup, revoca, audit trail, quarantena |

## 6. Test di equivalenza e controlli obbligatori

**Piramide minima di test:**

- **Unit:** money/value objects, `decimal↔rappen`, intervalli, data di competenza, Unicode, firme, policy di completezza, conversione CRS.
- **Integration SQLite:** vincoli e FK, uniqueness, `BEGIN IMMEDIATE`, contatori sovrapposti, race ACL, idempotenza e sigilli annuali. Usare **file SQLite reali**, non soltanto provider in memoria.
- **Contratti HTTP:** stessi request/response JSON, status code e nulla/zero; cambio pagina; errori e input malevoli; endpoint legacy intenzionalmente negati.
- **Security:** sessioni e CSRF, diversi portafogli condividono un EGID, revoche temporali, autorizzazioni prima del commit, 4 occhi, dati legacy in quarantena.
- **GIS:** punti di riferimento LV95↔WGS84, limiti bbox, popolazione per Comune, ricerca EGID, cluster GRID e completezza/limiti dichiarati.
- **E2E browser:** avvio mappa, WebGL reale e assente, filtri rapidi, rete interrotta, import visibile solo a proprietario, export coerente, doppio submit, logout fallito.
- **Golden master:** dataset di prova identico portato in Python e C#, confronto per **codice HTTP, schema JSON, classificazione, somme e stati**; le stringhe errore possono avere un vocabolario nuovo solo con decisione documentata.

**Non trattare 71/71 come target sufficiente:** un sistema C# può superare un numero maggiore o minore di test e comunque essere sbagliato. La metrica utile è **copertura degli invarianti e degli scenari di regressione**, con zero differenze monetarie e nessuna violazione di ACL.

## 7. Principali rischi della conversione

| Rischio | Gravità | Mitigazione |
|---|---|---|
| Password scrypt non compatibili con hash .NET nativi | Alta | Adapter legacy e rehash su login, oppure reset forzato; invalidare sessioni |
| Sigilli SHA-256 diversi per ordinamento/JSON/Unicode | Critica funzionale | Serializer canonico documentato; golden vector byte-per-byte e migrazione versionata |
| SQLite `BEGIN DEFERRED` invece di lock immediato | Alta | API di transazione `deferred:false` o SQL controllato; test concorrenti reali |
| Unicode `ToLower()` ≠ Python `casefold()` | Alta | Normalizzazione UTF-8 versionata, fixture non ASCII, unique index canonico |
| Cambi involontari di data/anno/coorte | Alta | `DateOnly`, `IClock`, competenza esplicita e test boundary 31/12 |
| EF/ORM altera join o restituisce 0 per NULL | Alta | SQL controllato sui KPI, confronto su fixture, repository tipizzati nullable |
| ProjNet trasformazioni non equivalenti a PROJ/pyproj | Media/Alta | Test punti noti, pipeline selezionata e tolleranza per uso cartografico |
| Portafogli e building EGID interpretati come stesso scope | Critica sicurezza | Tenancy sulle risorse, test cross-portfolio |
| MapLibre browser CDN e CSP | Alta | npm bundle locale, worker CSP e test reali |
| Migrazione DB non reversibile o con legacy quarantena dispersa | Alta | Backup consistente, report pre/post, modalità dry-run, rollback provato |
| Nuove librerie native GIS complicano l'installer Windows | Media | Minimizzare dipendenze native all'inizio; pacchetto/firma/checksum |

## 8. Criteri per tag di release

| Tag | Può essere distribuita? | Criterio minimo |
|---|---|---|
| `net-preview.1` | Solo sviluppo | API + database RO + CI + contratti congelati |
| `net-preview.2` | Solo sviluppo | Security/ACL e sessioni validate contro la baseline |
| `net-preview.3` | Ambiente test | Contabilità e import con totale identico al centesimo |
| `net-preview.4` | Ambiente test | FM/portafogli e KPI coerenti |
| `net-preview.5` | Ambiente test | GIS e servizi federali verificati nel perimetro possibile |
| `net-rc.1` | Pilota controllato | MapLibre completo + E2E + migrazione verificata |
| `1.0.0` | Solo dopo gate finale | Audit sicurezza, backup/restore, UAT, prova su Windows, rischi accettati |

**La roadmap non attribuisce automaticamente una data di pubblicazione:** serve misurare lo sforzo delle fasi con backlog e test, senza compromettere integrità contabile e ACL per rispettare una scadenza.

## 9. Checklist iniziale operativa

- [ ] Creare branch di migrazione e tag immutabile della v0.9.3.
- [ ] Registrare hash del sorgente, GeoPackage, schema e fixtures.
- [ ] Creare `SwissFm.sln` .NET 10 e il progetto test C#.
- [ ] Pubblicare OpenAPI con esempi e codici status attuali.
- [ ] Generare fixture golden master solo con dati sintetici.
- [ ] Scrivere test `null≠zero`, `CHF↔rappen`, Unicode e signature canoniche.
- [ ] Collegare il GeoPackage in sola lettura con test zero-write.
- [ ] Implementare il transaction boundary **prima** di migrare qualsiasi endpoint POST.
- [ ] Integrare isolamento portafoglio e sessioni.
- [ ] Portare un flusso completo import→verifica→riconciliazione senza differenze.
- [ ] Solo dopo, sostituire le API Python una alla volta e aggiornare la UI.

## 10. Riferimenti

### Riferimenti del progetto, letti direttamente

- Archivio `SwissFM_Geo_v0.9.3_SOLO_CODICE.zip`: `README.md`, `COLLAUDO_V093.md`, `SECURITY_V093.md`, `schema*.sql`, sorgenti applicativi.
- GeoPackage `gestionale_fm_ticino.gpkg`, mantenuto come riferimento geografico e non come database contabile privato.

### Riferimenti esterni, consultati al 14 novembre 2026

- Microsoft, [.NET support policy](https://dotnet.microsoft.com/en-us/platform/support/policy): .NET 10 LTS, supportato fino a novembre 2028.
- Microsoft, [Transactions — Microsoft.Data.Sqlite](https://learn.microsoft.com/en-us/dotnet/standard/data/sqlite/transactions): semantica delle transazioni e lock SQLite.
- Microsoft, [Rate limiting middleware in ASP.NET Core](https://learn.microsoft.com/en-us/aspnet/core/performance/rate-limit?view=aspnetcore-10.0): policy e limiti delle richieste.
- Microsoft, [Spatial Data — EF Core / NetTopologySuite](https://learn.microsoft.com/en-us/ef/core/modeling/spatial): supporto delle geometrie e avvertenze sulle trasformazioni.
- MapLibre, [MapLibre GL JS documentation](https://maplibre.org/maplibre-gl-js/docs/): installazione npm, ESM, worker e CSP.

---

**Decisione finale proposta:** non riscrivere tutto in un colpo. Creare prima la base .NET e la suite di equivalenza, migrare sicurezza e contabilità, poi FM/GIS e infine cambiare il server dietro la stessa interfaccia MapLibre. L'obiettivo è un **SwissFM Geo più mantenibile e sicuro senza perdere alcuna capacità o dato reale della v0.9.3**.
