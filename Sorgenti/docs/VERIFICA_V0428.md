# Verifica v0.4.28 — Accessibilità, velocità, sicurezza (awesome-agent-skills)

Data: 30.11.2026. Ambiente: Linux x64, .NET 10. **Il pacchetto Windows non è mai stato avviato.**

Richiesta: usare `VoltAgent/awesome-agent-skills` su SwissFM. Dall'elenco (oltre mille voci) scelte le skill che coprono ciò che le versioni precedenti non avevano ancora controllato: **qualità web** di Addy Osmani (accessibilità, prestazioni, Core Web Vitals, buone pratiche) e, da OpenAI, **aspnet-core** e **security-threat-model**. Copiate in `.claude/skills/` con licenze e provenienza. Quattro letture senza contesto, rapporti in `.scratch/volt/`.

## Che cosa cambia
- **Accessibilità** (WCAG 2.2 AA): grafici di Costi, Stato ed Energia con tabella dei valori per i lettori di schermo; scorciatoie a un tasto spegnibili e mai attive nei campi; focus sul titolo all'apertura del gestionale e di ritorno al pulsante alla chiusura; Esc in un campo non chiude più il gestionale né cancella il testo; bordi dei campi da 1,3–1,6:1 a 3,3–4,3:1; titolo della finestra per vista; dialogo «Nuovo intervento» con nome; annullamento 15 s, annunciato e sospeso con mouse o focus sopra; selettore del tema mappa 112×44 px anche a 320 px. axe: 0 violazioni a 390 px su 8 pagine (prima 2–3 per pagina).
- **Prestazioni**: richieste GET uguali in volo condivise; dati di Oggi caricati in parallelo; un solo ascoltatore `hashchange`; il calcolo del raggio di prossimità caricato solo quando serve (−16 % di codice all'avvio); nessun ridisegno della mappa a tema invariato. Apertura: 15 → 12 richieste, doppioni 4 → 1. File con hash tenuti in cache dal browser (`immutable`), statici di testo compressi.
- **Server e sicurezza**: corpo delle richieste in memoria (prima un POST oltre 30 KB finiva in un file temporaneo in chiaro); errori con il codice giusto (allegato danneggiato e indice di ricerca non più «servizio federale non disponibile»; registro: 503/502/429); richiesta interrotta dal browser senza errore 500; accessi falliti, blocchi e 403 registrati in `fm_security_events` (con limite); `--disable-user`, `--enable-user`, `--revoke-portfolio` (l'utente disattivato perde subito le sessioni; mai l'ultimo amministratore); i comandi su utenti e permessi registrano utente Windows e macchina; 415 per corpi non JSON; 405 con corpo JSON; ogni errore con `code`; anno predefinito = anno corrente; tolta da `appsettings.json` la configurazione che nessuno leggeva.

## Decisioni del proprietario (non fatte)
- Scadenza per inattività della sessione (oggi 8 ore fisse) o riconferma della password sulle approvazioni a quattro occhi.
- Cifratura della banca dati e delle copie di sicurezza; firma dell'eseguibile.
- Dove sta `data\swissfm.sqlite`: su una condivisione di rete la modalità WAL rischia la corruzione.

## Prove

| Prova | Esito |
|---|---|
| Compilazione Release (avvisi bloccanti), tipi TypeScript | pulita |
| Controlli di contratto | 184 superati, 0 falliti (6 nuovi; 20 saltati: Internet o Windows) |
| Prove dei modelli | 37 file su 37 (nuove: accessibilità 63 controlli, richieste in volo) |
| Sicurezza dell'API · Utenti · Nuove prove HTTP v0.4.28 | 236 · 29 · 80 superati |
| Browser, prova d'insieme della mappa | 231 ok, 0 FAIL |
| Browser, correzioni · ultimi ritocchi · simboli e mappa | 143 · 66 · 80 ok, 0 FAIL |
| Funzionali | 96 superati, 0 falliti (binario Linux pubblicato) |
| Pacchetto: ricostruzione dai sorgenti dello zip | manifest verificato, compilazione Release senza avvisi, 184 controlli e 37 prove dei modelli ripassati, web compilato |
