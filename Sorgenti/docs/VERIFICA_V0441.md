# Verifica della v0.4.4.1

Eseguita il 21.11.2026 su Linux x64 (Python 3, Node 22, .NET SDK 10, Chrome). Risponde al rapporto di beta test esterno della v0.4.4.

## Rilievi del rapporto esterno

| Rilievo | Stato | Che cosa è stato fatto |
|---|---|---|
| BT-01 Collaudo Windows non dimostrato | **Aperto** | Aggiunti il job CI `windows` e `tools/smoke_package_windows.ps1`: preparano, avviano e interrogano l'eseguibile pubblicato su Windows. **Non sono mai stati eseguiti**: qui non ci sono né Windows né PowerShell. La loro prima esecuzione è la prima prova reale. |
| BT-02 Test browser non portabile | Chiuso | Percorsi assoluti tolti; prerequisiti da variabili d'ambiente; `SKIPPED` esplicito. Eseguito davvero: `PASS map-cold-overview: 5 cold changes + 2 fast double-changes + phone 390`. |
| BT-03 Fixture SQL assente | Chiuso | I tre test lo generano al primo uso; generazione deterministica (file golden identici byte per byte). |
| BT-04 CI non autonoma | Chiuso per `autonomous`, da provare per `windows` | Tutti i comandi del job `autonomous` eseguiti localmente su una copia pulita dei sorgenti (vedi sotto). Il file YAML è sintatticamente valido; **nessun job è stato eseguito su GitHub**. |
| BT-05 Verifiche di release | Parziale | `web/dist` ricostruito da `npm ci` + `npm run build` in tutte le verifiche delle versioni; firma dell'eseguibile assente. |

## Comandi del job `autonomous`, eseguiti su una copia pulita

| Passo | Esito |
|---|---|
| Fixture generato dal primo test SQL; file golden invariati | sì |
| `test_fm_v030_sql.py` / `test_telemetry_v031_sql.py` / `test_alarm_energy_v033_sql.py` | 23 controlli / 16 su 16 / OK |
| `npm ci`, `npm audit --omit=dev --audit-level=high`, `npm run build` | 0 vulnerabilità, build completata |
| `tools/test_*.mjs` con `node --experimental-strip-types` | 19 file: 18 superati, 1 `SKIPPED` (browser, senza programma avviato) |
| `dotnet build -warnaserror` | 0 errori, 0 avvisi |
| Controlli di contratto, con il fixture rigenerato | 41 superati, 0 falliti, 20 saltati |
| `test_users_four_eyes_v0321.py` senza GeoPackage | 29 su 29 |

## Sui «test residui» elencati dal rapporto esterno

Il rapporto li indica come non eseguiti perché il suo ambiente non aveva .NET. Molti sono stati eseguiti sulle versioni 0.4.2–0.4.4 con il programma in funzione
(versione Linux dello stesso codice): autenticazione, isolamento tra portafogli, CSRF, idempotenza, validazione di date e importi (4 568 richieste alterate),
limiti di dimensione, iniezioni nei parametri, concorrenza, copia di sicurezza e ripristino sotto scritture, sessione scaduta, larghezze di schermo, ricerca online
con risposte valide ed errate. Sono descritti in `docs/VERIFICA_V042.md`, `VERIFICA_V043.md`, `VERIFICA_V044.md`.
Restano davvero non eseguiti: tutto ciò che riguarda Windows, Edge, antivirus e SmartScreen, assenza di internet durante la ricerca, EGID duplicati, GeoPackage reale.
