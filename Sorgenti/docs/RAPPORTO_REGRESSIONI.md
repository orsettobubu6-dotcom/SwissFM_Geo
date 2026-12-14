# Rapporto regressioni - v0.4.43.2 (fase K)

Prove sul programma vero (processo `dotnet SwissFm.Raccoglitore.dll`, broker MQTT amqtt in-process, porte 18766 e 18885-18889), non su funzioni isolate. Numerazione NUOVA REG-001 ... REG-019; i vecchi scenari della 0.4.43.1 che non hanno un posto nella numerazione nuova restano con il prefisso `REG431-` (nessuno e' stato tolto). `tools/test_regressioni_v04431.py` e `tools/test_compat_v04431.py` sono MANTENUTI cosi' come sono (numerazione vecchia, 290 e 43 controlli, tutti superati con la 0.4.43.2): non sono migrati; i nuovi `tools/test_regressioni_v04432.py` e `tools/test_compat_v04432.py` sono le suite della versione.

## Comandi
```
export PATH=$DOTNET_ROOT:$PATH
python3 tools/test_regressioni_v04432.py <radice> <cartella vuota>        # circa 8 minuti, 350 controlli
REG_ONLY=REG-010,REG-012,REG-018 python3 tools/test_regressioni_v04432.py <radice> <cartella vuota>
python3 tools/test_compat_v04432.py <radice> <cartella vuota>             # REG-002 ... REG-005, circa 2 minuti
```
Variabili: `SWISSFM_REG_JSON`, `SWISSFM_DLL`, `SWISSFM_REL_BASE` (versioni vecchie compilate; `SWISSFM_OLD_CACHE` non esiste piu'). Le versioni precedenti (0.4.41, 0.4.42, 0.4.43, 0.4.43.1) sono compilate dalle cartelle di rilascio (la 0.4.43.1 dallo zip dei sorgenti) e fanno scrivere i dati; poi la versione nuova e avviata sugli stessi file.

## Esito (07.12.2026, Linux; ultima esecuzione completa due volte: 350 controlli superati, 0 falliti)
| ID | Scenario | Controlli | Esito |
|---|---|---|---|
| REG-001 | Installazione pulita (rapporto, zip, copia, verifica, ripristino) | 19 | PASS |
| REG-002 | Aggiornamento dalla 0.4.41 | 19 | PASS |
| REG-003 | Aggiornamento dalla 0.4.42 | 19 | PASS |
| REG-004 | Aggiornamento dalla 0.4.43 (v1 e v2) | 20 | PASS |
| REG-005 | **Aggiornamento dalla 0.4.43.1** (nuovo): archivio e configurazione della 0.4.43.1 aperti senza modifiche, stesse letture, rapporto, copie e API | 20 | PASS |
| REG-006 | Acquisizione durante elaborazione | 11 | PASS |
| REG-007 | Arresto improvviso kill -9, quattro casi | 21 | PASS + `REQUISITO_NON_SODDISFATTO ... RR-01` |
| REG-008 | Riavvio dopo arresto anomalo | 11 | PASS |
| REG-009 / REG-009b | Archivio bloccato; coda volatile oltre il limite e kill -9 | 7 + 10 | PASS + `REQUISITO_NON_SODDISFATTO ... RR-01` |
| REG-010 | **Disco pieno** (nuovo): volume tmpfs di 6 MiB | 10 | PASS + `REQUISITO_NON_SODDISFATTO ... RR-01` |
| REG-011 | Backup durante acquisizione | 13 | PASS |
| REG-012 | **Ripristino di una copia piu' vecchia** (nuovo): le letture piu' nuove della copia non ci sono piu', nessuna riga inventata, il programma acquisisce | 9 | PASS |
| REG-013 | Configurazione cambiata a mano e dalla pagina | 18 | PASS |
| REG-014 | Modello energetico cambiato | 11 | PASS |
| REG-015 | Cambio d'ora (23 e 25 ore) | 12 | PASS |
| REG-016 | Dati incompleti e malformati | 10 | PASS |
| REG-017 / REG-017b | Compatibilita delle API (rotte, campi) / nuova: campi in piu' del verdetto | 10 + 8 | PASS |
| REG-018 / REG-018b | **Riprodurre i rapporti precedenti** (nuovo: due rapporti con orologi diversi; il rapporto della versione vecchia e il nuovo sullo stesso archivio) | 10 + 14 | PASS |
| REG-019 | Modello energetico (CEA) mancante o illeggibile | 29 | PASS + `REQUISITO_NON_SODDISFATTO ... RR-09` |
| REG-020 ... REG-025 | **provati dalla suite pura `tools/test_evidenze_v04432.py`** (classe `TestRegressioniDelleEvidenze`, test `test_REG_020_...` ... `test_REG_025_...`, stampati come `REG-02n PASS (1 test)`; questa suite NON li stampa piu' come NOT_RUN, ma una riga `NOTA`): REG-020 verifica da una seconda macchina (albero copiato in una cartella con spazi e lettere non ASCII), REG-021 evidenze alterate, REG-022 evidenze mancanti, REG-023 build Windows assente, REG-024 test critico saltato, REG-025 pacchetto sorgente modificato | 0 qui | `NOTA REG-02n: provato dagli strumenti puri` |
| REG431-005, -010, -012, -020 | scenari della 0.4.43.1 senza posto nella numerazione nuova (configurazione scritta dalle versioni vecchie; 11 esportazioni insieme; archivio guasto; baseline intera) | 22, 8, 9, 0 | PASS (REG431-020: NOT_RUN da solo) |

## Che cosa dicono i nuovi scenari
- **REG-010, disco pieno** (volume tmpfs di 6 MiB; senza root la prova sarebbe NOT_RUN): 6000 letture confermate dal broker; con il disco pieno ne sono finite nell'archivio 7 e 5993 sono rimaste **solo in memoria** (coda volatile, limite 10000); liberato lo spazio, tutte e 6000 sono state scritte senza riavviare, 0 perse; il programma e' rimasto in vita e l'archivio integro. **Requisito non soddisfatto (RR-01):** in quella finestra un arresto perderebbe le letture in memoria. Non corretto in questa versione.
- **REG-012, copia piu' vecchia:** due copie, A (240 ore di storico) e B (altri 5 giorni); l'archivio vivo ha piu' righe di B (3264 > 2880 > 1920). Ripristinata A sopra l'archivio piu' recente: uscita 0; l'archivio ha esattamente le righe e gli hash delle tabelle dei dati di A (il lavoro piu' recente e' tolto, ed e' detto: e' lo scopo del ripristino); `sensori.json` identico, identita' dell'archivio nuova; l'archivio sostituito e' conservato; il programma riparte e il rapporto del vecchio periodo e' possibile; si puo' poi ripristinare B. Il caso con Geo (letture «fantasma», RR-03) e' in `test_sqlite_v04431.py` e stampa `REQUISITO_NON_SODDISFATTO GEO-x RR-03`.
- **REG-018, riprodurre i rapporti precedenti:** un rapporto (comando e pagina) rifatto con `istantanea.json` DOPO l'arrivo di nuove letture e' uguale byte per byte (CSV e `istantanea.json`, e lo zip della pagina); un rapporto nuovo vede le nuove letture; due rapporti dello stesso periodo con due orologi di prova diversi (02.12 e 04.12) hanno le stesse righe di dati. **REG-018b:** il rapporto della versione precedente (0.4.41...0.4.43.1) e il nuovo sullo stesso archivio hanno gli stessi file e le stesse righe di dati; `istantanea.json` e' l'identita' di UNA corsa e per costruzione differisce a ogni corsa: se ne confrontano i campi (nessuno di quelli della vecchia e' sparito), non i valori.

## Righe diagnostiche
`REQUISITO_NON_SODDISFATTO <id> <rischio> <json>` (la prova passa e documenta un requisito non soddisfatto) per REG-007 (per caso e in totale), REG-009b, REG-010 -> RR-01 con `confirmed`/`persisted`/`lost`, e REG-019 -> RR-09. Nessuno e' stato corretto.

## Kill -9: i numeri vanno letti come intervalli
La perdita con kill -9 non e' ripetibile (dipende da quanti messaggi sono nel gestore e nella coda nell'istante del kill). Nelle due esecuzioni complete di oggi: REG-007 totale `lost` 100 su 2490 confermati (prima) e 696 su 3744 (seconda); carico massimo 48 e 644. Conta l'invariante, non il numero: persistiti = prefisso contiguo, nessuna riga fantasma, confermati = persistiti + non persistiti. Il paragrafo con 5 esecuzioni per caso della 0.4.43.1 resta valido (sotto).

## Non eseguito
Windows; Mosquitto vero (solo amqtt); REG-020...025 non sono scenari di questo script (sono nella suite pura degli strumenti, vedi sopra); archivi di molti GB; durata oltre i minuti; il profilo da 10'000 sensori (limite del prodotto: 2'000).

