# SwissFM Universal Telemetry — Roadmap di sviluppo e collaudo

Base: Collector v0.4.41 / SwissFM Geo v0.4.34. Data: 05.12.2026.

## Scopo

Un core comune, moduli configurabili per piccoli impianti e patrimoni complessi. Telemetria, sensori, check diagnostici, energia/acqua CHF, CEA ed EnergyPlus. Nessuna funzione di comando OT. SQLite locale per nodo, storage sostituibile se i benchmark lo richiedono.

## Evidenze della baseline

Eseguiti in questa sessione: tools/test_fm_v030_sql.py (23/23), tools/test_telemetry_v031_sql.py (16/16), tools/test_alarm_energy_v033_sql.py (21/21). .NET non disponibile; nessuna compilazione o prova hardware effettuata. docs/VERIFICA_V0441.md dichiara 369 contract checks pass, 20 skip, un test intermittente, assenza di collaudi Windows/contatori/Mosquitto/file reali CEA e EnergyPlus.

Riferimenti codice: src/SwissFm.Collector/Acquisizione/Servizi.cs (coda RAM MaxPending=10000 e perdita registrata a saturazione/arresto); Arrivo.cs (qualità indice); Configurazione.cs, src/SwissFm.Application/TelemetryService.cs e db/schema/schema_telemetry_v031.sql (17 unità); Archivio/Archivio.cs (WAL, chiave codice+timestamp); .github/workflows/build-net10.yml (CI).

## Politica dei gate

PASS richiede evidenza e tutti i check del gate PASS, oltre ai predecessori PASS. FAIL blocca il gate e tutti i successori. NOT_RUN o SKIP non approvato non è PASS. Ogni cambio invalida il gate interessato e i discendenti, con riesecuzione della baseline e regressioni trasversali. Il verificatore dimostra la coerenza strutturale e simula scenari; non esegue automaticamente i check applicativi.

## Fasi e criteri di accettazione

### G00 — Baseline e riproducibilità

Dipendenze: nessuna

Gate: Build Release Windows/Linux, suite obbligatorie verdi, inventario skip e fixture congelate



- [ ] `G00-C01` CRC ZIP e manifest verificati; hash sorgente registrato
- [ ] `G00-C02` Build .NET 10 Release con warnaserror su Windows e Linux
- [ ] `G00-C03` SQL FM 23/23, telemetria 16/16, allarmi 21/21
- [ ] `G00-C04` ContractChecks: zero fallimenti, skip motivati e nessuno critico
- [ ] `G00-C05` Riprodurre o isolare l’intermittenza totali.csv con snapshot fisso
- [ ] `G00-C06` Avvio del Collector pubblicato su Windows e Linux
- [ ] `G00-C07` Test browser e API senza skip critici
- [ ] `G00-C08` Backup e ripristino baseline con confronto record e hash logico



### G01 — Contratti dati e metrologia

Dipendenze: G00

Gate: Compatibilità delle 17 unità e validazione dimensionale condivisa



- [ ] `G01-C01` Registro unico per grandezza, unità, scala, offset, dominio e tipo lettura
- [ ] `G01-C02` Le 17 unità esistenti conservano codici e semantica
- [ ] `G01-C03` 1 m³ = 1000 L; 1 kWh = 3.6 MJ; 0 °C = 273.15 K
- [ ] `G01-C04` Differenze di temperatura senza offset; pH non trattato come grandezza lineare
- [ ] `G01-C05` Risoluzione configurabile; nessun overflow o troncamento silenzioso di value_milli
- [ ] `G01-C06` Rifiutare NaN, infinito, unità incompatibili e conversioni non definite
- [ ] `G01-C07` Timestamp osservato/ricevuto distinti, UTC e precisione esplicita
- [ ] `G01-C08` Qualità e motivazione preservate tra Collector, API, CSV e database
- [ ] `G01-C09` Migrazione transazionale e ripristino delle fixture precedenti



### G02 — Integrità acquisizione e archivio

Dipendenze: G01

Gate: Nessuna perdita di eventi confermati negli scenari di guasto definiti; recupero idempotente



