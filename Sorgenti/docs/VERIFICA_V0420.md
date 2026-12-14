# Verifica v0.4.20 — La mappa al centro

Data: 27.11.2026. Ambiente: Linux x64, .NET 10. **Il pacchetto Windows non è mai stato avviato.**

Richiesta: «la parte della mappa deve essere centrale su tutto (la georeferenziazione)».
Lettura adottata: la mappa è il centro del programma, e ogni cosa (interventi, scadenze, contratti, costi, allarmi, stato, energia)
si vede e si raggiunge dalla posizione dell'edificio. Niente è stato tolto: «Solo elenco» è lo schermo di prima.

## 1 · Che cosa cambia

### 1.1 La mappa resta sempre visibile
- Lo spazio di lavoro non copre più la mappa: sta **accanto**. Tre larghezze, in alto a destra: **Mappa grande** (il lavoro occupa un terzo),
  **Metà**, **Solo elenco** (come prima). La scelta resta dopo F5 e alla riapertura.
- Predefinito: «Metà» da 1280 px in su, «Solo elenco» tra 1100 e 1279 px. Sotto i 1100 px (tablet, telefono) un interruttore
  **Mappa | Elenco** a tutto schermo, con la striscia «Pagina aperta: … · Torna all'elenco».
- La mappa accanto è viva: si trascina, si ingrandisce, si cerca. Gli edifici del portafoglio sono inquadrati nella parte libera
  a ogni apertura e a ogni cambio di larghezza.

### 1.2 La mappa segue la pagina
- Ogni pagina colora gli edifici con il proprio tema: **Oggi**, **Interventi**, **Contratti** (scadenzario), **Costi**, **Stato**, **Allarmi**, **Energia**.
- Quattro classi, ognuna con **forma e colore** propri (non solo colore): rombo rosso, triangolo ambra, cerchio verde, quadrato grigio;
  dentro il simbolo il numero che conta (interventi aperti, contratti in scadenza, …).
- **La mappa non ha regole sue**: usa le stesse regole delle pagine (budget superato, grado 5, contratto con termine entro 7 o 90 giorni,
  contatore senza letture da 45 giorni, …). Se la pagina dice rosso, la mappa è rossa.
- Legenda compatta con le sole classi che il tema produce; un clic su una classe la nasconde. «Dettagli» apre le parole, l'elenco
  degli edifici (usabile da tastiera), «Senza posizione: n», «Tutti gli edifici» e «Scarica per QGIS (GeoJSON)».
- Edifici vicini raggruppati in un cerchio con il numero; un clic li separa.
- Senza Internet: sfondo minimo locale e una riga che lo dice; gli edifici si vedono lo stesso.

### 1.3 Mappa e pagine si parlano nei due sensi
- **Clic su un edificio** nella mappa → la pagina aperta si filtra su quell'edificio (etichetta «Edificio: … ✕» per togliere il filtro).
  In Oggi e in Interventi anche numeri e frasi sono quelli dell'edificio.
- **Segnaposto su una riga** dell'elenco → la mappa porta l'edificio nella parte libera e lo segna; la pagina resta dov'è.
- **«Solo edifici nella mappa»** (Costi, Stato, Energia, scadenzario): l'elenco mostra solo ciò che si vede nella mappa, e segue
  spostamenti e ingrandimenti. Tiene conto delle classi nascoste nella legenda.
- Passando il mouse su una riga, l'edificio si accende sulla mappa.

### 1.4 La posizione è un dato curato
- Ogni edificio ha una posizione con la sua **origine**: «registro federale» o «manuale».
- **Edifici senza posizione**: contati nella legenda e nel pannello Portafoglio, con «Posiziona».
- **Posiziona / Correggi posizione** (non per il profilo di sola lettura): clic sulla mappa, oppure coordinate **LV95** (E, N) o
  **WGS84** (latitudine, longitudine); anteprima con la distanza dello spostamento; **nota obbligatoria**.
- Protezioni: fuori dalla Svizzera rifiutato; a più di 20 km da ogni altro edificio del portafoglio, o a più di 2 km dalla posizione
  del registro, il programma chiede conferma con la distanza.
- **Storia delle posizioni** nel giornale (chi, quando, nota, prima e dopo) con «Torna a questa posizione».
  Un edificio condiviso tra portafogli lo dice, e il cambio si vede nel giornale di ognuno.
- Esportazioni: **GeoJSON** del portafoglio con tutte le classi dei temi (per QGIS); il CSV del portafoglio ha in più
  `est_lv95;nord_lv95;latitudine;longitudine;origine_posizione`.

### 1.5 Interfaccia per i programmi (nuova)
- `GET /api/fm/{pid}/map?year=` — per ogni edificio posizione, origine e, per ogni tema, classe, numero e frase; legende.
- `GET /api/fm/{pid}/map.geojson?year=` — lo stesso come FeatureCollection.
- `POST /api/fm/buildings/position` — `e`+`n` oppure `lat`+`lon`, `note` obbligatoria, `confirm_far` per le posizioni lontane.
- `GET /api/fm/{pid}/buildings/{bid}/positions` — posizione attuale e storia.

## 2 · Come è stato fatto

