# Rapporto cybersecurity - v0.4.43.2 (fase G, sicurezza delle API)

Questo rapporto descrive che cosa e' stato PROVATO, con quali comandi e con quale esito. Non e' una certificazione. Le prove sono nello strumento `tools/test_cybersecurity_v04432.py` (identificatori SEC-001 ... SEC-020 della specifica 0.4.43.2); la sezione «Rapporto 0.4.43.1» in fondo resta come storia.

## A. Come e' stata eseguita la suite di Geo (isolamento)
`tools/test_api_security_v0443.py` (239 controlli: autenticazione, sessioni, CSRF, ruoli, isolamento dei portafogli, richieste malevole, aggiunta di edifici) e' stata ESEGUITA davvero. Geo ascolta SOLO sulla porta 8765, scritta nel codice di Geo (che non si cambia): la 8765 del computer non va mai toccata. La suite quindi gira in uno spazio di rete privato: `python3 tools/test_api_security_v0443.py . <cartella> --rete-privata`, che si rilancia sotto `unshare -n --kill-child` e alza l'interfaccia di loopback. Nessuna asserzione e' stata indebolita: l'unica modifica e' la porta, ora letta da `SWISSFM_PORTA_GEO` (predefinita 8765), al posto del numero scritto nelle asserzioni. Esito: TOTALE PASS=239 FAIL=0.
`test_cybersecurity_v04432.py` la esegue come sottoprocesso e ASSEGNA ogni riga a un solo SEC (per sezione e per parole del controllo): righe per SEC di Geo 001:22, 002:19, 003:34, 004:22, 005:3, 006:10, 007:16, 008:5, 009:16, 010:4, 011:37, 012:6, 013:7, 019:4, 020:8. La mappatura e' per parole: e' una ripartizione di comodo, il testo di ogni riga e' stampato con il suo SEC.

## B. Raccoglitore (istanza locale 127.0.0.1:18766, punto di raccolta di prova 18885)
Con una chiave per /api, una password del punto di raccolta e un sensore con il nome `<script>...onerror...`.

