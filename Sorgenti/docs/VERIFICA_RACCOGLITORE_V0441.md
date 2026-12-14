# Verifica v0.4.41 — Raccoglitore dei sensori: «Collegare i sensori»

Data: 05.12.2026. Base: v0.4.40. SwissFM Geo non cambia e resta alla v0.4.34. Disegno: `docs/designs/analisi-telemetria.md`, sezione 23 (23.10 = punti da confermare).

**Mai avviato su Windows. Nessun Mosquitto, nessun sensore vero. Nessun file prodotto davvero da EnergyPlus/OpenStudio o CityEnergyAnalyst.**

## Che cosa cambia
1. Albero dei contatori (contatore principale e sotto-contatori), bilancio con «resto» e soglia, coerenza potenza contro contatore, zone, sensori finti ampliati (piccolo ufficio, metodo `sensori finti v3`).
2. Definizioni nuove: `albero v1`, `bilancio v1`, `coerenza v1`.

## Revisione indipendente e correzioni
Una revisione separata ha trovato un difetto grave (contatore che inizia a metà periodo: bilancio e coerenza sbagliati su «dati certi») e difetti minori (SP-2…SP-6, ST-1, test deboli). Tutti corretti. Ora un periodo di bilancio o coerenza è «non calcolabile», con la causa, se un contatore inizia oltre 2·T dopo l'inizio del periodo.

## Esiti (Linux, rieseguiti dal coordinatore)
| Prova | Esito |
|---|---|
| Compilazione Release `-warnaserror` | 0 avvisi, 0 errori |
| ContractChecks | 369 superati, 0 falliti, 20 saltati |
| test_collegare_v0441 | 137/137 |
| test_grafici_v0440 | 165/165 |
| test_analisi_v0439 | 106/107 nella corsa del coordinatore (1 intermittente: zip contro comando, `totali.csv`); 107/107 in due riprove dell'agente |
| test_uso_v0438 / correzioni_v0437 / uso_v0436 / uso_v0435 | 159 / 11 / 96 / 133 su tutti |
| test_correzioni_v0434 / analisi_v0433 / analisi_v0432 / raccoglitore_v0431 | 74 / 204 / 134 / 111, 0 FAIL |
| browser collegare 0441 / grafici 0440 / analisi 0439 / uso 0438 | 70 / 90 / 67 / 138 ok |
| browser correzioni 0437 / uso 0436 / uso 0435 / raccoglitore 0434 | 9 / 112 / 93 / 32 ok |

Intermittente: il controllo confronta lo zip della pagina con i file del comando generati qualche secondo dopo; con il periodo in corso e letture che arrivano nel frattempo `totali.csv` può differire. Non è stata dimostrata la causa; il dettaglio ora nomina i file diversi. Le prove di SwissFM Geo non sono state rieseguite (codice invariato).

## Scelte che deve confermare il proprietario
- Bilancio/coerenza «non calcolabile» se un contatore inizia tardi: sull'insieme inventato, ieri è sempre non calcolabile e il «resto» dell'albero lo dice; calcola solo oggi fino ad ora.
- Il periodo in corso è confrontato tra inizio e adesso.
- Coerenza non calcolabile per un contatore con copertura sotto il 95 %.
- «Senza zona» è nome riservato (senza distinzione maiuscole, dopo trim).
- A schermo tre decimali sotto 10, uno da 10 in su; il CSV resta grezzo.
- Insieme inventato ridotto a un piccolo ufficio (circa 173,4 kWh/giorno); gli archivi v2 vengono ricostruiti all'avvio.
- La rotta `albero` ignora `da`/`a`.
- Nomi dei campi `padre`, `resto_massimo_percento`, `contatore_associato`, `zona`.

## Limiti noti ancora aperti
Regola d'arrivo dopo azzeramento/sostituzione del contatore (letture «da verificare» fino a superare il vecchio valore); virgola decimale; broker incorporato; prova reale su Windows.