1. Disegno e contratto dell'interfaccia scritti prima (un solo file comune, `web/src/map-link.ts`, che nessun agente poteva cambiare).
2. **Cinque agenti in parallelo**, ognuno sui propri file: server · mappa e temi · disposizione accanto · pagine · georeferenziazione.
3. Unione in una sola copia (un solo conflitto, sulle righe di importazione) e finitura dell'insieme.
4. **Tre verificatori indipendenti**, che non avevano visto il codice, sul programma in funzione:
   regole dei temi e georeferenziazione · mappa accanto e temi · pagine e posizione.
5. Tre giri di correzione sui loro risultati (capitolo 3) e regressione completa (capitolo 5).

## 3 · Che cosa ha trovato la verifica indipendente

- **Regole diverse tra mappa e pagine** (Costi, Stato, Energia, Contratti): la mappa calcolava per conto suo. → Ora chiama le stesse funzioni
  delle pagine; controllo di contratto che confronta mappa e pagine edificio per edificio.
- **Grave**: su schermo grande il segnaposto di una riga faceva lasciare la pagina. → Corretto.
- Oggi ignorava il filtro per edificio; in Interventi numeri e frase non lo seguivano. → Corretto.
- La pagina restava vecchia se il trascinamento finiva sopra il pannello di lavoro. → Corretto.
- «Solo edifici nella mappa» restava acceso con «Solo elenco»; non teneva conto delle classi nascoste. → Corretto.
- Posizione: edificio condiviso non segnalato; nessuna protezione dalle coordinate sbagliate; nessuna storia. → Corretto (1.4).
- Etichetta al passaggio del mouse fuori dallo schermo; prima ricerca che portava l'edificio sotto il pannello. → Corretto.
- Accessibilità: nomi dei selettori con la mappa accanto, fuoco dopo aver tolto un filtro, nomi dei segnaposto, comandi della mappa
  in italiano, bersagli da 44 px sul telefono. → Corretto.
- Telefono: legenda sopra gli edifici a 320–390 px; barra di ricerca fuori schermo a 320 px. → Corretto.
- Minori (numeri con l'apostrofo, «99+» nel simbolo, gradi-minuti-secondi, edificio nell'indirizzo dopo F5, riga «Sfondo non disponibile»
  visibile anche con la legenda compatta, …). → Corretti.

Ultimo giro (verificatore «mappa accanto e temi», 11 problemi medi e lievi): tutti corretti e riprovati nel browser (80 controlli).

## 4 · Limiti noti

1. **Windows mai avviato.** I file `.cmd` non sono cambiati rispetto alla v0.4.19, salvo il numero di versione.
2. «Dentro la Svizzera» è un rettangolo, non il confine: un punto appena oltre il confine passa. Lo attenua la conferma per le posizioni lontane.
3. Si torna alla posizione del registro federale solo dalla storia, o con la verifica del registro (amministratore, con Internet).
4. «Solo edifici nella mappa» non c'è in Interventi, Piani, Controlli, Allarmi, Diagnosi, Registro e nelle finestre «Da approvare»
   (lì vale il clic sull'edificio).
5. Oggi filtrato per edificio: per approvazioni e contratti il conteggio vale sulle righe che il server manda (6 per blocco); una nota lo dice.
6. Energia: un contatore è «senza dati recenti» dopo 45 giorni, soglia diversa da quella di Diagnosi; per un canale senza cadenza
   la mappa segue la scheda Telemetria, non la pagina Energia.
7. Con il pannello a metà la riga in alto dello spazio di lavoro va su due righe.
8. Sfondo swisstopo verificato una volta con Internet su Linux; le prove automatiche girano senza rete (sfondo minimo).
9. Pizzico a due dita e rotazione provati solo in simulazione, non su un dispositivo vero.
10. Resta da confermare la decisione della v0.4.19 sulla disdetta tardiva.

## 5 · Prove sulla versione consegnata

| Prova | Esito |
|---|---|
| Compilazione `-warnaserror`, tipi TypeScript | pulita |
| Controlli di contratto | 140 superati, 0 falliti (20 saltati: richiedono Internet o Windows) |
| Prove dei modelli (`tools/test_*.mjs`) | 32 file su 32 |
| Sicurezza dell'API | 218 superati, 0 falliti |
| Utenti e doppio controllo | 29 superati, 0 falliti |
| Funzionali | 96 superati, 0 falliti (binario Linux pubblicato) |
| Registro federale online | 33 su 34: l'unico «fallito» è un'aggiunta di un edificio già presente nella banca dati di prova (risposta corretta «già presente»), non un difetto |
| Browser, v0.4.20 (insieme, ultimi, correzioni, verifica 2, disposizione, pagine, posizione, mappa) | insieme 231, correzioni 143, verifica 2 80, telefono e posizione 66: tutti superati |
| Browser, versioni precedenti (con «Solo elenco») | tutte superate (v413 e v47 da sole: in parallelo cadono per tempi); v417 1 e v418 2 attese già cambiate di proposito nella v0.4.19 |
| Pacchetto: ricostruzione dai sorgenti dello zip | manifest verificato, compilazione senza avvisi, 140 controlli e 32 prove dei modelli ripassati |
