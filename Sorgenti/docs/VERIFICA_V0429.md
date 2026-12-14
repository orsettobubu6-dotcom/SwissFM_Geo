# Verifica v0.4.29 — Edifici del portafoglio, disdetta tardiva

Data: 30.11.2026. Ambiente: Linux x64, .NET 10. **Il pacchetto Windows non è mai stato avviato.**

Due decisioni del proprietario, prese sulle proposte del 30.11.2026.

## 1 · Edifici del portafoglio
- Il **responsabile (MANAGER)** aggiunge edifici solo ai portafogli che gli sono assegnati (controllo nel server: 403 altrimenti). Creare portafogli resta all'amministratore; chi ha il ruolo di analista non aggiunge.
- **«Togli dal portafoglio»** nella scheda edificio, con conferma. L'edificio non si cancella: il legame si chiude (`valid_to` = ieri) con `removed_at` e `removed_by`; ogni elenco, mappa, Oggi e rapporto applicava già quel filtro. Rimetterlo riattiva lo stesso legame, senza doppioni.
- Il responsabile toglie solo un edificio **aggiunto da lui**, su un suo portafoglio, **senza interventi né costi** in quel portafoglio (ordini, piani, investimenti; fatture, voci di costo, budget, spese storiche, contratti, letture). Negli altri casi lo toglie l'amministratore. Rifiuti 409 con codice stabile e frase (es. «L'edificio ha già 3 interventi: solo l'amministratore può toglierlo.»).
- Eventi nel registro di sicurezza e nel registro attività.

## 2 · Disdetta tardiva
- Si registra anche **dopo il termine**, ma solo per **l'ultimo termine passato**; i termini più vecchi restano chiusi.
- Obbligatori: **data di ricezione** da parte dell'altra parte (è quella che conta; se è dopo l'ultimo giorno utile la disdetta è arrivata tardi e il programma lo dice) e **prova** (almeno 10 caratteri).
- **Quattro occhi**: la registrazione è una richiesta in attesa; la conferma un'altra persona con diritto (stesso meccanismo della verifica delle fatture). Si può rifiutare con motivo o ritirare. Se nel frattempo un nuovo termine è passato, la richiesta scade e si può solo rifiutare.
- Dopo la conferma il contratto è terminato a quel termine come per una disdetta normale, e il programma **segnala le fatture successive** dello stesso fornitore sull'edificio (da contestare o stornare), anche in Oggi. Con più contratti dello stesso fornitore sullo stesso edificio è un avviso da controllare.
- Nota in `docs/designs/disdetta-tardiva.md`: non è un parere legale; la data che conta va confermata da chi segue i contratti.

## Prove

| Prova | Esito |
|---|---|
| Compilazione Release (avvisi bloccanti), tipi TypeScript | pulita |
| Controlli di contratto | 197 superati, 0 falliti (13 nuovi; 20 saltati: Internet o Windows) |
| Prove dei modelli | 38 file su 38 |
| Sicurezza dell'API · Utenti · Prove HTTP v0.4.28 | 239 · 29 · 80 superati |
| Prove HTTP nuove: portafoglio · disdetta tardiva | 66 · 55 superati |
| Browser nuove: togliere un edificio · disdetta tardiva | 36 · 37 ok, 0 FAIL |
| Browser, prova d'insieme della mappa | 231 ok, 0 FAIL |
| Browser, correzioni · ultimi ritocchi · simboli e mappa | 143 · 66 · 80 ok, 0 FAIL |
| Funzionali | 96 superati, 0 falliti (binario Linux pubblicato) |
| Pacchetto: ricostruzione dai sorgenti dello zip | manifest verificato, compilazione Release senza avvisi, 197 controlli e 38 prove dei modelli ripassati, web compilato |

Prove aggiornate alla nuova regola: «il responsabile non può aggiungere» (ora vale per analista e utente di un altro portafoglio); i controlli v0.4.19 sulla disdetta tardiva.
