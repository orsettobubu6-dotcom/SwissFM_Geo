# Verifica v0.4.32 — Analisi della telemetria su dati certi (Raccoglitore dei sensori)

Data: 30.11.2026. Ambiente: Linux x64, .NET 10. **Il pacchetto Windows non è mai stato avviato.** SwissFM Geo non cambia (resta v0.4.31).

Realizza il disegno approvato dal proprietario il 30.11.2026, `docs/designs/analisi-telemetria.md`: struttura in quattro strati e prime due analisi (1 · qualità e copertura, 3 · superamenti a episodi).

## Che cosa c'è
- **Libreria `src/SwissFm.Analisi`**: regole pure, senza banca dati, rete né orologio nascosto; un controllo fallisce se vi entra una dipendenza.
- **Raccoglitore in quattro strati**: `Acquisizione/`, `Archivio/`, `Presentazione/`, più la libreria di analisi. La presentazione non calcola: chiama la libreria.
- **Anagrafica dei sensori** in `sensori.json`: `locale`, `in_servizio_dal`, `intervallo_atteso_secondi`, `soglie`. Un file della v0.4.31 resta valido.
- **Rotte** `/api/analisi/copertura`, `/superamenti`, `/riepilogo`; **pagina «Analisi»**; **rapporto** `--rapporto <cartella> --da --a` in CSV con la base in testa.

## Letture prudenti dei punti che il disegno lasciava aperti
- La copertura è **troncata** a un decimale, mai arrotondata in su.
- La «prima lettura in assoluto» è di qualsiasi qualità (per non nascondere buchi); `in_servizio_dal` vale dalle 00:00 UTC.
- Sensore con letture ma nessuna valida nel periodo: copertura 0,0 % (insufficiente). Sensore senza alcuna lettura o non ancora in servizio: «non calcolabile».
- «In corso» significa: ancora oltre soglia alla fine del periodo utile.
- Con copertura sotto il 50 % gli episodi trovati si mostrano comunque, come «parziali», senza totali.
- Senza superamenti e con copertura sufficiente il risultato è 0 episodi: qui lo zero è un risultato certo.
- Nessun aggiornamento automatico della pagina «Analisi»: c'è «Aggiorna».

## Prove

| Prova | Esito |
|---|---|
| Compilazione Release dell'intera soluzione (avvisi bloccanti) | pulita |
| Controlli di contratto | 243 superati, 0 falliti (24 nuovi sulla libreria: buchi al secondo, bordi delle classi, episodi chiusi da un buco, determinismo, assenza di dipendenze) |
| `tools/test_analisi_v0432.py`: programma vero, broker vero, numeri attesi al secondo sulle tre rotte, errori, chiave, rapporto | 134 superati |
| `tools/test_raccoglitore_v0431.py` (dopo lo spostamento dei file) | 108 superati |
| I due programmi insieme `tools/test_insieme_v0431.py` | 28 superati (rifatta dopo lo spostamento dei file) |
| Pagina «Analisi» in Chrome senza finestra | numeri a schermo uguali a quelli attesi; immagine guardata |

## Non provato
- Windows (eseguibile, `Avvia_Raccoglitore.cmd`, fuso `W. Europe Standard Time` per il rapporto).
- Tastiera, lettore di schermo, tema scuro a occhio, apertura degli elenchi con un clic, altri browser.
- Archivi grandi (mesi di letture al minuto): tempi di risposta non misurati.
- Dati di sensori veri: le serie di prova sono costruite.

## Aperti
- Rimandati dal disegno: profili, consumi dai contatori, anomalie e deriva, rapporto in PDF, allarmi a schermo, uso della libreria dentro SwissFM Geo.
- `in_servizio_dal` in UTC e non nell'ora svizzera: qualche ora di differenza al massimo, sempre a sfavore della copertura.
- La copertura dice se il sensore ha trasmesso, non se misura giusto.
