# Verifica della v0.4.3

Eseguita il 20.11.2026 su Linux x64 (.NET SDK 10, Node 22, Chrome senza schermo), su una copia pulita di questo albero.
Le prove online hanno interrogato davvero `api3.geo.admin.ch` con un edificio reale di Mendrisio (Via Municipio 13, EGID 11158706).

## Controlli automatici

| Controllo | Esito |
|---|---|
| `tsc --noEmit` + `vite build` | nessun errore |
| `npm audit --omit=dev` | 0 vulnerabilità |
| `dotnet build SwissFm.sln -c Release` | 0 errori, 0 avvisi |
| `dotnet list package --vulnerable --include-transitive` | nessun pacchetto vulnerabile noto |
| Controlli di contratto | 41 superati, 0 falliti, 20 saltati |
| Test dei modelli (`tools/test_*.mjs`) | 18 eseguiti, 18 superati; `test_map_cold_overview_v041.mjs` non eseguibile qui (percorsi di un'altra macchina) |
| Test SQL (3 file) | superati |
| `tools/test_users_four_eyes_v0321.py` | 29 su 29 |
| `tools/test_functional_v042.py` (con archivio locale presente) | 96 su 96 |
| **Nuovo:** `tools/test_online_registry_v043.py` (senza GeoPackage, banca dati vuota) | 21 su 21 |

## Senza GeoPackage, partendo da zero

Cartella del pacchetto Windows con la build Linux: banca dati creata con `--prepare`, un amministratore, un MANAGER.

- Nel browser, come amministratore: «Crea portafoglio» → ricerca «Via Municipio 13 Mendrisio» → scheda dell'edificio letta dal registro federale →
  «Aggiungi a …» → l'edificio compare nel portafoglio e sulla mappa, colorato; «Nuovo intervento» attivo. Nessun errore in tutta la sessione.
- Un MANAGER vede la scheda ma non può creare portafogli né aggiungere edifici (anche via chiamata diretta: 403).
- Senza accesso la ricerca online è rifiutata (401) e l'interfaccia invita ad accedere.
- EGID inesistente o non valido, edificio già nel portafoglio, portafoglio inesistente: rifiutati con una frase.

## Correzioni del beta test, ricontrollate

| Difetto | Prova | Esito |
|---|---|---|
| Programma che non parte senza GeoPackage | avvio senza il file | parte, registro online |
| Quadro del portafoglio lento | stessa banca dati con 1 960 fatture, vecchio e nuovo programma | 3 179 ms → 214 ms; risposta identica (stesso SHA-256) per 2026, 2025 e Svizzera |
| Assegnatario | utente di sola lettura, utente senza accesso | rifiutati; nome esterno scritto a mano ancora ammesso |
| Password sbagliata / troppi tentativi | nel browser | «Nome utente o password non corretti.» / messaggio che dice di attendere |
| Programma spento a pagina aperta | nel browser | «Programma non raggiungibile…» |
| Porta occupata, banca dati mancante o danneggiata | avvio | una frase, codice d'uscita diverso da zero |
| Risposta senza accesso | chiamata diretta | «Accesso richiesto» |
| Controllo eseguito nel futuro / scadenza prima dell'esecuzione | chiamata diretta | rifiutati |
| Tasto Tab sotto il gestionale | nel browser | i primi 10 Tab restano nel gestionale |
| Regressioni | 4 568 richieste alterate; 57 controlli di sicurezza; uso contemporaneo | 0 errori del programma; 55 superati (restano cookie senza `Secure` su http locale e, prima della correzione, l'intestazione `Server`); una sola approvazione su 15 simultanee |

Rettifica rispetto al rapporto di beta test: l'assegnazione a un nome che non è un utente non era un difetto. L'interfaccia prevede
l'assegnatario «esterno» a testo libero; la regola nuova riguarda solo i nomi che corrispondono a un utente del programma.
Anche «comando sconosciuto con codice d'uscita 0» era un errore di lettura mio: il codice era già 1.

## Limiti del registro online

- La ricerca federale è tollerante: per un testo senza senso può comunque proporre indirizzi in altre parti della Svizzera.
- Il registro non si può filtrare per attributi: niente punti di tutti gli edifici, niente conteggi per categoria o per area.
- Un edificio aggiunto resta com'era nel registro quel giorno.
- Se il servizio federale cambia formato o non risponde, ricerca e «Aggiungi» non funzionano; il resto del programma sì.
- Un edificio senza EGID (per esempio non ancora registrato) non si può aggiungere dall'interfaccia.

## Non verificato

- **Windows**: eseguibile e file `.cmd` mai avviati su Windows; `5_Copia_di_sicurezza.cmd` è nuovo e usa PowerShell per la data nel nome del file.
- Un solo edificio reale aggiunto; nessuna prova con decine di edifici o con edifici a più ingressi.
- Mappa con GeoPackage reale (non disponibile); con il file di prova ridotto il gestionale funziona, la scheda REA locale no.
- Safari, Firefox, telefono reale, persone reali, uso prolungato.
- Non corretti: limiti di lunghezza dei testi, conferma alla chiusura di un modulo già scritto, contrasti e nomi accessibili sul telefono, riconciliazione contabile.
- Nessuna revisione di sicurezza o privacy indipendente.
