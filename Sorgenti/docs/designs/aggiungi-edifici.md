# Aggiungere edifici dalla ricerca: più edifici in un passo

Stato: rivista (revisione EGM dettagli del codice e zoom out, 29.11.2026; riscritta nella variante semplice) · Versione prevista: v0.4.26 · Richiesta: «l'inserimento nel portafoglio deve essere molto più facile», partendo «dalla ricerca indirizzo / EGID».

## Problema

Oggi, per mettere un edificio in un portafoglio, l'amministratore deve:
1. scegliere il portafoglio nel pannello «Portafoglio»;
2. cercare l'indirizzo o l'EGID (`#egid-search`, `/api/geo/search-v2`);
3. aprire la scheda del registro dal risultato (`publicBuilding` → `displayBuildingDossier`);
4. lì scegliere la data d'ingresso e premere «Aggiungi a «…»» (`renderAddToPortfolio` → `POST /api/buildings/add`).

Un edificio alla volta, quattro passi, una richiesta al registro federale online per ogni aggiunta (limite locale di 15 al minuto), anche quando l'edificio è già nella banca dati perché sta in un altro portafoglio. Nei risultati non si vede se un edificio è già nel portafoglio o in un altro.

## Obiettivi

- Dai **risultati della ricerca** si aggiunge direttamente: un pulsante «+» per riga (un edificio) e una casella per riga (più edifici), senza aprire la scheda.
- Ogni riga dice se l'edificio è **già in questo portafoglio** (niente pulsante) o **in un altro portafoglio** («sarà condiviso»).
- Una **barra** in fondo ai risultati: «Aggiungi 7 edifici a «Comune di Mendrisio» · nel portafoglio dal 01.01.2026 [data] [Aggiungi]», una data sola per il gruppo.
- **Avanzamento** visibile («3 di 7…») e **riepilogo** alla fine: aggiunti, già presenti, non trovati, da riprovare (con «Riprova»).
- Un edificio già nella banca dati si aggiunge **senza chiedere al registro** (nessun limite, anche senza Internet).
- Restano: «Aggiungi» nella scheda del registro (stesso percorso nuovo, un edificio) e la regola «solo l'amministratore» (decisione invariata, vedi Non obiettivi). *(Dalla v0.4.29 anche il responsabile, sui suoi portafogli.)*

## Non obiettivi

- Permessi: aggiungere resta riservato all'amministratore. Allargarlo al manager è una decisione di regole interne, non presa qui. *(Superato dalla v0.4.29: vedi l'ultima sezione.)*
- Importazione da Excel/CSV e aggiunta manuale di edifici senza EGID: lavori successivi.
- Nessun cambio della ricerca stessa (risultati, filtri, paginazione).

## Architettura proposta (rivista: variante semplice)

### Server
1. **`POST /api/buildings/add`** (resta l'unica rotta di scrittura, un EGID per chiamata):
   - **edificio già nella banca dati** (`buildings.egid`) → nessuna richiesta al registro: si crea solo l'appartenenza, con nome, Comune e posizione salvati (i dati del registro non sovrascrivono quelli curati: ADR 0004; per un confronto c'è già la verifica del registro). Il controllo «già noto» e il Comune obbligatorio passano dalla rotta al servizio (`FacilityService`), così la rotta chiede al registro solo per gli EGID nuovi;
   - **idempotenza lato server** (oggi assente: il browser manda la chiave ma il server non la legge), sul modello di `FacilityService.CreateAsset` (`fm_idempotency`, hash del corpo); stessa chiave e stesso corpo → stessa risposta; stessa chiave e corpo diverso → rifiuto come nelle altre rotte;
   - **data d'ingresso** controllata sul server: non nel futuro (altrimenti l'edificio sarebbe invisibile: `CanBuilding` richiede `valid_from<=oggi`) e non prima del 2000 (la regola del lettore delle date del server), come `SetMembershipStart`;
   - risposta come oggi più `created` (edificio nuovo nella banca dati) e `shared` (era già in altri portafogli).
