# Raccoglitore dei sensori v0.4.44.24 DEV — correzioni di compatibilita (SwissFM Geo v0.4.44.24 DEV)

> **DEV R0 REV11 · Solo dati di prova. G00 NO-GO.** Leggere le [note di revisione](docs/REVISIONE_R0.md), il [changelog della REV6](docs/CHANGELOG_R0_REV6.md) (prove del registro delle ricevute MQTT) e il [changelog della REV7](docs/CHANGELOG_R0_REV7.md) (compatibilità delle suite storiche) e il [changelog della REV8](docs/CHANGELOG_R0_REV8.md) (prima esecuzione su Windows).

Nessun gate approvato. Vedere `docs/CHANGELOG_V044424.md`.

# Raccoglitore dei sensori v0.4.43.3 — QUALIFICAZIONE FINALE E SBLOCCO DEI GATE (parte del prodotto; SwissFM Geo resta alla v0.4.34)

**v0.4.43.3** (disegno: `docs/designs/analisi-telemetria.md`, sezione 28). Due interventi sul prodotto, nessuna funzione dei gate G01–G11:

- **Impostazioni senza perdite (RR-27, corretto alla radice).** La vista ha una macchina a stati (caricamento, pronto, modificato, salvataggio, salvato, errore, conflitto), numeri di sequenza e `AbortController` per le letture (vince l'ultima), un limite di 15 secondi, una precondizione opzionale `X-Impronta-Configurazione` sulle quattro scritture (409 con `conflitto` se la configurazione è cambiata; senza intestazione tutto come prima), avviso e `beforeunload` con modifiche non salvate. Prove: `tools/browser_impostazioni_v04433.mjs` (UX-001…UX-012), `tools/test_precondizione_v04433.py` (PRE-0xx), `V04433Checks1.cs`.
- **Qualificazione della copertura, regola G-16 (`qualificazione v2`, predefinita; `qualificazione=v1` = 0.4.43.2).** Sparisce il gradino a 24 ore vuote: un mese giudicato (contato, oppure con almeno metà delle sue ore nel periodo) con copertura propria sotto il 50 % limita un buon totale a «parziale, con riserva»; le schegge ai bordi sono nominate, non giudicate. **DA CONFERMARE DAL PROPRIETARIO** (tabella prima/dopo in `docs/RAPPORTO_MATEMATICO.md`). Verdetto (numeri e parole) invariato. Prove: `tools/test_matematica_v04433.py` (G16-0xx, ricalcolo dalle letture grezze), `V04433Checks1.cs`.

Versione precedente, **v0.4.43.2** (sezione 27). Nessuna funzione dei gate G01–G11, nessun grafico nuovo, nessuna crescita del catalogo; i difetti di integrità della telemetria (RR-01…RR-05, RR-09, limite di 2'000 sensori) **non sono corretti**: sono documentati e marcati nei log (`REQUISITO_NON_SODDISFATTO`, `LIMITE_NOTO`), trasferiti a G02/G09.

- **Verdetto, matematica (fase H).** `verdetto v1` e `verdetto v2` danno gli stessi numeri e le stesse parole di prima (nessun «verdetto v3»: nessuna regola cambia un risultato). In più, solo come campi riportati: classe di copertura (alta ≥ 95 %, buona da 80 % a meno di 95 %, parziale con riserva da 50 % a meno di 80 %, insufficiente sotto 50 %: **proposta di progetto, non una norma, DA CONFERMARE DAL PROPRIETARIO**), copertura di ogni mese e di ogni coppia sensore-modello, distribuzione dei buchi, declassamento quando un mese contato ha una copertura propria sotto il 50 %; RMSE, MAE, scarto medio, gradi di libertà e parametri stimati. Nella pagina (tabella «Copertura dei dati»), nel JSON e nel CSV.
- **Sicurezza API (fase G), regressioni (fase K), regressione visiva (fase L):** `tools/test_cybersecurity_v04432.py`, `tools/test_regressioni_v04432.py`, `tools/browser_visiva_v04432.mjs` (immagini di riferimento in `tests/riferimenti_visivi/`: una base per le regressioni FUTURE, non provano nulla sul passato).
- Archivi e configurazioni 0.4.41…0.4.43.2 si aprono senza modifiche (`tools/test_compat_v04433.py`). Elenco dei file cambiati: `docs/CHANGELOG_V04433.md` (0.4.43.3), `docs/CHANGELOG_V04432.md` (0.4.43.2).

---

# Raccoglitore dei sensori v0.4.43.1 — FONDAMENTA, AFFIDABILITÀ E CHIUSURA DEL G00 (SwissFM Geo resta alla v0.4.34)

**v0.4.43.1** (disegno: `docs/designs/analisi-telemetria.md`, sezione 26). Rapporto riproducibile con `istantanea.json` (stessa istantanea: CSV uguali byte per byte; lo zip no) e orologio iniettato; **verdetto v2** (soglie sui numeri non arrotondati, CV(RMSE) con n−1, copertura oraria complessiva minima 50 % **DA CONFERMARE DAL PROPRIETARIO**, tabella «Copertura dei dati»; `metodo=v1` dà la 0.4.42); SQLite: il secondo programma sullo stesso archivio esce con 4 in pochi secondi (causa vera: `DefaultTimeout` di 30 s), ripristino con preimmagine e ritorno allo stato di prima su ogni errore (costo: altro spazio pari all'archivio), `foreign_key_check`, copie 0600 su Linux. Rapporti: `docs/RAPPORTO_MATEMATICO.md`, `docs/RAPPORTO_SQLITE.md`, `docs/RAPPORTO_BACKUP_RESTORE.md`. Non eseguito: Windows (NTFS compreso, DB-019), contatori e Mosquitto veri. Archivi e configurazioni 0.4.41–0.4.43 si aprono invariati (`tools/test_compat_v04431.py`).

---

# Raccoglitore dei sensori v0.4.43 — BASE SICURA: UN RAPPORTO, UNA ISTANTANEA; COPIA DI SICUREZZA (SwissFM Geo resta alla v0.4.34)

**Mai avviato su Windows (il lavoro Windows della CI c'è ma NON è stato eseguito). Mai provato con contatori veri né con Mosquitto.** Gate G00 «Baseline e riproducibilità», per quanto provabile su Linux. Disegno: `docs/designs/analisi-telemetria.md`, sezione 25. Risultati controllo per controllo: `docs/EVIDENZE_G00.md`; controlli saltati: `docs/INVENTARIO_SKIP_G00.md` (generato).

- **Un rapporto, una istantanea (G00-C05).** Causa della differenza fra lo zip della pagina e `--rapporto`: la copertura del mese in corso dipende da «adesso» (riprodotta in modo deterministico: 97.9 % contro 97.8 % a un secondo di distanza) e il rapporto leggeva l'archivio in momenti diversi. Ora un rapporto fissa un solo istante e un taglio delle letture (`# Istantanea: archivio:letture:scarti@istante` in ogni file); letture che arrivano durante il rapporto non lo cambiano; `--istantanea` / `?istantanea=` rifanno lo stesso rapporto. La tolleranza di 0.1 punti in `test_analisi_v0439.py` è tolta: il confronto è esatto.
- **Copia di sicurezza (G00-C08).** `--copia-sicurezza`, `--verifica-copia`, `--ripristina` (con `--sovrascrivi`): copia coerente col WAL anche a programma acceso, righe e impronta logica v1 (definita in 25.3), rifiuto di sovrascrivere, ripristino solo a programma spento, `sensori.json` mai toccato, archivio dei sensori finti escluso.
- **Dopo un ripristino e nella vita di tutti i giorni (ciclo 2 dopo l'audit).** Il ripristino dà all'archivio una **identità nuova** (`archivio_id`): SwissFM Geo se ne accorge e rilegge l'ultima settimana; le istantanee prese prima non valgono più. Il **file di riferimento** `<copia>.verifica.json` è **obbligatorio**: senza, la copia si rifiuta (anche con `--sovrascrivi`). Rifiuti con una frase, senza toccare nulla: copia vuota, estranea, alterata o con letture di sensori finti; destinazioni vietate (`sensori.json`, `prova.*`, archivio e file di servizio, cartella, file che non è una copia); archivio che è un collegamento a un altro file. Se l'archivio che c'è è **guasto, vuoto o senza identità**, `--ripristina --sovrascrivi` lo mette da parte **com'è** come `<archivio>.guasto-<istante>` e va avanti; ogni ripristino lascia anche `<archivio>.prima-del-ripristino-<istante>` (con il suo `.verifica.json`) e dice quante copie ci sono e quanto spazio occupano: **non si cancellano da sole, le cancella il proprietario a mano**. `<archivio>.lock`: tenuto aperto dal programma, **da non cancellare**; il programma controlla anche con SQLite se un altro processo ha l'archivio aperto (provato su Linux; Windows non provato). I file `.ripristino-…` di un ripristino interrotto si tolgono da soli all'avvio e al ripristino successivo. Uscite: 0 fatto, 1 rifiutato o non riuscito, 2 uso o istantanea rifiutata, 4 archivio in uso.
- **Verifica pacchetto (G00-C01).** `tools/verifica_pacchetto.py`: CRC-32 di ogni file, SHA-256 del manifest, hash dei sorgenti; rifiuta anche voci collegamento simbolico, collisioni NFC/NFD, un nome file e cartella insieme, nomi riservati di Windows; senza versione nel nome serve `--versione` (o un solo manifest).
- **CI (G00-C02/C06/C07).** Lavoro Linux (prove di contratto, Python, browser, SQL, avvio del programma pubblicato) e lavoro Windows (NON eseguito).
- **Osservazioni della 0.4.42.** O-1 (WAL dell'archivio finto chiuso), O-2 (frase sul verdetto dei dati inventati), O-3/O-4 (prova nel browser), O-5 (prove indipendenti dalla finestra 02:00–02:20), O-6 (non riprodotto).
- Prove: `tests/SwissFm.ContractChecks/V0443Checks1.cs`, `tools/test_base_v0443.py`.

# Raccoglitore dei sensori v0.4.42 — MISURE CONTRO MODELLO: IL VERDETTO (SwissFM Geo resta alla v0.4.34)

**Mai avviato su Windows. Mai provato con contatori veri né con file prodotti davvero da CityEnergyAnalyst, EnergyPlus/OpenStudio o CESAR-P.** Seconda tappa della «sostanza prima della vetrina». Disegno: `docs/designs/analisi-telemetria.md`, sezione 24 (le scelte non decise dal proprietario sono in 24.10). Nota completa: `docs/RACCOGLITORE_V0431.md`, «v0.4.42».

- Verdetto (`verdetto v1`, famiglia raffronto): sulle ore di `confronto v1` con le sole letture valide, totali per giorno svizzero (23/24/25 ore; conta con almeno metà delle sue ore) e per mese (conta con almeno metà dei suoi giorni), misurato e modello sulle stesse ore. NMBE e CV(RMSE) (p = 0, da confermare); limiti di ASHRAE Guideline 14: mesi ±5 % / 15 % con almeno 3 mesi, giorni ±10 % / 30 % provvisori con almeno 14 giorni. Tre parole: «coerente», «da rivedere», «non calcolabile» (con il motivo). Il verdetto è quello dei mesi, altrimenti dei giorni (detto), altrimenti non calcolabile.
- Indizi, che non cambiano il verdetto: possibile unità sbagliata (×1000, ×3,6 …), possibile spostamento d'ora (−12…+12 ore), segno dello scarto in inverno e in estate.
- Vista «Misure contro modello»: modello, periodo (ultimi 30 giorni, ultimi 12 mesi, anno civile scorso, personalizzato), verdetto grande con forma e parola, le due misure contro i limiti, grafico dei mesi (misurato pieno, modello a tratti corti), tabella con CSV, indizi, limiti. `GET /pagina/verdetto` e `GET /api/verdetto` (con la chiave; `formato=csv`); sensori finti sotto `/api` solo con `finti=si`. `GET /api/letture` invariato; nessuna rotta di scrittura nuova; `verdetto.csv` non entra nel rapporto.
- Sensori finti: il verdetto funziona con il loro modello; l'archivio inventato ha 21 giorni di passato, quindi il verdetto sui giorni è subito calcolabile (quello sui mesi no: servono 3 mesi contati).
- CESAR-P: il formato del file orario non è documentato pubblicamente: nessun lettore; il disegno (24.11) dice quale file serve dal proprietario.
- Prove: `tests/SwissFm.ContractChecks/V0442Checks1.cs`, `tools/test_verdetto_v0442.py`, `tools/browser_verdetto_v0442.mjs`.

# Raccoglitore dei sensori v0.4.41 — COLLEGARE I SENSORI: ALBERO DEI CONTATORI, BILANCIO, COERENZA, ZONE (SwissFM Geo resta alla v0.4.34)

**Mai avviato su Windows. Mai provato con contatori veri né con Mosquitto.** Prima tappa della «sostanza» decisa dal proprietario il 04.12.2026. Disegno: `docs/designs/analisi-telemetria.md`, sezione 23 (le scelte non decise dal proprietario sono elencate in 23.9). Nota completa: `docs/RACCOGLITORE_V0431.md`, «v0.4.41».

- Albero dei contatori (`albero v1`): un contatore può indicare il suo contatore principale (`padre`); stessa unità, niente cicli, al più 4 livelli, veri e finti mai insieme; la validazione è una sola, per il file e per la pagina.
- Bilancio (`bilancio v1`), per giorno e per mese: principale − somma dei sottocontatori diretti = «resto» con la sua quota. Se il principale o anche un solo sottocontatore non è calcolabile, il bilancio è «non calcolabile» e dice la causa: il resto non viene mai da dati parziali. Resto negativo oltre 0.5 unità + 2 % del principale: rilievo «i sottocontatori superano il principale», mai portato a zero. `resto_massimo_percento` facoltativo: «resto alto». Dati certi, con il gemello «tutte le letture» nel raffronto.
- Coerenza potenza–contatore (`coerenza v1`), per giorno e per mese: energia dalla potenza (letture valide, valore tenuto fino alla lettura seguente, un buco non si attraversa) contro il consumo certo del contatore associato (`contatore_associato`): «coerenti», «da controllare», «non calcolabile». Famiglia raffronto: non cambia nessuna lettura.
- Zone (`zona`, testo libero): «Raggruppa per zona» in «Adesso» e in «Grafici», ricordato nel browser, con una riga per gruppo. Nessuna analisi per zona. «Senza zona» è un nome riservato.
- Dove: «Qualità dei dati» → «Albero dei contatori» e «Coerenza potenza–contatore»; tessera ingrandita di un contatore principale; `GET /api/analisi/albero`, `/bilancio`, `/coerenza` (gemelle `/pagina`); rapporto `bilancio.csv`, `bilancio_raffronto.csv`, `coerenza.csv` solo se ci sono legami. `GET /api/letture` invariato; nessuna rotta di scrittura nuova.
- Sensori di prova: sette (`sensori finti v4`, 21 giorni di passato), un piccolo ufficio (circa 173 kWh al giorno) con un resto voluto del 5 %, il sottocontatore del clima che segna il 12 % in meno dalle 13 alle 16 e la potenza che nei giorni pari segna il 60 % in più dalle 10 alle 11; tre zone; 53'904 letture al giorno (prima 53'040). Un archivio finto di una versione precedente è rifatto all'avvio; quello vero mai.
- Prove: `tests/SwissFm.ContractChecks/V0441Checks1.cs` e `V0441Checks2.cs` (le correzioni dopo la revisione indipendente, sezione 23.10 del disegno), `tools/test_collegare_v0441.py`, `tools/browser_collegare_v0441.mjs`.

# Raccoglitore dei sensori v0.4.40 — GRAFICI IN TEMPO REALE, CURVA DEL MODELLO, SENSORI DI PROVA (SwissFM Geo resta alla v0.4.34)

**Mai avviato su Windows. Mai provato con un file prodotto davvero da EnergyPlus né con Mosquitto.** Disegno: `docs/designs/analisi-telemetria.md`, sezione 22 (deciso dal proprietario il 04.12.2026: tutti i sensori insieme con un grafico piccolo ciascuno che si aggiorna da solo, le due simulazioni, la rimozione dei sensori finti; tutte le altre scelte sono elencate in 22.9). Nota completa: `docs/RACCOGLITORE_V0431.md`, «v0.4.40».

- Vista «Grafici»: una tessera per sensore, stesso asse del tempo (15 minuti … 7 giorni, all'apertura 1 ora), aggiornata ogni 5 secondi con richieste corte (`GET /pagina/grafici`, gemella `GET /api/grafici`; solo ciò che è nuovo); «Ferma l'aggiornamento»; tessera ingrandita con punto sotto il puntatore o con le frecce, minimo/media/massimo, copertura, tabella dei punti.
- Un contatore è disegnato come consumo all'ora (`gradini v1`, dagli aumenti certi di `contatore v1`); i buchi restano buchi.
- Curva «Previsto dal modello (anno tipo)» sopra le misure (`curva del modello v1`, famiglia raffronto); il file del modello può essere anche un CSV orario di EnergyPlus / OpenStudio (riconosciuto dal file, dichiarato nel risultato); CityEnergyAnalyst come prima.
- Sensori di prova («Prova con sensori finti»): letture generate dal programma in file separati (`prova.json`, `prova.sqlite`, `prova_modello.csv`), avviso fisso «DATI INVENTATI», mai in `GET /api/letture`, mai nel rapporto vero; «Togli i sensori finti» cancella quei file e solo quelli. Prefisso `PROVA-` riservato.
- Sul telefono la tabella «Totali per giorno e per mese» è una scheda per riga.

# Raccoglitore dei sensori v0.4.39 — CONTATORI, TOTALI, FRESCHEZZA, SOGLIE CON PAUSA, GRAFICI (SwissFM Geo resta alla v0.4.34)

**Mai avviato su Windows. Mai provato con Mosquitto né con un contatore vero.** Disegno: `docs/designs/analisi-telemetria.md`, sezione 21 (sei punti approvati dal proprietario il 04.12.2026; le scelte non decise da lui in 21.9). Nota completa: `docs/RACCOGLITORE_V0431.md`, «v0.4.39». Idee da Emoncms, MyEMS e OpenRemote: nessun codice copiato.

- Contatori che salgono: consumo = differenza fra due letture valide consecutive; un calo non aggiunge nulla ed è riferito; limite orario facoltativo (`limite_orario_min` / `limite_orario_max`): un aumento fuori limite non conta e sta fra gli esclusi, con il motivo.
- Totali per giorno e per mese in ora svizzera (giorni di 23 e 25 ore compresi), calcolati quando si leggono e mai conservati; minimo, media e massimo per gli altri sensori; sotto il 50 % «non calcolabile». `GET /api/analisi/totali`, quattro file in più nel rapporto.
- «Adesso»: freschezza di ogni sensore con forma e parola (aggiornato, in ritardo, molto in ritardo, fermo, ora nel futuro).
- Soglie: `pausa_minuti` raggruppa gli episodi in eventi (`superamenti v2`, accanto a `superamenti v1` che non cambia); silenzi (`silenzio_minuti`). Solo risultati di analisi: nessuna notifica.
- Grafico: al più 500 punti con Largest-Triangle-Three-Buckets, «Grafico ridotto a N punti su M», la linea si interrompe ai buchi. Le esportazioni e `GET /api/letture` non cambiano.
- **Da decidere dal proprietario:** dopo un azzeramento vero la regola dell'arrivo lascia «da verificare» le letture del contatore finché non supera il vecchio valore: fino ad allora i consumi si vedono solo nel raffronto.

# Raccoglitore dei sensori v0.4.38 — USO SEMPLICE, TERZO GIRO (SwissFM Geo resta alla v0.4.34)

**Mai avviato su Windows («Avvia con Windows» compreso: provato solo su Linux, in una cartella temporanea). Mai provato con Mosquitto.** Disegno: `docs/designs/analisi-telemetria.md`, sezione 20 (dieci punti approvati dal proprietario il 04.12.2026). Nota completa: `docs/RACCOGLITORE_V0431.md`, «v0.4.38».

- «Registra entrambi»: da un messaggio con più numeri (fino a 8) un sensore per numero, con nome, misura e codice proposti e modificabili prima di salvare; una scrittura sola, tutti o nessuno.
- Modulo del sensore: prima l'indirizzo («Ascolta tutto per 30 secondi» in evidenza, «Prova questo indirizzo» accanto), poi il valore, poi il nome già scritto. Il risultato è in parole («Il sensore manda 2 numeri: co2 = 812, temperatura = 21,5. Quale registrare?»), il messaggio grezzo sotto «Dettagli»; un guasto dice prima una frase corta, poi «Cosa fare».
- Primo avvio: solo titolo e «Primi passi» (a 390 px il primo campo è a 376 px invece di 829); le viste su una riga che scorre; «Persone presenti» solo dove c'è la stima.
- «Avvia con Windows»: un interruttore in «Impostazioni» (i due file `.cmd` restano).
- Dal primo avvio a due sensori con la prima lettura in «Adesso», solo tastiera: 6 azioni con la porta di prova, 5 con la 1883 (nella 0.4.37: 14 e 13).
- Non in questo giro, decide il proprietario: un punto di raccolta incorporato; il numero degli indirizzi oltre il 200°; ogni modifica a SwissFM Geo.

# Raccoglitore dei sensori v0.4.37 — CORREZIONI DOPO LA REVISIONE DEL 03.12.2026 (SwissFM Geo resta alla v0.4.34)

**Mai avviato su Windows. Mai provato con Mosquitto.** Nota completa: `docs/VERIFICA_V0437.md`. Disegno: `docs/designs/analisi-telemetria.md`, sezione 19.

- I 30 secondi di «Prova» e «Ascolta tutto» comprendono il collegamento (SP-1).
- «Prova e salva» salva esattamente ciò che ha provato (SP-2).
- Dopo 200 indirizzi, uno non utilizzabile è contato fra gli ignorati (SP-3).
- Non toccati, decide il proprietario: firma di `IngestReading` in SwissFM Geo (SP-R1); numero degli indirizzi oltre il 200°.

# Raccoglitore dei sensori v0.4.36 — USO SEMPLICE, SECONDO GIRO (SwissFM Geo resta alla v0.4.34)

**Mai avviato su Windows. Mai provato con Mosquitto (solo con il broker di prova amqtt).** Disegno: `docs/designs/analisi-telemetria.md`, sezione 18 (dieci punti approvati dal proprietario). Nota completa: `docs/RACCOGLITORE_V0431.md`, «v0.4.36».

- «Ascolta tutto per 30 secondi» trova gli indirizzi dei sensori che trasmettono (al massimo 200, nulla viene scritto); «Prova e salva» in un solo pulsante, con `localhost` e `1883` già scritti; se su questo computer nessun punto di raccolta risponde, la pagina lo dice (serve un broker MQTT, per esempio Mosquitto).
- Passi compatti e veri: «Prima lettura: in attesa / arrivata»; «da fare» con un cerchio vuoto, il triangolo solo per gli avvisi. Corretto il difetto della 0.4.35 (passi a schermo con «da fare» anche con un sensore presente).
- In «Adesso» il motivo di una lettura «da verificare»; con una sola lettura una frase al posto del grafico.
- Misurato: 7 azioni dal primo avvio alla prima lettura con la porta di prova (6 con la 1883); erano 9 e 8. Primo campo a 390 px: da 1176 px a 829 px.

# Raccoglitore dei sensori v0.4.35 — USO SEMPLICE (SwissFM Geo resta alla v0.4.34)

**Mai avviato su Windows. Confronto mai provato con un file prodotto da CityEnergyAnalyst.** Base: i sorgenti v0.4.34 corretti del 02.12.2026. Nota completa: `docs/VERIFICA_V0435.md`. Disegno: `docs/designs/analisi-telemetria.md`, sezioni 16 e 17.

- Sensori e punto di raccolta dalla pagina (solo da questo computer), con «Prova il collegamento» e «Prova» dell'indirizzo; la password non torna mai indietro; copia del file prima di ogni modifica.
- Primo avvio senza `sensori.json`: il browser si apre da solo e la pagina guida i «Primi passi». Misurato: 9 azioni dal primo avvio alla prima lettura.
- Avvio automatico su Windows: `Avvio_automatico_SI.cmd` / `Avvio_automatico_NO.cmd`.

# v0.4.34 — CORREZIONI DALLE REVISIONI CON LE SKILL (Raccoglitore dei sensori e SwissFM Geo)

**Mai avviato su Windows. Confronto mai provato con un file prodotto da CityEnergyAnalyst.** Rapporti delle revisioni: `.scratch/volt33/`. Nota completa: `docs/VERIFICA_V0434.md`. Regole aggiunte: `docs/designs/analisi-telemetria.md`, sezione 15.

- Tre revisioni senza contesto con le skill di awesome-agent-skills già nel repository (`security-threat-model`, `aspnet-core`, `accessibility`/`performance`/`best-practices`): 50 rilievi, 2 alti (entrambi sulla pagina), corretti i più gravi.
- Raccoglitore: ora di ogni lettura (sensore o arrivo) e «ora incerta» dopo un ricollegamento; rifiutate a raffica; una sola analisi pesante alla volta; consensi espliciti per password e chiave in chiaro; una sola copia accesa; rapporto con la famiglia giusta; pagina corretta per tastiera, telefono e durate negative.
- SwissFM Geo: la stessa regola sulle rifiutate a raffica. Nient'altro.

# Raccoglitore dei sensori v0.4.33 — LETTURE ESCLUSE E CONFRONTO CON CITYENERGYANALYST (SwissFM Geo resta alla v0.4.31)

**Mai avviato su Windows. Il confronto non è mai stato provato con un file prodotto da CityEnergyAnalyst.** Disegno: `docs/designs/analisi-telemetria.md` (modifica del 30.11.2026). Nota completa: `docs/VERIFICA_V0433.md`.

- Le letture escluse servono: statistiche proprie (motivo, giorni, ore, serie, valori) e raffronto «solo valide / tutte le letture» su copertura e superamenti. Tre famiglie di risultati sempre etichettate: dati certi, raffronto, letture escluse.
- Si conservano il motivo di ogni esclusione e un registro dei messaggi scartati.
- Confronto con il modello orario di CityEnergyAnalyst sulle stesse ore, con i limiti scritti a schermo.

# Raccoglitore dei sensori v0.4.32 — ANALISI SU DATI CERTI (SwissFM Geo resta alla v0.4.31)

**Mai avviato su Windows.** Disegno approvato: `docs/designs/analisi-telemetria.md`. Nota completa: `docs/VERIFICA_V0432.md`.

- Il Raccoglitore diventa uno strumento di analisi: nei calcoli entrano solo le letture valide; ogni risultato dichiara la sua base (periodo, letture, copertura, metodo); sotto il 50 % di copertura è «non calcolabile».
- Prime due analisi: qualità e copertura dei dati (`copertura v1`), superamenti a episodi (`superamenti v1`). Pagina «Analisi», rapporto in CSV.
- Quattro strati; le regole di analisi stanno nella libreria `src/SwissFm.Analisi`, senza dipendenze.

# SwissFM Geo C# v0.4.31 — RACCOGLITORE DEI SENSORI

**Né il pacchetto Windows di SwissFM Geo né quello del Raccoglitore sono mai stati avviati su Windows.** Nota completa: `docs/VERIFICA_V0431.md`; il programma nuovo: `docs/RACCOGLITORE_V0431.md`.

- Nuovo programma a sé, `src/SwissFm.Collector` (eseguibile `SwissFm.Raccoglitore`): resta acceso, riceve le letture dal punto di raccolta, le conserva in un suo file, le mostra in una pagina locale di sola lettura. Funziona senza SwissFM Geo.
- SwissFM Geo, quando si apre, recupera dal Raccoglitore le letture dell'ultima settimana che non ha ancora (connessione in uscita: resta solo su localhost).

# SwissFM Geo C# v0.4.30 — SENSORI IN DIRETTA, STIMA DEGLI OCCUPANTI

**Il pacchetto Windows non è mai stato avviato.** Nota completa: `docs/VERIFICA_V0430.md`. Decisione: `docs/adr/0006-telemetria-in-diretta-solo-in-uscita.md`.

- Le letture dei sensori arrivano da sole: il programma si collega in uscita a un punto di raccolta (broker MQTT) e le scrive nei canali esistenti; resta solo su localhost e non manda mai comandi.
- «Sensori in diretta» nella telemetria dell'edificio: collegare un canale all'indirizzo di un sensore, scollegarlo con un motivo. «Occupanti stimati» da un canale di CO₂ (canale calcolato e riservato).
- Nessun aggiornamento della banca dati: le tabelle nuove si aggiungono all'avvio.

# SwissFM Geo C# v0.4.29 — EDIFICI DEL PORTAFOGLIO, DISDETTA TARDIVA

**Il pacchetto Windows non è mai stato avviato.** Nota completa: `docs/VERIFICA_V0429.md`.

- Il responsabile aggiunge edifici ai suoi portafogli; «Togli dal portafoglio» (resta nello storico, si rimette).
- Disdetta tardiva per l'ultimo termine passato: data di ricezione, prova, conferma di un'altra persona, fatture successive segnalate.

# SwissFM Geo C# v0.4.28 — ACCESSIBILITÀ, VELOCITÀ, SICUREZZA

**Il pacchetto Windows non è mai stato avviato.** Nota completa: `docs/VERIFICA_V0428.md`.

- Skill da awesome-agent-skills: qualità web (Addy Osmani), aspnet-core e modello delle minacce (OpenAI).
- Grafici leggibili dai lettori di schermo, focus e Esc corretti, bordi dei campi a 3:1; meno richieste e meno codice all'avvio; accessi falliti registrati, disattivazione utenti da riga di comando, errori con il codice giusto.

# SwissFM Geo C# v0.4.27 — RIFINITURA DI INTERFACCIA E MOVIMENTI

**Il pacchetto Windows non è mai stato avviato.** Nota completa: `docs/VERIFICA_V0427.md`.

- Skill di Emil Kowalski: movimenti brevi e coerenti (camera 350 ms, rispetto di «riduci movimento»), Oggi compatto, tessere neutre, numero dei simboli in capsula, aree di tocco 44 px.
- Importi, plurali e conteggi corretti; telefono senza zoom automatico e senza sovrapposizioni; `:hover` solo con mouse.

# SwissFM Geo C# v0.4.26 — AGGIUNGERE EDIFICI DALLA RICERCA

**Il pacchetto Windows non è mai stato avviato.** Nota completa: `docs/VERIFICA_V0426.md`.

- Dalla ricerca per indirizzo o EGID: «+ Aggiungi» e caselle su ogni riga, una data per tutti, avanzamento e riepilogo; stato «nel portafoglio» / «sarà condiviso».
- Edifici già nel programma aggiunti senza il registro federale; protezione dai doppi invii sul server; data d'ingresso controllata sul server.

# SwissFM Geo C# v0.4.25 — CONTROLLO DEL CODICE C# (DOTNET-SKILLS)

**Il pacchetto Windows non è mai stato avviato.** Nota completa: `docs/VERIFICA_V0425.md`.

- Slopwatch e analisi CRAP sul server, tre revisori senza contesto: 16 difetti corretti (diagnosi in errore con fatture non OPEX sovrapposte, allarmi pianificati robusti, WAL sempre, indice del giornale, pulizia delle sessioni, versione 0.4.25 nell'eseguibile…).
- Slopwatch come strumento locale del repository, con baseline.

# SwissFM Geo C# v0.4.24 — NUMERI E IMPORTI TUTTI ALLO STESSO MODO

**Il pacchetto Windows non è mai stato avviato.** Nota completa: `docs/VERIFICA_V0424.md`.

- `1’493`, `CHF 1’493.00`, `3.2 km`, `−12` ovunque a schermo e nei testi del server; esportazioni invariate.
- Un solo modulo di formato nel web (`ui-format.ts`); gli importi in rappen passano sempre da `fromRappen`; tabella di casi comune a web e server.

# SwissFM Geo C# v0.4.23 — LA DISPOSIZIONE IN UN SOLO POSTO

**Il pacchetto Windows non è mai stato avviato.** Nota completa: `docs/VERIFICA_V0423.md`.

- Realizzato il disegno approvato `docs/designs/disposizione.md`: lo stato della mappa accanto al lavoro sta solo in `split-layout.ts`, una risposta per domanda in `split-model.ts`, nessuna lettura degli attributi del `<body>` da mappa e pagine.
- Sul telefono il segnaposto di una riga vola sull'edificio senza attese fisse. Nient'altro cambia a schermo.

# SwissFM Geo C# v0.4.22 — DOCUMENTI CONFRONTATI CON IL CODICE (ELEPHANT–GOLDFISH)

**Il pacchetto Windows non è mai stato avviato.** Nota completa: `docs/VERIFICA_V0422.md`.

- Plugin EGM proposto nel progetto; rapporto di deriva fra documenti e codice; documenti riallineati (API: 115 rotte documentate).
- Tre difetti trovati dalla deriva e corretti: filtro «Gravità» degli allarmi, storia delle posizioni accettate dal registro, fuoco visibile nella finestra della posizione.
- Disegno della «Disposizione» rivisto a 5 stadi con revisori senza contesto: pronto, in attesa di approvazione.

# SwissFM Geo C# v0.4.21 — REVISIONE DEL CODICE DELLA v0.4.20

**Il pacchetto Windows non è mai stato avviato.** Nota completa: `docs/VERIFICA_V0421.md`.

- Skill di metodo di mattpocock/skills nel repository (`.claude/skills/`), con glossario, decisioni (ADR) e regole del codice.
- Revisione su due assi e rapporto di architettura; 7 difetti corretti (un ottavo era già a posto): energia con letture da verificare, conferma della posizione lontana con codice, stessa estensione svizzera nella finestra e nel programma (un controllo confronta le due copie), apostrofo svizzero nelle frasi della mappa, nella ricerca e nei conteggi, CSV in parole e mai bloccato. Importi CHF e decimali non sono ancora uniformi (ticket 11).

# SwissFM Geo C# v0.4.20 — LA MAPPA AL CENTRO

**Il pacchetto Windows non è mai stato avviato.** Nota completa: `docs/VERIFICA_V0420.md`.

- **Mappa sempre visibile**: il lavoro sta accanto alla mappa, non sopra. Tre larghezze: «Mappa grande», «Metà», «Solo elenco» (lo schermo di prima). Sul telefono l'interruttore «Mappa | Elenco».
- **La mappa segue la pagina**: Oggi, Interventi, Contratti, Costi, Stato, Allarmi, Energia colorano gli edifici con le stesse regole della pagina; forma e colore per classe, numero nel simbolo, legenda compatta.
- **Nei due sensi**: clic su un edificio → la pagina si filtra; segnaposto su una riga → la mappa lo porta in vista; «Solo edifici nella mappa» filtra l'elenco con la vista.
- **Georeferenziazione curata**: origine della posizione (registro federale o manuale), edifici senza posizione contati, «Posiziona» con clic o coordinate LV95/WGS84, nota obbligatoria, conferma per posizioni lontane, storia con ritorno.
- **Esportazioni**: GeoJSON per QGIS con tutte le classi; CSV con coordinate LV95 e WGS84.
- **API nuova**: `/api/fm/{pid}/map`, `/map.geojson`, `POST /api/fm/buildings/position`, `/buildings/{bid}/positions`.
- Come: 5 agenti in parallelo, 3 verificatori indipendenti, 3 giri di correzione.

# SwissFM Geo C# v0.4.19 — CORREZIONE DEI 59 DIFETTI DEL BETA TEST DELLA v0.4.18

**Il pacchetto Windows non è mai stato avviato.** Nota completa: `docs/VERIFICA_V0419.md`.

- **Telemetria**: le letture di oggi si vedono nel periodo proposto (anche sui canali a 15 minuti); «adesso» resta valido a scheda aperta; un mese intero si analizza anche con il cambio dell'ora.
- **Controllo dei testi**: non si aggira più (BOM, UTF-16, metodo scritto in minuscolo); i caratteri invisibili non fanno registrare due volte la stessa fattura.
- **Contratti**: una disdetta spedita in tempo ma registrata dopo l'ultimo giorno utile si registra con una nota che indichi la prova, finché il termine non è passato (decisione da confermare).
- **Contratti (v0.4.29)**: la disdetta tardiva si registra anche dopo il termine, ma solo per l'ultimo termine passato, con la data di ricezione (è quella che conta) e la prova; resta in attesa finché un'altra persona non la conferma (quattro occhi); dopo la conferma le fatture successive al termine sono segnalate. Vedi `docs/designs/disdetta-tardiva.md`.
- **Scheda dell'edificio**: scelte giuste negli elenchi; al cambio di edificio nulla parte finché non arrivano gli elenchi nuovi.
- **Messaggi**: un errore resta finché non lo si chiude; il messaggio si vede e si usa anche dentro le finestre.
- **Avvio**: banca dati vuota, danneggiata, vecchia o in sola lettura → mai «pronto», sempre che cosa fare; `--status` con codici di uscita.
- **Aspetto**: tema scuro leggibile, contorno del fuoco visibile, 44 px sul tocco.
- Come: 7 agenti hanno corretto, 7 verificatori indipendenti hanno ricontrollato (25 problemi in più, 24 corretti), 3 hanno rifatto il giro (altri 8, 7 corretti).
- Prove: 125 controlli di contratto, 28 prove dei modelli, 218 di sicurezza, 96 funzionali, 34 online, prove nel browser vecchie e nuove.

# SwissFM Geo C# v0.4.18 — DATA E ORA DELLA TELEMETRIA, APERTURA DEL BROWSER

Dettaglio: `docs/VERIFICA_V0418.md`.

- Telemetria: data e ora si scelgono da un calendario, in ora svizzera; elenchi, tabella e periodo in ora svizzera. La banca dati resta in UTC.
- File CSV delle letture: ora svizzera con l'intestazione `observed_at`, UTC come prima con `observed_at_utc`.
- `--open`: il programma apre il browser quando è pronto. Il file di avvio di Windows lo usa e non apre più il browser prima.
- Avvio senza righe in inglese del sistema; «porta già in uso» in una frase sola.
- Prova nuova: `tools/test_open_browser_v0418.sh <cartella del programma>` (Linux).

Non verificato: Windows, compresa l'apertura del browser.

---

# SwissFM Geo C# v0.4.17 — CONTROLLI SUI DATI INSERITI

Dettaglio: `docs/VERIFICA_V0417.md`.

- Un solo controllo su ogni testo di ogni scrittura: niente caratteri di controllo, a capo solo in descrizione e note, al massimo 4’000 caratteri.
- Nove campi liberi limitati a 240 caratteri.
- Date future al massimo a 30 anni da oggi; fine di un contratto a 100. Stesso limite nei campi data dell'interfaccia.
- Metodo di riparto della fattura: solo i cinque previsti.
- Data di spedizione di una disdetta: non più vecchia dell'ultimo giorno utile del termine precedente.

Non verificato: Windows. I dati già salvati non vengono corretti.

---

# SwissFM Geo C# v0.4.16 — ELENCHI A SCELTA AL POSTO DEI NUMERI

Dettaglio: `docs/VERIFICA_V0416.md`.

- Scheda dell'edificio: 15 campi «ID» sostituiti da elenchi (intervento, piano, componente, fornitore, fattura, budget, allegato, dispositivo, canale).
- Le voci dicono di che cosa si tratta; un elenco vuoto dice perché; l'intervento appena creato è già scelto.
- Rotta nuova di sola lettura: `GET /api/fm/{pid}/choices?building=`. Rotte: 113.

Non verificato: Windows. Ogni elenco mostra al massimo i 300 più recenti.

---

# SwissFM Geo C# v0.4.15 — LISTE LUNGHE E SCADENZARIO DEI CONTRATTI

Dettaglio: `docs/VERIFICA_V0415.md`.

- Oggi, «Da approvare»: un pulsante per fatture, budget e investimenti; ognuno apre l'elenco completo, 25 righe per pagina.
- Costi, budget dell'esercizio: 25 alla volta, filtro per stato.
- Scadenzario dei contratti: tutti i contratti del portafoglio, quattro filtri, ricerca, decisioni dalla riga.
- Rotta nuova di sola lettura: `GET /api/fm/{pid}/approvals`. Rotte: 112.

Non verificato: Windows. Costi riceve ancora dal server tutte le righe dell'esercizio.

---

# SwissFM Geo C# v0.4.14 — MESSAGGI

Dettaglio: `docs/VERIFICA_V0414.md`.

- La conferma in basso scompare da sola (6–15 secondi).
- Conferme in parole, senza codici interni: «Intervento n. 1 creato in bozza.»
- Errori che nominano il campo o l'oggetto: «Campo obbligatorio mancante: fornitore.»
- Comandi: messaggi in italiano su banca dati danneggiata, cartelle mancanti; un file di zero byte conta come assente.
- Corretto: nella prima ora dopo mezzanotte la data di oggi era rifiutata come futura (il server usava il giorno UTC).

Non verificato: Windows.

---

# SwissFM Geo C# v0.4.13 — UNA SOLA REGOLA PER «CONTRATTO IN CORSO»

Dettaglio: `docs/VERIFICA_V0413.md`.

- Il numero in alto «Contratti (90 giorni)» è lo stesso del riquadro di Oggi; è cliccabile.
- La finestra fattura propone tutti i contratti in corso oggi, rinnovi taciti compresi.
- Il titolo dei contratti nella scheda mostra l'ultimo giorno utile, non una data passata.
- I numeri in alto si aggiornano dopo ogni azione da una finestra.
- `GET /api/fm/{pid}/queue`: `contracts_expiring_60d` sostituito da `contract_terms_90d`.

Non verificato: Windows.

---

# SwissFM Geo C# v0.4.12 — LETTURE DEI CONTATORI

Dettaglio: `docs/VERIFICA_V0412.md`.

- Una lettura non può avere la data nel futuro: prima veniva accettata e bloccava il contatore.
- «Annulla» accanto a ogni lettura, con motivo; la lettura resta tra le annullate e il giorno torna libero.
- Elenco delle letture nella scheda dell'edificio; il contatore si sceglie da un elenco.
- Rotte nuove: `GET /api/fm/{pid}/meter-readings`, `POST /api/fm/meter-indexes/annul`.

Aperti: gli altri difetti dei due beta test. Non verificato: Windows.

---

# SwissFM Geo C# v0.4.11.1 — COLLEGAMENTI E INDIRIZZI CON PIÙ PORTAFOGLI

Dettaglio: `docs/VERIFICA_V04111.md`.

- Corretta una regressione della v0.4.11: «Vedi su mappa» da una pagina aperta dal suo indirizzo.
- Ricarica, segnalibri e indirizzi diretti restano sul portafoglio indicato; il menu «Portafoglio» e l'elenco degli edifici sono sempre quelli giusti.
- Solo interfaccia: server, rotte e banca dati invariati.

Aperti: tasto Indietro tra le pagine, ricerca limitata al portafoglio a schermo; difetti 2–10 del beta test. Non verificato: Windows.

---

# SwissFM Geo C# v0.4.11 — CORREZIONE: UN SOLO PORTAFOGLIO PER MAPPA E GESTIONALE

Dettaglio: `docs/VERIFICA_V0411.md`.

- Corretto il difetto grave del beta test: con due o più portafogli le finestre del gestionale (fattura, verifica, respingi, decisione) usavano il portafoglio della mappa.
- La mappa segue il portafoglio scelto nel gestionale; il portafoglio è scritto in testa a ogni finestra.
- Solo interfaccia: server, rotte e banca dati invariati.

Aperti: difetti da 2 a 10 del beta test. Non verificato: Windows.

---

# SwissFM Geo C# v0.4.10 — CONTRATTI: DECISIONE

Dettaglio: `docs/VERIFICA_V0410.md`.

- Pulsanti di decisione in Oggi e nella scheda dell'edificio: rinnova, disdici (o lascia terminare), rinegozia; «Annulla la decisione».
- Una disdetta con data di spedizione ferma il contratto alla sua scadenza: non si rinnova più nel calcolo.
- Il rinnovo tacito è indicato sul contratto, con o senza decisione registrata.
- Ogni decisione è una riga nuova: nulla viene sovrascritto. Nessuna lettera viene prodotta.
- Rotta nuova: `POST /api/fm/contract-decision`. Codice: `ContractService.Decide`, `web/src/contract-model.ts`, `web/src/contract-ui.ts`.

Non fatto: scadenzario. Non verificato: Windows.

---

# SwissFM Geo C# v0.4.9 — CONTRATTI: AVVISI IN «OGGI»

Dettaglio: `docs/VERIFICA_V049.md`.

- Riquadro «Contratti: disdette e scadenze entro 90 giorni» in Oggi, con soglie a 90, 30 e 7 giorni.
- Ogni riga dice che cosa fare ed entro quando; un clic apre la scheda dell'edificio sull'elenco dei contratti.
- I contratti senza dati sufficienti sono contati a parte.
- Nessuna rotta nuova: `GET /api/fm/{pid}/contracts` restituisce in più `alert` e `alerts`.

Non fatto: e-mail o notifiche, decisione Rinnova/Disdici/Rinegozia, scadenzario. Non verificato: Windows.

---

# SwissFM Geo C# v0.4.8 — CONTRATTI: TERMINE DI DISDETTA

Dettaglio: `docs/VERIFICA_V048.md`.

- Tipo di contratto e tre campi nuovi: preavviso in mesi, durata del rinnovo, regola della data di disdetta.
- Ultimo giorno per disdire calcolato anche con rinnovo tacito; accanto, l'ultimo giorno per spedire (7 giorni prima).
- Elenco nella scheda dell'edificio in tre gruppi: con una data, senza dati sufficienti, scaduti. I dati mancanti sono nominati, nessuna data inventata.
- Rotte nuove: `GET /api/fm/{pid}/contracts`, `POST /api/fm/contract-notice`. Codice: `ContractService.cs`, `web/src/operations-ui.ts`.

Calcolo indicativo, non parere legale. Non fatto: avvisi in «Oggi», decisione, scadenzario. Non verificato: Windows.

---

# SwissFM Geo C# v0.4.7 — FATTURA: RICERCA DELL'EDIFICIO, PROPOSTE, DOPPIONI, PIÙ EDIFICI

Dettaglio: `docs/VERIFICA_V047.md`.

- Campo edificio con ricerca (nome, indirizzo, Comune, EGID) e recenti in cima.
- Edificio e servizio proposti dall'ultima fattura dello stesso fornitore.
- Avviso di doppione mentre si scrive: stesso numero, oppure stesso importo entro 10 giorni.
- Più edifici con una spunta e riparto in parti uguali, per superficie o a mano; i totali si aggiornano mentre si scrive e tornano al centesimo.
- Rotta nuova: `GET /api/fm/{pid}/invoice-duplicates`. Codice: `web/src/invoice-model.ts`, `web/src/invoice-ui.ts`, `FinancialService.InvoiceContext` e `InvoiceDuplicates`.

Non fatto: lettura del codice QR. Non verificato: Windows.

---

# SwissFM Geo C# v0.4.6 — FATTURA DA OVUNQUE, VERIFICA IN UN CLIC

Dettaglio: `docs/VERIFICA_V046.md`.

- **«Nuova fattura»** nell'intestazione di ogni pagina del gestionale, nella ricerca Ctrl+K (anche dalla mappa) e in Costi: una finestra sopra la pagina corrente, che al salvataggio si chiude e lascia dove si era. Edificio e fornitore proposti dal contesto.
- **«Verifica» e «Respingi»** accanto a ogni fattura in Oggi e in Costi; «Ritira» per chi l'ha registrata. Motivo obbligatorio; nulla viene cancellato; il numero torna libero.
- Rotte nuove: `POST /api/documents/{id}/reject`, `GET /api/fm/{pid}/invoice-context`. Codice: `web/src/invoice-ui.ts`, `FinancialService.RejectInvoice` e `InvoiceContext`.

---

# SwissFM Geo C# v0.4.5 — CONFRONTO CON IL REA E DIAGNOSTICA PREVENTIVA

Dettaglio, regole e limiti: `docs/VERIFICA_V045.md`.

- **Registro** (`#manutenzione/registro`): differenze tra i dati salvati e il registro federale per indirizzo, Comune, anno, superficie, coordinate, stato, destinazione, piani e abitazioni. Le modifiche sono proposte; l'amministratore aggiorna o tiene il proprio valore; ogni modifica resta nello storico.
- **Diagnosi** (`#manutenzione/diagnostica`): nove regole statistiche spiegabili su contatori, letture mancanti, spese, manutenzioni ripetute, scadenze, spesa e consumo, fuori orario, deriva lenta, fatturazione. Ogni segnalazione riporta valore, riferimento e soglia.
- Nessun aggiornamento della banca dati richiesto. Rotte nuove: `GET /api/portfolio/{pid}/registry-check`, `GET …/building/{bid}/registry-history`, `POST /api/buildings/registry-check`, `POST /api/buildings/registry-apply`, `GET /api/fm/{pid}/diagnostics`.
- Codice: `src/SwissFm.Application/RegistryCompareService.cs`, `DiagnosticsService.cs`, `web/src/diagnostics-ui.ts`; casi di riferimento in `tests/SwissFm.ContractChecks/DiagnosticsChecks.cs`.

Non verificato: Windows; soglie su dati reali di gestione.

---

# SwissFM Geo C# v0.4.4.4 — CREAZIONE DELLA PASSWORD

- La password nuova è chiesta due volte e controllata subito; un errore viene spiegato («troppo corta: 12 caratteri, scritti 5») e si riprova, fino a tre volte.
- Il nome utente è controllato prima di chiedere la password, con la regola scritta per esteso.
- `1_Primo_avvio.cmd` si può rieseguire: se la banca dati esiste ma non ha utenti, riprende dalla creazione dell'amministratore (prima restava bloccato).
- Nuovo `6_Password_dimenticata.cmd`.
- Gli script `.cmd` non sono stati eseguiti qui (nessun Windows); i comandi del programma che essi chiamano sì.

---

# SwissFM Geo C# v0.4.4.3 — SICUREZZA DELL'API

Ogni utente accede soltanto alle operazioni e ai dati autorizzati. Dettaglio: `docs/VERIFICA_V0443.md`.

- Nuova prova `tools/test_api_security_v0443.py`: 194 controlli su autenticazione, sessioni, CSRF, ruoli, isolamento tra portafogli, richieste malevole. Legge le rotte dal sorgente: una rotta nuova non coperta la fa fallire.
- Corretto: chi è fuori da un portafoglio non può più capire quali numeri di oggetto esistono (403 al posto di 404).
- Corretto: alla creazione di un intervento l'incaricato deve avere accesso al portafoglio.
- Corretto: la verifica online di un edificio richiede l'accesso anche con l'archivio locale; accesso `text/plain` rifiutato con 415.
- Uso: `python3 tools/test_api_security_v0443.py <cartella dei sorgenti> <cartella di lavoro vuota>` (programma compilato in Release, porta 8765 libera).

Aperto: comandi per disattivare un utente e revocare un portafoglio (v0.4.5); Windows mai avviato.

---

# SwissFM Geo C# v0.4.4.2 — CONTROLLO GEOGRAFICO E CATASTALE

Risultati geografici corretti oppure errori espliciti, senza dati inventati. Dettaglio e misure: `docs/VERIFICA_V0442.md`.

- **Conversione LV95 ↔ WGS84 rigorosa** (formule swisstopo): scarto verificato su 14 punti REFRAME sceso da 2,3 m a 1,5 cm.
- **Registro federale non disponibile**: errore 503/502/429 con frase, mai «non trovato», mai dati parziali; nessun edificio aggiunto.
- **Comune**: solo quello indicato dal registro; la località postale (es. Rancate) non è più presentata come Comune; senza Comune l'edificio non viene aggiunto.
- **Posizione**: coordinate fuori dalla Svizzera scartate, mai corrette; punto dell'ingresso usato solo se dichiarato; senza punto, nessuna posizione.
- **Valori sconosciuti** (abitazioni, anno, superficie, volume): «n.d.», non 0.
- Ricerca: «EGID 2001» riconosciuto; «#» tolto dai nomi di via senza numero; ingressi ripetuti contati una volta.
- 17 casi di riferimento nuovi in `tests/SwissFm.ContractChecks/GeoReferenceChecks.cs`, senza rete.

Non verificato: archivio locale GeoPackage, Windows.

---

# SwissFM Geo C# v0.4.4.1 — PROVE ESEGUIBILI DA UN CHECKOUT PULITO

Solo prove e automazione: **il programma è identico alla v0.4.4** (nessun file in `src/`, `web/src/` o `db/` è cambiato; il pacchetto Windows v0.4.4 resta valido).
Risponde ai rilievi BT-02, BT-03 e BT-04 del rapporto di beta test esterno del 21.11.2026.

**Eseguire le prove partendo dai soli sorgenti**

```
python -m pip install -r tools/requirements-fixture.txt     # una volta: serve a generare il fixture sintetico
python tools/test_fm_v030_sql.py                            # i tre test SQL generano il fixture da soli se manca
python tools/test_telemetry_v031_sql.py
python tools/test_alarm_energy_v033_sql.py
cd web && npm ci && npm run build && cd ..
for t in tools/test_*.mjs; do node --experimental-strip-types "$t"; done
dotnet build SwissFm.sln -c Release && dotnet run -c Release --no-build --project tests/SwissFm.ContractChecks
```

- `tools/ensure_fixture.py` genera `fixtures/management_synthetic_2025.sqlite` dal baseline Python incluso; è deterministico e verifica di riprodurre i file golden.
- `tools/test_map_cold_overview_v041.mjs` non ha più percorsi di un'altra macchina: Playwright da `web/node_modules`, browser, programma e credenziali da variabili d'ambiente
  (`SWISSFM_CHROME`, `SWISSFM_BASE`, `SWISSFM_TEST_USER`, `SWISSFM_TEST_PASSWORD`, `SWISSFM_TEST_PORTFOLIO`). Senza prerequisiti stampa `SKIPPED`; con `SWISSFM_REQUIRE_BROWSER=1` fallisce.
- `.github/workflows/build-net10.yml` ha tre job: `autonomous` (tutto ciò che non richiede nulla fuori dal repository), `windows` (build, controlli di contratto,
  pubblicazione dell'eseguibile e `tools/smoke_package_windows.ps1`), `geodata` (regressione del baseline con il GeoPackage: solo avvio manuale).

Verifica: `docs/VERIFICA_V0441.md`. Hash dei file: `MANIFEST_V0441.txt`.

## SwissFM Geo C# v0.4.4 — DATI CHE NON SPARISCONO

Tre correzioni emerse dal beta test prolungato della v0.4.3. Schema della banca dati invariato.

- **Data d'ingresso dell'edificio.** «Aggiungi a …» chiede «Nel portafoglio dal» (predefinito: 1° gennaio dell'anno in corso).
  Budget e fatture per un esercizio in cui l'edificio non era nel portafoglio sono rifiutati con una frase che dice da quando c'è:
  prima venivano accettati e non comparivano in nessuna pagina. Nella scheda di un edificio del portafoglio l'amministratore vede la data e può correggerla:
  anticiparla è sempre possibile; posticiparla è rifiutato se nasconderebbe budget o fatture già registrati.
  Route: `GET /api/portfolio/{pid}/building/{bid}/membership`, `POST /api/buildings/membership-start` (solo ADMIN).
- **Registro a schermo ridotto.** `appsettings.json` limita i messaggi agli avvisi: una prova di 34 controlli produce 9 righe invece di centinaia.
  Restano le righe di avvio e gli avvisi «ATTENZIONE».
- **La mappa inquadra il portafoglio.** Alla scelta di un portafoglio, e dopo l'aggiunta di un edificio, la mappa si porta sui suoi edifici.

Non cambia nulla per i dati già presenti: le nuove regole valgono solo per le nuove registrazioni. Su una banca dati con 2 720 fatture
le risposte di Costi, quadro del portafoglio, Stato e mappa sono identiche a quelle della v0.4.3.

Rettifica al rapporto del beta test prolungato: le fatture di investimento **sono** indicate nella pagina Costi, in una nota sotto i totali
con il collegamento al piano degli investimenti. Non era un difetto.

Verifica della v0.4.4: `docs/VERIFICA_V044.md`.

## SwissFM Geo C# v0.4.3 — UNA SOLA BANCA DATI, REGISTRO EDIFICI ONLINE

**Il GeoPackage non serve più.** Basta `data/swissfm.sqlite`. Senza GeoPackage:

- la ricerca per indirizzo o EGID interroga il registro federale degli edifici (REA) tramite `api3.geo.admin.ch`, solo su richiesta e solo per utenti che hanno eseguito l'accesso;
- l'amministratore crea un portafoglio dalla scheda «Portafoglio» e, dalla scheda di un edificio trovato, lo aggiunge con «Aggiungi a …»:
  l'edificio viene letto dal registro e salvato nella tabella `buildings` con le coordinate;
- sulla mappa compaiono solo gli edifici dei propri portafogli, colorati secondo lo stato; i punti di tutti gli edifici REA,
  i filtri REA e i conteggi per area non sono disponibili;
- servono internet per la ricerca e per lo sfondo della mappa (swisstopo); il resto lavora in locale.

Limiti verso il servizio federale: al massimo 15 richieste al minuto, memoria di un'ora, attesa massima 8 secondi.
Con un GeoPackage in `data/gestionale_fm_ticino.gpkg` il programma si comporta come nella v0.4.2.

Nuove route: `GET /api/registry/mode`, `POST /api/buildings/add` (solo ADMIN; `portfolio_id`, `egid`, facoltativi `name`, `valid_from`, `evidence_ref`).

**Correzioni dal beta test della v0.4.2**

- quadro del portafoglio: da 3,2 s a 0,2 s con 1 960 fatture, risultato identico byte per byte;
- un intervento non si può assegnare a un utente disattivato, di sola lettura o senza accesso al portafoglio (un nome esterno scritto a mano resta ammesso);
- messaggi in parole: password sbagliata, troppi tentativi, programma non raggiungibile, porta occupata, banca dati mancante o danneggiata, accesso richiesto;
- un controllo non può essere eseguito nel futuro né scadere prima dell'esecuzione;
- con il gestionale aperto il tasto Tab non entra più nei comandi della mappa;
- importi da approvare scritti come altrove; `--help`; intestazione `Server` rimossa; `5_Copia_di_sicurezza.cmd` nel pacchetto Windows.

Non corretti in questa versione: limiti di lunghezza dei testi, conferma prima di chiudere un modulo già scritto, contrasti e nomi accessibili sul telefono,
riconciliazione contabile (resta disattivata). Verifica della v0.4.3: `docs/VERIFICA_V043.md`.

## SwissFM Geo C# v0.4.2 — UTENTI, PREPARAZIONE DEL DATABASE, VERIFICA FUNZIONALE

Base: v0.4.1 ricevuta il 20.11.2026, invariata nell'interfaccia. Aggiunte solo in C# (`Program.cs`, `Security.cs`, `Database.cs`):

- `--add-user <username> <ADMIN|MANAGER|ANALYST> [tutti | id portafoglio ...]`, `--grant-portfolio <username> <tutti | id ...>`, `--list-users`:
  prima non esisteva alcun modo di creare un secondo utente, quindi su un database con il solo amministratore nessuna doppia approvazione poteva concludersi.
  Solo da riga di comando, per chi ha accesso al file del database; nessuna route di rete.
- `--status` e `--prepare`: dicono che cosa manca al database e aggiornano una **copia** (dalla v0.3.3 in poi); l'originale non viene mai scritto.
- All'avvio la console avvisa se il database non è aggiornato o se un solo utente può approvare.

**Limite noto, non risolto.** Su un database nuovo non si può lavorare: l'interfaccia non permette di creare un portafoglio e nessuna funzione
(interfaccia, API o riga di comando) registra un edificio nella tabella `buildings`. Serve un database che contenga già portafoglio ed edifici.

Verifica della v0.4.2: `docs/VERIFICA_V042.md`.

## SwissFM Geo C# v0.4.1 — BASE 0.3.20 E AREA DI LAVORO UNIFICATA

Questa versione prende come base la v0.3.20 (stato e investimenti, mappa con colori di stato, ricerca universale Ctrl/Cmd+K, bacheche Costi ed Energia per edificio) e vi riporta, senza sostituirne le API, quanto la linea 0.4.0d aveva in più: striscia KPI, scheda account sul telefono, stato di vista con «Torna a …», chip di sessione intero, panoramica energetica di portafoglio (`/energy/overview`), formattazione svizzera, controlli di contratto e scorciatoia G poi M.

Il database «Stato e investimenti» (schemi v0.3.18 e v0.3.19) si aggiorna solo su una copia, con `--upgrade-condition-copy <originale> <nuova-copia>`.

## SwissFM Geo C# v0.3.20 — AREA DI LAVORO COMPLETA

Dalla v0.3.6 alla v0.3.20 l'area di lavoro è stata estesa pagina per pagina. In breve:

| Versione | Contenuto |
|---|---|
| 0.3.7 – 0.3.11 | Oggi, Interventi (elenco e bacheca, filtri salvati, modelli, annulla, scheda stampabile) |
| 0.3.12 – 0.3.13 | Mappa: stato operativo degli edifici, ricerca universale, codici REA in parole |
| 0.3.14 | Energia: profilo di oggi, soglie, allarmi collegati agli interventi |
| 0.3.15 – 0.3.17 | Costi: budget e speso confermato, fatture, CSV; correzioni e collegamenti |
| 0.3.18 – 0.3.19 | Stato e investimenti: stato di conservazione, ciclo di vita, piano decennale, fondo di rinnovamento |
| 0.3.20 | Mappa e gestionale con un solo edificio e un solo esercizio; scheda dell'edificio come snodo |

**Database.** L'unica modifica di schema rispetto alla v0.3.6 è il blocco «Stato e investimenti»:
un database esistente si aggiorna, sempre su una copia, con `--upgrade-condition-copy <originale> <nuova-copia>`.
Un database nuovo (`--init`) contiene già tutte le tabelle.

**Verifica.** I controlli eseguiti su questo albero sono elencati in `docs/VERIFICA_V0320.md`; gli hash dei file in `MANIFEST_V0320.txt`.
Questa resta una preview locale: i punti del `tools/release_gate.py` (prova su Windows reale, revisione di sicurezza indipendente,
revisione privacy, manifest firmato) non sono soddisfatti da questa consegna.

Dettagli per pagina: `docs/STATO_INVESTIMENTI_V0318.md`.

## SwissFM Geo C# v0.3.6 — NOME VISUALIZZATO

Questa release aggiunge un nome visualizzato opzionale (`display_name`) agli utenti:
compare al posto dello username in elenchi, dettagli e cronologia, con fallback allo
username se assente. «Creato da te» non cambia. Gli utenti possono aggiornare il
proprio nome (POST `/api/auth/me/display-name`, CSRF); un amministratore può
impostarlo per altri (`POST /api/users/{id}/display-name`).

Per un database v0.3.5 esistente usare `--upgrade-display-name-copy <originale> <nuova-copia>`:
la colonna è aggiunta in modo idempotente, i dati restano invariati, il file originale
non viene modificato. `--init` crea già la colonna. Impostazione da CLI:
`--set-display-name <utente|id> <Nome Cognome>` e, in creazione,
`--bootstrap-admin <username> [Nome visualizzato]`.

## SwissFM Geo C# v0.3.5 — MANUTENZIONE OPERATIVA (elenco portafoglio, cronologia, allarmi)

Questa release completa la schermata Manutenzione con elenco ordini a livello di portafoglio
(filtri e paginazione lato server, `created_by`), dettaglio e cronologia eventi, schede Piani e
Controlli, e l’elenco Allarmi con bozza ordine da caso. Nessuna nuova tabella: la cronologia
è composta dai registri già esistenti (`fm_work_order_events_v030`, tempi, prove, materiali).
`--init` e le copie aggiornate con `--upgrade-*` restano validi, senza una migrazione aggiuntiva.

Il seed locale (secondo portafoglio, piani, controlli, allarmi) è descritto in
[`docs/SEED_SCRATCH_V034.md`](docs/SEED_SCRATCH_V034.md). Nessuna credenziale è inclusa
in questa distribuzione.

## SwissFM Geo C# v0.3.4 — MANUTENZIONE OPERATIVA

Questa release aggiunge la schermata **Manutenzione** (ordini di lavoro) nello stile del mockup
in `docs/design/manutenzione-mockup/`, collegata agli endpoint FM già presenti in v0.3.3.
La carta pubblica non cambia. Autenticazione obbligatoria; la chiusura a quattro occhi è
enforced dal backend e mostrata in interfaccia.

**Seed del database di prova (solo ambiente locale / scratch):** vedere
[`docs/SEED_SCRATCH_V034.md`](docs/SEED_SCRATCH_V034.md). Nessuna credenziale è inclusa
in questa distribuzione. Non usare `--init` su un database esistente.

---

## SwissFM Geo C# v0.3.3 — PREVIEW ALLARMI E ANALISI ENERGETICA

Questa release estende la v0.3.1 con **regole di allarme approvate a quattro occhi**, casi tracciati,
ordini FM in bozza e **analisi energetica di dati a 15 minuti**. Nessuna connessione automatica a impianti.

**Avvio, API, migrazione e limiti:** [`docs/ALLARMI_ANALISI_ENERGETICA_V033.md`](docs/ALLARMI_ANALISI_ENERGETICA_V033.md).
Per un database v0.3.1 esistente usare `--upgrade-alarm-copy <originale> <nuova-copia>`;

Per attivare «Stato e investimenti» (v0.3.18 e v0.3.19) su un database esistente, anche già aggiornato alla v0.3.18, usare `--upgrade-condition-copy <originale> <nuova-copia>`:
crea una nuova copia con le tabelle di stato, ciclo di vita e piano investimenti e lascia invariato l'originale.
Senza questo passaggio la pagina resta visibile ma segnala che la funzione non è attiva.
non sovrascrivere e non usare `--init` su dati esistenti.

---

## SwissFM Geo C# v0.3.1 — Programma con modulo Telemetria

**Novità integrata:** dispositivi e canali, letture manuali/CSV atomiche, serie storiche, controllo qualità, reset indici cumulativi, gradi-giorno tracciati. **Non include** driver automatici OT né dati reali di sensori.

Per installazione, migrazione e collaudo consultare `docs/TELEMETRIA_PROGRAMMA_V031.md`.

---

## SwissFM Geo C# v0.3.0 — Preview gestionale

Questa release estende la v0.1.8 con un **workbench FM operativo**: manutenzioni, piani periodici, asset, contratti, misure, budget, allegati e cronologia. I dati REA restano in GeoPackage read-only, i dati privati in SQLite distinto. **Non pronta per produzione: build .NET e collaudo WebGL su Windows ancora da eseguire**.

Documentazione: [`docs/GESTIONALE_V030.md`](docs/GESTIONALE_V030.md) · [`docs/COLLAUDO_V030.md`](docs/COLLAUDO_V030.md).

---

## Hotfix cartografico v0.1.7.1 — PREVIEW

Cluster REA: font swisstopo esplicito, gestione difensiva dei valori numerici nulli, compatibilità deck.gl 9.4, caricamento lazy degli effetti GPU, versioni MapLibre/Vite aggiornate nel manifest (da verificare con `npm install` e `npm audit` su Windows). **Nessun file C#, SQL o GeoPackage viene modificato.** Leggere `docs/FIX_V0171.md` prima della distribuzione.

---

## Nuovo design cartografico v0.1.7 — PREVIEW

La v0.1.7 aggiunge un'interfaccia visivamente rifinita, **deck.gl come effetto GPU opzionale** e **Turf.js per buffer esplorativi da 100/250/500 m** intorno al punto REA. La carta rimane una sola, MapLibre. Il GeoPackage, le API e la contabilità non sono modificati.

**L'installazione npm della nuova componente non è stata eseguita qui** per mancato accesso al registry: consulta `docs/VISUAL_UPGRADE_V017.md` e valida `npm install`, `npm run build`, `dotnet build` e gli smoke test nel tuo Windows.

---

## SwissFM Geo — Migrazione C# / .NET 10 (sorgenti PREVIEW)

**Origine:** codice reale `SwissFM_Geo_v0.9.3_SOLO_CODICE.zip` / GeoPackage Ticino originale.

**AVVERTENZA: NON È UNA RELEASE PRODUZIONE.** La precedente correzione viewport è stata compilata e collaudata dall'utente su Windows (19/19 test). Le modifiche addizionali descritte sotto sono state sottoposte soltanto ai controlli statici disponibili in questo ambiente, senza SDK .NET 10. Non confondere le due verifiche.
Questa consegna contiene l'implementazione sorgente progressiva, fixture, contratti, interfaccia TypeScript,
script di migrazione non distruttiva e CI, **non** una migrazione integralmente convalidata.
Vedere `docs/MIGRATION_STATUS.md` per il grado di copertura reale di M0–M7.

## Motore ricerca professionale — v0.1.3 PREVIEW

È stata aggiunta la ricerca per **via, numero civico, località, NPA, Comune ed EGID**, con
**FTS5**, suggerimenti dopo 220 ms, tolleranza agli accenti, correzione prudente dei refusi
nei nomi dei Comuni, filtri Comune/categoria, conteggi distinti e paginazione.
L'indice derivato `data/geo_search_v013.sqlite` è separato dal GeoPackage federale.

Per collaudare la versione C# su Windows eseguire `dotnet build SwissFm.sln -c Release`,
`dotnet run --project src/SwissFm.Api -- --build-search-index`,
`$env:SWISSFM_REQUIRE_GPKG='1'` e `dotnet run --project tests/SwissFm.ContractChecks`.
Vedere **`docs/SEARCH_ENGINE_V013.md`** per esempi di indirizzi e API.

**Questa modifica non è stata compilata con .NET 10 nel presente ambiente:** i test C#
sono predisposti ma devono essere eseguiti dall'utente su Windows prima del rilascio.

## Aggiornamento di consolidamento C# — v0.1.2 PREVIEW (14 novembre 2026)

Questa versione prosegue dal codice della correzione viewport/root con 19 test confermati su Windows. Include:

- Aggiornamento NuGet a `Microsoft.Data.Sqlite` **10.0.15** e `SQLitePCLRaw.bundle_e_sqlite3` **2.1.14**. Verificare sempre il grafo risolto, non solo i file `.csproj`.
- Verifica **fail-closed** della versione SQLite nativa: richiesta almeno **3.50.2** all'avvio dell'API. Controllo CLI: `dotnet run --project src/SwissFm.Api -- --sqlite-version`.
- Login PBKDF2 calcolato **fuori** dal blocco di scrittura SQLite; all'atto di creare la sessione si ricontrollano credenziali e stato in una transazione `IMMEDIATE`, impedendo sessioni da credenziali appena revocate.
- Rate limiter login atomico con eliminazione periodica delle voci scadute; contenimento delle chiavi per username.
- Portafogli e schede gestionali letti con uno **snapshot SQLite coerente** per autorizzazioni, importi, superfici e stato della riconciliazione.
- Bug `hidden`/CSS risolto: il modulo per creare asset non appare prima di una sessione valida; icona SVG locale.
- **6 nuovi casi di test C#**: bootstrap, isolamento documentale fra portafogli, versione SQLite nativa, login concorrenti, revoca password/sessione e fattura sintetica con quattro occhi/idempotenza. Sono **25 test definiti** in totale, ma solo i 19 precedenti erano stati eseguiti dal tuo collaudo Windows. I 6 nuovi test NON sono stati ancora eseguiti qui.
- Tre test geografici richiedono il GeoPackage originale: lo ZIP solo sorgenti li indica **SKIP**, mentre `SWISSFM_REQUIRE_GPKG=1` impone la loro esecuzione (e fallisce se manca il dataset).

Per verificare su Windows con lo ZIP completo:

```powershell
powershell -ExecutionPolicy Bypass -File tools/verify_dependencies.ps1
dotnet build SwissFm.sln -c Release
$env:SWISSFM_REQUIRE_GPKG = '1'
dotnet run --project tests/SwissFm.ContractChecks
dotnet run --project src/SwissFm.Api -- --sqlite-version
# Con API avviata su localhost:
powershell -ExecutionPolicy Bypass -File tools/smoke_http_windows.ps1
```

**Non abilitare `/api/ledger/reconcile`**: il percorso di attestazione annuale rimane disabilitato nonostante la parità della fixture sintetica. Nessun dato finanziario ipotetico è stato aggiunto.

## Architettura

- `src/SwissFm.Domain`: CHF in rappen `long`, NFKC + mapping Unicode casefold, domini temporali.
- `src/SwissFm.Infrastructure`: `Microsoft.Data.Sqlite`, `BEGIN IMMEDIATE`, foreign keys, GPKG RO, backup.
- `src/SwissFm.Application`: account e permessi; fatture documentate e verifica a quattro occhi; coorti, portfolio, FM.
- `src/SwissFm.Geo`: REA via GeoPackage in sola lettura, ricerca, viewport/GRID, GeoAdmin puntuale.
- `src/SwissFm.Api`: ASP.NET Core minimal API, sessioni/cookie/CSRF, binding localhost, CSP.
- `web`: **unica interfaccia MapLibre + TypeScript/Vite**. Nessuna seconda UI desktop.
- `db/schema`: SQL ereditato dalla v0.9.3 senza modifiche sostanziali; tabelle .NET ADDITIVE.
- `tests/SwissFm.ContractChecks`: test C# su DB sintetico firmato da Python.
- `baseline/`: archivio della v0.9.3, per ripetere le prove originali.

## Prerequisiti per eseguire realmente C# su Windows

1. Windows 11, SDK .NET 10 LTS, Node.js 22 + npm, accesso a NuGet e npm.
2. Dal root del progetto: `powershell -ExecutionPolicy Bypass -File tools/setup_windows.ps1`.
3. Controllare **che tutte le compilazioni e verifiche passino**; in assenza di prove bloccare il rilascio.
4. Se non esiste un DB gestionale e si desidera un archivio locale nuovo:
   `dotnet run --project src/SwissFm.Api -- --init`.
5. Creare il primo ADMIN **solo su database nuovo e privo di account**:
   `dotnet run --project src/SwissFm.Api -- --bootstrap-admin admin`.
6. `powershell -ExecutionPolicy Bypass -File tools/run_local_windows.ps1`.
7. Aprire `http://127.0.0.1:8765` sul medesimo computer.

`npm install` genera il lock file solo quando si è online: il lockfile deve essere verificato e versionato
prima di qualsiasi distribuzione. Il progetto non contiene la libreria MapLibre precaricata.

## Migrazione NON distruttiva da Python

Non modificare `swissfm.sqlite` originale. Effettuare prima backup con SQLite Backup API, non `copy`
manuale di file WAL aperti. Esempio (PowerShell):

```powershell
powershell -File tools/migrate_copy_windows.ps1 -SourcePythonSqlite C:\origine\swissfm.sqlite `
  -TargetNetSqlite C:\SwissFM\swissfm_net_copy.sqlite `
  -GeoPackage C:\SwissFM\gestionale_fm_ticino.gpkg
```

Dopo il cutover **gli hash scrypt Python esistenti non sono verificati dal sistema .NET**.
Eseguire un reset locale controllato `--reset-user <id>` sulla copia per ciascun account
prima di tentare il login: non è consentita la conversione arbitraria di hash.
**Le sessioni Python non vengono trasferite.** Le risorse senza ownership rimangono
non accessibili. L'EGID non attribuisce ownership privata.

## Stato dei sigilli contabili

**Il POST `/api/ledger/reconcile` è intenzionalmente disabilitato** (risponde 503) finché un
SDK .NET reale non avrà dimostrato parità byte-per-byte con il digest Python.
Il test C# `Certified ledger signature byte parity` usa `fixtures/management_synthetic_2025.sqlite`
firmato originariamente da Python con SHA-256 **d96487e00ef063857662f6e7c311d7001972e725f569aea382a6cf6eab29a097**.
Non abilitare attestation modificando il flag in codice senza validazione anche su dati storici autorizzati.

## Controlli realmente eseguiti qui

- Python baseline originale: **71 test passati** (copiato il progetto in cartella temporanea isolata).
- TypeScript: `tsc --noEmit` eseguito, nessun errore.
- Fixture contabile su Python: 100.00 CHF, 100 m², costi/m²=1.00, four-eyes, sigillo.
- GeoPackage: SQLite `quick_check=ok`, **197'857** edifici, zero EGID duplicati nei controlli,
  SHA-256 **463df697c87552ed6bb1e8a5e4f0aceea6431be6cb58d1f3e778c93500cb71d8**.
- Trasformazione cartesiana di visualizzazione: campione 150 edifici, scarto massimo 0.666 m rispetto a PROJ.
- SDK `dotnet`: **non installato**. Build C#, test C#, Vite `npm install`, HTTP .NET,
  live GeoAdmin, WebGL e Windows: **NON ESEGUITI**.

## Sicurezza e dati

- Accesso limitato a localhost. Non pubblicare il servizio, né utilizzarlo con documenti riservati reali prima della review.
- GeoPackage RO separato dal gestionale privato. Non si importa alcun costo stimato come costo effettivo.
- `NULL` significa dato mancante; `0` è un costo documentato pari a zero.
- I calcoli monetari persistono in rappen interi, mai `double`.
- Nuove utenze .NET utilizzano PBKDF2-SHA256 con salt e 600'000 iterazioni (non equivalenza scrypt).
- Ogni mutazione contabilmente critica deve entrare in transazione immediata prima di ACL e controlli.
- Estensione multi-portafoglio della stessa fattura **non** supportata; le allocazioni fuori scope vengono negate.
- La conversione LV95/WGS84 usa dalla v0.4.4.2 le formule rigorose di swisstopo (scarto < 5 cm); il punto mostrato resta quello del registro, **non** una misura catastale.

## Comandi tecnici disponibili

```text
dotnet run --project src/SwissFm.Api -- --geo-status
dotnet run --project src/SwissFm.Api -- --backup <nuovo-backup.sqlite>
dotnet run --project src/SwissFm.Api -- --migrate-copy <originale.sqlite> <nuova-copia.sqlite>
dotnet run --project src/SwissFm.Api -- --reset-user <user-id>
dotnet run --project src/SwissFm.Api -- --signature <database.sqlite> <building-id> <year> <portfolio-id>
dotnet run --project tests/SwissFm.ContractChecks
python tools/migration_precheck.py --sqlite ... --gpkg ... --output ...
python tools/release_gate.py docs/ACCEPTANCE_EVIDENCE_TEMPLATE.json
```

L'ultimo comando **deve fallire** finché le prove effettive M7 non sono disponibili.


## Patch locale: viewport GeoJSON e homepage HTML

Per verificare la correzione C# sul computer Windows:

```powershell
dotnet build SwissFm.sln -c Release
dotnet run --project tests/SwissFm.ContractChecks
# Con il server in esecuzione su 127.0.0.1:8765:
powershell -ExecutionPolicy Bypass -File tools/smoke_http_windows.ps1
```

Lo smoke HTTP verifica `GET /` come `text/html`, la ricerca REA e il
raggruppamento di `/api/geo/viewport`. Per i limiti della diagnosi, leggere
`docs/FIX_VIEWPORT_ROOT.md`. La compilazione .NET non è stata eseguita in
questo ambiente di preparazione.

## Cartografia professionale v0.1.4 — Preview

Nuovi strumenti MapLibre (tematizzazione, cluster numerati, ricerca per coordinate, analisi del rettangolo, distanze indicative e 3 basemap swisstopo). Nuove API pubbliche `GET /api/geo/coordinates` e `GET /api/geo/area-summary` con controlli di qualità e provenienza.
**Leggere `docs/CARTOGRAFIA_V014.md` prima di usare coordinate e superfici.** Il codice è stato verificato staticamente e confrontato con il GeoPackage, ma le modifiche C# sono ancora da compilare e collaudare con .NET 10 su Windows.

## Novità v0.1.5 — Fascicolo tecnico edificio

Seleziona un edificio sulla mappa MapLibre, dalla ricerca per indirizzo/civico oppure da un portafoglio autorizzato per aprire la **scheda REA completa**, con sei sezioni: Panoramica, Indirizzi, Superfici, Energia, Abitazioni, Fonti e qualità. Puoi espanderla, copiare EGID, aprire il punto LV95 su geo.admin.ch e stamparla/salvarla in PDF dal browser.

La scheda legge solo il GeoPackage in **sola lettura**, non mostra alcun costo/contratto privato e **non presenta superfici derivate come misurate**. Per dettagli e istruzioni vedi `docs/BUILDING_DOSSIER_V015.md`.

Nuova API: `GET /api/geo/building-dossier?egid=728736` (REA pubblico, senza login).

Test aggiuntivi:

```powershell
$env:SWISSFM_REQUIRE_GPKG = '1'
dotnet run --project tests/SwissFm.ContractChecks
python tools/test_building_dossier_v015.py
powershell -ExecutionPolicy Bypass -File tools/smoke_dossier_windows.ps1
```

Il comando smoke richiede un server `dotnet run --project src/SwissFm.Api` già in ascolto su `http://127.0.0.1:8765`. La compilazione .NET e il collaudo browser live devono essere ripetuti sul tuo computer; questo ambiente non include l'SDK .NET 10.

## Aggiornamento cartografico v0.1.6

Correzioni per lo stile MapLibre, unità del conteggio tra mappa e analisi territoriale, trattamento dei valori null, CSV pagina corrente, collegamento hover lista/mappa e tema scuro. Si veda `docs/BUGFIX_CARTOGRAFIA_V016.md`. **Sviluppo C# da compilare e collaudare su Windows**; il test browser non è dichiarato passato da questo archivio.

## v0.1.8 — Filtri REA e livelli di portafoglio (preview)

- Slider su **anno costruzione**, **SUP stimata** e categoria REA. Filtri applicati alle API server `/api/geo/viewport` e `/api/geo/area-summary` prima del calcolo cluster.
- `@deck.gl/extensions` DataFilterExtension caricato solo all'occorrenza per anteprima GPU dei singoli punti, senza sostituire i conteggi del server.
- Livelli privati di riconciliazione OPEX annua e archi verso il centroide virtuale del portafoglio, solo con dati già autorizzati; niente indicatori di pagamento inventati.
- PathLayer predisposto esclusivamente per futuri itinerari documentati; assenti nel dataset.
- Dettagli, limiti e collaudo: [docs/FILTRI_GPU_PORTAFOGLIO_V018.md](docs/FILTRI_GPU_PORTAFOGLIO_V018.md).
