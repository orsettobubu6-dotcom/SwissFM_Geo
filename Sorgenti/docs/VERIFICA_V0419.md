# Verifica v0.4.19 — Correzione dei 59 difetti del beta test della v0.4.18

Data: 27.11.2026. Ambiente: Linux x64, .NET 10. **Il pacchetto Windows non è mai stato avviato**: i sei file `.cmd` sono stati
riletti riga per riga da tre persone diverse (chi li ha scritti e due verificatori), ma mai eseguiti.

## Come è stato fatto

1. **Sette agenti** hanno corretto, ognuno su una copia propria dei sorgenti e su una copia isolata del programma, un gruppo di difetti:
   telemetria · controllo dei testi e API · contratti · scheda dell'edificio · avvio e pacchetto Windows · messaggi, liste e Costi · aspetto.
2. Il lavoro è stato unito in una sola copia (nessun conflitto vero: solo le righe di registrazione delle prove).
3. **Sette verificatori indipendenti**, che non avevano visto le correzioni, hanno ricontrollato i 59 difetti sul programma in funzione,
   provando anche le varianti vicine. Hanno confermato le correzioni e trovato **25 problemi** in più (uno grave, vecchio: vedi 2.1); 24 sono stati corretti.
4. **Un secondo giro di tre verificatori** ha ricontrollato quelle correzioni e trovato altri 8 problemi, medi e lievi; 7 sono stati corretti.
   I due non corretti sono lievi e sono detti al capitolo 3.
5. Alla fine tutte le prove automatiche sono state rieseguite sulla versione consegnata (capitolo 4).

## 1 · I 59 difetti

Esito dopo i due giri di verifica: **56 corretti, 3 corretti in parte** (28, 43, 50: vedi il capitolo 3).

### Gravi
| | Prima | Ora |
|---|---|---|
| 1 · Telemetria, periodo proposto | Con «al» = oggi il server rifiutava il periodo: le letture di oggi non si vedevano | La fine del periodo è «adesso». Con più di 500 letture si vedono le **più recenti** (erano le più vecchie) |
| 2 · Controllo dei testi | Un corpo con BOM o in UTF-16 saltava il controllo: byte nulli, a capo e testi senza limite venivano salvati | Il controllo legge come la rotta; ciò che non sa leggere è rifiutato. Vedi anche 2.1 |
| 3 · Disdetta spedita in tempo, registrata tardi | Non si poteva registrare: il contratto risultava rinnovato | Si registra per il termine appena passato, **solo con una nota che indichi la prova** e solo finché quel termine non è trascorso. Si annulla come ogni decisione |

La regola del difetto 3 è una **decisione presa in corso d'opera**, da confermare: è la lettura più prudente. Dopo la data del termine
la disdetta tardiva non si registra più (il contratto è di fatto continuato): il programma lo dice con una frase.

### Medi
- **4, 5, 6, 13, 22** · Scheda dell'edificio: l'intervento appena creato è quello scelto; cambiando «Allegato a» la scelta si azzera;
  al cambio di edificio gli elenchi si svuotano subito e nulla parte finché non arrivano quelli nuovi (anche in Telemetria);
  ore e materiale offrono solo gli interventi che il server accetta; «Gestisci piano» aggiorna l'elenco.
- **7** · «Data e ora della lettura»: il limite segue l'orologio; il rifiuto di un'ora futura è una frase nostra, in italiano.
- **8, 21** · Avvio: banca dati vuota, senza tabelle, di una versione precedente o in sola lettura → il programma non dice più «pronto»
  e spiega che cosa fare; `--backup` dà la colpa alla destinazione quando è la destinazione.
- **9** · La regola «data di spedizione troppo vecchia» vale per tutte le regole di termine, con il giorno esatto.
- **10** · Si può annullare più volte una lettura di contatore dello stesso giorno; il numero di una lettura non viene mai riusato.
- **11** · L'analisi dell'energia accetta 31 giorni di calendario anche con il cambio dell'ora (745 ore).
- **12** · I caratteri invisibili non fanno più registrare due volte la stessa fattura.
- **14, 15** · Il messaggio in basso si vede e si usa ovunque (anche dentro una o due finestre); un errore resta finché non lo si chiude,
  una conferma scompare da sola e si ferma sotto il mouse.
- **16, 17** · Finestra delle liste: il fuoco della tastiera non si perde più; a 320 px «Chiudi» resta nello schermo.
- **18, 19** · Tema scuro leggibile nella scheda; contorno del fuoco pieno (contrasto ≥ 3:1).
- **20** · «Da approvare» si sfoglia «dopo l'ultima riga vista»: nessuna riga saltata se un altro utente verifica nel frattempo.

### Lievi (23–59)
Tutti corretti, salvo quanto detto al capitolo 3. In breve: niente più errori 500 con corpi grandi; rifiuti sempre con una frase;
date di fatti avvenuti non nel futuro; telemetria dal 2000 in poi; allegato in base64 su più righe; scadenzario «In corso» con la regola
unica e nuovo filtro «Da iniziare»; primo periodo giusto per inizi il 29.02 o il 31; numeri con il separatore («1’493»);
filtro dei budget nell'indirizzo; nomi dei pulsanti dei budget; codici interni sostituiti da parole; bersagli di tocco da 44 px;
comandi senza `--` rifiutati; `/api/health` non READY con la banca dati inutilizzabile; `--status` con codici di uscita
(0 aggiornata, 3 assente o vuota, 4 da aggiornare, 5 danneggiata, 8 in sola lettura); file `.cmd` e `LEGGIMI.txt` corretti.

## 2 · Che cosa ha trovato in più la verifica indipendente (corretto, salvo i due punti lievi detti al capitolo 3)

