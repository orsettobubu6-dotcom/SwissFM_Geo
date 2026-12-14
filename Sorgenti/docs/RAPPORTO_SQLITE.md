# Rapporto SQLite - v0.4.43.1 (fase E)

Disegno: `docs/designs/analisi-telemetria.md`, sezione 26.4.

## Comandi
```
SWISSFM_CHECK_FILTER="DB-" dotnet run -c Release --no-build --project tests/SwissFm.ContractChecks
python3 tools/test_sqlite_v04431.py <radice> <cartella vuota>   # processi veri, porte 18766 e 18885: 33 superati, 0 falliti, 1 NOT_RUN
```

## Causa vera di R-2
`Microsoft.Data.Sqlite` riapplica il timeout di attesa a ogni comando dal valore `DefaultTimeout` (30 secondi di base). La sonda sul blocco si fermava 30 s e il secondo programma sembrava avviato. Ora `DefaultTimeout=1` in `BloccoArchivio` e `Math.Max(1, ceil(busyMs/1000))` in `Copia.Open`: il secondo programma esce con 4 in meno di 15 s.

## Prove in-process (ContractChecks)
| ID | Prova (nome) | Esito |
|---|---|---|
| DB-001 | `CONTRACT v0.4.43.1 DB-001 ...` in `tests/SwissFm.ContractChecks/V04431Checks3.cs` | PASS |
| DB-002 | `CONTRACT v0.4.43.1 DB-002 ...` in `tests/SwissFm.ContractChecks/V04431Checks3.cs` | PASS |
| DB-006 | `CONTRACT v0.4.43.1 DB-006 ...` in `tests/SwissFm.ContractChecks/V04431Checks3.cs` | PASS |
| DB-007 | `CONTRACT v0.4.43.1 DB-007 ...` in `tests/SwissFm.ContractChecks/V04431Checks3.cs` | PASS |
| DB-010 | `CONTRACT v0.4.43.1 DB-010 ...` in `tests/SwissFm.ContractChecks/V04431Checks3.cs` | PASS |
| DB-011 | `CONTRACT v0.4.43.1 DB-011 ...` in `tests/SwissFm.ContractChecks/V04431Checks3.cs` | PASS |
| DB-012 | `CONTRACT v0.4.43.1 DB-012 ...` in `tests/SwissFm.ContractChecks/V04431Checks3.cs` | PASS |
| DB-013 | `CONTRACT v0.4.43.1 DB-013 ...` in `tests/SwissFm.ContractChecks/V04431Checks3.cs` | PASS |
| DB-014 | `CONTRACT v0.4.43.1 DB-014 ...` in `tests/SwissFm.ContractChecks/V04431Checks3.cs` | PASS |
| DB-015 | `CONTRACT v0.4.43.1 DB-015 ...` in `tests/SwissFm.ContractChecks/V04431Checks3.cs` | PASS |
| DB-016 | `CONTRACT v0.4.43.1 DB-016 ...` in `tests/SwissFm.ContractChecks/V04431Checks3.cs` | PASS |
| DB-017 | `CONTRACT v0.4.43.1 DB-017 ...` in `tests/SwissFm.ContractChecks/V04431Checks3.cs` | PASS |
| DB-018 | `CONTRACT v0.4.43.1 DB-018 ...` in `tests/SwissFm.ContractChecks/V04431Checks3.cs` | PASS |
| DB-020 | `CONTRACT v0.4.43.1 DB-020 ...` in `tests/SwissFm.ContractChecks/V04431Checks3.cs` | PASS |
| R-1 | `CONTRACT v0.4.43.1 R-1 ...` in `V04431Checks3.cs` | PASS |

## Prove su processi veri (`tools/test_sqlite_v04431.py`)
| ID | Esito | Note |
|---|---|---|
| DB-003 due processi | PASS | il secondo esce con 4 e dice perche; il primo risponde e l'archivio e integro |
| DB-004 .lock residuo dopo kill -9 | PASS | il programma riparte, la riga confermata c'e |
| DB-005 .lock cancellato (con e senza configurazione) | PASS | uscita 4 in meno di 15 s (prima 30 s) |
| DB-006 processo esterno | PASS | lettore in WAL; transazione in DELETE: ripristino rifiutato con 4, archivio com'era |
| DB-007 database occupato | PASS | in-process e processo vero |
| DB-008 permessi insufficienti | PASS | eseguito come utente `nobody` con `setpriv` |
| DB-009 disco pieno | PASS | file system tmpfs montato dalla prova, grande 1.6 volte l'archivio |
| DB-019 NTFS | NOT_RUN | serve Windows |

## Limite dichiarato (expected-current)
Una connessione esterna aperta e ferma (senza transazione) su un archivio in modo DELETE non si vede dalla sonda `BEGIN EXCLUSIVE`: il ripristino riesce, il lettore resta sul file vecchio (provato).

## Non eseguito
DB-019 (NTFS) e tutto Windows.

## Nota sulle etichette R-1, R-2, R-4
In questo rapporto «R-1», «R-2» e «R-4» sono le tre riserve reali della v0.4.43 (archivio guasto con `-wal`; `.lock` cancellato e processo esterno in DELETE; pulizia con `$` invece di `\z`). Sono controllate in modo indipendente da `tools/test_riserve_v04431.py` sul programma vero (28 controlli: passano sulla build nuova, falliscono sui punti attesi sulla build 0.4.43). Resta aperto solo il lettore fermo su un archivio in DELETE (`RISCHI_RESIDUI.md`, RR-05).
