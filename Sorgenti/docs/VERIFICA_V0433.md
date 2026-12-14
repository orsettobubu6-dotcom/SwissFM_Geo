# Verifica v0.4.33 — Letture escluse e confronto con CityEnergyAnalyst (Raccoglitore dei sensori)

Data: 30.11.2026. Ambiente: Linux x64, .NET 10. **Mai avviato su Windows. Mai provato con un file prodotto da CityEnergyAnalyst.** SwissFM Geo non cambia (v0.4.31).

Realizza la «Modifica del 30.11.2026» del disegno `docs/designs/analisi-telemetria.md` (sezioni 9–14), decisa dal proprietario: le letture sbagliate entrano comunque, per le statistiche e per il raffronto con il modello; il modello è CityEnergyAnalyst.

## Che cosa c'è
- **Tre famiglie di risultati** sempre etichettate (campo `famiglia` e scritta a schermo): dati certi, raffronto, letture escluse. I risultati sui dati certi della v0.4.32 non cambiano.
- **Motivo dell'esclusione** salvato con ogni lettura nuova non valida; le vecchie restano «motivo non registrato». Un archivio v0.4.32 si apre senza perdere righe.
- **Registro degli scarti** (illeggibile, doppione, troppo ravvicinata, ripetuta, indirizzo senza sensore), al massimo 200’000 righe; i contatori ripartono dal registro dopo un riavvio.
- **Statistiche sulle escluse** (`escluse v1`), **raffronto** valide/tutte su copertura e superamenti (`raffronto v1`), **confronto con il modello** (`confronto v1`): stesse ore, ore usate dichiarate, per giorno, statistiche dello scarto (percentili con il metodo del rango più vicino), doppio calcolo, limiti scritti sotto.
- Tutte le regole nuove sono funzioni pure della libreria `src/SwissFm.Analisi`; il file del modello lo legge il Raccoglitore.
- `fixtures/cea_demand_esempio.csv` è **inventato**, nel formato documentato di CEA: serve a provare, non è un risultato di CEA.

## Letture prudenti dei punti aperti
- Un'ora di contatore è calcolabile solo con due letture di confine distinte e recenti (entro 2·T); un'ora del modello conta solo se tutti i suoi sensori sono calcolabili.
- Sotto il 50 % delle ore il totale è «non calcolabile» anche per il singolo giorno.
- Se uno dei due calcoli (valide, tutte) non è calcolabile, l'effetto delle escluse è «non calcolabile».
- Un messaggio oltre 4 KiB è registrato come illeggibile senza il contenuto.
- L'ora del modello è assunta **solare** (UTC+1 tutto l'anno) se non si indica altro: assunzione non verificata su CEA.

## Prove

| Prova | Esito |
|---|---|
| Compilazione Release dell'intera soluzione (avvisi bloccanti) | pulita |
| Controlli di contratto | 263 superati, 0 falliti (20 nuovi: escluse, raffronto, allineamento del modello, energia oraria, confronto, percentili a mano, motivo ⇔ qualità) |
| `tools/test_analisi_v0433.py` (programma vero, broker vero, attesi calcolati a mano) | 204 superati; 1 punto dichiarato «non provato» (vedi sotto) |
| `tools/test_analisi_v0432.py` · `tools/test_raccoglitore_v0431.py` | 134 · 108 superati |
| I due programmi insieme `tools/test_insieme_v0431.py` | 28 superati |
| Pagine «Letture escluse» e «Confronto con il modello» in Chrome senza finestra | numeri attesi nel DOM, limiti presenti; un'immagine guardata |

## Non provato
- **Un file vero di CityEnergyAnalyst**: nomi delle colonne, formato di `DATE`, ora del modello e unità sono presi dalla documentazione e dal codice di CEA letti il 30.11.2026, non da un risultato.
- **Indirizzo senza sensore** nel registro degli scarti: il codice c'è, il broker di prova non riconsegna quel messaggio.
- La potatura giornaliera del registro (provata solo quella all'avvio); il numero di «ripetute» dipende dal broker.
- Windows; sensori e contatori veri; archivi grandi; tastiera, lettore di schermo, tema scuro a occhio.

## Aperti
- Un controllo di `test_raccoglitore_v0431.py` è stato aggiornato (doppioni dopo il riavvio da 1 a 2) perché ora i contatori ripartono dal registro: è il comportamento voluto dal disegno.
- Il confronto usa un anno tipo: per confrontare con il clima reale servirebbe la temperatura esterna misurata (colonna `T_ext_C` del modello contro un sensore), non ancora previsto.
- Rimandati: profili, consumi dai contatori come analisi a sé, anomalie e deriva, rapporto in PDF, allarmi a schermo, uso della libreria dentro SwissFM Geo.
