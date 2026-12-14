# Verifica v0.4.21 — Revisione del codice della v0.4.20

Data: 28.11.2026. Ambiente: Linux x64, .NET 10. **Il pacchetto Windows non è mai stato avviato.**

Richiesta: usare per SwissFM le skill di https://github.com/mattpocock/skills.

## 1 · Le skill nel repository
- `.claude/skills/`: le skill «engineering» più `grilling`, `grill-me`, `handoff` (licenza MIT, provenienza in `.claude/skills/PROVENIENZA.txt`).
- Configurazione (`setup-matt-pocock-skills`): ticket come file locali in `.scratch/` (il repository non ha un server Git), le cinque etichette standard, un solo glossario. Blocco «Agent skills» in `CLAUDE.md`; dettagli in `docs/agents/`.
- `GLOSSARY.md` (lingua del dominio), `docs/adr/0001–0005` (decisioni: solo localhost, la mappa non ha regole sue, mappa e pagine solo tramite `map-link.ts`, posizione come dato curato, un solo file SQLite), `CODING_STANDARDS.md` (regole del codice raccolte dalle istruzioni degli agenti).

## 2 · Revisione della v0.4.20 (skill `code-review`, due assi in parallelo)
- **Regole del codice** e **specifica** (`.scratch/mappa-al-centro/spec.md`), su `dceccbe...b43123b`.
- Permessi delle rotte nuove: corretti (lettore respinto, portafogli altrui respinti).
- Ticket in `.scratch/revisione-v0420/issues/` (13): 8 corretti in questa versione, 4 di architettura da discutere (`ready-for-human`), 1 deciso senza codice (grado 3, ADR 0002).

| Ticket | Che cosa | Esito |
|---|---|---|
| 01 | Energia: canali con l'ultima misura da verificare o scartata erano verdi | corretto: classe WARN, frase e legenda |
| 02 | Contratti: dati mancanti nascosti da un termine vicino | già corretto (la frase lo diceva); aggiunto un controllo |
| 03 | 409 «posizione lontana» senza modo di confermare da programma | corretto: `code:"POSITION_FAR"`, `confirm:"confirm_far"`, `distance_m`; il web riconosce il codice |
| 04 | Due rettangoli diversi per «dentro la Svizzera» | corretto: estensione svizzera sul server, controllo che confronta server e web |
| 05 | Numeri senza apostrofo svizzero | corretto: frasi della mappa e GeoJSON dal server; un formattatore degli interi nel web usato da mappa, ricerca e conteggi (altri 9 formattatori restano: ticket 11) |
| 06 | CSV: codici interni nell'origine, esportazione bloccata | corretto |
| 07 | Toni del client non usati, con test che davano falsa sicurezza | tolti |
| 08 | Regola CSS in fondo a `shell.css` | spostata |

## 3 · Architettura (skill `improve-codebase-architecture`)
Rapporto visivo pubblicato a parte. Cinque candidati; da dove partire: la **Disposizione** (un solo module per «la mappa è accanto?»), radice comune di tre difetti della v0.4.20. Ticket 09–12, da discutere prima di farli.

## 4 · Cambi voluti
- Una posizione fuori dall'estensione svizzera (per esempio Milano) ora è rifiutata subito (400), non più con la richiesta di conferma.
- I decimali con `toLocaleString` (metri, chilometri, m², giorni) restano come prima.

## 5 · Prove

| Prova | Esito |
|---|---|
| Compilazione `-warnaserror`, tipi TypeScript | pulita |
| Controlli di contratto | 145 superati, 0 falliti (20 saltati: Internet o Windows) |
| Prove dei modelli | 30 file su 30 (2 tolti con il ticket 07) |
| Sicurezza dell'API · Utenti | 218 · 29 superati |
| Funzionali | 96 superati, 0 falliti (binario Linux pubblicato) |
| Browser (insieme, correzioni, verifica 2, telefono e posizione) | 231 · 143 · 80 · 66, tutti superati |
| Pacchetto: ricostruzione dai sorgenti dello zip | manifest verificato, compilazione senza avvisi, 145 controlli e 30 prove dei modelli ripassati, web compilato |
