# SwissFM Geo C# v0.1.5 — Scheda edificio tecnica professionale

## Perimetro

Questa release estende **v0.1.4**, che conserva MapLibre come unica interfaccia cartografica. Introduce una scheda tecnica pubblica del singolo EGID, alimentata soltanto dai dati **già registrati nel GeoPackage consegnato**.

**Non vengono inventati:** superfici non disponibili, contorni di edifici, consumi, certificati energetici, costi effettivi, dati catastali, diritti di proprietà o attestazioni SIA 416.

## Funzioni e sorgenti SQL

| Sezione | Tabelle | Contenuto e limitazioni |
|---|---|---|
| Identità | `edificio`, `territorio`, `codice` | EGID, stato/categoria/classe con etichetta ufficiale, costruzione, piani, abitazioni dichiarate, volume se disponibile |
| Indirizzi | `ingresso` | Tutte le vie e numeri civici collegati, EDID, EGAID, NPA, punto ingresso distinto dal punto edificio |
| Superfici | `tipo_superficie`, `superficie`, `fonte` | SUP/SP/SRE/SAB/IMP con valore, metodo, data, fonte, provenienza; tipi senza valore espliciti |
| Energia | `edificio`, `codice` | Riscaldamento principale e secondario, vettori energetici, ACS, origine e data se disponibili |
| Abitazioni | `abitazione` | Solo aggregati; `WSTAT=3004` per abitazioni esistenti, distribuzione per locali senza pubblicare EWID individuali |
| Geografia | `edificio`, `impronta` | Punto edificio LV95 come fonte; assenza di impronta segnalata, nessuna asserzione di perimetro catastale |
| Qualità e fonte | `fonte`, record REA | Data riferimento, avvisi su stime/mancanze, dichiarazione di snapshot offline |

**Endpoint nuovo:** `GET /api/geo/building-dossier?egid=<numero>` (senza autenticazione, **solo informazioni pubbliche REA**). La rotta precedente `GET /api/geo/building` rimane invariata. Tutte le query sono parametrizzate e operano sul GeoPackage in sola lettura con transazione **deferred**.

La scheda è integrata nella selezione dei risultati e dei punti MapLibre; dal portafoglio utilizza l'EGID per aprire **la stessa scheda pubblica**, senza eludere le API private gestionali autorizzate. Cambi rapidi di edificio scartano risposte obsolete e la selezione pubblica cancella la precedente vista gestionale in memoria.

## Classificazione dell'evidenza

- `REGISTERED` significa presente nel registro/snapshot, **non** certificato o misurato secondo SIA 416.
- `ESTIMATED` significa derivato da un calcolo o fattore registrato; viene indicato in modo riconoscibile anche nel grafico.
- `UNAVAILABLE` significa assenza di dato. Per esempio `SRE` non viene sostituita automaticamente con SUP.
- `certified_sia416=false` esplicito finché manca una documentazione distinta che attesti la misura.
- I dati del GeoPackage sono uno snapshot; non si dichiarano aggiornati automaticamente o verificati sul REA federale live.
- Le coordinate LV95 restano originali. Le coordinate WGS84 convertite con polinomio svizzero sono **solo per visualizzazione**, non per misurazione ufficiale.
- La tabella `impronta` è vuota nel dataset fornito: non viene disegnata alcuna sagoma come se fosse verificata.

## Interfaccia

Sei tab navigabili anche da tastiera: **Panoramica, Indirizzi, Superfici, Energia, Abitazioni, Fonti e qualità**. Possibili azioni: copia EGID, collegamento a geo.admin.ch con coordinate LV95 secondo i parametri del visualizzatore federale, espansione della scheda, stampa completa dal browser verso PDF. Dati e stringhe di origine DB sono sempre inseriti con `textContent` (non con `innerHTML`). Layout adattivo per desktop/tablet.

## Accettazione su Windows

Dalla radice estratta del pacchetto completo:

```powershell
dotnet build SwissFm.sln -c Release
$env:SWISSFM_REQUIRE_GPKG = '1'
dotnet run --project tests/SwissFm.ContractChecks
powershell -ExecutionPolicy Bypass -File tools/run_local_windows.ps1
```

In una seconda PowerShell:

```powershell
powershell -ExecutionPolicy Bypass -File tools/smoke_dossier_windows.ps1
```

Prova manuale nel browser: cercare **Via Casoro 14**, aprire EGID **728736**, verificare **SUP stimata 100 m²**, **SP stimata 666 m²**, **SAB registrata 100 m²**, **SRE assente**, generatore e vettore termici con codice, data snapshot **2026-11-13** e link a geo.admin.ch. Cambiare rapidamente edificio e verificare che la scheda rimanga coerente. Stampare e salvare le sei sezioni in PDF. Provare anche un edificio senza anno di costruzione e un edificio con più ingressi.

La precedente baseline v0.1.4 **non è stata ricompilata** in questo ambiente per mancanza dell'SDK .NET 10: test C# e verifica grafica live restano da effettuare su Windows. I nuovi test SQL/Python verificano direttamente le query sulla sorgente originale.

## Sicurezza e riservatezza

L'endpoint pubblico accede solo a tabelle REA e alle sue classificazioni. Niente contabilità FM, contratti, fatture, utenti o altri campi del database gestionale. L'ownership e le ACL private continuano a essere applicate dalle precedenti API ASP.NET Core. Il link esterno geo.admin.ch è limitato all'host HTTPS ufficiale, e usa un'ubicazione geometrica non un attestato di proprietà.

## Rischi residui

- Senza un rilievo o una fonte verificata, non si possono mostrare impronte catastali come corrette.
- Mancano misure SIA 416 accertate, consumo misurato e certificato energetico per l'EGID di esempio.
- Il rischio di latenza su edifici con molti ingressi/abitazioni va misurato nel browser reale.
- Non è eseguito un audit indipendente di accessibilità e cybersecurity su questa release.
- La soluzione .NET 10 non è stata compilata in questo ambiente; richiede ripetizione dei test sul PC dell'utente.