2. **`GET /api/portfolio/{pid}/egid-status?egids=…`** (solo amministratore, fino a 50 EGID): per ogni EGID `{egid, known, in_portfolio, in_other}`. `in_portfolio` = appartenenza a questo portafoglio non chiusa prima di oggi (`valid_to IS NULL OR valid_to>=oggi`), la stessa regola che `AddBuilding` applica con la data di oggi; `in_other` = idem per altri portafogli (booleano: l'amministratore li vede tutti, il nome non serve).
3. Prova di sicurezza: le due rotte in `ADMIN_ONLY`, `egid-status` anche fra le GET con segnaposto.

### Web (`add-buildings-model.ts` senza DOM + `add-buildings.ts`)
- `renderAddressSearch`: per l'amministratore con un portafoglio scelto, una chiamata `egid-status` per pagina di risultati; per ogni riga una casella e «+ Aggiungi»; più righe con lo stesso EGID (ingressi diversi) condividono lo stato: si aggiunge una volta. Etichette: «Nel portafoglio» (niente casella), «In un altro portafoglio: sarà condiviso». La selezione vale per la pagina mostrata e si azzera con una nuova ricerca.
- Barra in fondo ai risultati: «Aggiungi N edifici a «…»», data d'ingresso (1° gennaio dell'anno in corso, massimo oggi), pulsante.
- Invio **in sequenza dal browser**, un `POST /api/buildings/add` per EGID con la propria chiave; avanzamento «3 di 7». Gli edifici già noti non consumano richieste al registro. Se il registro risponde «troppe richieste», il lotto si ferma e il riepilogo offre «Riprova» per i restanti (nuove chiavi).
- Riepilogo per esito (aggiunti, condivisi, già presenti, non trovati, Comune mancante, da riprovare); poi `loadOverview()` e un solo `mapLink.refresh()`.
- La scheda del registro (`renderAddToPortfolio`) usa lo stesso invio per un EGID.

## Alternative considerate

1. **Rotta di lotto `POST /api/buildings/add-many`** (prima stesura). Respinta dalla revisione: richiesta tenuta aperta fino a minuti, risposta persa se interrotta, stato `waiting` e accessore nuovo sul limite del registro. Con gli edifici noti senza registro, l'invio in sequenza dal browser dà lo stesso guadagno.
2. **Aggiungere dalla tavolozza di ricerca rapida (Ctrl K).** Respinta per ora: la tavolozza serve a spostarsi, la ricerca del pannello ha già risultati paginati e filtri.
3. **Usare il GeoPackage locale invece del registro online quando c'è.** Utile, ma il GeoPackage non è sempre installato; il caso «già nella banca dati» copre gran parte del guadagno. Lavoro successivo.

## Rischi e mitigazioni

- **Dati salvati di un edificio condiviso** (nome o posizione vecchi): si usano quelli curati; il riepilogo dice «condiviso» e la verifica del registro resta il modo di aggiornarli.
- **Rientro di un edificio uscito** dal portafoglio: nuova appartenenza accanto a quella chiusa, come oggi.
- **Limite del registro** condiviso con le ricerche: riguarda solo gli EGID nuovi; il lotto si ferma con «Riprova».
- **Doppio clic, rete instabile**: idempotenza lato server per ogni EGID; un EGID già aggiunto risponde «già nel portafoglio».
- **Analista e utenti di altri portafogli**: entrambe le rotte solo per l'amministratore.

## Verifica

- Controlli di contratto (sul servizio): `egid-status` (in portafoglio, uscito con `valid_to` passato, in altro portafoglio, sconosciuto); aggiunta di un edificio noto senza dati del registro (riusa nome e Comune salvati, `shared`); data futura e prima del 1900 rifiutate; idempotenza (stessa chiave e corpo → stessa risposta, corpo diverso → rifiuto); permessi.
- Prova del modello `tools/test_add_buildings_v0426.mjs`.
- Script del browser: cerca un indirizzo, sceglie tre righe, aggiunge, vede il riepilogo e i tre edifici sulla mappa; una riga già presente non ha casella.
- Tutte le prove esistenti verdi.

## Piano

Server (un agente, `src/`, `tests/`, `tools/test_api_security_v0443.py`): rotta, servizio, idempotenza, `egid-status`, controlli `V0426Checks1`.
Web (un agente, `web/`, `tools/test_*.mjs`, `tools/browser_aggiungi_v0426.mjs`): modello, interfaccia, ricerca, scheda, prove. Contratto delle due rotte come sopra.

## v0.4.29 · il responsabile aggiunge; «Togli dal portafoglio»

Decisione del proprietario (approvata): il **MANAGER** aggiunge edifici, ma solo ai portafogli che gli sono assegnati; creare portafogli resta dell'**ADMIN**; l'**ANALYST** non aggiunge né toglie nulla. Nuovo: **«Togli dal portafoglio»**, che non cancella l'edificio.

