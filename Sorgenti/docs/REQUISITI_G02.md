# Requisiti supplementari del futuro G02 (G02-P01..P15) - v0.4.43.2

Fonte unica: `tools/roadmap/requisiti_g02.json` (questo documento ne e' la copia leggibile; i dati li legge il verificatore). Fatti, nessuna percentuale.

## 1. Che cosa sono

- Quindici requisiti **supplementari** del futuro G02 (acquisizione affidabile). **Non sostituiscono** G02-C01..G02-C10 della roadmap originale, non cambiano il suo grafo, **non sono implementati**.
- Ogni requisito ha: testo, rischio di origine (RR-nn), criteri G02 collegati, prove esistenti, fixture esistenti, dipendenze (gate e criteri predecessori) e `stato_attuale`.
- `stato_attuale` e' lo stato **proposto** ai fatti noti della 0.4.43.1. Il verificatore lo **ricalcola dai log** con i marcatori (`REQUISITO_NON_SODDISFATTO <id> <RR-nn> <json>`, `LIMITE_NOTO <id>:`, `[misura] ...`) e `tools/roadmap/requisiti_diagnostici.json`. Senza marcatore lo stato e' `REQUIREMENT_UNKNOWN`, mai `REQUIREMENT_PASS`.
- Una non conformita' si propaga al gate di destinazione (esito tecnico FAIL, NO-GO). Nessun requisito di questa tabella e' `REQUIREMENT_PASS`.

## 2. Tabella

| Id | Requisito | Rischio | Criteri G02 | Predecessori | Stato proposto | Nota |
|---|---|---|---|---|---|---|
| G02-P01 | Persistenza prima della conferma applicabile al protocollo | RR-01 | G02-C02 | G01, G01-C07, G01-C08 | REQUIREMENT_FAIL | Misurato: da 37 a 570 messaggi confermati non persistiti al carico massimo (REG-007); non risolto. |
| G02-P02 | Recupero dopo arresto improvviso | RR-01 | G02-C03 | G01, G01-C09 | REQUIREMENT_FAIL | REG-008 prova che l'archivio e' integro e il programma riparte; la perdita delle letture in coda resta. |
| G02-P03 | Deduplicazione idempotente | RR-03 | G02-C04 | G01, G01-C07 | REQUIREMENT_FAIL | GEO-5 documenta i duplicati (expected-current). |
| G02-P04 | Coda persistente | RR-01 | G02-C01 | G01 | REQUIREMENT_FAIL | Misurato: 10300 confermati, 0 persistiti con l'archivio bloccato. |
| G02-P05 | Gestione del database bloccato | RR-05 | G02-C05 | G01 | REQUIREMENT_FAIL | R-2c e' un limite noto non risolto. |
| G02-P06 | Gestione del disco pieno | RR-12 | G02-C05 | G01 | REQUIREMENT_UNKNOWN | La prova copre copia e ripristino; il disco pieno DURANTE l'acquisizione non e' provato. |
| G02-P07 | Riconsegna MQTT | RR-11 | G02-C02, G02-C03 | G01 | REQUIREMENT_FAIL | Con amqtt i messaggi pubblicati a programma spento non sono recuperati. |
| G02-P08 | Collaudo Mosquitto | RR-11 | G02-C02 | G01 | REQUIREMENT_UNKNOWN | Nessuna prova con Mosquitto reale: NOT_RUN. |
| G02-P09 | Reset dei contatori | RR-02 | G02-C06 | G01, G01-C05, G01-C07 | REQUIREMENT_UNKNOWN | La regola della 0.4.30 non e' stata toccata; non esiste una prova che dica che il requisito e' soddisfatto. |
| G02-P10 | Sostituzione dei contatori | RR-02 | G02-C06 | G01, G01-C01 | REQUIREMENT_UNKNOWN | Nessuna prova dedicata. |
| G02-P11 | Letture fuori sequenza | RR-03 | G02-C07 | G01, G01-C07, G01-C08 | REQUIREMENT_FAIL | GEO-2 documenta lo stato attuale (expected-current). |
| G02-P12 | Letture fantasma dopo ripristino | RR-03 | G02-C09 | G01 | REQUIREMENT_FAIL | GEO-1 e GEOR-1: letture fantasma documentate. |
| G02-P13 | Correzioni con timestamp identico | RR-03 | G02-C04 | G01, G01-C07 | REQUIREMENT_FAIL | GEO-3 documenta lo stato attuale. |
| G02-P14 | Acquisizione indipendente da CEA | RR-09 | G02-C05 | G01 | REQUIREMENT_FAIL | REG-019: all'avvio senza il modello il programma esce con 2. |
| G02-P15 | Riconciliazione dei conteggi | RR-01 | G02-C03, G02-C08 | G01, G01-C08 | REQUIREMENT_UNKNOWN | La prova riconcilia i conteggi ma documenta anche la perdita: il requisito di conteggio e' provato solo come diagnostica. |

Conteggio dallo stato proposto: REQUIREMENT_FAIL 10 (P01-P05, P07, P11-P14), REQUIREMENT_UNKNOWN 5 (P06, P08, P09, P10, P15), REQUIREMENT_PASS 0.

## 3. Dipendenze

Tutti e quindici richiedono G01 (in particolare G01-C07 e G01-C08 dove indicato nel JSON). Le prove esistenti e le fixture sono elencate per requisito nel JSON; non ci sono file in `fixtures/` (le prove creano gli archivi nella cartella di lavoro).

## 4. Verifica

- La struttura del file (15 id, campi, stati ammessi, criteri esistenti nella roadmap, rischi esistenti) e' provata da `tools/test_verifica_roadmap.py` e `tools/test_strumenti_v04432.py`.
- Cio' che il file **non** prova: che un requisito sia soddisfatto. NOT_RUN per ogni requisito non ancora misurato.
