# Verifica della v0.3.20

Eseguita il 20.11.2026 su Linux x64 con .NET SDK 10.0.404 e Node, su un albero ricostruito da zero:
sorgente originale v0.3.6 + patch cumulativa v0.3.20. L'albero ricostruito è risultato identico, file per file, alla copia di lavoro.

## Cosa è stato eseguito e con quale esito

| Controllo | Esito |
|---|---|
| `npm ci` + `tsc --noEmit` + `vite build` | nessun errore di tipo, build completata |
| `npm audit --omit=dev` | 0 vulnerabilità note |
| `dotnet build SwissFm.sln -c Release` | 0 errori, 0 avvisi |
| `dotnet list package --vulnerable --include-transitive` | nessun pacchetto vulnerabile noto |
| Controlli di contratto (`tests/SwissFm.ContractChecks`) | 38 superati, 0 falliti, 20 saltati |
| Test dei modelli (`tools/test_*.mjs`, 10 file) | tutti superati |
| Test SQL (`test_fm_v030_sql.py`, `test_alarm_energy_v033_sql.py`, `test_telemetry_v031_sql.py`) | superati, con la fixture sintetica |
| Pacchetto pubblicato (stessa struttura di cartelle del pacchetto Windows, build Linux): `--init`, `--bootstrap-admin`, avvio, accesso | superato |

## Cosa NON è stato verificato

- **L'eseguibile Windows non è mai stato avviato su Windows.** È stato compilato per `win-x64` da Linux; la stessa struttura di cartelle è stata provata solo con la build Linux dello stesso codice.
- I 20 controlli saltati e cinque test Python (`test_address_search`, `test_building_dossier_v015`, `test_cartography_v014`, `test_filters_sql_v018`, `test_geo_count_equivalence_v016`) richiedono il GeoPackage completo, che non fa parte del sorgente.
- La fixture `fixtures/management_synthetic_2025.sqlite` non è inclusa (come nella v0.3.6 ricevuta): serve per i controlli di contratto e i test SQL.
- L'interfaccia è stata provata solo in Chrome senza schermo, su dati sintetici: mai su Safari, Firefox o un telefono reale.
- La stampa è stata vista come anteprima a schermo; i CSV non sono stati aperti in Excel.
- Il confronto tra la regola contabile veloce e quella originale copre, nei controlli automatici, una sola registrazione accettata.
- Nessuna revisione di sicurezza o privacy indipendente; nessuna prova con dati reali o con più utenti contemporanei.

## Scelte da confermare

- Scala dei voti di stato: 1 = ottimo, 5 = critico (il vecchio campo «Condizione» non dichiarava il verso).
- Elenco degli undici elementi dell'edificio: scelta del programma, non una norma.
- Soglia di 5 anni per segnalare una valutazione da aggiornare: scelta del programma.
- Festivi considerati nel riferimento energetico: quelli del Canton Ticino; le vacanze scolastiche non sono distinte.