- [ ] `G02-C01` Sostituire coda volatile di Servizi.cs con spool durevole e limite in byte
- [ ] `G02-C02` Verificare ACK MQTT solo dopo persistenza durevole per QoS 1; QoS 0 dichiarato best effort
- [ ] `G02-C03` Crash prima e dopo commit: replay con effetto unico
- [ ] `G02-C04` Duplicato identico ignorato; duplicato discordante quarantinato
- [ ] `G02-C05` Disco pieno, DB bloccato e spool saturo: backpressure e allarme visibile
- [ ] `G02-C06` Reset, rollover e sostituzione contatori: segmenti separati e nessun delta fittizio
- [ ] `G02-C07` Letture tardive, fuori ordine e orologio guasto: classificazione esplicita
- [ ] `G02-C08` Snapshot rapporti con cutoff e ID stabile; confronto CSV/ZIP/CLI
- [ ] `G02-C09` Backup coerente in WAL e ripristino verificato
- [ ] `G02-C10` Separare identificativo evento, punto, sorgente e sequenza; niente collisioni tra gateway



### G03 — Modello semantico e catalogo

Dipendenze: G01

Gate: Impianti configurabili senza ricompilare; nessuna perdita o duplicazione dell’anagrafica



- [ ] `G03-C01` Riutilizzare portfolios, buildings, assets e fm_telemetry_points_v031
- [ ] `G03-C02` Migrare Zona libera preservando codice sensore e vecchi dati
- [ ] `G03-C03` Schema versionato per sito, zona, sistema, impianto, dispositivo, punto
- [ ] `G03-C04` Relazioni N:M per reti condivise; rilevare cicli illegali e doppi conteggi
- [ ] `G03-C05` JSON Schema rifiuta ruoli duplicati, unità errate e formula ignota
- [ ] `G03-C06` Modello minimo: un contatore senza edificio dettagliato o impianto complesso
- [ ] `G03-C07` Template per quadro elettrico, acqua, pompa di calore, UTA, piscina, FV
- [ ] `G03-C08` Template riutilizzabile tra residenza, retail, scuola, campus e ufficio
- [ ] `G03-C09` Duplicazione e aggiornamento template senza modificare storico
- [ ] `G03-C10` Isolamento portafogli e autorizzazioni per ogni relazione



### G04 — Motore tariffario CHF

Dipendenze: G02, G03

Gate: Riconciliazione su fatture e fixture tariffarie; nessun costo senza prezzo valido



- [ ] `G04-C01` Prezzo semplice CHF/kWh e CHF/m³; conversione da ct/kWh
- [ ] `G04-C02` Componenti energia, rete, tributi, acqua, reflui, misurazione, fissi
- [ ] `G04-C03` Più fornitori e contratti; versioni senza sovrapposizioni non autorizzate
- [ ] `G04-C04` Cambio tariffa a metà periodo: suddivisione deterministica e qualità stima
- [ ] `G04-C05` Fasce orarie e DST Europe/Zurich con giorni di 23/25 ore
- [ ] `G04-C06` Potenza fatturabile secondo contratto, non max campione istantaneo
- [ ] `G04-C07` IVA, esenzione e arrotondamento per componente e regola contrattuale
- [ ] `G04-C08` Prezzi mancanti, consumo negativo o export: stato esplicito, non zero fittizio
- [ ] `G04-C09` Non sommare fattura principale e costi allocati ai sottocontatori
- [ ] `G04-C10` Riconciliare fixture al centesimo secondo regola di arrotondamento; confronto fatture reali



### G05 — Driver e sicurezza OT

Dipendenze: G02, G03

Gate: Driver isolati, sola lettura, prove con broker e hardware reale



- [ ] `G05-C01` Interfaccia driver con eventi normalizzati e cancellazione
- [ ] `G05-C02` MQTT con broker Mosquitto: TLS, QoS 1, sessione e riconnessione
- [ ] `G05-C03` Modbus TCP e RTU: endian, registri, fattore scala, timeout
- [ ] `G05-C04` M-Bus: unità, identificativi, accesso e profili contatore
- [ ] `G05-C05` BACnet/IP: oggetti, unità, lettura e sottoscrizioni supportate
- [ ] `G05-C06` Driver non affidabile isolato senza bloccare le altre sorgenti
- [ ] `G05-C07` Credenziali fuori dal JSON in chiaro; rotazione e ACL per gateway
- [ ] `G05-C08` Certificato scaduto o non valido rifiutato
- [ ] `G05-C09` Nessuna scrittura o comando a impianti OT; test negativo
- [ ] `G05-C10` Collaudo almeno un dispositivo reale per protocollo dichiarato supportato



### G06 — Calcoli fisici e bilanci

Dipendenze: G02, G03

Gate: Oracoli analitici, intervalli comuni e risultati tracciabili



