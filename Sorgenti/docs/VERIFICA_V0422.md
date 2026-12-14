# Verifica v0.4.22 — Elephant–Goldfish Model: deriva dei documenti e disegno della Disposizione

Data: 28.11.2026. Ambiente: Linux x64, .NET 10. **Il pacchetto Windows non è mai stato avviato.**

Richiesta: usare per SwissFM il metodo di https://github.com/google/elephant-goldfish-model (EGM, Apache 2.0).

## 1 · EGM nel progetto
- `.claude/settings.json` propone il plugin `egm@egm` a chi apre il repository in Claude Code (si installa e si aggiorna da sé); `CLAUDE.md` indica dove vanno disegni (`docs/designs/`) e rapporti (`.scratch/`).

## 2 · Rapporto di deriva (`egm-drift-report`)
Tre revisori senza contesto hanno confrontato con il codice: `API_SURFACE.md`, `SECURITY_NOTES.md`, la specifica della mappa, `GLOSSARY.md`, gli ADR, `CODING_STANDARDS.md`, `CLAUDE.md`, README e LEGGIMI (ultime due versioni). Rapporto completo: `.scratch/deriva/2026-11-28_DRIFT_REPORT.md`.

**Difetti veri nel codice, corretti in questa versione**
| Difetto | Correzione |
|---|---|
| Il filtro «Gravità» degli allarmi accettava LOW e NORMAL (mai salvati) e rifiutava WARNING; il menu mandava NORMAL | il filtro accetta i valori salvati (INFO, WARNING, HIGH, CRITICAL); il menu propone «Avviso» |
| Accettare le coordinate del registro federale non lasciava una riga nella storia delle posizioni (contro l'ADR 0004) | riga nel giornale per tutti i portafogli dell'edificio, nota «Posizione presa dal registro federale»; l'origine resta «registro federale» |
| Nella finestra della posizione il contorno del fuoco della tastiera non si vedeva (`outline` senza stile) | contorno 3 px come nel resto del programma; una prova controlla tutti i fogli di stile |

**Documenti corretti**
- `API_SURFACE.md` rifatto dal codice: 115 rotte `/api` (59 GET, 56 POST), contro 56 documentate prima; `/api/geo/federal-rea` non è pubblica.
- `SECURITY_NOTES.md`: tolti dagli «aperti» i punti già fatti, aggiunti limitatore del login, CSP, controllo dei testi, limite di 1 MiB, SQLite minimo, limite di richieste al registro.
- `GLOSSARY.md` allineato a ciò che si vede a schermo (Analista, REA, scala dei gradi Ottimo → Critico, Livello distinto da Tema, Disposizione).
- ADR 0005 (tre file SQLite, nessun export GeoPackage), note di stato agli ADR 0002 e 0004; `CLAUDE.md` (comando dei tipi); README e nota della v0.4.21 senza affermazioni eccessive sui formattatori.

**Restano aperti (ticket)**: 9 formattatori di numeri e CHF diversi (ticket 11); testi a schermo con termini da evitare («ordine di lavoro», «REA»); regole di Stato, Interventi e Contratti ripetute sul server per la mappa (ADR 0002).

## 3 · Disegno della Disposizione (`egm-review`, 5 stadi)
`docs/designs/disposizione.md`, ticket 09, previsto per la v0.4.23. Revisione completa senza interruzioni (zoom out e catalizzatore → comprensione → critico, struttura e stile → zoom out intermedio → prontezza e dettagli del codice), 10 revisori senza contesto. Il disegno è stato riscritto due volte: da un module nuovo con un metodo nuovo nel contratto della mappa a **nessun file nuovo** (lo stato resta in `split-layout.ts`, una risposta per domanda in `split-model.ts`, tabella di 9 combinazioni). Due affermazioni false della prima stesura (`map.resize()` innocuo; il contenitore della mappa cambia misura) sono state trovate e tolte. Rapporti e matrice di tracciabilità in `.scratch/disposizione/egm/`. **Attende l'approvazione prima della realizzazione.**

## 4 · Prove

| Prova | Esito |
|---|---|
| Compilazione `-warnaserror`, tipi TypeScript | pulita |
| Controlli di contratto | 147 superati, 0 falliti (20 saltati: Internet o Windows) |
| Prove dei modelli | 31 file su 31 |
| Sicurezza dell'API · Utenti | 218 · 29 superati |
| Funzionali | 96 superati, 0 falliti (binario Linux pubblicato) |
| Browser (insieme, telefono e posizione) | 231 · 66, tutti superati |
| Pacchetto: ricostruzione dai sorgenti dello zip | manifest verificato, compilazione senza avvisi, 147 controlli e 31 prove dei modelli ripassati, web compilato |