### Permessi (tutto controllato dal server)
- `POST /api/buildings/add`, `GET /api/portfolio/{pid}/egid-status`: ADMIN su ogni portafoglio; MANAGER solo se il portafoglio è fra i suoi (`fm_user_portfolios`), altrimenti 403, **prima** di dire se il portafoglio esiste; ANALYST 403. La regola sta in `FacilityService.RequireAddRight`, una sola volta per aggiunta, `AddNeedsRegistry` e stato EGID. Il manager non ha altri poteri: date d'ingresso, chiusura e assegnazione restano ADMIN.
- `POST /api/buildings/remove` `{portfolio_id, building_id}` con `Idempotency-Key`, come l'aggiunta (tabella `fm_idempotency`, azione `remove-building`).
- Un utente di un altro portafoglio e l'analista: 403, anche per un edificio che non esiste (nessun indizio).

### Schema: scelta e motivi
Il legame portafoglio-edificio è `portfolio_buildings(portfolio_id, building_id, valid_from, valid_to, evidence_ref)` e **ogni** elenco, mappa, «Oggi», rapporto e controllo di accesso lo filtra già con `valid_from<=oggi AND (valid_to IS NULL OR valid_to>=oggi)` (una ventina di query in `Security.cs`, `PortfolioService`, `MapService`, `OperationsService`, `AlarmService`, `ConditionService`, `DiagnosticsService`, `RegistryCompareService`, `EnergyOverviewService`, `ContractService`, `LedgerService`). Per questo **togliere = chiudere il periodo a ieri** (`valid_to = ieri`): il filtro è uno solo, già applicato ovunque, e gli esercizi passati restano consultabili dove lo erano (un periodo chiuso è già un caso previsto: «edificio uscito»). Nessuna query da toccare, nessun rapporto rotto.

Tre colonne nuove, **nullable**, aggiunte da un passo idempotente (`SqliteStore.EnsureMembershipColumns`, chiamato a ogni avvio da `EnsureOperationalIndexes`, alla creazione di una banca dati nuova e nei percorsi di aggiornamento della copia; ripetibile, nessun «aggiorna database» necessario, come per l'indice del registro attività):

| Colonna | Significato |
|---|---|
| `added_by` | chi ha messo l'edificio nel portafoglio (aggiunta, ripristino, assegnazione dell'amministratore). `NULL` nelle righe di prima: per il manager valgono come «non aggiunto da lui», le toglie solo l'amministratore |
| `removed_at` | giorno in cui è stato tolto con «Togli dal portafoglio»; distingue una **rimozione** da un periodo chiuso a mano (`/api/membership/close`) |
| `removed_by` | chi l'ha tolto |

Caso limite: un legame iniziato **oggi** non può finire «ieri» (`valid_to>=valid_from` è un vincolo della tabella): diventa `valid_from = valid_to = ieri`, un periodo di lunghezza zero che non è mai contato; il giorno vero è in `removed_at` e nel registro attività. Se esistesse già un periodo che comincia ieri per lo stesso edificio: 409 `REMOVE_PERIOD_CONFLICT`.

### Regole di «Togli»
- **ADMIN**: sempre, su ogni portafoglio. I dati (interventi, fatture, contratti, letture) restano dove sono.
- **MANAGER**, solo su un suo portafoglio, solo se l'edificio l'ha aggiunto **lui** (`added_by`) **e** non ha interventi né costi. Altrimenti 409 con `code` stabile e frase italiana:

| `code` | Quando | Frase (esempio) |
|---|---|---|
| `REMOVE_NOT_ADDED_BY_YOU` | `added_by` diverso o `NULL` | «Questo edificio non l'hai aggiunto tu: solo l'amministratore può toglierlo.» |
| `REMOVE_HAS_INTERVENTIONS` | ordini di lavoro, piani di manutenzione o voci di investimento del portafoglio | «L'edificio ha già 3 interventi: solo l'amministratore può toglierlo.» |
| `REMOVE_HAS_COSTS` | righe di fattura attribuite all'edificio (documenti del portafoglio), righe di budget, spese storiche (`expenses`), contratti, letture dei contatori (consumi, indici, `energy_readings`) | «L'edificio ha già 2 fatture o voci di costo e 1 contratto: solo l'amministratore può toglierlo.» |
| `BUILDING_NOT_IN_PORTFOLIO` | non è (più) nel portafoglio, per tutti i ruoli | «L'edificio non è in questo portafoglio (forse è già stato tolto).» |

  Si conta solo ciò che appartiene a **questo** portafoglio (un edificio condiviso tiene i dati degli altri). Il controllo è uno (`FacilityService.ManagerStop`): lo applica `RemoveBuilding` e lo riporta `GET …/membership` come `can_remove`, perché la scheda mostri il pulsante solo a chi può. Non sono contati: componenti (`assets`), controlli, telemetria, allarmi (non sono interventi né costi).
