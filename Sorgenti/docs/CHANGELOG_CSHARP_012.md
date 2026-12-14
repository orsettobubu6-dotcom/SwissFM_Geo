# SwissFM Geo — consolidamento C# v0.1.2 PREVIEW

Data: 14 novembre 2026. Base: `SwissFM_CSharp_Viewport_Root_SOLO_CODICE.zip` (correzione 19/19 test verificata sul computer dell'utente).

## Modifiche tecniche

| Modulo | Cambiamento | Motivo |
|---|---|---|
| `Directory.Packages.props` | Microsoft.Data.Sqlite 10.0.15; SQLitePCLRaw.bundle_e_sqlite3 2.1.14 | Allontanamento dalla libreria SQLite 2.1.11 segnalata come vulnerabile |
| `Infrastructure/Database.cs` | Diagnostica e rifiuto nativo SQLite < 3.50.2 | Il pacchetto gestito non prova da solo la versione nativa effettivamente caricata |
| `Application/Security.cs` | PBKDF2 prima del lock scrittura; verifica contro revoche sotto transazione; limiter con sweeps | Ridurre la contesa per SQLite e la crescita della cache |
| `Application/PortfolioService.cs` | Snapshot di lettura per dashboard, KPI, metadati e dati operativi | Non mescolare risultati da momenti diversi durante modifiche concorrenti |
| `web/src/style.css` | `[hidden]{display:none!important}` | Evitare che `display:grid` renda visibile il modulo privato prima del login |
| `web/public/favicon.svg` | Icona inclusa nella build Vite | Ridurre gli errori browser per favicon mancante |
| `tests/SwissFm.ContractChecks` | 6 prove aggiuntive + SKIP geodati espliciti nel sorgente-only | Proteggere sessioni, scope, contabilità e test geografici |
| `tools` | Smoke HTTP esteso e controllo del grafo NuGet | Test operativi riproducibili su Windows |

## Limiti

- La nuova versione non è stata compilata o eseguita con .NET 10 nell'ambiente di preparazione. La compilazione **19/19** confermata dall'utente riguarda la *versione precedente*.
- La suite corrente contiene **25 test C# dichiarati**, non 25 test già superati. Su ZIP solo-sorgenti, tre test geografici sono esplicitamente `SKIP`.
- La sicurezza NuGet definitiva richiede `dotnet restore` e l'ispezione degli asset risolti sul sistema di destinazione.
- Il codice esegue il digest contabile nella suite; la scrittura dei nuovi sigilli non è abilitata.
- La verifica dei dati non certifica la conformità normativa, né sostituisce penetration test, test browser reali o backup prima del cambio versione.
