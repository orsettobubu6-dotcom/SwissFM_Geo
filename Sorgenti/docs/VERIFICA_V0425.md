# Verifica v0.4.25 — Controllo del codice C# con le skill .NET

Data: 29.11.2026. Ambiente: Linux x64, .NET 10. **Il pacchetto Windows non è mai stato avviato.**

Richiesta: usare https://github.com/Aaronontheweb/dotnet-skills (MIT) sul pacchetto v0.4.24. Rapporto completo: `.scratch/dotnet-audit/rapporto.md`.

## Come
- Strumenti: **Slopwatch 0.5.0** (9 segnalazioni sulla v0.4.24) e **analisi CRAP** (copertura dei controlli di contratto 81.4 % delle righe, 70.7 % dei rami; 81 metodi su 1’094 con CRAP > 30, i peggiori nella ricerca nel registro).
- Tre revisori senza contesto: regole C# e nullabilità; concorrenza e database; struttura del progetto e pubblicazione. Due costruttori in parallelo su file separati (servizi; API e infrastruttura).
- Il plugin `dotnet-skills` è proposto nel progetto (`.claude/settings.json`); Slopwatch è uno strumento locale del repository (`.config/dotnet-tools.json`) con una baseline di 7 catch vuote giustificate e commentate.

## Corretti (16)
Diagnosi in errore con fatture non OPEX sovrapposte; allarmi pianificati (regola difettosa che fermava le altre, tetto di 500, giorno UTC, lettura sotto lock di scrittura, errori ora nel registro); elementi null nelle fatture (500 → 400); `catch` generica per leggere un importo; scansione di tutti i documenti a ogni fattura; date dipendenti dalla cultura; WAL solo alla creazione; indice del giornale per edificio; due letture della sessione per richiesta; primo giro degli allarmi sul thread di avvio; catch che nascondevano errori; errori del framework senza traccia; sessioni e chiavi di idempotenza mai potate (ora 7 giorni); `HttpClient` senza rinnovo DNS e cache del registro senza tetto; versione dell'eseguibile (ora 0.4.25), avvisi bloccanti in Release, analizzatore single-file e `AnalysisLevel` latest; `long.TryParse` senza cultura.

## Restano (ticket)
Ricerca nel registro (indice ricostruito alla prima ricerca dentro un lock, tre query FTS, quasi senza prove); orologio iniettato poco usato; metodi pubblici che restituiscono oggetti anonimi e opzioni JSON in più punti; `.slnx` e file di lock dei pacchetti.

## Prove

| Prova | Esito |
|---|---|
| Compilazione Release (avvisi bloccanti, `AnalysisLevel` latest), tipi TypeScript | pulita |
| Slopwatch con baseline | 0 nuovi problemi |
| Controlli di contratto | 167 superati, 0 falliti (16 nuovi; 20 saltati: Internet o Windows) |
| Prove dei modelli | 33 file su 33 |
| Sicurezza dell'API · Utenti | 218 · 29 superati |
| Funzionali | 96 superati, 0 falliti (binario Linux pubblicato) |
| Browser: insieme · telefono e posizione | 231 · 66, tutti superati |
| Pacchetto: ricostruzione dai sorgenti dello zip | manifest verificato, compilazione Release senza avvisi, 167 controlli e 33 prove dei modelli ripassati, web compilato; l'eseguibile dichiara 0.4.25 |
