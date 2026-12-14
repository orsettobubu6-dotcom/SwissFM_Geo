# Baseline v0.4.43 (fase A)

Pacchetto: `${HOME_SVILUPPO}/swissfm/rel0443/SwissFM_Geo_v0.4.43_SORGENTI.zip`, SHA-256 `66f765874035cb08ca60249ee6ab78c108d8f28f8c148f60169b6ddcacf29823`.
Cartella baseline del coordinatore: `g00_20261206_144049_yKE7pW`. Dove un dato non e' stato verificato qui lo dico: non e' stato ricostruito a memoria.

## 1-3. Integrita' del pacchetto e hash

- CRC-32: tutti i 604 file validi (`python3 tools/verifica_pacchetto.py <zip> --versione 0.4.43`).
- Manifest `SwissFM_Geo_v0.4.43/MANIFEST_V0443.txt`: 603 file elencati, SHA-256 di tutti uguali. Esito: pacchetto verificato.
- Hash sorgente del pacchetto (righe del manifest, senza il manifest): `ef6df3ac9d36c8ea2b7b719dced8f8b9135a224beae7c187223ca16bae8cf2e9`.
- Hash di valutazione dell'albero (regola di `manifest_sorgente.scan`, senza `*.sqlite*`, `.pyc`, `bin/obj/node_modules/.git/dist/__pycache__`, file generati e manifest della versione corrente): **baseline hash** `8ff436be1a15d75a453430487f3f6a532360ef3430a28237b5c2e2e1feabe05a` (`tree.hash` della baseline). L'evidenza `pacchetto.json` porta `41c4532c...`: e' di un albero diverso, quindi i gate la marcano INVALIDATED (corretto).

## 4. Inventario (dal listato dello zip, 604 file)

| Area | File | Tipi |
|---|---|---|
| src/SwissFm.Analisi | 22 | 21 cs, 1 csproj |
| src/SwissFm.Api | 6 | 4 cs, csproj, json |
| src/SwissFm.Application | 18 | 17 cs |
| src/SwissFm.Collector | 46 | 30 cs, 8 js, 6 css, html |
| src/SwissFm.Domain | 4 | 2 cs |
| src/SwissFm.Geo | 8 | 7 cs |
| src/SwissFm.Infrastructure | 3 | 2 cs |
| tests/SwissFm.ContractChecks | 38 | 37 cs |
| tools | 113 | 42 py, 53 mjs, 11 ps1, 3 sh |
| web | 72 | 59 ts, 9 css |
| docs | 93 | 88 md |
| db | 17 | sql |
| fixtures | 10 | json, csv, sqlite (+wal, shm) |
| packaging | 11 | cmd, txt |
| .claude, .scratch, .github, .config, baseline, radice | resto | note, workflow, props, sln |

Osservazione: lo zip contiene `.claude/` (81 file) e `.scratch/` (38 file): materiale di lavoro non di prodotto, nel pacchetto sorgenti. Non verificato se voluto.

## 5. Dipendenze

Dirette (da `Directory.Packages.props` e csproj): `Microsoft.Data.Sqlite` e `SQLitePCLRaw.bundle_e_sqlite3` (Infrastructure), `MQTTnet` (Api, Collector). Transitive: `SQLitePCLRaw.lib.e_sqlite3`, `SQLitePCLRaw.provider.e_sqlite3`, versione 2.1.14 (da `dotnet list package --include-transitive`, log nello step di restore). Python: `pyproj` solo per `tools/ensure_fixture.py` (`requirements-fixture.txt`). Node: Playwright/Chrome per i test `browser_*` e `test_*.mjs` (versione non registrata dalla baseline).

## 6. Struttura .NET

Soluzione `SwissFm.sln`, target `net10.0`, LangVersion 14. Progetti: Domain, Infrastructure, Application, Geo, Api, Analisi, Collector, e `tests/SwissFm.ContractChecks`, che e' un **eseguibile** (non un progetto `dotnet test`): `dotnet run -c Release --no-build --project tests/SwissFm.ContractChecks`.
Difetto di versione PRE-ESISTENTE: `Directory.Build.props` dice `VersionPrefix 0.4.34` nel pacchetto 0.4.43; la versione reale e' impostata nei csproj di Collector/Analisi (nell'albero corrente 0.4.43.1). Tre posti da tenere allineati.

