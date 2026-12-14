# SwissFM Geo — superficie dell'API

Data: **28.11.2026** · Versione: **v0.4.21** (`README.md` riga 1, `src/SwissFm.Domain/Core.cs`)
Fonte unica: `src/SwissFm.Api/Program.cs` (tutte le rotte `app.MapGet/MapPost/MapMethods`). La colonna «Riga» rimanda a quel file.

**Conteggio.** Il file ha 131 chiamate `app.Map*`: 12 rotte geo sono dichiarate due volte (ramo senza GeoPackage righe 593–610, ramo con GeoPackage righe 616–637) e la radice `/` ha due varianti (898 e 900). Le rotte distinte sono **124 coppie metodo + percorso sotto `/api`** (62 GET, 62 POST; v0.4.29: + `POST /api/buildings/remove`, + `POST /api/fm/contract-late`; v0.4.30: + 2 GET e 4 POST della telemetria in diretta), di cui **3 dismesse** (rispondono 410) e 121 in uso, più la radice statica `/` (GET e HEAD) che non è API e non è contata. Questa tabella ha una riga per ogni coppia metodo + percorso.

## Regole comuni

Le regole stanno nei due middleware di `Program.cs` (righe 355–481) e non si ripetono nelle righe della tabella.

- **Solo localhost.** Il server ascolta solo `localhost:8765` (`ListenLocalhost`, riga 313). L'intestazione `Host` deve essere `127.0.0.1` o `localhost`, altrimenti 400 (riga 375). Non esiste CORS (nessun `AddCors`). `appsettings.json`: `AllowedHosts` = `localhost;127.0.0.1`.
- **Origin.** Sulle richieste POST/PUT/PATCH/DELETE, se l'intestazione `Origin` c'è deve essere uguale a `schema://host` della richiesta, altrimenti 403; se manca la richiesta passa (righe 376–380). Vale anche per il login.
- **Metodo.** Un metodo HTTP non scritto in maiuscolo è rifiutato con 405; anche il 405 del routing (metodo non previsto per quell'indirizzo) ha il corpo JSON `{error, code: METHOD_NOT_ALLOWED, request_id}` (v0.4.28).
- **Sessione e CSRF sulle scritture.** Ogni POST sotto `/api`, tranne `POST /api/auth/login`, richiede il cookie di sessione `swissfm_net_sid` (altrimenti 401) e l'intestazione `X-CSRF-Token` uguale al valore consegnato dal login (altrimenti 403), controllati prima della rotta (righe 381–389). Il token CSRF è per sessione. Le GET non hanno CSRF.
- **Sessione.** Token casuale di 256 bit, cookie HttpOnly e SameSite=Strict (`Secure` solo se la richiesta è HTTPS), validità 8 ore. A ogni richiesta sessione e utente (non disattivato) sono riletti dal database (`AuthService.FromCookie`, `Security.cs` 359–370).
- **Ruoli e portafogli.** `ADMIN` vede tutti i portafogli; `MANAGER` e `ANALYST` solo quelli assegnati (`fm_user_portfolios`). `ANALYST` è sola lettura: ogni controllo con `edit:true` lo rifiuta con 403 (`Security.cs` 384–388); non c'è altro controllo di ruolo nelle scritture, salvo dove la riga dice «ADMIN». Ai lettori sono nascosti i canali di telemetria non di classe `BUILDING` (telemetria, allarmi, energia, diagnosi, stato, mappa).
- **Portafoglio ed edificio.** «Lettura/Scrittura portafoglio» = `RequirePortfolio` (ACL; la scrittura esclude `ANALYST`). «Lettura/Scrittura edificio» = in più l'edificio deve far parte del portafoglio alla data di oggi (`RequireBuilding`). Le risorse (componenti, contatori, contratti, controlli, fatture, ecc.) si riconoscono per `fm_resource_scopes`: una risorsa di un altro portafoglio risponde come una assente.
- **Quattro occhi.** Dove la riga dice «quattro occhi» chi approva, verifica o chiude deve essere una persona diversa dal creatore.
- **`InputGuard`.** Ogni POST sotto `/api` tranne il login ha il corpo letto e controllato prima della rotta: JSON in UTF-8, nessun carattere di controllo (a capo e tabulazioni solo in `description`, `notes`, `note`), nessun carattere invisibile o bidirezionale, testi al massimo 4000 caratteri dove il campo non ha un limite proprio (righe 465–481, `Core.cs` 288 e seguenti). Le query non passano da `InputGuard`: i parametri li controlla la singola rotta (tipo e, dove previsto, lunghezza).
- **Limite del corpo.** 1 MiB (Kestrel `MaxRequestBodySize`, riga 315, più controllo esplicito righe 469 e 475): oltre, 400 «La richiesta è troppo grande». Gli allegati (`POST /api/fm/evidence`) sono in base64 e valgono al massimo 512 KiB decodificati.
- **Idempotency-Key.** Obbligatoria, da 16 a 96 caratteri (altrimenti 400), solo su sette rotte: `POST /api/assets`, `POST /api/documents`, `POST /api/documents/{id}/verify`, `POST /api/documents/{id}/reject`, `POST /api/fm/orders`, `POST /api/buildings/add` (v0.4.26), `POST /api/buildings/remove` (v0.4.29). Una ripetizione con lo stesso utente, la stessa operazione, la stessa chiave e lo stesso corpo restituisce la risposta già data; la stessa chiave con un corpo diverso è 409 (tabella `fm_idempotency`). Nessun'altra scrittura la accetta o la richiede.
- **Intestazioni di risposta.** Su ogni risposta: `X-Content-Type-Options: nosniff`, `Referrer-Policy: no-referrer`, `X-Frame-Options: DENY`, `Cache-Control: no-store`, `Content-Security-Policy` (righe 358–364). JSON in snake_case. Eccezione v0.4.28: i file sotto `/assets/` con hash nel nome (`nome-AbCdEfGh.js`) hanno `Cache-Control: public, max-age=31536000, immutable`; i file senza hash, `index.html` e tutte le API restano `no-store`. I file statici di testo (js, css, svg, json) sono compressi gzip/brotli se il browser lo accetta; le API e la pagina `/` mai. Le altre intestazioni e la CSP sono identiche.
- **Registro di sicurezza (v0.4.28).** `fm_security_events` riceve anche `NET_LOGIN_FAIL` (utente provato e motivo, mai la password), `NET_LOGIN_BLOCK` (pausa o server occupato) e `NET_DENIED` (403 di un utente con sessione: rotta e utente); al massimo una riga al minuto per tipo, utente e rotta e 120 righe al minuto in tutto. I comandi che cambiano utenti o permessi scrivono nell'evento `cli=<utente Windows>@<computer>; cmd=<comando>`.
- **Errori.** Corpo `{error, code, request_id}` (v0.4.28: `code` stabile, per i programmi; per esempio `UNSUPPORTED_MEDIA_TYPE`, `METHOD_NOT_ALLOWED`, `ATTACHMENT_CHECKSUM`, `SEARCH_INDEX_DAMAGED`, `REGISTRY_UNAVAILABLE`, `REGISTRY_BAD_RESPONSE`, `REGISTRY_RATE_LIMIT`, `FEATURE_DISABLED`). 400 argomento non valido; 401 sessione assente; 403 non autorizzato; 404 non trovato; 409 conflitto o regola del dominio; 415 non JSON (v0.4.28: anche sulle sei rotte che leggono il corpo a mano); 429 troppe richieste (anche il limite locale delle ricerche federali); 502/503 registro federale o funzione spenta. Un errore 5xx dice solo «Operazione non disponibile», salvo gli errori del registro federale, che hanno la loro frase e il loro codice (righe 420–453). Un allegato con checksum errato o un indice di ricerca non integro sono errori locali: 500 con il proprio `code` e la propria frase, mai «Servizio federale non disponibile». Il registro federale: tempo scaduto 503, JSON illeggibile 502, limite locale 429. Una funzione spenta (503) e un `NotSupportedException` qualsiasi del framework (500) sono distinti. Una richiesta chiusa dal browser non produce risposta né errore nel log.

Legenda della colonna «Scrive»: **Sì** = modifica la banca dati; **No** = sola lettura. Con «+ Idem.» la Idempotency-Key è obbligatoria.

## Accesso (3)

| Metodo | Percorso | A che cosa serve | Chi può chiamarla | Scrive | Riga |
|---|---|---|---|---|---|
| POST | `/api/auth/login` | Apre la sessione, imposta il cookie e restituisce utente e `csrf`. | Pubblica; senza CSRF; Content-Type JSON (415); limitatore per utente, 429 | Sì (sessione, evento `NET_LOGIN`) | 491 |
| GET | `/api/auth/me` | Utente della sessione e token `csrf`. | Sessione | No | 517 |
| POST | `/api/auth/logout` | Chiude la sessione e cancella il cookie. | Sessione | Sì (sessione, evento `NET_LOGOUT`) | 532 |

## Utenti (2)

| Metodo | Percorso | A che cosa serve | Chi può chiamarla | Scrive | Riga |
|---|---|---|---|---|---|
| POST | `/api/auth/me/display-name` | L'utente cambia il proprio nome visualizzato (vuoto = cancella). | Sessione | Sì | 522 |
| POST | `/api/users/{uid}/display-name` | Cambia il nome visualizzato di un utente attivo. | Sessione: il proprio id con qualsiasi ruolo; l'id di un altro solo `ADMIN`. Un utente disattivato risponde 404 | Sì | 527 |

Vincoli del nome: al massimo 80 caratteri (solo nell'applicazione), solo lettere, spazio, apostrofo, trattino e punto, non uguale a nome utente o nome di altri (409). Gli utenti non si creano via HTTP: solo da riga di comando (`--add-user`, `--grant-portfolio`, `--reset-user`).

## Portafoglio ed edifici (20)

| Metodo | Percorso | A che cosa serve | Chi può chiamarla | Scrive | Riga |
|---|---|---|---|---|---|
| GET | `/api/portfolios` | Portafogli visibili all'utente. | Sessione (ADMIN: tutti) | No | 646 |
| GET | `/api/portfolio/{pid}/overview` | Riepilogo del portafoglio per anno e regione. | Lettura portafoglio | No | 647 |
| GET | `/api/portfolio/{pid}/building/{bid}/management` | Scheda di gestione dell'edificio (elenchi paginati). | Lettura edificio | No | 649 |
| POST | `/api/portfolios` | Crea un portafoglio. | `ADMIN` | Sì | 651 |
| POST | `/api/buildings/add` | Mette l'edificio (EGID) nel portafoglio. Se l'EGID è già in `buildings` non chiede nulla al registro e riusa nome, Comune e posizione salvati (nessuna sovrascrittura); solo per un EGID nuovo legge geo.admin.ch (Comune mancante: 502; troppe richieste: 429). Corpo `{portfolio_id, egid, valid_from?}`, data non nel futuro e non prima del 1900 (come `membership-start`: prima del 2000 risponde «Data non valida»), risposta `{building_id, membership_id, created, name, located, coordinate_source, shared, reactivated}` (`shared`: era già in un altro portafoglio con appartenenza non chiusa prima di oggi; `reactivated` v0.4.29: l'edificio era stato tolto con «Togli dal portafoglio» e torna sullo stesso legame, senza duplicato, con la data d'ingresso di prima); già nel portafoglio 409. Stessa chiave e stesso corpo: stessa risposta; stessa chiave e corpo diverso: 409. | `ADMIN` su ogni portafoglio; `MANAGER` solo sui portafogli che gli sono assegnati (v0.4.29; altrimenti 403, controllato dal server); `ANALYST` 403. Chiama geo.admin.ch solo per EGID nuovi | Sì + Idem. | 647 |
| POST | `/api/buildings/remove` | **v0.4.29 «Togli dal portafoglio».** Corpo `{portfolio_id, building_id}`. L'edificio non si cancella: l'appartenenza finisce ieri (`valid_to`, il filtro che elenchi, mappa e «Oggi» applicano già) e registra chi e quando (`removed_by`, `removed_at`); gli esercizi passati restano consultabili. Evento `NET_REMOVE_BUILDING` nel registro di sicurezza e `MEMBERSHIP_REMOVED` nel registro attività. Un'appartenenza iniziata oggi diventa un periodo di lunghezza zero (ieri). Rimettere = `POST /api/buildings/add` (riattiva). Risposta `{building_id, portfolio_id, membership_id, removed, removed_on, valid_to}`. Stessa chiave e stesso corpo: stessa risposta; stessa chiave e corpo diverso: 409. Rifiuti 409 con `code` e frase italiana: `BUILDING_NOT_IN_PORTFOLIO` (non è nel portafoglio o già tolto), e solo per il `MANAGER`: `REMOVE_NOT_ADDED_BY_YOU` (non l'ha aggiunto lui), `REMOVE_HAS_INTERVENTIONS` («L'edificio ha già 3 interventi: solo l'amministratore può toglierlo.»: ordini di lavoro, piani di manutenzione, voci di investimento del portafoglio), `REMOVE_HAS_COSTS` (fatture e voci di costo del portafoglio, budget, spese storiche, contratti, letture dei contatori); `REMOVE_PERIOD_CONFLICT` (caso raro). Edificio inesistente 404. | `ADMIN` sempre; `MANAGER` su un suo portafoglio solo alle condizioni sopra (portafoglio non suo 403); `ANALYST` 403 | Sì + Idem. | 667 |
| GET | `/api/portfolio/{pid}/egid-status` | `?egids=1,2,3` (da 1 a 50, doppioni uniti, non validi 400): per ogni EGID `{egid, known, in_portfolio, in_other}`; «in» = appartenenza con `valid_to` vuoto o non prima di oggi (un edificio tolto non è «in»). | `ADMIN`; `MANAGER` del portafoglio (v0.4.29; altri portafogli e `ANALYST` 403) | No | 675 |
| POST | `/api/membership` | Assegna un edificio a un portafoglio con date e prova. | `ADMIN` | Sì | 653 |
| POST | `/api/membership/close` | Chiude l'appartenenza di un edificio. | `ADMIN` | Sì | 655 |
| GET | `/api/portfolio/{pid}/building/{bid}/membership` | Data d'ingresso dell'edificio, se si può cambiare (`can_change`, solo ADMIN) e, v0.4.29, se chi chiede può toglierlo dal portafoglio (`can_remove`: ADMIN sempre, MANAGER alle condizioni di `buildings/remove`). | Lettura edificio | No | 585 |
| POST | `/api/buildings/membership-start` | Cambia la data d'ingresso dell'edificio nel portafoglio. | `ADMIN` | Sì | 587 |
| POST | `/api/areas` | Aggiunge una superficie a un edificio. | Scrittura edificio | Sì | 657 |
| POST | `/api/areas/close` | Chiude una superficie. | Scrittura edificio | Sì | 659 |
| POST | `/api/assets` | Crea un componente (voto tecnico 1–5). | Scrittura edificio | Sì + Idem. | 661 |
| GET | `/api/fm/{pid}/condition/board` | Pagina «Stato»: edifici, dettaglio di uno e piano investimenti. | Lettura portafoglio (con `building`: edificio) | No | 727 |
| POST | `/api/fm/condition/assess` | Registra una valutazione dello stato di un componente. | Scrittura edificio | Sì | 729 |
| POST | `/api/fm/condition/lifecycle` | Imposta la vita utile di un componente. | Scrittura edificio | Sì | 731 |
| POST | `/api/fm/investments` | Crea una voce del piano investimenti (bozza). | Scrittura edificio | Sì | 733 |
| POST | `/api/fm/investments/action` | Approva, ritira o dichiara realizzata una voce. | Scrittura edificio; `APPROVE` quattro occhi; ritirare una voce approvata propria è vietato | Sì | 735 |
| POST | `/api/fm/renewal-fund` | Registra il saldo del fondo di rinnovamento. | Scrittura edificio | Sì | 737 |
| POST | `/api/fm/renewal-fund/withdraw` | Ritira un saldo del fondo registrato. | Scrittura portafoglio (e edificio del saldo) | Sì | 739 |

## Mappa e posizioni (5)

| Metodo | Percorso | A che cosa serve | Chi può chiamarla | Scrive | Riga |
|---|---|---|---|---|---|
| GET | `/api/fm/{pid}/map` | I sette temi della mappa per ogni edificio, in una lettura. | Lettura portafoglio | No | 746 |
| GET | `/api/fm/{pid}/map.geojson` | Gli stessi dati come file GeoJSON (WGS84) per QGIS, scaricato come allegato. | Lettura portafoglio | No | 748 |
| GET | `/api/fm/{pid}/buildings/status` | Stato operativo di ogni edificio (critico, avviso, ok). | Lettura portafoglio | No | 743 |
| GET | `/api/fm/{pid}/buildings/{bid}/positions` | Posizione dell'edificio e storia dei cambi. | Lettura edificio | No | 755 |
| POST | `/api/fm/buildings/position` | Imposta la posizione (E/N LV95 oppure lat/lon) con nota; 409 `POSITION_FAR` se lontana, da confermare con `confirm_far`. | Scrittura edificio (ANALYST rifiutato per primo) | Sì | 757 |

## Interventi, piani, controlli e allegati (23)

| Metodo | Percorso | A che cosa serve | Chi può chiamarla | Scrive | Riga |
|---|---|---|---|---|---|
| GET | `/api/fm/service-codes` | Elenco dei codici servizio. | Sessione (nessun portafoglio) | No | 710 |
| GET | `/api/fm/{pid}/queue` | Coda del giorno (`as_of`). | Lettura portafoglio | No | 712 |
| GET | `/api/fm/{pid}/building/{bid}` | Operatività dell'edificio per anno. | Lettura edificio | No | 714 |
| GET | `/api/fm/{pid}/orders` | Elenco interventi con filtri, ordinamento e pagine. | Lettura portafoglio | No | 716 |
| GET | `/api/fm/{pid}/orders/counts` | Contatori per i filtri e le colonne. | Lettura portafoglio | No | 723 |
| GET | `/api/fm/{pid}/orders/{oid}` | Dettaglio di un intervento e passaggi consentiti. | Lettura edificio | No | 777 |
| GET | `/api/fm/{pid}/orders/{oid}/events` | Cronologia dell'intervento (stati, ore, allegati, materiale). | Lettura edificio | No | 779 |
| GET | `/api/fm/{pid}/assignees` | Utenti che possono ricevere un intervento. | Lettura portafoglio | No | 725 |
| GET | `/api/fm/{pid}/inbox` | «Oggi»: scadenze e cose che aspettano una seconda persona. | Lettura portafoglio | No | 759 |
| GET | `/api/fm/{pid}/choices` | Scelte per i moduli della scheda edificio (`building` obbligatorio). | Lettura edificio | No | 762 |
| GET | `/api/fm/{pid}/approvals` | Elenco «Da approvare» (`kind` = invoices, budgets o investments), con pagina o cursore `after`. | Lettura portafoglio | No | 767 |
| POST | `/api/fm/orders` | Crea un intervento (bozza). | Scrittura edificio | Sì + Idem. | 787 |
| POST | `/api/fm/orders/transition` | Cambia lo stato di un intervento. | Scrittura edificio; la chiusura (`DONE`→`CLOSED`) va fatta da chi non l'ha creato | Sì | 793 |
| POST | `/api/fm/orders/time` | Registra ore su un intervento assegnato, in corso o eseguito. | Scrittura edificio | Sì | 795 |
| POST | `/api/fm/orders/material` | Registra materiale su un intervento (stessi stati). | Scrittura edificio | Sì | 797 |
| GET | `/api/fm/{pid}/plans` | Elenco dei piani periodici. | Lettura portafoglio | No | 781 |
| POST | `/api/fm/plans` | Crea un piano periodico. | Scrittura edificio | Sì | 799 |
| POST | `/api/fm/plans/action` | Sospende, riprende o chiude un piano. | Scrittura edificio | Sì | 801 |
| GET | `/api/fm/{pid}/controls` | Elenco dei controlli. | Lettura portafoglio | No | 784 |
| POST | `/api/controls` | Registra un controllo; l'eventuale componente deve essere dello stesso edificio. | Scrittura edificio | Sì | 674 |
| POST | `/api/fm/asset-specs` | Scheda tecnica di un componente (inserisce o aggiorna). | Scrittura edificio | Sì | 803 |
| POST | `/api/fm/evidence` | Carica un allegato (PDF, PNG o JPEG, firma verificata, 512 KiB) su componente, contratto, controllo, fattura o intervento dello stesso edificio. | Scrittura edificio | Sì | 822 |
| GET | `/api/fm/{pid}/evidence/{eid}` | Scarica un allegato (controllo del checksum). | Lettura edificio | No | 824 |

## Costi e fatture (10)

| Metodo | Percorso | A che cosa serve | Chi può chiamarla | Scrive | Riga |
|---|---|---|---|---|---|
| GET | `/api/fm/{pid}/costs/board` | Bacheca Costi per anno: budget, speso, fatture, mesi. | Lettura portafoglio | No | 741 |
| POST | `/api/fm/budgets` | Crea una riga di budget (bozza). | Scrittura portafoglio (con `building`: edificio, presente nell'anno) | Sì | 816 |
| POST | `/api/fm/budgets/approve` | Approva un budget in bozza. | Scrittura portafoglio; quattro occhi | Sì | 818 |
| POST | `/api/fm/budgets/withdraw` | Ritira un budget con motivo e prova. | Scrittura portafoglio; un budget approvato non lo ritira il suo autore | Sì | 820 |
| POST | `/api/documents` | Registra una fattura con righe e ripartizioni (da verificare). | Scrittura portafoglio (e edificio di ogni ripartizione, presente nell'anno) | Sì + Idem. | 676 |
| POST | `/api/documents/{id}/verify` | Verifica una fattura (attestazione interna). | Scrittura portafoglio; quattro occhi (revisore diverso dal creatore) | Sì + Idem. | 682 |
| POST | `/api/documents/{id}/reject` | Respinge (un collega) o ritira (il creatore) una fattura ancora da verificare, con motivo. | Scrittura portafoglio | Sì + Idem. | 689 |
| GET | `/api/fm/{pid}/invoice-duplicates` | Cerca possibili doppioni (`supplier`, `ref`, `amount`, `date`). | Lettura portafoglio | No | 703 |
| GET | `/api/fm/{pid}/invoice-context` | Fornitori usati e contratti in corso per il modulo fattura. | Lettura portafoglio (con `building`: edificio) | No | 705 |
| POST | `/api/ledger/reconcile` | Chiusura annuale con sigillo. **Bloccata** finché la parità hash non è provata. | Qualsiasi sessione: risponde 503 sempre, prima di ogni controllo di ruolo | No (oggi non arriva a scrivere) | 707 |

Gli elenchi «Da approvare» delle fatture sono in `/api/fm/{pid}/approvals` (gruppo Interventi).

## Contratti e fornitori (7)

| Metodo | Percorso | A che cosa serve | Chi può chiamarla | Scrive | Riga |
|---|---|---|---|---|---|
| GET | `/api/fm/{pid}/contracts` | Contratti con date di disdetta e avvisi. Dalla v0.4.29 ogni contratto ha `late_pending` (disdetta tardiva in attesa: chi, quando, `can_confirm`), `late` (confermata) e `late_invoices` (fatture dello stesso fornitore sull'edificio con data dopo il termine: conteggio, totale, elenco; «da contestare o stornare»); `alerts` ha `late_pending` e `late_invoices`. | Lettura portafoglio (con `building`: edificio) | No | 696 |
| POST | `/api/contracts` | Registra un contratto. | Scrittura edificio | Sì | 672 |
| POST | `/api/fm/contract-notice` | Dati della disdetta di un contratto (preavviso, rinnovo, regola). | Scrittura edificio | Sì | 698 |
| POST | `/api/fm/contract-decision` | Decisione sul termine in corso: rinnovare, disdire, rinegoziare o ritirarla. Dalla v0.4.29 con `decision=TERMINATE` sull'ultimo termine passato (anche dopo il termine) registra una disdetta tardiva: campi `received_on` (data di ricezione da parte dell'altra parte, quella che conta) e `proof` (prova), `sent_on` facoltativa; crea una richiesta in attesa (`late_status=PENDING`), non una decisione. `decision=REOPEN` sul termine di una richiesta in attesa la annulla. | Scrittura edificio | Sì | 815 |
| POST | `/api/fm/contract-late` | Disdetta tardiva in attesa (v0.4.29): `action` = `CONFIRM` (scrive la disdetta; deve farlo un'altra persona, non chi l'ha proposta: 403 «Quattro occhi») oppure `REJECT` (serve `note` con il motivo). Corpo: `portfolio_id`, `contract_id`, `request_id`, `action`, `note`. | Scrittura edificio (conferma: persona diversa dal proponente) | Sì | 818 |
| POST | `/api/fm/contract-terms` | Condizioni economiche del contratto (importo, periodicità, SLA). | Scrittura edificio | Sì | 807 |
| POST | `/api/fm/suppliers` | Registra un fornitore. | Scrittura portafoglio | Sì | 805 |

## Contatori ed energia (10)

| Metodo | Percorso | A che cosa serve | Chi può chiamarla | Scrive | Riga |
|---|---|---|---|---|---|
| POST | `/api/meters` | Registra un contatore. | Scrittura edificio | Sì | 668 |
| POST | `/api/meters/consumption` | Registra un periodo di consumo di un contatore. | Scrittura edificio | Sì | 670 |
| POST | `/api/fm/meter-indexes` | Registra una lettura (indice) di contatore, non nel futuro. | Scrittura edificio | Sì | 809 |
| POST | `/api/fm/meter-indexes/annul` | Annulla una lettura inserita per errore (resta tra le annullate). | Scrittura edificio | Sì | 814 |
| GET | `/api/fm/{pid}/meter-readings` | Letture dei contatori di un edificio (`building` obbligatorio). | Lettura edificio | No | 812 |
| GET | `/api/fm/{pid}/energy/board` | Profilo energetico di un edificio (`building` obbligatorio). | Lettura edificio | No | 875 |
| GET | `/api/fm/{pid}/energy/overview` | Panoramica energetica del portafoglio, da inizio anno. | Lettura portafoglio (con `building`: edificio) | No | 877 |
| GET | `/api/fm/{pid}/energy/profile` | Curva a 15 minuti di un canale (`point_id`, `from`, `to`). | Lettura edificio del canale | No | 879 |
| GET | `/api/fm/{pid}/energy/compare` | Confronto fra due periodi dello stesso canale. | Lettura edificio del canale | No | 882 |
| GET | `/api/fm/{pid}/energy/hdd-summary` | Gradi-giorno di riscaldamento (`building_id`, stazione, metodo). | Lettura edificio | No | 886 |

## Telemetria e allarmi (15)

| Metodo | Percorso | A che cosa serve | Chi può chiamarla | Scrive | Riga |
|---|---|---|---|---|---|
| GET | `/api/fm/telemetry/catalog` | Catalogo di canali, metriche e unità. | Sessione (nessun portafoglio) | No | 830 |
| GET | `/api/fm/{pid}/telemetry/building/{bid}` | Dispositivi e canali di un edificio. | Lettura edificio (ai lettori solo canali `BUILDING`) | No | 832 |
| GET | `/api/fm/{pid}/telemetry/series` | Letture di un canale (`point_id`, `from`, `to`, `limit` 1–500). | Lettura edificio del canale | No | 835 |
| GET | `/api/fm/{pid}/telemetry/consumption` | Consumo di un canale in un periodo. | Lettura edificio del canale | No | 839 |
| POST | `/api/fm/telemetry/devices` | Registra un dispositivo. | Scrittura edificio | Sì | 843 |
| POST | `/api/fm/telemetry/points` | Registra un canale di misura. | Scrittura edificio | Sì | 846 |
| POST | `/api/fm/telemetry/samples` | Importa da 1 a 500 letture in un canale attivo. | Scrittura edificio del canale | Sì | 849 |
| POST | `/api/fm/telemetry/degree-days` | Registra un valore di gradi-giorno. | Scrittura edificio | Sì | 852 |
| GET | `/api/fm/{pid}/telemetry/live/building/{bid}` | v0.4.30 · Stato del collegamento ai sensori (stato, frase, contatori) e collegamenti canale ↔ indirizzo del sensore di un edificio. | Lettura edificio (i canali riservati non compaiono agli analisti) | No | v0.4.30 |
| POST | `/api/fm/telemetry/live/bindings` | v0.4.30 · Collega un canale (origine sensore o contatore, attivo, non già collegato) all'indirizzo esatto di un sensore. 409 `LIVE_POINT_ORIGIN`, `LIVE_POINT_INACTIVE`, `LIVE_ALREADY_BOUND`. | Scrittura edificio del canale | Sì | v0.4.30 |
| POST | `/api/fm/telemetry/live/bindings/{id}/retire` | v0.4.30 · Toglie un collegamento (resta nello storico). 409 `LIVE_ALREADY_RETIRED`. | Scrittura edificio del canale | Sì | v0.4.30 |
| GET | `/api/fm/{pid}/telemetry/occupancy/building/{bid}` | v0.4.30 · Stime degli occupanti di un edificio. Agli analisti risponde con elenco vuoto e `restricted=true`. | Lettura edificio | No | v0.4.30 |
| POST | `/api/fm/telemetry/occupancy-models` | v0.4.30 · Crea il canale calcolato «Occupanti stimati» accanto a un canale di CO₂ (volume e ricambi d'aria dichiarati). 409 `OCC_NOT_CO2`, `OCC_ALREADY`. | Scrittura edificio del canale | Sì | v0.4.30 |
| POST | `/api/fm/telemetry/occupancy-models/{id}/retire` | v0.4.30 · Toglie una stima (il canale e le stime già scritte restano). 409 `OCC_ALREADY_RETIRED`. | Scrittura edificio | Sì | v0.4.30 |
| GET | `/api/fm/{pid}/alarms/building/{bid}` | Regole e casi di allarme di un edificio. | Lettura edificio | No | 857 |
| GET | `/api/fm/{pid}/alarms` | Casi di allarme con filtri e pagine. | Lettura portafoglio | No | 860 |
| POST | `/api/fm/alarms/rules` | Crea una regola (bozza; nessun comando verso impianti). | Scrittura edificio del canale | Sì | 864 |
| POST | `/api/fm/alarms/rules/action` | Approva, attiva o disattiva una regola. | Scrittura edificio; `APPROVE` quattro occhi | Sì | 866 |
| POST | `/api/fm/alarms/evaluate` | Valuta subito le regole di un edificio e può aprire casi. | Scrittura edificio | Sì | 868 |
| POST | `/api/fm/alarms/cases/action` | Prende in carico, risolve o segna falso positivo. | Scrittura edificio | Sì | 870 |
| POST | `/api/fm/alarms/cases/work-order` | Crea o collega l'intervento di un caso. | Scrittura edificio | Sì | 872 |

## Diagnosi (1)

| Metodo | Percorso | A che cosa serve | Chi può chiamarla | Scrive | Riga |
|---|---|---|---|---|---|
| GET | `/api/fm/{pid}/diagnostics` | Regole di diagnosi su contatori, canali, costi e interventi, con reperti. | Lettura portafoglio (con `building`: edificio del portafoglio) | No | 583 |

## Registro federale e catalogo geografico (17)

Con il GeoPackage in `data/` le rotte `/api/geo/*` rispondono dall'archivio locale in sola lettura; senza di esso (modalità online, `localRegistry=false`, riga 264) rispondono dal registro federale su richiesta o con dati vuoti. La colonna «Chi può chiamarla» dice i due casi.

| Metodo | Percorso | A che cosa serve | Chi può chiamarla | Scrive | Riga |
|---|---|---|---|---|---|
| GET | `/api/registry/mode` | Dice se c'è il GeoPackage locale o si usa il registro online. | Pubblica | No | 539 |
| GET | `/api/geo/status` | Stato del catalogo. | Pubblica (online: valore costante `ONLINE`) | No | 616 / 593 |
| GET | `/api/geo/municipalities` | Comuni del catalogo. | Pubblica (online: elenco vuoto) | No | 617 / 594 |
| GET | `/api/geo/layers` | Livelli di sfondo e sovrapposizioni. | Pubblica | No | 618 / 595 |
| GET | `/api/geo/search-filters` | Filtri della ricerca (comuni, categorie). | Pubblica (online: vuoti) | No | 620 / 596 |
| GET | `/api/geo/search-v2` | Ricerca per indirizzo/EGID con pagine e filtri. | Con GeoPackage pubblica; online sessione | No | 621 / 597 |
| GET | `/api/geo/search` | Ricerca per EGID/comune. | Con GeoPackage pubblica; online sessione | No | 625 / 599 |
| GET | `/api/geo/building` | Un edificio per EGID. | Con GeoPackage pubblica; online sessione | No | 626 / 601 |
| GET | `/api/geo/building-dossier` | Scheda dell'edificio per EGID. | Con GeoPackage pubblica; online sessione | No | 627 / 603 |
| GET | `/api/geo/viewport` | Edifici nell'area visibile (`bbox`, filtri). | Pubblica (online: insieme vuoto) | No | 628 / 605 |
| GET | `/api/geo/coordinates` | Interpreta una coordinata scritta a mano. | Pubblica | No | 633 / 607 |
| GET | `/api/geo/area-summary` | Conteggio degli edifici nell'area. | Pubblica (online: zeri con avviso) | No | 634 / 608 |
| GET | `/api/geo/federal-rea` | Consulta il registro federale per un EGID (chiama geo.admin.ch). | **Sessione**, in entrambe le modalità. Con GeoPackage l'EGID deve esistere nel catalogo e serve `SWISSFM_CONTACT` (email o `https://`); limite locale di 15 richieste al minuto, 8 s, risposta max 500 KB, cache 1 ora | No | 637 / 610 |
| GET | `/api/portfolio/{pid}/registry-check` | Esito dell'ultimo confronto con il registro per ogni edificio. | Lettura portafoglio | No | 555 |
| GET | `/api/portfolio/{pid}/building/{bid}/registry-history` | Valori presi dal registro per un edificio, dal più recente. | Lettura edificio | No | 557 |
| POST | `/api/buildings/registry-check` | Chiede al registro federale e confronta (a lotti; si ferma al limite di richieste). | Scrittura portafoglio ed edificio; non `ANALYST` | Sì (istantanee di confronto) | 559 |
| POST | `/api/buildings/registry-apply` | Riprende nei dati dell'edificio i campi scelti dall'ultima lettura (non più vecchia di un giorno). | `ADMIN` | Sì | 581 |

Rotte di altri gruppi che toccano il registro: `POST /api/buildings/add` (Portafoglio ed edifici).

## Sistema (1)

| Metodo | Percorso | A che cosa serve | Chi può chiamarla | Scrive | Riga |
|---|---|---|---|---|---|
| GET | `/api/health` | `READY`, oppure 503 `NOT_READY` con la frase da dare all'utente; `mode`, `ledger_attestation` = `PARITY_NOT_VERIFIED`. | Pubblica | No | 485 |

Fuori da `/api` (non contata): `GET` e `HEAD /` servono `web/dist/index.html`; senza `web/dist` rispondono con un testo che dice di scaricare di nuovo il pacchetto (righe 893–900). I file statici di `web/dist` sono serviti dal middleware.

## Rotte dismesse (3)

Rispondono 410 senza dati (righe 891–892), così non espongono mai dati privati senza ambito.

| Metodo | Percorso | Risposta | Chi può chiamarla | Riga |
|---|---|---|---|---|
| GET | `/api/summary` | 410 | Pubblica | 892 |
| GET | `/api/expenses` | 410 | Pubblica | 891 |
| POST | `/api/expenses` | 410, ma solo dopo i controlli comuni: senza sessione 401, senza CSRF 403 | Sessione + CSRF | 891 |

## Parametri e limiti verificati

- `GET /api/fm/{pid}/orders`: `status` (elenco con virgole tra DRAFT, OPEN, ASSIGNED, IN_PROGRESS, DONE, CLOSED, CANCELLED), `priority`, `building`, `q` (max 80), `overdue`, `mine` (`created` o `assigned`), `due_from`, `due_to`, `page` (1–10000), `page_size` (1–100, default 50), `sort`, `dir` (`OperationsService.cs` 674–690, 1273–1286; `Program.cs` 716–722).
- `GET /api/fm/{pid}/approvals`: `kind` obbligatorio, `page` 1–100000, `page_size` 1–100 con default 25, `after` (cursore) non insieme a `page` (`Program.cs` 767–776).
- `GET /api/fm/{pid}/plans` e `/controls`: `page` 1–10000, `page_size` 1–100, default 50.
- `GET /api/fm/{pid}/alarms`: `status` (RAISED, ACKNOWLEDGED, RESOLVED, FALSE_POSITIVE), `severity`, `building`, `page`, `page_size`. Il filtro `severity` accetta i valori che le regole salvano: INFO, WARNING, HIGH, CRITICAL (corretto nella v0.4.22; prima accettava LOW e NORMAL e rifiutava WARNING).
- Ogni errore di un numero fuori campo risponde 400 con una frase in italiano.
