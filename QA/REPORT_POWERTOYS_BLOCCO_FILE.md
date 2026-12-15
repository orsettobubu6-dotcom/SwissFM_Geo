# Report · Blocco dei file su Windows: cosa fa PowerToys e cosa conviene a SwissFM

Fonte: `microsoft/PowerToys`, commit `a2d3c4be` del 2026-12-15 (licenza MIT), letto in sola lettura. Nessun codice copiato in SwissFM.

## Il problema in SwissFM (DB-006)

Prima di ripristinare, il Collector controlla se qualcuno usa l'archivio con due prove SQLite (`Copia.cs`, righe 664–676): l'uscita dal modo WAL e il blocco esclusivo. Una connessione aperta ma ferma su un archivio in modo DELETE non tiene blocchi SQLite, quindi non viene vista.

- Su Linux il ripristino prosegue (limite dichiarato, progetto 26.4.3).
- Su Windows il sistema rifiuta la sostituzione del file («Access to the path is denied»): il ripristino parte, fallisce a metà e rimette l'archivio com'era. Corretto, ma tardivo e con una frase tecnica.

## Come lo risolve PowerToys (File Locksmith)

File Locksmith risponde alla domanda «chi tiene aperto questo file». Il cuore è in `src/modules/FileLocksmith/FileLocksmithLibInterop/` (C++, circa 1'200 righe):

1. `NtQuerySystemInformation(SystemExtendedHandleInformation)` elenca **tutti gli handle di tutti i processi** (`NtdllExtensions.cpp`, riga 353).
2. Per ogni handle apre il processo con `PROCESS_DUP_HANDLE` e lo duplica nel proprio processo (righe 381–390).
3. Con `NtQueryObject` ne legge tipo e nome del kernel e lo confronta con il percorso cercato (`FileLocksmith.cpp`, righe 70–80).
4. Controlla anche i moduli (DLL) caricati da ogni processo.

Limiti che il codice stesso dichiara o mostra:

- Sono API di `ntdll` non documentate come stabili.
- `GetFileType` e `NtQueryObject` possono **bloccarsi all'infinito** su certi handle e non accettano scadenza: PowerToys li esegue su un thread d'appoggio che, se si blocca, viene abbandonato (commento alle righe 51–55).
- I processi che non si riescono ad aprire (altro utente, servizi, processi elevati) vengono saltati: per vederli serve riavviare lo strumento come amministratore.
- È una scansione dell'intero sistema: lenta e sproporzionata per un solo file.

Altrove PowerToys usa anche il **Restart Manager** di Windows (`src/runner/RestartManagement.cpp`), ma per riavviare processi, non per cercare chi tiene un file.

## Valutazione per SwissFM

**Non conviene portare la tecnica di File Locksmith.** A SwissFM serve sapere *se* l'archivio è aperto, non fare l'inventario degli handle del computer. API non documentate, thread abbandonati e dipendenza dai privilegi sono rischi fuori scala per un raccoglitore di dati che deve restare semplice e verificabile.

## Cosa propongo

| | Proposta | Cosa dà | Costo |
|---|---|---|---|
| **A** | Prima di toccare qualcosa, su Windows, aprire l'archivio in modo esclusivo (`FileShare.None`) e richiuderlo. Se l'apertura è rifiutata: uscita 4 con la frase già esistente «Un altro processo ha ancora aperto l'archivio … Non è stato toccato nulla». | Su Windows il limite di DB-006 sparisce: rifiuto immediato e pulito, come negli altri casi. | Circa 10 righe in `Copia.cs`. Il prodotto usa già lo stesso schema (`BloccoArchivio.cs` riga 30, `Sincronizza`). |
| **B** | Facoltativa: chiedere al Restart Manager (`rstrtmgr.dll`: `RmStartSession`, `RmRegisterResources`, `RmGetList`) **quale** programma tiene il file, e dirlo nella frase. | L'utente legge il nome del programma da chiudere. | Circa 60 righe di P/Invoke solo Windows. API documentata e stabile; può non vedere processi di altri utenti, quindi la frase deve funzionare anche senza nome. |
| — | Su Linux nulla cambia: l'apertura esclusiva non vede le connessioni SQLite. | Il limite resta dichiarato. | — |

Raccomando **A subito** e **B solo se** in collaudo la frase senza nome risulta insufficiente.

## Riserve

- La proposta A non è stata scritta né provata: tocca il ripristino e si verifica solo su Windows (il flusso `windows-rev7.yml` lo permette).
- Con A il controllo DB-006 (b) su Windows va reso più severo: uscita 4 e nessun file lasciato, non solo «archivio rimesso com'era».
- Non ho eseguito File Locksmith: la descrizione viene dalla lettura del codice e di `doc/devdocs/modules/filelocksmith.md`.