## 7. Migrazioni SQLite e schema

- Nessun `PRAGMA user_version` in tutto il codice: la versione di schema non e' dichiarata dal database.
- `db/*.sql` (17 file) per Geo/gestionale; Geo: `SchemaStatus` / `UpgradeToCurrentOnCopy` in `src/SwissFm.Infrastructure/Database.cs` (migra su copia).
- Collector: DDL in linea in `src/SwissFm.Collector/Archivio/Archivio.cs` (righe ~86-125 creazione, ~160-196 evoluzione con `ALTER TABLE ADD COLUMN` per `motivo`, `ora_fonte`, `archivio_id`). Modalita' WAL.

## 8. Suite di test (nome, tipo, come, porte/browser/radice)

| Suite | Tipo | Come | Note |
|---|---|---|---|
| build Debug/Release `-warnaserror` | build | `dotnet build SwissFm.sln -c <cfg> -warnaserror` | Linux; Windows NON eseguito |
| ContractChecks | esegue controlli | vedi sopra | 404 passati, 0 falliti, 20 saltati |
| `inventario_skip.py` | strumento | su `contract.txt` | exit 1 se saltati critici |
| `test_fm_v030_sql`, `test_telemetry_v031_sql`, `test_alarm_energy_v033_sql` | SQL | `python3 tools/<f>.py` | PASS |
| `test_base_v0443` 122, `test_correzioni_v0443` 168, `test_verdetto_v0442` 59, `test_collegare_v0441` 145, `test_grafici_v0440` 165, `test_analisi_v0439` 110, `test_uso_v0438` 159, `test_correzioni_v0437` 11, `test_uso_v0436` 96, `test_uso_v0435` 133, `test_correzioni_v0434` 74, `test_analisi_v0433` 204, `test_analisi_v0432` 134, `test_raccoglitore_v0431` 111 | Python (Collector) | `python3 tools/<t>.py <copia pulita> <lavoro>` | avviano il Collector su porte locali: mai due insieme |
| `test_geo_ripristino_v0443` | Python | idem | 13/13, archivio ripristinato |
| `browser_*_v04xx.mjs` (9 in baseline) | browser | `node tools/<t>.mjs`, `SWISSFM_SHOTS`, `SWISSFM_WORK` | Chrome, porte locali |
| Smoke Linux | smoke | `bash tools/smoke_collector_linux.sh` | sul file pubblicato |
| `test_api_security_v0443` | Python | porta 8765 | NOT_RUN in baseline |
| `test_filters_sql_v018` | Python | richiede GeoPackage | NOT_RUN |
| Smoke Windows | PowerShell | `tools/smoke_*_windows.ps1` | NOT_RUN |
Conteggi in `evidence/regression_checks.json`.

## 9. Saltati

20 controlli ContractChecks, tutti per GeoPackage assente: elenco e classificazione in `docs/INVENTARIO_SKIP_V04431.md`.

## 10. Errori PRE-ESISTENTI noti