| ID | Prova (Raccoglitore) | Esito |
|---|---|---|
| SEC-001 | tutte le 21 rotte /api senza chiave: 401; chiave sbagliata, vuota, piu' lunga/corta, con SQL, di 5000 caratteri, maiuscola; chiave nell'indirizzo, in Authorization o in un cookie: 401; X-Forwarded-For non conta | PASS |
| SEC-002 | PUT, DELETE, PATCH, TRACE, OPTIONS su /api, /pagina e sulle scritture: 405; POST su una lettura e GET su una scrittura: 405 | PASS |
| SEC-003, SEC-004 | nessun portafoglio ne' utente nel Raccoglitore (per Geo vedi le righe [Geo]) | NOT_APPLICABLE |
| SEC-005 | nessuna sessione; il gettone di sicurezza vale fino al riavvio, non a tempo | NOT_APPLICABLE + LIMITE_NOTO |
| SEC-006 | gettone nuovo a ogni avvio; dopo il riavvio quello vecchio e' rifiutato (403) | PASS |
| SEC-007 | scrittura senza gettone, con gettone falso, Origin di un altro sito o null, senza Sec-Fetch-Site, cross-site, Content-Type text/plain, gettone nell'indirizzo, Host estraneo: rifiutate; nessuna intestazione CORS | PASS |
| SEC-008 | 6 payload SQL su 4 rotte: mai 500; archivio identico dopo (righe e tabelle) | PASS |
| SEC-009 | 12 percorsi di attraversamento (%2e%2e, \\, NUL, ;): 400/404, nessun file | PASS |
| SEC-010 | nomi con HTML come testo JSON con nosniff; CSP senza script in linea; la pagina non usa innerHTML, eval, document.write | PASS |
| SEC-011 | date, formati, metodo, cursori, limiti non validi; JSON troncato, vuoto, lista, annidato 5000, UTF-8 non valido: 400 | PASS |
| SEC-012 | riga di 10 KB, intestazioni da 40 KB, corpo da 70 KB (413), 5 MB dichiarati; il programma resta vivo | PASS |
| SEC-013 | password e chiave non in nessuna risposta ne' nel registro del processo | PASS |
| SEC-014 | copia e riferimento 0600; nessuna rotta serve le copie; ripristino rifiutato a programma acceso | PASS + LIMITE_NOTO (RR-06) |
| SEC-015 | manifest: coperto da test_strumenti/test_evidenze (strumenti, non scritto qui) | NOT_RUN |
| SEC-016 | nessuna rotta di registri; nessun file di registro scritto | PASS + LIMITE_NOTO |
| SEC-017 | `dotnet list SwissFm.sln package --vulnerable --include-transitive`, dotnet 10.0.100, fonte api.nuget.org, data della corsa stampata: 8 progetti senza pacchetti vulnerabili | PASS (se la fonte non e' raggiungibile: NOT_RUN, mai PASS) |
| SEC-018 | file non scrivibili da altri; nessun setuid | PASS + LIMITE_NOTO (RR-16) |
| SEC-019 | nessun 500 in 35 richieste ostili, nessuna traccia dello stack nel registro, archivio integro | PASS |
| SEC-020 | socket in ascolto letti da /proc/net/tcp: solo 127.0.0.1:18766; la connessione al punto di raccolta e' in uscita, nessuna porta MQTT; nessuna chiamata di pubblicazione nel codice; ascolto in rete rifiutato anche con chiave, ammesso solo con «consenti_ascolto_in_chiaro» | PASS + LIMITE_NOTO |

## C. Limiti noti scoperti o confermati
- Il gettone di sicurezza della pagina non scade a tempo (vale fino al riavvio).
- Archivio vivo e configurazione sono creati con la umask (0644 nelle prove); solo le copie sono 0600 (RR-16). Il programma non abbassa i privilegi e non rifiuta di girare da amministratore (nelle prove girava da root).
- Il riferimento `.verifica.json` non e' firmato (RR-06).
- Con «consenti_ascolto_in_chiaro» il programma ascolta in rete senza HTTPS: non provato.
- Il Raccoglitore non ha utenti, ruoli, sessioni o portafogli: SEC-003/004/005 sono NOT_APPLICABLE per lui, non PASS.
- La ripartizione delle righe di Geo per SEC e' fatta per parole: va letta come indicativa.
- Nessuna prova di intrusione, nessun fuzzing prolungato, nessun HTTPS, nessun Windows.

---
# Rapporto 0.4.43.1 (storia)

Questo rapporto riunisce la revisione fatta dal lavoro sul prodotto (era `RAPPORTO_CYBERSECURITY_PRODOTTO.md`, ora cancellato) e le prove negative scritte dopo. NON e un'attestazione di sicurezza: dice cosa e stato provato, con quali comandi e con quale esito.

## Perimetro
Il Raccoglitore (programma locale, pagina su 127.0.0.1, MQTT verso un broker, archivio SQLite) e gli strumenti in `tools/`. Le prove negative girano solo contro un'istanza locale avviata dalla prova, su porte 18766/18885 e in una cartella di lavoro a parte. NON coperto: la superficie dell'API Geo su porta 8765 (suite di sicurezza dedicata, vedi `docs/RISCHI_RESIDUI.md`), autenticazione e rete del broker vero, Windows, crittografia a riposo, firma delle copie.

## 1. Pacchetti con vulnerabilita note
Comando: `dotnet list SwissFm.sln package --vulnerable --include-transitive`
Fonte: `https://api.nuget.org/v3/index.json`, eseguito il 2026-12-06. Esito: nessun pacchetto vulnerabile (output: «The given project `X` has no vulnerable packages given the current sources.» per tutti e otto i progetti: Domain, Infrastructure, Application, Geo, Api, ContractChecks, Collector, Analisi). Nessuna dipendenza nuova rispetto alla 0.4.43. L'elenco dipende dal database delle vulnerabilita di quel giorno: va ripetuto prima del rilascio.

## 2. Revisione delle modifiche della versione (dal lavoro sul prodotto)
| Tema | Esito |
|---|---|
| Iniezione SQL | Nessuna stringa di SQL costruita con valori esterni nelle modifiche; i percorsi e i nomi dei file non entrano in nessuna istruzione. Le sonde (`BEGIN EXCLUSIVE`, `PRAGMA integrity_check`, `foreign_key_check`) hanno testo fisso. |
| Attraversamento di percorso | I file provvisori e di servizio (`.ripristino-`, `.preimmagine-`, `.analisi-`, `.sospeso-`, `.guasto-`) stanno accanto all'archivio e il loro nome e fisso piu 32 cifre esadecimali; la rimozione dei residui accetta solo quel nome esatto (`\z`). `--istantanea` legge un file solo se l'utente lo indica sulla riga di comando. |
| Accesso alle copie | Su Linux copie, riferimenti, preimmagini e `.guasto-` sono creati con modo 0600 (prima: modo di base). L'archivio ripristinato conserva il modo di quello sostituito, altrimenti 0600. |
| Parametri | `metodo` ammette solo `v1` e `v2` (altro: 400); `--prova-orologio` solo con `--rapporto`, formato fisso, mai nel futuro, avviso in ogni file; non esiste una variabile d'ambiente che lo attivi e il programma che raccoglie usa sempre l'ora vera. |
| Segreti nei log | Nessuna chiave o configurazione nei messaggi nuovi; gli errori sono frasi, senza traccia dello stack (provato con DB-008 e DB-009). |
| File provvisori | Tolti su ogni errore e all'avvio; `DB-013` controlla che dopo un guasto in ognuno dei punti non resti nulla oltre alle copie volute. |
| Ingressi grandi | I numeri troppo grandi danno «non calcolabile» invece di un'eccezione (overflow decimale); righe del modello illeggibili (NaN, infinito, 1e999) si contano e si dicono. |
| Eccezioni e blocchi | Il timeout dei comandi SQLite e limitato (`DefaultTimeout=1`): niente attese di 30 s e niente blocco circolare fra il blocco dell'archivio e la sonda. |


## 3. Prove negative eseguite
Comando: `python3 tools/test_cybersecurity_v04431.py <radice> <cartella vuota>` - 87 controlli, 0 falliti (entra nella baseline G00).
| Area | Cosa si prova | Esito |
|---|---|---|
| Parametro dell'istantanea (pagina e comando) | valori ostili: SQL (`'; DROP`, UNION), `../`, percorso assoluto, file inesistente, CR/LF, NUL, unicode, 3000 e 100000 caratteri, `%`, JSON, shell, backtick: sempre rifiuto con una frase (400/409/414/431 dalla pagina, uscita 2 dal comando), mai 200 o 500, nessun file scritto, nessuna traccia dello stack, nessun comando eseguito | PASS |
| `metodo=` | `v3`, `sql`, vuoto, lungo, `;`, maiuscolo, unicode, doppio, NUL: 400 (414 per il lungo), mai un risultato inventato | PASS |
| Percorsi di backup | `--copia-sicurezza` verso `sensori.json`, l'archivio stesso, il suo `-wal`, il `.lock`, una cartella, `/dev/null`, vuoto: rifiutato, byte intatti. Verso un percorso con `..`: e il percorso scelto dall'utente, scritto dove dice il percorso normalizzato, copia verificabile. Verso un collegamento simbolico: nessun file fuori dal lavoro | PASS |
| Percorsi di ripristino | `--ripristina` da `sensori.json`, file inesistente, cartella, testo, `/etc/passwd`, traversal, `/dev/zero`: rifiutato, archivio e configurazione intatti | PASS |
| Riferimento della copia | `.verifica.json` alterato, enorme e non JSON, byte della copia cambiati: la verifica fallisce con una frase, nessun arresto anomalo | PASS |
| Strumenti del manifest (`tools/verifica_pacchetto.py`) | zip ostili: zip-slip, percorso assoluto, backslash, voci doppie, differenza di sole maiuscole, nome riservato Windows, manifest assente, hash falso, percorso `..`, file fuori dal manifest, collegamento simbolico, file non zip: NON VALIDO con uscita 1 e senza traccia; controllo positivo: un pacchetto corretto passa | PASS |
| `tools/manifest_sorgente.py` | cartella inesistente: errore con una frase (prima dava l'impronta del nulla: corretto, vedi CHANGELOG) | PASS |
| Ingressi troppo grandi (programma acceso) | riga di richiesta di 10 KB, intestazioni da 40 KB, corpo dichiarato di 5 MB, intestazione `Host` di un altro nome, cursore e limite enormi, codice sensore con SQL: rifiutati o limitati, mai 500; messaggi MQTT da 1 MB, numero di 300000 cifre, 50000 parentesi annidate: il programma resta vivo e collegato e scrive scarti con una frase; memoria 92 MB (soglia della prova 400 MB) | PASS |
| Effetti collaterali | archivio integro dopo tutte le prove; nessun file creato fuori dalla cartella di lavoro | PASS |

## 4. Limiti e non eseguito
- Connessione esterna ferma su un archivio in modo DELETE: non rilevata (RR-05).
- Riferimento `.verifica.json` non firmato: chi puo scrivere nella cartella delle copie puo rifare riferimento e copia insieme; la verifica protegge dagli errori, non da un avversario (RR-06).
- Copie e archivio non cifrati; il modo 0600 e provato su Linux, NON su Windows (NTFS).
- Nessuna prova di intrusione, nessun fuzzing prolungato, nessuna prova contro un broker MQTT con autenticazione.
- La suite di sicurezza dell'API Geo (porta 8765) non e stata eseguita in questo lavoro.

(Nota storica: in 0.4.43.1 la suite di Geo non fu eseguita; in 0.4.43.2 e' stata eseguita, vedi la sezione A.)

L'assenza di rilievi non e' una certificazione di sicurezza.