1. **Grave, presente da prima**: scrivendo il metodo della richiesta in minuscolo (`post`) si saltavano il controllo dei testi,
   il controllo dell'origine e il token CSRF. Ora un metodo scritto così è rifiutato (405). Da un browser non era sfruttabile.
2. Disdetta tardiva usabile per far terminare un contratto a un termine passato da anni → limitata al termine non ancora trascorso.
3. Telemetria: letture di oggi nascoste sui canali a 15 minuti; canale analizzato diverso da quello mostrato; lettura salvata
   sull'edificio precedente subito dopo un cambio di edificio.
4. Messaggio in basso visibile ma non utilizzabile nello spazio di lavoro; «Programma non raggiungibile» che restava a schermo.
5. Banca dati in sola lettura data per buona o per danneggiata; banca dati vecchia avviata come «pronta»; primo avvio in una cartella protetta.
6. Altri caratteri che non si vedono nel numero di fattura; nomi tecnici e gergo in una trentina di messaggi; singolari («1 lettura»).
7. Tema scuro: priorità scelta e testo segnaposto illeggibili; colori forzati dal sistema; fuoco perso alla seconda apertura dello scadenzario.

## 3 · Che cosa resta (dichiarato)

- **28 · Nomi tecnici nei messaggi**: tolti da tutti i messaggi trovati; possono restarne in rotte poco usate.
- **43 · Codici e gergo a schermo**: restano alcune scritte in inglese o tecniche («SWISSFM · OPERATIONS INTELLIGENCE», «OPEX/CAPEX»,
  «Gap massimo (secondi)», «nessun comando OT», nomi dei comandi della mappa in inglese).
- **50 · Bersagli di tocco**: l'altezza è 44 px ovunque; alcuni restano stretti (barra in fondo a 320 px, pulsante dei livelli della mappa).
- Un testo di 121 emoji è rifiutato come «oltre 240 caratteri» (il limite conta le unità, non i caratteri visibili).
- Caratteri d'uso privato e alcune bandiere (Scozia, Inghilterra) sono rifiutati o accettati in modo non uniforme.
- Una richiesta oltre 1 MiB è rifiutata chiudendo la connessione: il browser può mostrare un errore di rete al posto della frase.
- Chiudendo il messaggio con il mouse dentro una finestra il fuoco va alla pagina (con Esc torna dov'era).
- Su Linux, come amministratore, il segno «sola lettura» non viene letto: vale la prova di scrittura fatta all'avvio. Sempre su Linux,
  dopo aver tolto la sola lettura al solo file della banca dati possono restare in sola lettura i due file accessori accanto (`-wal`, `-shm`).
- Mappa a 320 px: la barra in alto è tagliata a destra (non corretto).
- Restano fuori per decisione: limite degli allegati (512 KiB). Già noti e non toccati: barra in fondo a 320 px, limitatore degli
  accessi, peso della pagina Costi, scadenzario senza indirizzo proprio, elenchi a scelta oltre 300 voci.

## 4 · Prove sulla versione consegnata

| Prova | Esito |
|---|---|
| Compilazione (`-warnaserror`) e tipi dell'interfaccia | 0 avvisi, 0 errori |
| Controlli di contratto | **125 superati**, 0 falliti, 20 saltati (erano 96) |
| Prove dei modelli (`tools/test_*.mjs`) | **28 file** su 28 (erano 25) |
| Sicurezza delle rotte | **218** su 218 (erano 213; nuovi: metodo in minuscolo, `head`) |
| Utenti e doppia approvazione | 29 su 29 |
| Funzionale completa (da una banca dati v0.3.3 aggiornata con `--prepare`) | 96 su 96 |
| Registro federale online | 34 su 34 |
| Avvio e browser (`tools/test_open_browser_v0418.sh`, casi A–J) | tutti superati |
| Avvio, comandi, banche dati rotte (script del correttore) | 109 su 109 |
| Browser, prove nuove: telemetria 22 · API 71 · contratti · scheda · messaggi e liste · «Da approvare» 74 · aspetto 88 misure · ultime correzioni 9 | tutte superate |
| Browser, prove delle versioni precedenti (v0.4.6 – v0.4.18) e giro di 80 pagine | superate; 4 attese aggiornate perché il comportamento è cambiato di proposito |

Attese cambiate di proposito: lo scadenzario ha cinque filtri («Da iniziare»); «Pagina 2» senza «di 32» in «Da approvare»;
un errore non scompare da solo; un'ora futura è fermata dalla pagina prima che dal server; una disdetta con data molto vecchia
su un contratto con preavviso di dieci anni chiede la prova invece di essere rifiutata.

## 5 · Correzioni alle note precedenti

- `VERIFICA_V0417.md` diceva che il controllo dei testi «non si aggira»: **era falso** (BOM, UTF-16, metodo in minuscolo). Chiuso ora.
- `VERIFICA_V0416.md` diceva che l'intervento appena creato «è già scelto»: vero solo se non ne era scelto un altro. Corretto ora.
- `LEGGIMI.txt` della v0.4.14 diceva che `1_Primo_avvio.cmd` sostituisce una banca dati di zero byte: non lo faceva. Ora sì.

## 6 · Per chi aggiorna

- Banca dati: nessun aggiornamento. Alla prima lettura annullata la tabella delle letture annullate viene adeguata da sola.
- API: `/api/fm/{pid}/approvals` ha i campi nuovi `next` e `before` e il parametro `after`; l'elenco dei contratti ha `running`,
  `earliest_send`, `previous_term`; la serie della telemetria rende le letture più recenti quando sono troppe;
  `/api/health` risponde 503 quando la banca dati non è utilizzabile.
- `--status` non esce più sempre con 0.
