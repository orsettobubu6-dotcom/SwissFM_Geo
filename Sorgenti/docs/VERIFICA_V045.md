# SwissFM Geo v0.4.5 — Confronto con il REA e diagnostica preventiva

Eseguita il 25.11.2026 su Linux x64 (.NET SDK 10, Chrome). Due pagine nuove nel gestionale: **Registro** (`#manutenzione/registro`) e **Diagnosi** (`#manutenzione/diagnostica`).
Nessuna modifica alla struttura delle banche dati esistenti: le due tabelle del confronto vengono create alla prima verifica; non serve `3_Aggiorna_database.cmd`.

## 1. Confronto con il registro federale (REA)

**Che cosa fa.** Per ogni edificio del portafoglio legge il registro (geo.admin.ch) e confronta. Le differenze sono proposte; l'amministratore sceglie che cosa aggiornare, oppure dichiara di tenere il proprio valore.

| Dato | Con che cosa è confrontato | Tolleranza |
|---|---|---|
| Indirizzo e denominazione | nome salvato | proposto ma **non selezionato**: il nome può essere stato scelto da voi |
| Comune, Cantone | valore salvato | maiuscole e spazi ignorati |
| Anno di costruzione | valore salvato | nessuna; un anno fuori da 1700–2200 è mostrato ma non applicabile |
| Superficie al suolo | valore salvato | 0,5 m² |
| Coordinate LV95 | punto salvato | 1 m; è indicata la distanza; il punto dell'ingresso non è selezionato |
| Stato, categoria e classe (destinazione), NPA e località, piani, abitazioni | prima lettura del registro | nessuna |

**Regole.**
- Nessun dato dell'edificio cambia senza la scelta dell'amministratore. Verificare è permesso a chi lavora sul portafoglio; il profilo di sola lettura vede l'ultimo confronto.
- Stato, destinazione, NPA, piani e abitazioni non hanno una colonna nella banca dati: la prima lettura diventa il riferimento (annotata nello storico). Da allora un valore diverso è una differenza; «demolito», «non utilizzabile» e «non realizzato» sono segnalati come gravi.
- Un dato che il registro non indica non è mai proposto e non cancella mai il valore salvato.
- EGID non più presente nel registro: segnalato come caso più grave, nulla viene modificato.
- Registro non raggiungibile: l'edificio resta «mai verificato» oppure conserva l'ultimo confronto riuscito, con il tentativo fallito annotato. Mai «in ordine».
- L'aggiornamento vale solo per il confronto mostrato (stessa data e ora) e solo se ha meno di 24 ore.
- Ogni modifica finisce nello storico: chi, quando, da quale valore a quale valore, stato del registro.
- Al massimo 8 edifici per verifica, a partire da quelli verificati da più tempo (il programma interroga il registro al massimo 15 volte al minuto).

**Prova sul registro reale** (4 edifici di Mendrisio e Rancate, con tre dati invecchiati apposta): trovati Comune «Coldrerio → Mendrisio», superficie «1100 → 1282 m²», coordinate spostate di 42,0 m, nome personalizzato; nessuna differenza sugli edifici non toccati. Applicazione dall'interfaccia, «Mantieni i miei», storico: verificati nel browser.

## 2. Diagnostica preventiva

Nove regole, calcolate al momento sui dati già registrati (0,3 s su 2 720 fatture, 1 704 interventi e 132 000 misure). Niente è scritto. Ogni segnalazione riporta **valore misurato, riferimento e soglia**; ogni regola ha la spiegazione «Come funziona»; una regola senza dati sufficienti lo dichiara e non segnala nulla.

