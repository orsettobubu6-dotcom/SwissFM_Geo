# Rapporto prove di carico - v0.4.43.1 (fase L)

## Cosa dice e cosa NON dice
Questa prova NON qualifica la scalabilita: la qualificazione e del gate G09 (soglie di accettazione, macchina di riferimento, broker vero, durata). Qui si misura il programma su UNA macchina di sviluppo con un broker di prova, per trovare rotture e per verificare che nessun messaggio sparisca senza spiegazione.

## Macchina
Linux 6.18 (x86_64), Intel Xeon @ 2,30 GHz, 2 core logici, 8023 MB di RAM, .NET 10.0.100, Python 3.13. Broker: amqtt 0.12.2 in-process (Python, non Mosquitto). Pubblicatori (4 thread Python), broker e programma sugli stessi 2 core: i tempi sono di questa macchina. 12 GB liberi all'inizio.

## Comando
```
python3 tools/stress_v04431.py <radice> <cartella di lavoro> --evidence evidence/stress_tests.json [--profili 10,100,500,1000,2000,10000] [--cartella-log <cartella nuova>]
```
Fuori dalla baseline (`tools/baseline_g00.sh` non la esegue). Limiti della prova: al massimo circa 3 minuti per profilo e 20 per tutto, controllo dello spazio libero (si ferma sotto 5 GB), archivi cancellati alla fine (solo la cartella di lavoro creata dalla prova). Un profilo non eseguibile e NOT_RUN con il motivo. **Correzione 1 (F-4):** ogni profilo ESEGUITO punta al suo log (`stress_log.txt` e `stress_esiti.tsv` con sha256, in `--cartella-log`, per difetto `<cartella di lavoro>_log`: una cartella nuova, mai nel repository), cosi' il verificatore (`tools/verifica_roadmap.py`) rilegge il log e ricalcola conteggi ed esito; la piattaforma e' provata da una sezione del log (`uname`), non dichiarata. Il risultato COMPLESSIVO e' **NOT_RUN** quando un profilo RICHIESTO (10, 100, 500, 1000, 2000, 10000) non e' stato eseguito, **FAIL** se un profilo eseguito fallisce, **PASS** solo se tutti i profili richiesti sono stati eseguiti e superati (modulo `tools/stress_evidenza.py`, provato da `tools/test_strumenti_v04431.py`). La prima versione dava PASS con il profilo da 10000 NOT_RUN: era il difetto. Evidenza: `evidence/stress_tests.json` (schema `swissfm-evidenza/1`). Durata dell'esecuzione registrata: circa 2 minuti e 20 secondi per i 5 profili eseguiti.

## Profili
Un sensore simulato per punto di misura, messaggi JSON validi su un indirizzo per sensore, QoS 1, valori distribuiti sul tempo simulato. Pubblicati: 3000 (10 punti), 6000 (100), 10000 (500, 1000, 2000).

## Riconciliazione: pubblicati = persistiti + scartati + persi + in attesa
La differenza non spiegata e un FAIL. Qui e 0 in tutti i profili.
| Punti | Pubblicati (confermati dal broker) | Persistiti | Scartati | Persi | In attesa | Differenza | Esito |
|---|---|---|---|---|---|---|---|
| 10 | 3000 | 3000 | 0 | 0 | 0 | 0 | PASS |
| 100 | 6000 | 6000 | 0 | 0 | 0 | 0 | PASS |
| 500 | 10000 | 10000 | 0 | 0 | 0 | 0 | PASS |
| 1000 | 10000 | 10000 | 0 | 0 | 0 | 0 | PASS |
| 2000 | 10000 | 10000 | 0 | 0 | 0 | 0 | PASS |
| 10000 | NOT_RUN | | | | | | NOT_RUN |

In ogni profilo anche: tutti i messaggi confermati dal broker sono stati ricevuti dal programma (contatore `ricevute`), nessun doppione, nessuno scartato, `perse` = 0, `in_attesa` = 0, e i messaggi attesi sono stati confermati dal broker entro 100 s.

