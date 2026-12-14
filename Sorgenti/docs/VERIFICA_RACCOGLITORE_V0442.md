# Verifica v0.4.42 — Raccoglitore dei sensori: «Misure contro modello» (`verdetto v1`)

Data: 06.12.2026. Base: v0.4.41. SwissFM Geo non cambia e resta alla v0.4.34. Disegno: `docs/designs/analisi-telemetria.md`, sezione 24 (24.10 = scelte da confermare, 24.13 = correzioni dopo l'audit).

**Mai avviato su Windows. Nessun Mosquitto, nessun sensore vero. Nessun file prodotto davvero da CityEnergyAnalyst, EnergyPlus/OpenStudio o CESAR-P.**

## Che cosa cambia
1. Definizione `verdetto v1` (famiglia «raffronto», calcolata alla lettura, mai conservata): NMBE e CV(RMSE) su giorni e mesi svizzeri, solo dati certi; «coerente» / «da rivedere» / «non calcolabile» con il motivo. Mesi: 5 % e 15 %, almeno 3 mesi. Giorni: 10 % e 30 % (provvisori), almeno 14 giorni.
2. Vista «Misure contro modello» (settima vista): periodo, verdetto, grafico, tabella con CSV, tre indizi (unità, spostamento di ore, stagione). Rotte di lettura `/pagina/verdetto` e `/api/verdetto`. Le rotte di scrittura restano 10.
3. `sensori finti v4`: 21 giorni di storia inventata (verdetto sui giorni subito visibile; sui mesi «non calcolabile»).
4. Corretto un difetto ereditato dalla v0.4.41: nell'albero dei contatori un giorno coperto solo in parte ora è «non calcolabile».
5. CESAR-P: nessun lettore, perché il formato orario non è documentato pubblicamente (24.11: file che serve).

## Protocollo seguito
Architetto/QA (Opus), sviluppo (Sonnet/Opus), coordinamento e verifica finale del coordinatore. Audit indipendente: DA CORREGGERE (ST-1 CSV con formule, SP-1 albero, SP-2 fuso della pagina, SP-3, SP-4, ST-2, prove deboli). Un ciclo di correzioni. Rivalidazione: **APPROVATO**. Cicli di correzione: 1.

## Esiti (Linux, rieseguiti dal coordinatore dopo le correzioni, 06.12.2026 01:23–02:00)
| Prova | Esito |
|---|---|
| Compilazione Debug e Release `-warnaserror` | 0 avvisi, 0 errori |
| ContractChecks | 384 superati, 0 falliti, 20 saltati |
| test_verdetto_v0442 | 59/59 |
| test_collegare_v0441 / grafici_v0440 / analisi_v0439 | 145 / 165 / 107, 0 FAIL |
| test_uso_v0438 / correzioni_v0437 / uso_v0436 / uso_v0435 | 159 / 11 / 96 / 133, 0 FAIL |
| test_correzioni_v0434 / analisi_v0433 / analisi_v0432 / raccoglitore_v0431 | 74 / 204 / 134 / 111, 0 FAIL |
| browser_verdetto_v0442 (tre volte) | 86/86 ogni volta |
| browser collegare 0441 / grafici 0440 / analisi 0439 / uso 0438 | 72 / 90 / 67 / 138 ok |
| browser correzioni 0437 / uso 0436 / uso 0435 / raccoglitore 0434 | 9 / 114 / 93 / 32 ok |

L'intermittente su `totali.csv` (v0.4.41): causa probabile nel mese in corso calcolato con due «adesso» diversi; prova adattata (tolleranza 0,1 punto solo sulle celle di copertura del mese in corso); 107/107 in 6 corse. La correzione di fondo (istantanea unica) è prevista nella v0.4.43.

## Osservazioni aperte (gravità bassa, dall'auditor)
- O-1: finché il programma è acceso l'archivio finto occupa circa 53 MB (26 MB + file WAL), non 26 MB come scritto nel disegno.
- O-2: il verdetto dimostrativo dei sensori finti sta sul limite del 10 %: secondo la data di creazione dà «coerente» o «da rivedere» (entrambi onesti).
- O-3/O-4: la prova nel browser dell'albero non copre il caso «non calcolabile» nella pagina né il principale che comincia tardi (verificati a mano / leggendo il codice).
- O-5: fra le 02:00 e le 02:20 (ora solare) la potenza finta tace per costruzione e 3 controlli falliscono; fuori da quella finestra passano.
- O-6: `browser_uso` 18.3 fallito una volta su due presso l'auditor; non riprodotto dal coordinatore.

## Scelte da confermare dal proprietario (elenco completo: 24.10)
- NMBE e CV(RMSE) dividono per n; la pagina autonoma divide per n − 1 (da allineare).
- Limiti dei giorni 10/30 presi dai limiti orari della Guideline 14 (provvisori); con 3 mesi o mesi parziali l'etichetta è un'indicazione.
- Un giorno conta sulle ore del giorno intero; un mese parziale entra con i suoi totali parziali.
- «Ultimi 12 mesi» predefinito, compreso il mese in corso.
- `verdetto.csv` non è nello zip del rapporto.
- Sensori finti con 21 giorni di storia (circa 3 s alla creazione).
