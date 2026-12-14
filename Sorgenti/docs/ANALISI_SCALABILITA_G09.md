# Analisi di scalabilita' per G09 (v0.4.43.2)

Fatti e numeri dalla prova di stress della 0.4.43.1 (`docs/RAPPORTO_STRESS_TEST.md`, una macchina con 2 core, un solo giro per profilo). Nessuna soglia di accettazione e' stata fissata. Nessuna percentuale.

## 1. Limite del prodotto

- Una configurazione accetta **al massimo 2'000 sensori**: con piu' punti `--controlla` esce con 2 e la frase «troppi sensori (al massimo 2000)».
- Il profilo da **10'000** punti, richiesto dal piano di stress, e' quindi **NOT_RUN**, e **il requisito non e' soddisfatto**: il prodotto non ammette quella dimensione. Non e' una mancanza della macchina. Il risultato complessivo dell'evidenza di stress resta NOT_RUN finche' il proprietario non alza il limite o cambia il requisito.

## 2. Misurato (profili eseguiti: 10, 100, 500, 1'000, 2'000)

| Punti | Persistiti / pubblicati | Scritture SQLite al secondo | RSS massimo MB | `/api/stato` p50 ms | `/api/analisi/riepilogo` p50 ms | Rapporto dal comando s |
|---|---|---|---|---|---|---|
| 10 | 3000 / 3000 | 1372.5 | 100.5 | 1.5 | 17.3 | 0.4 |
| 100 | 6000 / 6000 | 1664.1 | 108.2 | 4.5 | 94.6 | 1.2 |
| 500 | 10000 / 10000 | 1858.8 | 123.8 | 12.8 | 261.9 | 3.6 |
| 1000 | 10000 / 10000 | 1499.6 | 125.8 | 26.0 | 483.5 | 4.7 |
| 2000 | 10000 / 10000 | 1244.5 | 148.0 | 57.5 | 888.9 | 8.1 |

Riconciliazione: pubblicati = persistiti + scartati + persi + in attesa, differenza 0 in tutti e cinque i profili. Archivi misurati: da 0,5 a 1,7 MB. Le serie di tempo sono brevi (10'000 messaggi al massimo per profilo).

## 3. Teorico (non misurato)

Le seguenti sono **estrapolazioni dai punti sopra**, non misure. Se ne dichiara il metodo perche' non se ne faccia una qualifica.

- `/api/analisi/riepilogo`: dal p50 a 10 e a 2'000 punti la crescita e' circa lineare nel numero di sensori (circa 0,44 ms per punto sull'intervallo misurato). Estrapolata a 10'000 punti: dell'ordine di alcuni secondi per chiamata. **NON misurata.**
- Rapporto dal comando: circa 4 ms per punto sull'intervallo misurato; a 10'000 punti dell'ordine di decine di secondi. **NON misurato.**
- Memoria: RSS massimo da 100 a 148 MB fra 10 e 2'000 punti; l'andamento a 10'000 non e' noto.
- Tasso di scrittura: una transazione per lettura con `synchronous=FULL`; il tasso misurato diminuisce da 1858.8 a 1244.5 scritture/s fra 500 e 2'000 punti. Il limite teorico dipende dal disco e non e' stato misurato.

## 4. Non misurato

Archivi di molti GB; prove lunghe (ore, giorni); piu' di un giro per profilo (nessuna dispersione); macchina diversa; Windows; broker diverso da quello usato; 10'000 punti; carico con piu' client simultanei sulle API. Backup, verifica e ripristino sotto 1 s valgono solo per archivi di 1-2 MB.

## 5. Per decidere G09

1. Il proprietario sceglie se il requisito e' «fino a 2'000 sensori» (limite attuale: 10'000 va tolto dal piano) oppure «10'000 sensori» (serve un cambiamento di prodotto e una nuova prova).
2. Soglie di latenza, memoria e durata da fissare dal proprietario (oggi nessuna).
3. Una prova a 10'000 punti si fa solo dopo il cambiamento: NOT_RUN fino ad allora.