- [ ] `G06-C01` Potenza termica da portata e ΔT con densità e cp dichiarati
- [ ] `G06-C02` COP/SPF: numeratore e denominatore coerenti, zero gestito
- [ ] `G06-C03` Integrazione a gradini e trapezi con gap non inventati
- [ ] `G06-C04` Bilancio su intersezione degli intervalli e copertura esplicita
- [ ] `G06-C05` Accumuli e flussi bidirezionali: segni e variazioni di energia
- [ ] `G06-C06` Reti: nessun doppio conteggio di rami o contatori
- [ ] `G06-C07` Idraulica, SFP, punto di rugiada e PUE con casi analitici
- [ ] `G06-C08` Propagazione incertezza con covarianze se note
- [ ] `G06-C09` Misura stimata distinta da misura originale; niente riscritture
- [ ] `G06-C10` Ricalcolo con formula e configurazione versionate riproducibile



### G07 — Motore FDD e check

Dipendenze: G04, G06

Gate: Regole applicabili, spiegabili, configurabili e con stati non eseguibile



- [ ] `G07-C01` Registro regole con ID, versione, input, unità, prerequisiti e gravità
- [ ] `G07-C02` Sensore mancante o qualità bassa: NON_ESEGUIBILE, non PASS
- [ ] `G07-C03` Soglie, isteresi, permanenza e debounce con test ai confini
- [ ] `G07-C04` Sensore congelato distinto da processo fisicamente stabile
- [ ] `G07-C05` Fuori orario con calendario, festività e override documentato
- [ ] `G07-C06` Perdita acqua: flusso persistente, confronto con usi legittimi
- [ ] `G07-C07` Filtro UTA: pressione confrontata con portata e stato ventola
- [ ] `G07-C08` COP basso, cicli brevi e simultaneità caldo/freddo con contesto
- [ ] `G07-C09` Bilanci fuori incertezza: avviso con cause possibili e confidenza
- [ ] `G07-C10` Stima CHF anomalia separata da risparmio verificato
- [ ] `G07-C11` Eventi deduplicati, chiusura, riapertura e audit; niente azioni automatiche OT



### G08 — UX adattiva e simulatori

Dipendenze: G04, G05, G07

Gate: Flussi minimo/professionale/ingegneristico con regressioni browser



- [ ] `G08-C01` Wizard minimo: contatore + tariffa + dashboard senza campi non necessari
- [ ] `G08-C02` Wizard impianti: ruolo sensore, test collegamento, qualità e anteprima
- [ ] `G08-C03` Dashboard grande: filtri sito/edificio/impianto e ricerca globale
- [ ] `G08-C04` Vista sensore: timestamp, qualità, dato mancante, storico e unità
- [ ] `G08-C05` Sinottici template con stato non disponibile distinto da zero
- [ ] `G08-C06` Import massivo con dry-run, errori per riga, rollback e idempotenza
- [ ] `G08-C07` Simulatore deterministico con seed e namespace isolato dalla produzione
- [ ] `G08-C08` Export CSV/JSON e rapporti coerenti con API e UI
- [ ] `G08-C09` Test navigazione tastiera, locale italiano e tedesco opzionale
- [ ] `G08-C10` Test autorizzazioni e segregazione dati degli appartamenti



### G09 — Edge, capacità e recovery

Dipendenze: G05, G07

Gate: Benchmark documentati per profili dichiarati; recovery senza perdita confermata



- [ ] `G09-C01` Spool gateway locale: replay ordinato e idempotente
- [ ] `G09-C02` 72 h disconnessione su carico scelto, dimensionamento su byte reali
- [ ] `G09-C03` Batch scrittura, backpressure e limiti di RAM misurati
- [ ] `G09-C04` Archivi SQLite locali per nodo, niente WAL su filesystem di rete
- [ ] `G09-C05` Retention per classe dati, aggregati con copertura e min/max
- [ ] `G09-C06` Test 10, 500, 10 000 e 100 000 punti con frequenze realistiche
- [ ] `G09-C07` Misurare p95 latenza, throughput, RAM, disco, backlog e recupero
- [ ] `G09-C08` Saturazione storage con allarme anticipato e politica esplicita
- [ ] `G09-C09` Ripristino nodo e backup con RPO/RTO dichiarati e verificati
- [ ] `G09-C10` Separazione carichi di report e ingest; simulare gateway multipli



### G10 — CEA, EnergyPlus e meteo

Dipendenze: G06, G08

Gate: Import file reali, confronto indipendente e funzionamento senza simulatore



- [ ] `G10-C01` Import CEA file reale con versione, edificio, grandezza e unità
- [ ] `G10-C02` Import EnergyPlus file reale, colonne e intervalli verificati
- [ ] `G10-C03` UTC/ora locale/ora solare espliciti; anno bisestile e DST
- [ ] `G10-C04` Separare energia finale misurata da domanda utile simulata
- [ ] `G10-C05` Meteo: timestamp, fonte e lacune; nessuna imputation silenziosa
- [ ] `G10-C06` Confronto su periodo comune e copertura minima
- [ ] `G10-C07` Calibrazione su training e validazione temporale separata
- [ ] `G10-C08` Residui, bias, errore e incertezza; nessun risparmio automaticamente dedotto
- [ ] `G10-C09` Motore CEA indisponibile non blocca acquisizione o costi



