# Verifica v0.4.26 — Aggiungere edifici dalla ricerca

Data: 29.11.2026. Ambiente: Linux x64, .NET 10. **Il pacchetto Windows non è mai stato avviato.**

Richiesta: «l'inserimento nel portafoglio deve essere molto più facile», partendo dalla ricerca per indirizzo o EGID. Disegno `docs/designs/aggiungi-edifici.md`, rivisto senza contesto (dettagli del codice e zoom out) e riscritto nella variante semplice.

## Che cosa cambia
- Nei risultati della ricerca, per l'amministratore con un portafoglio scelto: **«+ Aggiungi»** e una **casella** su ogni riga; più righe dello stesso edificio (ingressi diversi) contano una volta.
- Ogni riga dice **«Nel portafoglio»** (niente casella) o **«In un altro portafoglio: sarà condiviso»**.
- **Barra** sotto i risultati: «Aggiungi N edifici a «…»», **una data d'ingresso** per tutti (1° gennaio dell'anno in corso, non nel futuro), «Scegli tutti nella pagina».
- **Avanzamento** e **riepilogo** per esito (aggiunti, condivisi, già presenti, non trovati, senza Comune, da riprovare) con «Riprova».
- Un edificio **già nel programma** si aggiunge senza chiedere al registro federale: subito, anche senza Internet, senza il limite di 15 richieste al minuto; nome, Comune e posizione curati restano.
- La scheda del registro usa lo stesso invio per un edificio.

## Correzioni emerse dalla revisione del disegno
- Il server **non proteggeva dai doppi invii** (il browser mandava la chiave di idempotenza ma il server non la leggeva): ora `POST /api/buildings/add` la richiede e la applica.
- La data d'ingresso era controllata solo nel browser: una data futura rendeva l'edificio invisibile. Ora il server rifiuta date future e anteriori al 2000 (la regola del lettore delle date).
- Prima stesura con una rotta di lotto respinta: richiesta aperta per minuti e risposta persa se interrotta.

## Decisioni
- Aggiungere resta riservato all'amministratore (nessuna indicazione di cambiarlo).
- Nuova rotta `GET /api/portfolio/{pid}/egid-status` (solo amministratore, fino a 50 EGID).

## Prove

| Prova | Esito |
|---|---|
| Compilazione Release (avvisi bloccanti), tipi TypeScript | pulita |
| Controlli di contratto | 178 superati, 0 falliti (11 nuovi; 20 saltati: Internet o Windows) |
| Prove dei modelli | 34 file su 34 (nuova: aggiunta, 87 controlli) |
| Sicurezza dell'API · Utenti | 236 (18 nuovi) · 29 superati |
| Browser, aggiunta dalla ricerca (registro online reale) | 22 ok, 0 FAIL: tre edifici aggiunti in un passo, stato delle righe, data, riepilogo, mappa aggiornata, nessun errore di pagina |
| Browser, prova d'insieme della mappa | 231 ok, 0 FAIL |
| Funzionali | 96 superati, 0 falliti (binario Linux pubblicato) |
| Pacchetto: ricostruzione dai sorgenti dello zip | manifest verificato, compilazione Release senza avvisi, 178 controlli e 34 prove dei modelli ripassati, web compilato |
