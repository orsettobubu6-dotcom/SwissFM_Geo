# La mappa non ha regole sue

Le **classi** dei **temi** sulla mappa sono calcolate sul server chiamando le stesse funzioni delle pagine (`OperationsService.CostState`, `TelemetryService.DataState`, …): se la pagina dice rosso, la mappa è rossa. La prima versione della v0.4.20 calcolava la mappa per conto suo e la verifica indipendente ha trovato edifici con colori diversi dalla pagina.

## Consequences

Una regola nuova (per esempio una soglia) si cambia in un solo posto. Le eccezioni accettate sono scritte in `docs/VERIFICA_V0420.md` (Energia per i canali senza cadenza segue la scheda Telemetria).

Il grado 3 della valutazione dello stato è OK sulla mappa (legenda «Gradi 1–3») mentre la pagina Stato lo mostra in una tinta neutra: la mappa ha solo quattro classi, e il grado 3 non è un problema da segnalare.

Stato al 28.11.2026 (rapporto di deriva): Costi ed Energia chiamano le funzioni condivise del server; per Stato, Interventi, Contratti e contatori la mappa ripete sul server regole equivalenti a quelle delle pagine, e la regola del grado esiste anche nel web (`condition-model.ts`). Un controllo di contratto confronta mappa e pagine per Costi; per le altre le prove del browser. Da unificare quando si tocca quella regola.