### G11 — Piloti reali e release

Dipendenze: G08, G09, G10

Gate: Collaudo reale dei profili e nessun blocker aperto; rollback provato



- [ ] `G11-C01` Pilota piccolo: contatore acqua/elettricità e tariffa
- [ ] `G11-C02` Pilota medio: pompa di calore/UTA, bilancio e allarme
- [ ] `G11-C03` Pilota complesso: più gateway, rete condivisa e contratti multipli
- [ ] `G11-C04` Piscina: monitoraggio in sola lettura senza sostituire autocontrollo
- [ ] `G11-C05` Liceo: calendario, CO₂ e ventilazione; amministrazione: zone
- [ ] `G11-C06` Campus: rami termici, laboratori e isolamento dei dati
- [ ] `G11-C07` Confronto fatture e misure manuali con evidenze e tolleranze
- [ ] `G11-C08` Test sicurezza e ripristino su installazione reale
- [ ] `G11-C09` Soak test 7 giorni proposto, nessuna perdita di eventi confermati
- [ ] `G11-C10` Upgrade/rollback Windows con dati esistenti; release firmata e note limiti



## Regressioni end-to-end

| ID | Flusso | Oracolo | Gate |
|---|---|---|---|
| E01 | Contatore 1000→1010 kWh a 0.25 CHF/kWh → costo | 10 kWh, CHF 2.50 | G04 |
| E02 | Acqua 12→13.5 m³ a 2 CHF/m³ | 1.5 m³, CHF 3.00 | G04 |
| E03 | Contatore 990→1000, reset confermato a 0→4 | 14 unità note; intervallo reset non inventato | G02 |
| E04 | Eventi duplicati + crash tra persistenza e ACK | effetti unici dopo replay; zero perdita confermata | G02 |
| E05 | Giorno 23 h / 25 h con carico costante 1 kW | 23/25 kWh in Europe/Zurich | G04 |
| E06 | Principale 100 kWh, secondari 30+50 kWh | resto 20 kWh solo su copertura comune | G06 |
| E07 | Temperatura/portata mancanti durante calcolo COP | NON_ESEGUIBILE | G06/G07 |
| E08 | Guasto di driver e CEA offline | altre sorgenti continuano; stato degradato | G05/G10 |
| E09 | Cambio template / tariffa / formula | storico invariato, nuovo risultato versionato | G03/G04/G06 |
| E10 | Modello edificio piccolo e campus condiviso | stesso core, aggregazioni senza duplicati | G08/G09 |
| E11 | Modifica concorrente durante generazione CSV | stesso snapshot, contenuto equivalente | G02 |
| E12 | Accesso portafoglio non autorizzato | rifiuto senza esposizione dati | G03/G08 |

## Profilo prestazionale proposto

Dimensionamento: rate = somma delle frequenze dei punti, non numero di punti. 10 punti/60s ≈ 0.17/s; 500/60s ≈ 8.33/s; 10 000/60s ≈ 167/s; 100 000/60s ≈ 1667/s. A 150 byte per evento ipotetico: 0.79 GB, 39.4 GB, 788 GB, 7.88 TB/anno (escluso overhead). Valori non misurati. Per carichi elevati valutare segmentazione e retention prima di dichiarare capacità.

Target iniziali da validare: p95 ingest→persistenza ≤ 2 s in regime nominale, p95 query dashboard ≤ 2 s su finestra dichiarata, RPO zero per eventi già confermati negli scenari testati, RTO centrale ≤ 4 h, buffer Edge 72 h; soak 7 giorni. Misurare condizioni e hardware; nessun target costituisce certificazione.

## Eseguire il verificatore

`python verifica_roadmap.py` (Python 3.10+, nessuna dipendenza). Exit 0 indica struttura e simulazioni coerenti, non rilascio autorizzato. `python verifica_roadmap.py --release` restituisce exit 2 finché tutti i gate non sono PASS. Aggiornare evidence.json solo con evidenze effettive.

## Limiti

I criteri, i profili, le soglie, le dipendenze e la sequenza sono proposte. Nessuna modifica al prodotto; nessuna validazione di norme, contratti reali o hardware. Non attribuire probabilità statistiche alla roadmap senza dati storici di sviluppo e test reali.