| Regola | Che cosa confronta | Soglia | Dati minimi |
|---|---|---|---|
| Anomalie dei contatori | ultimo periodo (al giorno) con la mediana dei precedenti; per calore, gas e olio con lo stesso periodo dell'anno prima | oltre il 30% e oltre 3 scarti robusti (MAD) | 5 periodi, o lo stesso periodo un anno prima |
| Letture mancanti | ritardo dell'ultima lettura rispetto alla cadenza abituale; periodi scoperti; canali muti o con poche misure | 1,5 × cadenza + 15 giorni; buco di 2 giorni; silenzio di 4 intervalli (min. 6 ore); meno del 90% in 7 giorni | un contatore o un canale attivo |
| Spese insolite | fattura OPEX degli ultimi 90 giorni con la mediana dello stesso servizio e edificio in 24 mesi; spesa approvata dell'anno con il budget approvato | +50%, 3 scarti robusti e almeno CHF 200; budget superato, o quota d'anno + 25 punti | 6 fatture precedenti, o un budget approvato |
| Manutenzioni ripetitive | interventi correttivi in 12 mesi sullo stesso impianto, o con lo stesso titolo nello stesso edificio | 3 | — |
| Scadenze e tempi di risoluzione | interventi aperti oltre la scadenza; quota eseguita in tempo in 180 giorni; aperti da molto più del tempo mediano della stessa priorità | scadenza superata; sotto l'80%; oltre 3 × la mediana (min. 7 giorni) | 5 interventi per quota e mediana |
| Spesa e consumo | variazione della spesa approvata e del consumo tra i due ultimi anni interi (ELE, RISC, ACQ) | oltre 20 punti di differenza e CHF 500 | 330 giorni letti per anno, stessa unità |
| Consumi fuori orario | media di notte (23–5) e nel fine settimana rispetto alle ore di lavoro (lun–ven 7–19), ora svizzera, 28 giorni | notte 60%, fine settimana 80% | 14 giorni; solo potenze e portate; esclusi gli edifici abitativi secondo il registro |
| Deriva lenta | pendenza di Theil–Sen sugli ultimi 6–12 periodi, o su 8–12 medie settimanali; riscaldamento: 12 mesi contro i 12 precedenti | 10% all'anno con il 70% delle coppie concordi; 10% | 6 periodi, 24 mesi, 8 settimane complete |
| Anomalie di fatturazione | stesso fornitore e importo entro 10 giorni; totale ≠ righe; attribuito > riga; data futura; fattura oltre 400 giorni dopo il periodo; stesso periodo due volte; non verificata dopo 30 giorni | come indicato | — |

In fondo alla pagina: tempi di risoluzione per priorità (eseguiti, tempo mediano, quota entro la scadenza, ancora aperti). Al massimo 40 segnalazioni per regola; il totale è sempre dichiarato.

**Limiti delle regole, dichiarati anche nel programma.**
- La scadenza è quella scritta sull'intervento: il programma non conosce i termini contrattuali (SLA) dei fornitori.
- Nessuna correzione climatica: per il riscaldamento il confronto è anno su anno, da leggere con i gradi-giorno della pagina Energia.
- I giorni festivi non sono distinti dai feriali.
- Le soglie sono fisse e uguali per tutti gli edifici; non si possono ancora regolare né si può archiviare una segnalazione già vista.
- Sono segnalazioni statistiche: indicano dove guardare, non che cosa è successo.

## 3. Prove

| Prova | Esito |
|---|---|
| `dotnet build -warnaserror` | 0 errori, 0 avvisi |
| Controlli di contratto | **75 superati**, 0 falliti, 20 saltati (GeoPackage). 17 nuovi: 13 per la diagnostica, 4 per il confronto |
| Sicurezza dell'API (ora 103 rotte) | 199 su 199. Le 5 rotte nuove sono nell'inventario; aggiunti: diagnostica filtrata su un edificio altrui, registro irraggiungibile durante il confronto, aggiornamento senza confronto |
| Prove funzionali | 96 su 96 |
| Registro federale reale | 34 su 34 |
| Utenti e quattro occhi | 29 su 29 |
| Prove SQL · modelli dell'interfaccia | 23 / 16 / OK · 19 su 19 |
| Browser, computer e telefono (390 px) | Registro: 12 controlli; Diagnosi: 8 controlli; nessun errore di pagina, nessuno scorrimento orizzontale |

Ogni regola ha un caso che **deve** essere segnalato, un caso vicino che **non deve** esserlo e la prova che con poca storia risponde «dati insufficienti». Esempi: bolletta dell'acqua +2% al mese (deriva: trovata; salto: non trovato); picco singolo (salto: trovato; deriva: non trovato); stesso importo a un mese di distanza (abbonamento: non segnalato) e a 4 giorni (doppia registrazione: segnalato).

## 4. Non verificato

- **Windows**: eseguibile compilato, mai avviato. Il fuso orario svizzero usa i dati del sistema; su Windows c'è un nome alternativo e, in mancanza, UTC+1 fisso (errore di un'ora in estate).
- La diagnostica è provata su dati costruiti a mano e su una banca dati di prova invecchiata, **non su dati reali di gestione**: le soglie vanno giudicate sui vostri edifici.
- «Spesa e consumo» e «Anomalie dei contatori» non hanno potuto essere viste sulla banca dati di prova (nessun contatore): solo sui casi di riferimento.
- Con l'archivio locale (GeoPackage) il confronto usa comunque il registro online.
- Portafogli grandi: 8 edifici per verifica significa più passaggi (100 edifici: 13 verifiche).
