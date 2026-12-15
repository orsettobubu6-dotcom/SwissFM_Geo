# SwissFM Geo 0.4.44.24 DEV · R0 REV9 — strumenti di qualifica su Windows e rilievi della revisione del codice

> Testo corretto nella R0 REV10 dopo una rilettura contro il codice (vedi `CHANGELOG_R0_REV10.md`). Il codice di questa revisione non è cambiato.

Base: R0 REV8 (impronta sorgenti `eb6e195071d41240bcdb2ec1c6eac8b1ba83e7d0ff18e03e641d1079f2ff0600`). La versione applicativa resta 0.4.44.24 DEV. Nessun gate approvato. G00 e G02 restano aperti.

## Perché

Il job `qualifica-windows` del kit è stato eseguito per la prima volta su un runner Windows (prova di sviluppo, flusso `.github/workflows/windows-dev.yml` nella radice del kit; la REV8 aveva eseguito solo i due job ordinari). Cinque strumenti del kit e una loro suite di prova fallivano per motivi che su Linux non si vedono. Il codice scritto dalla REV7 in poi è stato poi sottoposto a una revisione su due assi (standard del progetto `CODING_STANDARDS.md`; conformità alla tabella di marcia del titolare), fatta da due revisori automatici indipendenti: questa revisione ne applica i rilievi che si potevano correggere senza una decisione del titolare.

## Strumenti di qualifica

| Strumento | Difetto su Windows | Correzione |
|---|---|---|
| `ci_provenienza.py` (CI-006, canarino) | `bash` avviato da Python è il lanciatore WSL di System32, non la shell del job | usa la `bash` che sta nel PATH (`shutil.which`) |
| `windows_ntfs_sonda.py` (nome riservato `CON`) | l'apertura di `CON` riesce: Windows apre la console | il nome è riservato se dopo l'apertura la cartella non contiene un file `CON` |
| `evidenze_da_baseline.py`, `raccogli_evidenze.py` | l'impronta dichiarata per un log era quella del testo letto, diversa da quella dei byte se le righe finiscono con CR LF | `derivazione_log.sha256_del_log`: impronta dei byte del file, per `log.txt` e per `esiti.tsv` |
| `derivazione_log.py` | un log con righe CR LF non dava gli stessi passi dello stesso log con LF | `testo_di_log`: un log le cui righe finiscono TUTTE con CR LF è letto come lo stesso log con LF (in `deriva` e `deriva_piattaforma_corsa`) |
| `test_evidenze_v04432.py` (EVD-014) | `icacls /deny (R)` nega anche la lettura dei permessi e impedisce poi di toglierlo | nega `(RD)`, la sola lettura dei dati |

Limiti voluti delle due funzioni nuove: un log con righe LF resta com'è, compreso un CR al suo interno; un log con un byte che non è UTF-8 conserva l'impronta del testo letto, che non coincide con il manifesto, quindi il verificatore delle evidenze continua a rifiutarla come prima; se il file non esiste (chi chiama ha solo il testo) vale l'impronta del testo. Due prove nuove in `test_evidenze_v04432.py` (`test_REV9_…`) fissano questi comportamenti.

## Prodotto

**Ripristino su Windows, archivio aperto da altri.** Il controllo introdotto dalla REV8 fa tre tentativi in tutto, a 200 ms l'uno dall'altro (al massimo 0,4 secondi), prima di rifiutare: un programma che apre il file per un istante (antivirus, indicizzazione) non è «un altro processo che ha ancora aperto l'archivio». Messaggio e codice di uscita 4 sono invariati. Non provato con un antivirus vero: è coperto solo dai controlli di contratto, dove il file è aperto per tutta la prova.

## Controlli di contratto

`CaseSensitiveNames` (N-7) metteva in maiuscolo l'intero percorso invece del solo nome del file: su Linux dava il risultato giusto per il motivo sbagliato. Ora cambia solo il nome. Cinque commenti introdotti dalla REV8 portano ora il segno «R0 REV8 ·» e il commento di `ApertoDaAltri` porta anche «R0 REV9 ·».

## Asserzioni storiche toccate dalla REV8 e dalla REV9: serve l'accettazione del titolare

La regola del progetto vieta di cambiare le asserzioni storiche. Queste sono cambiate per far passare i controlli su Windows. Su Linux l'esito è lo stesso di prima, ma due cambiano anche lì nel testo: il confronto dell'unione v0.4.35 ignora CR LF su ogni sistema, e la prova degli argomenti di `icacls` gira su ogni sistema e ora attende `(RD)`. Il titolare le ha accettate il 15.12.2026 (`QA/ESITO_REV9.md`).

| Asserzione | Cambiamento |
|---|---|
| v0.4.43 N-7 | il nome in maiuscole non è provato dove i nomi non distinguono le maiuscole |
| v0.4.35 unione | il confronto ignora CR LF / LF |
| v0.4.43.1 DB-006 (b) | su Windows pretende il rifiuto con uscita 4 invece del limite dichiarato |
| sonda NTFS, `CON` | riservato se il file non compare nella cartella |
| EVD-014 e prova degli argomenti di `icacls` | `(R)` → `(RD)`, anche su Linux |

Rilievo aperto: su Windows il secondo caso di v0.4.43 SP-5 (un altro processo ha l'archivio aperto senza tenere il blocco del programma) è ora intercettato dal controllo della REV8, che usa la stessa frase; il rifiuto dato da SQLite lì non è più esercitato.

## Verifiche

Linux: build Release senza avvisi; controlli di contratto 524 superati, 0 falliti, 21 saltati; ExperimentalChecks 159 su 159; `test_evidenze_v04432` 77 prove, 0 fallite; `test_ci_v04433` 63; `test_ci_v04432` 25; `test_strumenti_v04432` 115; `test_verifica_roadmap` 54. Windows e sequenza G00: vedi `QA/ESITO_REV9.md` nella radice del kit.

In un clone con oggetti Git SHA-256 la build richiede `-p:EnableSourceControlManagerQueries=false`.

## File modificati rispetto alla REV8

- `src/SwissFm.Collector/Archivio/Copia.cs`
- `tests/SwissFm.ContractChecks/Program.cs`, `V0435Checks1.cs`, `V0443Checks2.cs`
- `tools/ci_provenienza.py`, `derivazione_log.py`, `evidenze_da_baseline.py`, `raccogli_evidenze.py`, `windows_ntfs_sonda.py`, `test_evidenze_v04432.py`
- `docs/CHANGELOG_R0_REV9.md`, `README.md`, `MANIFEST_V044424.txt`
- Fuori da `Sorgenti`: `.github/workflows/windows-dev.yml` (job di qualifica), `QA/sonda_mqtt_ordinaria_rev7.py`, le note sotto `QA/`, `LEGGIMI.md`, `crea_windows.py`, `SHA256SUMS`, `Windows/prepara.py`, `Windows/SwissFM.nsi`.
