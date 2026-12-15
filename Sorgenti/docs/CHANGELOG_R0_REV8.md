# SwissFM Geo 0.4.44.24 DEV · R0 REV8 — prima esecuzione su Windows

Base: R0 REV7 (impronta sorgenti `aa5745a4a1babe9ea08c37dfda13950673aa3199f9e56b7236cc23789831d660`). La versione applicativa resta 0.4.44.24 DEV. Nessun gate approvato. G00 e G02 restano aperti.

## Perché

La REV7 è stata compilata ed eseguita per la prima volta su Windows (runner GitHub `windows-2022`, prova di sviluppo: `QA/WINDOWS_REV7_CI.md` nella radice del kit). Build, pubblicazione e avvio di Geo e del Collector sono riusciti. Sei controlli di contratto su 545 fallivano solo su Windows.

## Correzione del prodotto

**Ripristino con l'archivio aperto da un altro programma (DB-006).** Una connessione aperta ma ferma su un archivio in modo DELETE non tiene blocchi SQLite. Su Windows il sistema rifiuta comunque la sostituzione del file: il ripristino partiva, falliva a metà con «Access to the path is denied» e rimetteva l'archivio com'era. Ora, solo su Windows, dopo aver preso il blocco e prima di toccare qualcosa il ripristino apre l'archivio in modo esclusivo e lo richiude. Se il sistema rifiuta, esce con codice 4 e la frase già esistente «Un altro processo ha ancora aperto l'archivio … Non è stato toccato nulla» (`Archivio/Copia.cs`, `ApertoDaAltri`).

Su Linux nulla cambia: l'apertura esclusiva non vede le connessioni SQLite e il limite del progetto 26.4.3 resta dichiarato.

## Correzioni dei controlli di contratto

Cinque difetti erano nei controlli, non nel prodotto. Su Linux le attese sono identiche a prima.

| Controllo | Difetto su Windows | Correzione |
|---|---|---|
| FM 0.3.6 `display_name` | cancellava file con connessioni ancora nel pool | `ClearAllPools()` prima della cancellazione |
| v0.4.43 SP-5, SP-6 | `File.ReadAllBytes` sull'archivio aperto da SQLite è rifiutato | lettura con `FileShare.ReadWrite` |
| v0.4.43 N-7 | il nome in maiuscole è lo stesso file di quello in minuscole | il nome in maiuscole si prova solo se i nomi distinguono le maiuscole |
| v0.4.35 unione | `sensori.json` è scritto con la fine riga del sistema (scelta voluta di `Testo`) | il confronto ignora la differenza CRLF/LF |
| v0.4.43.1 DB-006 (b) | dichiarava un limite che vale solo su Linux | su Windows pretende uscita 4, la frase, archivio intatto e nessun file lasciato |

**N-7, v0.4.35 e DB-006 (b) modificano asserzioni storiche**, cosa evitata nelle revisioni precedenti. Erano impossibili da soddisfare su Windows; su Linux non cambiano.

## Prove

- Linux, SDK 10.0.100: build Release `-warnaserror` 0 avvisi; ContractChecks 524 superati, 0 falliti, 21 saltati, stesso elenco; ExperimentalChecks 159 su 159.
- Windows: vedere `QA/` nella radice del kit per l'esito della corsa su questa revisione.

## Non corretto qui

- La nuova apertura esclusiva non dice **quale** programma tiene l'archivio. Il Restart Manager di Windows potrebbe dirlo: proposta B in `QA/REPORT_POWERTOYS_BLOCCO_FILE.md`, non realizzata.
- I flussi sotto `.github/workflows/` del kit non partono in un repository Git con oggetti SHA-256 (`actions/checkout` v4.2.2 e SourceLink li rifiutano). Non sono stati modificati.
- Regressione visiva, prove di aggiornamento e limite noto dei messaggi senza identificativo: invariati rispetto alla REV7.

## File modificati rispetto alla REV7

- `src/SwissFm.Collector/Archivio/Copia.cs`
- `tests/SwissFm.ContractChecks/Program.cs`, `V0435Checks1.cs`, `V0443Checks2.cs`, `V04431Checks3.cs`
- `docs/CHANGELOG_R0_REV8.md`, `README.md`, `MANIFEST_V044424.txt`
