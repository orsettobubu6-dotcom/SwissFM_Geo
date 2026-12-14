# Stato e investimenti (v0.3.18)

Pagina dell'area di lavoro: `#manutenzione/stato` (menu **Stato**, scorciatoia `G` poi `S`).

## Cosa registra
- **Valutazione di stato** di un componente o di un elemento dell'edificio: voto 1-5, data del sopralluogo, chi ha valutato, riferimento alla prova.
  Scala: 1 ottimo, 2 buono, 3 discreto, 4 scadente, 5 critico. Lo storico non si modifica: si aggiunge una nuova valutazione.
- **Ciclo di vita** di un componente: anno di installazione, vita utile attesa, costo di sostituzione (facoltativo) e da dove vengono questi dati.
- **Piano degli investimenti** su dieci anni: voci in bozza, approvate da una seconda persona, ritirabili con motivo.
- **Fondo di rinnovamento**: saldi riportati da un documento contabile (tabella `renewals_fund_snapshots`, già esistente).

## Cosa non fa
- Non assegna voti, non propone vite utili, non stima costi di sostituzione.
- "Fine vita" è la somma di due dati dichiarati (anno + vita utile), mostrata come tale.
- Il confronto tra fondo e piano è un rapporto tra due cifre dichiarate, non una valutazione di sufficienza.
- I festivi, le vacanze e i prezzi di mercato non entrano in nessun calcolo.

## Stato dell'edificio
`CRIT` se c'è almeno un voto 5 o un componente oltre la vita utile dichiarata; `WARN` se il voto peggiore è 4; `OK` altrimenti; `NODATA` senza valutazioni.
Il voto digitato alla registrazione del componente (`assets.condition_grade`) è mostrato come "voto iniziale" finché una valutazione datata non lo sostituisce,
ed è letto con la stessa scala (1 = migliore).

## Database
Tabelle nuove in `db/schema/schema_condition_v0318.sql`, tutte additive e con trigger che impediscono modifica e cancellazione.
Aggiornamento di un database esistente, sempre su una copia:

    dotnet run --project src/SwissFm.Api -- --upgrade-condition-copy "C:\\DB\\swissfm.sqlite" "C:\\DB\\swissfm-v0318.sqlite"

## API
- `GET  /api/fm/{pid}/condition/board?building=`
- `POST /api/fm/condition/assess`
- `POST /api/fm/condition/lifecycle`
- `POST /api/fm/investments` · `POST /api/fm/investments/action` (`APPROVE`, `WITHDRAW`)
- `POST /api/fm/renewal-fund`

## Aggiunte v0.3.19
- **Stato dell'edificio più prudente**: `CRIT` con un voto 5, oppure con un voto 4 su un componente oltre la vita utile dichiarata; `WARN` con un voto 4
  o con un componente oltre la vita utile mai rivalutato dopo quella data. Un componente oltre la vita utile ma rivalutato e trovato in ordine (voto 1-3) non alza lo stato.
- **Componenti ed elementi contati separatamente** (`grades` e `element_grades`): lo stesso oggetto visto due volte non pesa due volte.
- **Valutazioni da aggiornare**: oltre i 5 anni vengono segnalate. È una regola di visualizzazione del programma, non una norma, e non cambia nessun voto.
- **Investimento realizzato**: azione `COMPLETE` su una voce approvata, con data e consuntivo dichiarato; la voce non pesa più sul piano e non si modifica.
  Le voci approvate di anni passati non realizzate sono mostrate "in ritardo".
- **Fondo di rinnovamento per portafoglio** (`fm_fund_balances_v0319`): un saldo sbagliato si ritira (`POST /api/fm/renewal-fund/withdraw`) e se ne registra uno nuovo.
  I saldi registrati con la v0.3.18 vengono riportati dall'aggiornamento; la vecchia tabella non viene più scritta.
- **Collegamenti**: bozze del piano in "Oggi → Da approvare"; "Apri intervento" da un componente; riga "Stato di conservazione" nella scheda dell'edificio sulla mappa
  (il colore della mappa resta operativo: allarmi e interventi di oggi); rimando reciproco tra piano e pagina Costi.
- **Esportazione**: CSV del piano e stampa in formato A4.
- Lo stesso comando `--upgrade-condition-copy` porta alla v0.3.19 sia un database vecchio sia una copia già alla v0.3.18.
