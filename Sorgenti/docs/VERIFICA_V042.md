# Verifica della v0.4.2

Eseguita il 20.11.2026 su Linux x64 (.NET SDK 10, Node 22, Chrome senza schermo), su dati sintetici.
La v0.4.2 è la v0.4.1 ricevuta più tre file C# modificati; gli stessi controlli sono stati eseguiti anche sulla v0.4.1 così come ricevuta.

## Controlli automatici

| Controllo | v0.4.1 ricevuta | v0.4.2 |
|---|---|---|
| `tsc --noEmit` + `vite build` | nessun errore | nessun errore |
| `npm audit --omit=dev` | 0 vulnerabilità | 0 vulnerabilità |
| `dotnet build SwissFm.sln -c Release` | 0 errori, 0 avvisi | 0 errori, 0 avvisi |
| Controlli di contratto | 41 superati, 0 falliti, 20 saltati | 41 superati, 0 falliti, 20 saltati |
| Test dei modelli (`tools/test_*.mjs`) | 18 superati su 19 | 18 superati su 19 |
| Test SQL (3 file, con la fixture sintetica) | superati | superati |
| `tools/test_users_four_eyes_v0321.py` (installazione nuova, secondo utente, doppia approvazione) | non applicabile: i comandi non esistono | 29 su 29 |

Il test non eseguito è `test_map_cold_overview_v041.mjs`: usa percorsi fissi di un'altra macchina (`/workspace/swissfm/...`, Playwright) e qui non può partire. Non è un difetto del programma.

## Verifica funzionale (v0.4.2)

Punto di partenza: database v0.3.3 con un edificio, aggiornato con `--prepare`; due utenti MANAGER.

- **Chiamate al programma** (`tools/test_functional_v042.py`): 96 su 96. Accesso e sessione, portafoglio, componenti e stato, interventi (ciclo completo,
  ore, materiale, allegato), piani e controlli, contratti e contatori, costi (budget, fattura, verifica), investimenti e fondo, misure, allarmi, energia.
- **Doppia approvazione** provata per budget, fattura, investimento e regola d'allarme: chi propone è rifiutato (403), il secondo utente approva.
- **Browser**: le otto pagine del gestionale si aprono senza errori a 1440 px e a 390 px; nuovo intervento, nuovo budget e nuova voce di piano
  creati dai moduli; budget e investimento approvati dal secondo utente partendo da «Oggi»; al proponente «Approva» non è offerto.
- `--prepare` su database v0.3.3, intermedi, nuovo e già aggiornato: copia integra, stesse righe, originale identico byte per byte.

## Difetti e limiti trovati

1. **Database nuovo inutilizzabile.** L'amministratore vede «Nessun portafoglio autorizzato»; l'interfaccia non crea portafogli
   (esiste solo `POST /api/portfolios`) e nessuna funzione inserisce righe in `buildings`. `POST /api/membership` richiede un edificio già presente.
2. **Riconciliazione contabile disattivata nel codice** (`ParityAttestationEnabled`): `POST /api/ledger/reconcile` risponde 503
   «Operazione non disponibile»; «Riconciliati» resta a zero.
3. In «Oggi» chi ha proposto una voce la vede sotto «Da approvare» pur non potendola approvare.

## Non verificato

- **Mappa e registro edifici** (ricerca, scheda REA, punti): richiedono il GeoPackage reale, non disponibile. Il file di prova ridotto usato qui
  non ha le colonne attese, quindi gli errori osservati su queste chiamate non dicono nulla sul programma.
- **Windows**: l'eseguibile e i file `.cmd` non sono mai stati eseguiti su Windows.
- Safari, Firefox, un telefono reale, CSV aperti in Excel, stampa su carta, più utenti contemporanei, il ruolo ANALYST nell'interfaccia,
  la valutazione automatica degli allarmi ogni cinque minuti.
- Nessuna revisione di sicurezza o privacy indipendente.
