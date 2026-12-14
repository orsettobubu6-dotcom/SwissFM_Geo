# Rapporto Windows e Linux (v0.4.43.2)

Fatti, comandi, risultati. **Ogni voce Windows e' NOT_RUN**: in questo ambiente non c'e' Windows, non c'e' PowerShell Windows e GitHub Actions non e' mai stato eseguito. Nessuna percentuale.

## 1. Regola

Una corsa Linux **non vale mai** per Windows. Il record `windows/` del collettore nasce solo da un log scritto su Windows con `tools/windows_log.py` (piattaforma letta dalla macchina: `Microsoft Windows [Version ...]` e `RID: win-x64`). Senza quel log il record e' NOT_RUN con il motivo. Se l'hash sorgente o l'id della corsa del log Windows non coincidono con quelli di Linux, il collettore **rifiuta** il log.

## 2. Che cosa verifica il job Windows (`qualifica-windows`, e `collector-windows` nella CI ordinaria)

| Passo (nome nel log) | Comando | Che cosa prova | Stato qui |
|---|---|---|---|
| piattaforma | `python tools/windows_log.py piattaforma ...` | la macchina e' davvero Windows e il RID | NOT_RUN |
| build Release -warnaserror | `dotnet build SwissFm.sln -c Release -warnaserror` | compilazione senza avvisi su Windows | NOT_RUN |
| pubblicazione | `dotnet publish` del Collector win-x64 | l'eseguibile si produce | NOT_RUN |
| Smoke Windows | `pwsh tools/smoke_collector_windows.ps1 -Exe ... -LogDir ...` | avvio, `--aiuto`, `--controlla`, seconda copia rifiutata (exit 4), copia di sicurezza e verifica, ripristino rifiutato con il programma attivo e accettato dopo l'arresto, cartella con spazi | NOT_RUN |
| NTFS sonda | `python tools/windows_ntfs_sonda.py <cartella>` | DB-018 e DB-019, sotto | NOT_RUN |

Il log del PowerShell e' aggiunto con `windows_log.py aggiungi-ps1`; l'originale resta in `windows/originali_ps1/` (RR-21).

### NTFS (`tools/windows_ntfs_sonda.py`)

- DB-018: archivio SQLite e file `-wal` creati e letti in un percorso con spazi e caratteri non ASCII.
- DB-019: WAL con lettore aperto e scrittore; backup con l'API di sqlite3 confrontato per hash logico; due nomi che differiscono solo per maiuscole sono lo stesso file; il nome riservato `CON` non si crea; un nome con punto finale e' conservato senza punto; un file aperto non si cancella ne' si rinomina; un flusso alternativo (`file:flusso`) esiste; un percorso oltre 260 caratteri funziona con il prefisso `\\?\`.
- Su Linux e macOS esce con 2 e stampa `NOT_RUN DB-018` / `NOT_RUN DB-019`. Cartella di lavoro non NTFS: stesso NOT_RUN.
- Verifica Linux: `python3 -I tools/windows_ntfs_sonda.py <cartella>` -> exit 2, NOT_RUN (provato da test in `tools/test_evidenze_v04432.py` / `tools/test_strumenti_v04432.py`). Il comportamento reale su NTFS: NOT_RUN.

## 3. Differenze Linux / Windows note

| Tema | Linux | Windows | Stato Windows |
|---|---|---|---|
| Fine riga e hash sorgente | `core.autocrlf` irrilevante | serve `core.autocrlf false` prima del checkout, altrimenti l'hash differisce | NOT_RUN |
| Nomi di file | maiuscole distinte | non distinte (NTFS) | NOT_RUN |
| File aperto | cancellabile | violazione di condivisione | NOT_RUN |
| Percorsi lunghi | nessun limite pratico | 260 senza prefisso `\\?\` | NOT_RUN |
| Segnali / `kill -9` | usati dalle prove di persistenza (REG-007/008) | non esistono: quelle prove non valgono per Windows | NOT_RUN |
| Namespace di rete privato | usato da alcune prove (root) | non esiste | NOT_RUN |
| Shell | bash (`pipefail`) | Git Bash per i passi di script, `pwsh` per lo smoke | NOT_RUN |

## 4. Prove Linux fatte qui (e solo Linux)

`python3 -I tools/test_strumenti_v04432.py`, `test_evidenze_v04432.py`, `test_ci_v04432.py`, `test_verifica_roadmap.py`: PASS (vedi il rapporto finale del coordinatore per le corse). Provano che gli **strumenti** leggono un log in formato Windows, non che Windows funzioni. Le evidenze usate nei test sono fixture: non sono evidenza di prodotto.

## 5. Che cosa non e' stato fatto

- Nessuna corsa su Windows (build, smoke, NTFS): NOT_RUN. G00-C02/G00-C06 (piattaforma) restano NOT_RUN e G00 resta NO-GO.
- File con percorsi assoluti non portabili, di proprieta' del prodotto, da correggere: `tools/test_compat_v04431.py`, `tools/test_regressioni_v04431.py` (default `SWISSFM_REL_BASE=${HOME_SVILUPPO}/swissfm`), `tools/smoke_collector_linux.sh` (`$DOTNET_ROOT`).

## 0.4.43.3: la prova Windows reale
`DB-018`, `DB-019` ed `EVD-014` non sono piu' righe NOT_RUN fisse: `tools/windows_ntfs_sonda.py` stampa le righe vere su Windows/NTFS e `python3 tools/test_evidenze_v04432.py --solo-windows` esegue il test reale di EVD-014 (su Linux esce con 2, NOT_RUN, mai PASS). Ci sono solo se il job `qualifica-windows` gira su un runner Windows vero (`EXT-WINDOWS`, `docs/RAPPORTO_CI.md` sezione 7): nessuna corsa Windows e' stata eseguita qui.

**Correzione 1 (H-5): che cosa copre EVD-014.** `--solo-windows` ora prova, su Windows: percorsi relativi (dal padre e da una cartella accanto), separatori, collisioni di maiuscole (regole di `ntpath`), una junction (`cmd /c mklink /J`) alla cartella delle evidenze e dentro l'albero (rifiutate: `evidenze_portabili.e_giunzione`), un file con la lettura negata (`icacls <file> /deny *S-1-1-0:(R)`, ripristinato con `/remove:d`: il verificatore lo segnala, non va in errore), l'estrazione da zip, l'impronta del manifest e il verificatore severo sull'albero estratto (uscita 0 o 2). I costruttori degli argomenti, le regole dei nomi, la lettura dell'uscita, il rifiuto di una giunzione e il file illeggibile sono provati anche su Linux (`test_windows_*`), senza contare come EVD-014. **Le parti che servono Windows (`mklink`, `icacls`) sono scritte senza una macchina Windows e non sono mai state eseguite: la prima corsa del job `qualifica-windows` dira' se reggono; fino ad allora EVD-014 e' NOT_RUN.**
