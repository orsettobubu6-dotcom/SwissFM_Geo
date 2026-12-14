# Seed di un database scratch (v0.3.4 / v0.3.5)

Questa nota descrive come è stato popolato il database **locale di prova** usato
per le schermate Manutenzione. **Nessuna credenziale è inclusa nel pacchetto.**
Eseguire solo su una copia scratch (`SWISSFM_DB` puntato a un file nuovo);
non usare `--init` su un database esistente.

1. Impostare `SWISSFM_DB` su un file sqlite nuovo, fuori dalla directory di
   distribuzione. Dal root del progetto, con il binario già compilato in
   Release: `./src/SwissFm.Api/bin/Release/net10.0/SwissFm.Api --init`.

2. Creare il primo utente amministratore con il meccanismo dell'applicazione:
   `./src/SwissFm.Api/bin/Release/net10.0/SwissFm.Api --bootstrap-admin <username>`.
   La password (12–128 caratteri) è chiesta interattivamente da `ReadSecret`
   e viene scritta in `fm_net_passwords` (PBKDF2-SHA256). Funziona solo se
   `fm_users` è vuota.

3. Inserire un secondo utente (ruolo `MANAGER`, *reviewer*) in `fm_users` con
   sale e hash casuali (l'hash in quella tabella non è usato dal login .NET).
   Impostare la password .NET con
   `./src/SwissFm.Api/bin/Release/net10.0/SwissFm.Api --reset-user <id>`
   (di nuovo tramite `ReadSecret`, solo accesso locale al DB).

4. Inserire un edificio in `buildings` via SQL (`source='REA'`, ad es. EGID
   728736). Non esiste un endpoint HTTP di creazione edifici.

5. Avviare l'API dal root del progetto. Autenticarsi come amministratore
   (`POST /api/auth/login`) e creare il portafoglio con `POST /api/portfolios`.
   Collegare entrambi gli utenti al portafoglio inserendo le righe in
   `fm_user_portfolios` (non esiste un endpoint di assegnazione utenti).
   Collegare l'edificio con `POST /api/membership`
   (`portfolio_id`, `building_id`, `valid_from`, `valid_to`, `evidence_ref`).

6. Creare gli ordini di lavoro con `POST /api/fm/orders` (header
   `Idempotency-Key` da 16–96 caratteri e `X-CSRF-Token`). Farli avanzare con
   `POST /api/fm/orders/transition`. Per il collaudo della chiusura a quattro
   occhi: un ordine portato a `DONE` dall'autore, tentativo di `CLOSED` dallo
   stesso utente (il backend risponde 403), quindi chiusura da parte del
   reviewer. Eventuali tempi con `POST /api/fm/orders/time`.

7. Al termine, non copiare `swissfm.sqlite` né file di password nella
   distribuzione. Il GeoPackage e l'indice di ricerca in `data/` restano
   quelli della release, in sola lettura.


8. **v0.3.5** — sullo stesso database scratch, senza `--init` e senza copiare
   credenziali nella distribuzione:

   - Un secondo portafoglio e un edificio isolato, con membership solo per il
     reviewer, servono alle prove di isolamento. Un amministratore vede tutti i
     portafogli esistenti (regola già presente in `RequirePortfolio`); un
     MANAGER/ANALYST senza riga in `fm_user_portfolios` ottiene 403. Un ordine
     dell’altro portafoglio richiesto sotto un `pid` visibile resta 404
     «Ordine assente» e non compare nell’elenco.
   - Piani periodici: `POST /api/fm/plans`. Controlli: `POST /api/controls`.
   - Allarmi: punto di telemetria e campioni (`POST /api/fm/telemetry/points`,
     `/samples`), regola approvata da un secondo utente, poi
     `POST /api/fm/alarms/evaluate`. La bozza ordine è
     `POST /api/fm/alarms/cases/work-order`.
   - Lasciare almeno un ordine in `DONE` creato dall’autore, senza chiuderlo,
     per il collaudo «creato da te» e del blocco a quattro occhi.

9. **v0.3.6** — sul database scratch già popolato: non usare `--init`.
   Creare una copia con `--upgrade-display-name-copy <scratch.sqlite> <scratch-v036.sqlite>`
   e puntare `SWISSFM_DB` alla copia. Impostare i nomi di prova solo sul database
   scratch, ad es. `--set-display-name author "Marco Bernasconi"` e
   `--set-display-name reviewer "Laura Ferrari"`. Non inserire queste
   credenziali o nomi nel pacchetto di distribuzione.