- **PRE-ESISTENTE** `test_analisi_v0433`: 203/204, un test fallisce nella corsa della baseline (corsa a cavallo dell'ora, gia' registrata in `docs/VERIFICA_RACCOGLITORE_V0443.md`; ripetuta altrove 204/204, ma quella ripetizione non e' nella cartella della baseline). Il gate G00 resta FAIL su questa corsa.
- **PRE-ESISTENTE** `Directory.Build.props` con versione 0.4.34 (sopra).
- **PRE-ESISTENTE** salto parziale silenzioso in `Building dossier: bad and missing EGID rejected` (vedi inventario skip).
- Etichette R-1...R-4 citate dal compito: non ho i loro testi nei file letti; non le descrivo.

## 11. Dipendenze dal tempo

Ora UTC e locale usate in 50 punti di `src/` (`DateTime.Now/UtcNow`); il Collector ha un orologio sostituibile solo dai test (`StatoCollegamento.cs:21`), `ContractService.cs:515` segue l'orologio del servizio. I test che attraversano il limite d'ora (`test_analisi_v0433`) sono instabili vicino a hh:00.

## 12. Punti di concorrenza

- `src/SwissFm.Collector/Archivio/BloccoArchivio.cs:30`: file di blocco `FileShare.None` (un solo Collector per archivio).
- `src/SwissFm.Collector/Archivio/Copia.cs:155`: copia con `FileShare.None`.
- `src/SwissFm.Collector/Acquisizione/Servizi.cs:18,201-206`: coda volatile `MaxPending=10000`; oltre, la lettura e' PERSA (`status.Persa()`); stessa logica in `src/SwissFm.Api/LiveTelemetryHostedService.cs:14,56-61`.
- `src/SwissFm.Collector/Presentazione/LimiteAnalisi.cs:13`: `SemaphoreSlim` sulle analisi.
- `src/SwissFm.Api/Program.cs:412`: `SemaphoreSlim(3,3)` per il login.
- `src/SwissFm.Geo/GeoSearchService.cs:67` e `src/SwissFm.Analisi/SensoriFinti.cs:206`: `lock` su costruzione/cache.

## 13. Windows / Linux

La baseline e' solo Linux. Windows (build, smoke `.ps1`, percorsi, `FileShare`) NON e' stato eseguito: `build_windows.json` e' NOT_RUN. G00 richiede entrambe le piattaforme.

## 14. Fixture congelate (SHA-256, dallo zip)

```
cda11090aa92465cf45ae2cd9529837f0c6ac294c7deef5cf4b7eccb7921aec7  management_synthetic_2025.sqlite
e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855  management_synthetic_2025.sqlite-wal  (vuoto)
fd4c9fda9cd3f9ae7c962b0ddf37232294d55580e1aa165aa06129b8549389eb  management_synthetic_2025.sqlite-shm
865244e29dd56885a3d08797d8a2354d1680716c855a6280cfe5e8ba2d83bbff  cea_demand_esempio.csv
f43190d41eccf2f2a016df2f57a60a9a25cd74280b581c2e66bdb2af9572eecb  ledger_golden_expected.json
461414140ed9ff8e6d1d5de54e4d76006d15f7fe3a6648081e574ddb2d444f5f  map-mock-v0420.json
c2e6f41c5ca3b431dfe87ffe4785132e277a73d16a9a076e73e883f77d5e9fdb  portfolio_golden_python.json
e7cbfa5e880b6b2f905b3f0243cecbfd181277f8a5c4043e14d10c7c84cb7169  quality_precheck.json
d055f1345ecd35ada636112079a737187710f54bab2ea4413e42a800c945b315  telemetry_csv_template.csv
67461689aa206e4dd7dadd9eb81195f36372e98ecc407f9de2076fc1ad083002  unicode_casefold_golden.json
```

I tre file `*.sqlite*` sono esclusi dall'hash di valutazione perche' SQLite li modifica anche in sola lettura; si controllano da soli con questi hash.

## 15. Ripristino dal pacchetto

```
D=$(mktemp -d)                       # cartella nuova e vuota
unzip -q SwissFM_Geo_v0.4.43_SORGENTI.zip -d "$D"
python3 -I tools/verifica_pacchetto.py SwissFM_Geo_v0.4.43_SORGENTI.zip --versione 0.4.43
python3 -I tools/manifest_sorgente.py "$D/SwissFM_Geo_v0.4.43" --verifica MANIFEST_V0443.txt
#   atteso: solo i 3 file fixture *.sqlite* risultano MANCANTI/diversi (esclusi dall'hash)
cd "$D/SwissFM_Geo_v0.4.43" && dotnet restore && dotnet build SwissFm.sln -c Release -warnaserror
python3 tools/ensure_fixture.py      # richiede pyproj (requirements-fixture.txt)
```
Non eseguire in un albero condiviso: il build scrive `bin/` e `obj/`.