---
# Rapporto 0.4.43.1 (storia)

Prove sul programma vero (processo `dotnet SwissFm.Raccoglitore.dll`, broker MQTT amqtt in-process, porte 18766 e 18885-18889), non su funzioni isolate.

## Comandi
```
export PATH=$DOTNET_ROOT:$PATH
python3 tools/test_regressioni_v04431.py <radice> <cartella vuota>                 # tutte: REG431-001 ... REG431-020 (circa 6,5 minuti; nella versione storica del rapporto: REG-001 ... REG-020)
REG_ONLY=REG431-007,REG431-009b python3 tools/test_regressioni_v04431.py <radice> <cartella vuota>
```
Variabili: `SWISSFM_REG_JSON` (scrive misure e controlli in JSON), `SWISSFM_DLL` (provare un'altra build), `SWISSFM_REL_BASE` (versioni vecchie compilate per REG-002/3/4). **Dalla correzione dopo l'audit** questa suite stampa i suoi scenari come `REG431-nnn` (non piu' `REG-nnn`: i numeri `REG-001 ... REG-025` sono quelli della 0.4.43.2) e non legge piu' `SWISSFM_BASELINE_OUT` ne' `SWISSFM_OLD_CACHE` (due interruttori che cambiavano che cosa veniva provato); l'ultimo passo della baseline si chiama «REG431-020 baseline completa». `REG_ONLY` e `SWISSFM_DLL` restano per chi lavora a mano, ma la baseline rifiuta di partire se uno qualunque di questi interruttori e' impostato.
Le versioni precedenti (0.4.41, 0.4.42, 0.4.43) sono compilate dalle cartelle di rilascio e fanno scrivere i dati; poi la versione nuova e avviata sugli stessi file.

## Esito (ultima esecuzione completa: 290 controlli superati, 0 falliti)
| ID | Scenario | Controlli | Esito |
|---|---|---|---|
| REG-001 | Installazione pulita (rapporto, zip di 10 file, copia, verifica, ripristino) | 19 | PASS |
| REG-002 | Aggiornamento dalla 0.4.41: stessi dati, rapporto nuovo | 19 | PASS |
| REG-003 | Aggiornamento dalla 0.4.42 | 19 | PASS |
| REG-004 | Aggiornamento dalla 0.4.43 (verdetto v1 e v2) | 20 | PASS |
| REG-005 | Configurazione scritta dalla 0.4.41/0.4.42/0.4.43 (`--esempio`) valida e ripresa senza riscriverla; chiave sconosciuta rifiutata con una frase | 22 | PASS |
| REG-006 | Acquisizione durante elaborazione (12 rapporti mentre arrivano 600 letture: nessuna persa, istantanea per ogni rapporto) | 11 | PASS |
| REG-007 | Arresto improvviso kill -9, quattro casi (vedi sotto) | 21 | PASS |
| REG-008 | Riavvio dopo arresto anomalo dopo kill -9 restano `.lock` e `-wal`, il programma riparte, identita dell'archivio e letture intatte, elaborazione ripetuta uguale byte per byte | 11 | PASS |
| REG-009 | Database temporaneamente bloccato (8 s e 45 s) | 7 | PASS |
| REG-009b | Coda volatile oltre il limite e kill -9 (vedi sotto) | 10 | PASS |
| REG-010 | 11 esportazioni insieme (6 pagina, 3 comando, 2 `--esporta`): tutte riuscite e identiche sulla stessa istantanea, anche con letture in arrivo | 8 | PASS |
| REG-011 | Backup durante acquisizione (3 copie in 1,1-1,3 s, tutte verificate e con conteggio tra prima e dopo) | 13 | PASS |
| REG-012 | Archivio guasto: ripristino rifiutato senza `--sovrascrivi`; con, il guasto e messo da parte con lo stesso SHA-256; il programma riparte e acquisisce | 9 | PASS |
| REG-013 | Configurazione cambiata a mano e dalla pagina: sensore nuovo visto senza riavvio, letture vecchie intatte, istantanea vecchia 409, sensore tolto non cancella le letture | 18 | PASS |
| REG-014 | Modello energetico cambiato: confronto e verdetto cambiano (COERENTE poi DA_RIVEDERE), istantanea vecchia 409, ripristinato il modello torna valida; `metodo=v1/v2` | 11 | PASS |
| REG-015 | Cambio d'ora: 29.03.2026 giorno di 23 ore (23 aumenti contati), 25.10.2026 giorno di 25 ore (25 contati) | 12 | PASS |
| REG-016 | Dati incompleti: contatore con buchi, 12 messaggi malformati (1 scritto, 1 doppione, 10 illeggibili: letture + scarti = 12), nessun valore inventato | 10 | PASS |
| REG-017 | Compatibilita delle API (`/api/letture` byte per byte uguale alla 0.4.43; 26 rotte con lo stesso stato; nessun campo perso; tutte le rotte del sorgente esercitate; i soli valori diversi sono `versione` e gli istanti relativi a «adesso») | 10 | PASS |
| REG-018 | Compatibilita dei rapporti precedenti (0.4.41/42/43: nessun CSV perso, righe di dati uguali, solo `istantanea.json` in piu, righe «#» cambiate solo nei campi attesi; zip della pagina di 13 file) | 11 | PASS |
| REG-019 | Modello energetico (CEA) mancante o illeggibile (vedi limite) | 29 | PASS |
| REG-020 | Baseline intera dopo ogni correzione | 0 | NOT_RUN da solo; PASS solo con `SWISSFM_BASELINE_OUT` (vedi `docs/VERIFICA_V04431.md`) |

Le prove sono state scritte per fallire se il comportamento cambia: REG-002/3/4 sono confronti con la build vecchia, non con numeri attesi a mano.

## Kill -9 e coda volatile: i numeri misurati
Il programma scrive ogni lettura nell'archivio SQLite (`synchronous=FULL`) dentro il gestore del messaggio; il broker riceve il PUBACK dopo. Se l'archivio non risponde, le letture aspettano nella coda in memoria `pending` (limite `MaxPending` = 10000; oltre, il contatore `perse` e una frase nel registro «A reading is LOST»). La coda non e su disco: un kill -9 la perde.

**Correzione 1 (F-8): intervalli, non un numero.** La perdita con kill -9 NON e' ripetibile: dipende da quanti messaggi sono nel gestore e nella coda nell'istante del kill e da quanto lavora la macchina. Il numero singolo della prima stesura (un'esecuzione) non va letto come una misura. Per ogni caso di carico REG-007 e' stato eseguito **5 volte** (`REG_ONLY=REG-007`, stesso programma, cartelle nuove, `SWISSFM_REG_JSON`), tutte PASS (21 controlli su 21 ogni volta). Qui sotto, per ogni caso, il minimo, il massimo e la mediana delle 5 esecuzioni.

Conteggio per ogni caso (confermati = il broker ha confermato al publisher; persistiti = nell'archivio dopo il riavvio; il controllo indipendente, un secondo sottoscrittore QoS 1, ha ricevuto tutto). Valori: minimo - massimo (mediana), su 5 esecuzioni:
| Caso | Confermati dal broker | Non persistiti | di cui confermati prima del kill | di cui dopo il kill (programma spento) | Recuperati dopo il riavvio |
|---|---|---|---|---|---|
| a riposo (tutto scritto, poi kill) | 180 - 183 (181) | 0 - 0 (0) | 0 - 0 (0) | 0 - 0 (0) | 0 in tutte |
| carico moderato, 100/s | 269 - 274 (274) | 1 - 3 (2) | 0 - 0 (0) | 1 - 3 (2) | 0 in tutte |
| carico massimo (publisher senza pausa) | 3829 - 5171 (4619) | 37 - 570 (272) | 0 - 499 (234) | 5 - 71 (37) | 0 in tutte |
| messaggi mentre il programma e spento (100/s) | 228 - 233 (232) | 50 - 50 (50) | 0 - 0 (0) | 50 - 50 (50) | 0 in tutte |
| totale dei 4 casi | 4509 - 5858 (5308) | 89 - 622 (323) | | | 0 in tutte |

Le 5 esecuzioni del carico massimo hanno perso rispettivamente 272, 180, 313, 570 e 37 messaggi: **non e' ripetibile**, e l'ampiezza dell'intervallo (da 37 a 570) e' essa stessa il risultato. Il caso «messaggi mentre il programma e spento» perde sempre 50 su 50 perche' i 50 messaggi sono pubblicati con il programma morto e il broker di prova non li accoda. A riposo la perdita e sempre 0.

**La proprieta' provata (e tenuta come test) non e' un numero ma l'invariante di riconciliazione**, che vale in OGNI esecuzione e in OGNI caso: (1) confermati = persistiti + non persistiti, differenza non spiegata 0; (2) le letture persistite sono un **prefisso contiguo** dell'ordine di arrivo: la perdita e' la coda, mai un buco in mezzo (`persistiti_contigui_senza_buchi` vero in 20 casi su 20); (3) **nessuna riga fantasma**: nulla e' nell'archivio che non sia stato pubblicato (`non_confermati_ma_persistiti` 0 in 20 casi su 20). Sono i controlli di REG-007; i numeri di sopra misurano quanto e' grande la coda in quell'istante, non una soglia di accettazione.

Fatti:
- Le letture persistite sono sempre un prefisso contiguo dell'ordine di arrivo: la perdita e la coda, mai un buco in mezzo. Nessuna lettura persistita non pubblicata (nessun fantasma). Riconciliazione esatta in ogni caso e in ogni esecuzione.
- A riposo la perdita e 0. Sotto carico moderato le sole perse (da 1 a 3) sono quelle pubblicate dopo l'arresto.
- Al carico massimo da 0 a 499 messaggi (mediana 234) erano stati confermati dal broker al publisher ma non ancora gestiti dal programma: persi. Dopo il riavvio nessuno e stato riconsegnato (0 recuperati in tutte le esecuzioni).
- Archivio bloccato (REG-009b): 10300 messaggi confermati e consegnati al controllo; 10000 restano in memoria (`in_attesa`), 300 oltre il limite sono contati `perse`. Dopo kill -9, sblocco e riavvio: 0 persistiti, 10300 mancanti, tutti spiegati (10000 + 300), differenza non spiegata 0. Questa e la perdita della coda volatile.
- Il broker di prova (amqtt 0.12.2) non accoda per le sessioni durevoli e non riconsegna i messaggi non confermati: per questo i casi sopra danno 0 recuperati. Il comportamento di Mosquitto con la sessione persistente (`clean_session=false`) NON e stato verificato (NOT_RUN): qui puo cambiare quanto si perde, non il fatto che la coda in memoria sparisca.
- Con l'archivio bloccato per 8 s (REG-009a) 200 su 200 letture sono persistite dopo lo sblocco, nessuna persa; con blocco di 45 s la coda massima osservata e stata 1 (il blocco non e stato abbastanza lungo da riempire la coda con quel ritmo).

Non corretto in questa versione (decisione: gate G02). Descrizione in `docs/RISCHI_RESIDUI.md`, voce RR-01.

## Limite aperto trovato da REG-019
Con il file del modello energetico mancante all'AVVIO il programma non parte (uscita 2 con frase chiara: il file di configurazione non e valido); l'acquisizione non comincia. Se il file sparisce o diventa illeggibile a programma gia avviato, il confronto e il verdetto dicono `NON_CALCOLABILE` con una frase, le altre analisi e l'acquisizione continuano, il rapporto si fa o rifiuta con una frase e, rimesso il file, tutto torna senza riavviare. La prova controlla il comportamento attuale; il limite e in `docs/RISCHI_RESIDUI.md` (RR-09).

## Non eseguito
- Windows (nessuna prova di questi scenari su Windows).
- Mosquitto vero (solo amqtt).
- REG-020 se la baseline non e indicata.
- Archivi di molti GB, durata oltre i minuti.