- **Idempotenza**: stessa chiave e stesso corpo, stessa risposta (anche se nel frattempo l'edificio è già fuori); stessa chiave e corpo diverso, 409; una chiave nuova su un edificio già tolto, 409 `BUILDING_NOT_IN_PORTFOLIO`.
- **Registri**: evento di sicurezza `NET_REMOVE_BUILDING` (come `NET_ASSIGN_BUILDING`) e riga nel registro attività (`building_membership`, `MEMBERSHIP_REMOVED` / `MEMBERSHIP_ADDED` / `MEMBERSHIP_REACTIVATED`, con chi e quando). Un rifiuto non scrive nulla.
- **Rimettere = aggiungere di nuovo**: `POST /api/buildings/add` su un edificio tolto **riattiva lo stesso legame** (`valid_to`, `removed_at`, `removed_by` tornano vuoti, `added_by` è chi lo rimette, la data d'ingresso di prima resta) e risponde `reactivated: true`; niente duplicati. Il controllo «già nel portafoglio» ignora i legami tolti (il confronto con la data d'ingresso scelta rendeva un edificio tolto «ancora dentro»).
- **Elenchi**: `egid-status` dice «non nel portafoglio» per un edificio tolto, quindi la ricerca lo offre di nuovo.

### Web
- `add-buildings.ts`: l'aggancio `isAdmin` diventa `canAdd` (ADMIN o MANAGER; per il manager il portafoglio scelto è sempre uno dei suoi, il server lo ricontrolla). Casella, «+ Aggiungi», barra e scheda del registro compaiono anche al manager sul suo portafoglio.
- `remove-building.ts` + `remove-building-model.ts` (testi e decisioni senza DOM, prova `tools/test_remove_building_v0429.mjs`): nella scheda dell'edificio (riquadro «Nel portafoglio dal», `renderMembership`) il pulsante «Togli dal portafoglio», **solo se il server risponde `can_remove`**. Il dialogo (`<dialog id="rb-dialog">`, stile `iv-dialog iv-narrow`, già usato per «Respingi la fattura»): titolo «Togliere «…» dal portafoglio?», tre frasi (resta nello storico e non si cancella; sparisce da elenchi, mappa e «Oggi»; si può rimettere cercando l'edificio e premendo «Aggiungi»), focus iniziale su «Annulla», `aria-labelledby`/`aria-describedby`, Esc chiude e il focus torna al pulsante, pulsanti da 44 px, `role="alert"` per la frase di rifiuto. Se il server rifiuta, il dialogo resta aperto con **la frase del server** e rimane solo «Chiudi». Dopo la rimozione: avviso ««…» tolto dal portafoglio. Resta nello storico: si può rimettere.», la scheda si chiude, numeri, elenco e mappa si rileggono.
- Piccola correzione collegata: il riquadro «Nel portafoglio dal» (e il nuovo pulsante) ora compare anche quando il registro federale non è raggiungibile (prima dipendeva dalla riuscita della scheda pubblica).

### Fuori da questa versione
Un'azione «Togli» nella riga dell'elenco del portafoglio (oggi solo nella scheda); togliere più edifici in un passo; un elenco degli edifici tolti con «Rimetti» (oggi si rimette dalla ricerca); consultazione dei periodi chiusi di un edificio nella scheda.

### Verifica (v0.4.29)
- Controlli di contratto `V0429Checks2` (7): permessi di aggiunta e stato EGID per manager/analista/altro portafoglio; rimozione e ritorno sullo stesso legame; legame iniziato oggi; non aggiunto da lui; interventi e costi (frasi esatte, singolare/plurale), amministratore con dati collegati; idempotenza e diritti; colonne e ripetibilità del passo. `V0426Checks1` aggiornato: il controllo «il manager non può aggiungere» vale ora per analista e altro portafoglio.
- HTTP: `tools/test_api_v0429_portfolio.py`; `tools/test_api_security_v0443.py` aggiornato (egid-status e aggiunta del manager sul proprio portafoglio, nuova rotta nell'elenco delle rotte coperte).
- Browser: `tools/browser_togli_v0429.mjs` (responsabile, rifiuto, amministratore, telefono 390 px, analista). In questo ambiente il registro federale non è raggiungibile: la ricerca è sostituita da una risposta fissa con edifici della banca dati; stato, aggiunta e rimozione sono il vero server.
