# v0.4.44.12 DEV — Swiss Tariff Engine

Prototipo offline Python, stima CHF da contatore cumulativo Collector in transazione SQLite sola lettura. Non fattura, non modifica misure, non autorizza la contabilizzazione legale. Nessuna dipendenza esterna nuova; Python >=3.9, database fusi IANA Europe/Zurich disponibile (su Windows potrebbe richiedere tzdata). Per riprodurre la scelta delle fasce, conservare anche la versione della base fusi dell'ambiente; il rapporto registra offset e fold per ogni intervallo.

## Contratto

`fixtures/tariffe_dev/contract_synthetic.json` e `mapping_synthetic.json` sono esempi sintetici (prezzi arbitrari, nessun fornitore reale). Campi stretti: identità fornitore, contratto, sito, perimetro e mapping SHA-256 canonico dei cinque campi stabili (archive_id, codice, topic, value_key, unita), distinto dall’hash della configurazione completa del contatore. CHF, elettricità in kWh o acqua in m3. Importi netti e aliquote IVA come stringhe decimali non negative, massimo 6 decimali. Le unità di tariffa sono CHF/kWh o CHF/m3 per consumi, CHF/mese per FIXED e CHF/kW per DEMAND_15MIN. Ogni versione include intervallo UTC [inizio,fine), evidenza dichiarata, fasce settimanali esaustive e non sovrapposte (lunedì=0, domenica=6; minuti da mezzanotte locale) e voci mensili opzionali. Le componenti, categorie e IVA devono coincidere tra fasce della medesima versione; prezzo zero esplicito ammesso. Una nuova versione può cambiare le componenti e IVA. Nessuna imputazione automatica della validità fiscale. Voci mensili solo su mese civile completo con una sola versione; no pro rata. Potenza: massimo delle medie di intervalli esatti 15 min, non picco istantaneo. Ipotesi tariffaria dichiarata dal contratto, non adatta a tutti i fornitori.

## Calcolo

Il bilancio completo e quelli di ogni intervallo usano la stessa transazione read-only. Nessuna interpolazione. Un confine mancante invalida i relativi intervalli, anche se il bilancio aggregato è completo. Il mapping può essere riutilizzato con configurazioni temporali diverse; gli eventi dichiarati devono appartenere al periodo richiesto. Gli eventi confermati vengono distribuiti in (inizio,fine]. I risultati completi sono riconciliati contro il totale dell'intero periodo. I giorni del cambio ora usano UTC per i conteggi e Europe/Zurich per le fasce; le due ore ripetute hanno offset/fold distinti. Non si distinguono però due prezzi per i due fold locali.

Calcolo netto esatto in Decimal, raggruppamento per versione/componente/aliquota/tipo, arrotondamento di ciascuna voce al centesimo CHF half-up, poi IVA per aliquota sull'imponibile arrotondato aggregato. Politica esplicita, non universalmente quella di ogni contratto. Con dati incompleti solo subtotali delle voci variabili note, nessun totale lordo e nessuna voce mensile calcolata. Report JSON con hash di contratto, mapping, letture, output e righe per intervallo. Gli hash non sono firme; conservare file originali e versioni del software e tzdb.

## Uso

```
python -B -I tools/tariffe_ch_dev.py collector_synthetic.sqlite fixtures/tariffe_dev/mapping_synthetic.json fixtures/tariffe_dev/contract_synthetic.json --start 2026-12-01T06:00:00Z --end 2026-12-01T09:00:00Z
```

Il DB sintetico è nel pacchetto evidenze. Exit 0 = stima completa, 2 = dati incompleti, 1 = errore. Il rapporto può contenere informazioni commerciali o sui consumi: proteggerlo come l'archivio.

## Fonti e perimetro

- ElCom, Strutture delle tariffe e dei prodotti: https://www.elcom.admin.ch/it/strutture-delle-tariffe-e-dei-prodotti
- ElCom, FAQ tariffe: https://www.elcom.admin.ch/it/faq-tariffe-elettriche (componenti distinte, misurazione separata dal 2026)
- AFC, aliquote IVA: https://www.estv.admin.ch/it/aliquote-iva-svizzere (acqua condotte vs trattamento acque di scarico).

Fonti consultate per il modello concettuale, nessun tariffario importato. Prezzi ufficiali e applicabilità legale da verificare per ciascun contratto. Non supportati: festività, tariffe dinamiche esterne, prezzi negativi, compensazioni, esportazione, autoconsumo, scaglioni, potenza minima contrattuale, energia reattiva, acque reflue con basi di quantità diverse, altri vettori, simulazioni di fatture. Limite 32 giorni; 15 o 60 minuti, 2018+. Non integrato in API, UI o C#; non usa la regressione come misura fatturabile. Nessuna qualifica G04.