## Risorse (programma, durante il carico)
CPU: 100 = un core, la macchina ne ha 2. RSS in MB (a riposo / massimo campionato, uguale al picco `VmHWM`). Scritture: righe nell'archivio con `synchronous=FULL`, una transazione per lettura. Dimensioni in MB del file e massimo del `-wal`. «Pubblicazione» e il tempo per far confermare tutti i messaggi dal broker; «Elaborazione» e il tempo dall'inizio fino a tutte le righe persistite.
| Punti | CPU media / max % | RSS riposo / max MB | Scritture SQLite | File / WAL max MB | Pubblicazione s | Elaborazione s |
|---|---|---|---|---|---|---|
| 10 | 50.7 / 77.9 | 88.1 / 100.5 | 3000 (1372.5/s) | 0.52 / 4.14 | 2.2 | 2.2 |
| 100 | 59.3 / 143.9 | 89.5 / 108.2 | 6000 (1664.1/s) | 0.95 / 4.14 | 3.1 | 3.6 |
| 500 | 71.7 / 109.9 | 94.7 / 123.8 | 10000 (1858.8/s) | 1.62 / 4.14 | 3.8 | 5.4 |
| 1000 | 52.1 / 89.7 | 101.1 / 125.8 | 10000 (1499.6/s) | 1.63 / 4.14 | 6.0 | 6.7 |
| 2000 | 60.3 / 101.9 | 111.7 / 148.0 | 10000 (1244.5/s) | 1.66 / 4.14 | 6.0 | 8.0 |

## Tempi di rapporto, copia di sicurezza e ripristino, e latenza delle API (p50 / p95 ms)
Misure con il programma acceso e l'archivio del profilo (da 0,5 a 1,7 MB: archivi piccoli).
| Punti | Rapporto comando s | Rapporto pagina s | Backup s | Verifica copia s | Ripristino s | /api/stato | /api/letture?limite=100 | copertura (1 sensore) | /api/analisi/riepilogo |
|---|---|---|---|---|---|---|---|---|---|
| 10 | 0.4 | 0.2 | 0.2 | 0.2 | 0.3 | 1.5 / 2.7 | 1.4 / 1.9 | 1.9 / 4.4 | 17.3 / 19.9 |
| 100 | 1.2 | 0.6 | 0.5 | 0.2 | 0.5 | 4.5 / 7.2 | 1.1 / 1.8 | 1.6 / 3.7 | 94.6 / 132.6 |
| 500 | 3.6 | 2.0 | 0.4 | 0.3 | 0.8 | 12.8 / 16.7 | 0.9 / 2.1 | 1.3 / 2.2 | 261.9 / 401.8 |
| 1000 | 4.7 | 3.5 | 0.5 | 0.3 | 0.6 | 26.0 / 42.0 | 0.9 / 1.1 | 1.1 / 2.1 | 483.5 / 617.9 |
| 2000 | 8.1 | 7.1 | 0.5 | 0.4 | 0.9 | 57.5 / 85.4 | 1.0 / 1.3 | 1.3 / 3.0 | 888.9 / 1128.5 |

## Cosa si legge, senza interpretarlo come qualifica
- La latenza di `/api/stato` e di `/api/analisi/riepilogo` cresce con il numero di sensori (da 1,5 a 57,5 ms e da 17 a 889 ms al p50 tra 10 e 2000 punti); `/api/letture` e la copertura di un sensore restano attorno a 1-2 ms.
- Il tempo del rapporto dal comando cresce con i sensori (da 0,4 a 8,1 s).
- Backup, verifica e ripristino restano sotto 1 s su archivi di circa 1-2 MB. Archivi di molti GB: NON PROVATO.
- Non e stata fissata nessuna soglia: nessun profilo e «accettabile» o «non accettabile» (G09).

## Profilo da 10000 punti: NOT_RUN (stato dopo la correzione 1)
Limite del prodotto, non della macchina: la configurazione con 10000 sensori e rifiutata da `--controlla` (uscita 2) con la frase «troppi sensori (al massimo 2000)». Per questo e stato aggiunto il profilo da 2000, il massimo accettato (**2000 sensori** per configurazione: 2'000). Il profilo da **10000** resta RICHIESTO dal piano di stress e resta **NOT_RUN** con questo motivo: di conseguenza il **risultato complessivo dell'evidenza di stress e NOT_RUN**, anche se i cinque profili eseguiti passano, e lo restera finche' il proprietario non decide di alzare il limite del prodotto o di cambiare il piano (RR-10). Non e' un difetto nascosto e non si aggira: i profili 10, 100, 500, 1000 e 2000 hanno il loro log e il loro esito, ma l'evidenza di stress nel suo insieme non dice PASS.

## Non eseguito
Mosquitto o altro broker vero; 10000 punti; archivi di molti GB; prove lunghe (ore, giorni); contatori veri; Windows; macchina diversa da questa; kill -9 sotto carico (e in `docs/RAPPORTO_REGRESSIONI.md`, REG-007 e REG-009b).
