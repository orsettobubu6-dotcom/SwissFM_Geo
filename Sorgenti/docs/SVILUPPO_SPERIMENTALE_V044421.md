# SwissFM Geo 0.4.44.21 DEV — stress e failure injection estesa

## Scopo e uso
Solo collaudo sintetico offline. Nessuna modifica al servizio, alle istruzioni SQL di produzione, ai default o allo schema. Nessun accesso ad archivi operativi. Il nuovo harness crea e rimuove una directory temporanea propria.

```sh
python -B -I tools/stress_stabilita_dev.py --rows 32768 --fanout 9 --batch 32
python -B -I tools/stress_stabilita_dev.py --rows 8192 --fanout 50 --batch 32
python -B -I tools/test_dev_v044421_stress.py
```

Limiti: 128–32768 letture, 1–50 collegamenti, massimo 500000 esiti pianificati, batch 1–32, soglia WAL 4–128 MiB. La soglia è controllata prima di ogni batch, non è una quota rigida e può essere superata nel batch finale. L'harness fallisce se una fase non si completa. Non avvia servizi né automatizza riparazioni su dati reali.

## Metodo
DDL, INSERT delle ricevute, disposizioni e CAS del checkpoint sono estratti dal codice reale tramite i precedenti strumenti di test. Il campione è sintetico, come le impronte e la classificazione dei nove esiti. La tabella campioni non è quella del servizio. SQLite WAL/synchronous FULL. Lettore indipendente trattiene uno snapshot per i primi 512 ID al massimo. Un processo viene terminato con kill prima del commit; un altro dopo il commit. Rifiuto di un processo con cursore obsoleto e di un writer concorrente durante BEGIN IMMEDIATE. Ripartenza dal cursore effettivo; confronto puntuale di ogni campione, ricevuta, disposizione e contatore con il carico previsto, integrity_check, foreign_key_check e digest funzionale dopo chiusura/riapertura. Non prova i percorsi C# che generano gli esiti, né l'autenticità dei payload. I casi di mutazione dell'oracolo usano esclusivamente copie temporanee sintetiche.

## Risorse e qualificazione
Tempi complessivi comprendono avvio processi e verifiche; misure WAL e max batch riguardano i worker completati, RSS massimo Linux dei soli worker completati, include interprete/import e non equivale alla memoria dell'applicazione. Nessuna estrapolazione a numero di sensori o utenti. Test di durata breve, non soak di 24 ore. Nessuna vera perdita di alimentazione, rete MQTT/HTTP o disco fisico pieno. SQLite Python 3.46.1 inferiore al runtime richiesto >=3.50.2. SDK .NET 10 assente. G00 NO-GO. Prossimo passo: collaudo nativo reale sullo stesso hash prima di qualsiasi release candidate.
