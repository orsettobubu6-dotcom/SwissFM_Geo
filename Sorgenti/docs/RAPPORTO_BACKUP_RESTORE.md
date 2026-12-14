# Rapporto copia di sicurezza e ripristino - v0.4.43.1 (fase E)

Disegno: `docs/designs/analisi-telemetria.md`, sezioni 26.4 e 26.5.

## Comandi
```
SWISSFM_CHECK_FILTER="v0.4.43" dotnet run -c Release --no-build --project tests/SwissFm.ContractChecks
python3 tools/test_sqlite_v04431.py <radice> <cartella vuota>
python3 tools/test_compat_v04431.py <radice> <cartella vuota>    # 43 superati: archivi e configurazioni 0.4.41, 0.4.42, 0.4.43 aperti dalla versione nuova
```

## Sequenza del ripristino (ogni passo e un punto di guasto provato in DB-013)
preimmagine, dopo-verifica, dopo-temporaneo, dopo-copia-vecchio, dopo-sospensione, dopo-spostamento, dopo-verifica-finale; per la copia: copia-dopo-backup e copia-prima-del-nome. Dopo la fase distruttiva un guasto riporta tutto allo stato di prima (archivio, `-wal`, `-shm`, `-journal`, file di servizio) e la frase lo dice; prima della fase distruttiva la frase e quella generica dell'errore del disco e lo stato e identico (confrontato).

## Prove
Elenco con i nomi in `docs/RAPPORTO_SQLITE.md` (DB-010 ... DB-018, DB-020, R-1). In breve: DB-010 copia con WAL attivo; DB-011 copia incompleta; DB-012 copia corrotta; DB-013 ripristino interrotto in ogni punto, con archivio sano e guasto con `-wal`/`-shm`; DB-014 ripristino di una versione precedente; DB-015 `sensori.json` con gli stessi byte; DB-016 conteggi per tabella; DB-017 hash logici dopo un VACUUM; DB-018 percorsi con spazi e Unicode; DB-020 file system Linux (maiuscole e minuscole distinte).

## Sicurezza dei file
Copie, riferimenti `.verifica.json`, preimmagini e `.guasto-` hanno modo 0600 su Linux; l'archivio ripristinato conserva il modo di quello sostituito, altrimenti 0600. `foreign_key_check` si aggiunge a `integrity_check`.

## Costo e limiti
La preimmagine raddoppia lo spazio provvisorio durante il ripristino. Il campo `version` dello schema nell'impronta e un'impronta di contenuto, non un numero progressivo. Un lettore fermo in modo DELETE non si vede (RAPPORTO_SQLITE.md).

## Raccoglitore e Geo dopo un ripristino
Trasferito a G02 (design 26.5). Comportamento attuale provato con GEO-1 ... GEO-5 in `tools/test_sqlite_v04431.py`: nuovo `archivio_id`; id riusati (il cursore 300 resta accettato); `da` filtra l'istante osservato; `UNIQUE(codice, osservata_utc)` rifiuta le correzioni con lo stesso istante; il raccoglitore serve tutti gli id; duplicati per chiave naturale se il cursore si azzera (deduplicazione in Geo: `tools/test_geo_ripristino_v0443.py`).

## Non eseguito
DB-019 (NTFS/Windows); archivi di molti GB; Windows in generale.
