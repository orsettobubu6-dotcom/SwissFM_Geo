# Verifica v0.4.8 — Contratti: termine di disdetta

Data: 25.11.2026. Ambiente: Linux x64, .NET 10. **Il pacchetto Windows non è mai stato avviato.**

## Che cosa è stato fatto

1. **Tipo di contratto** (servizio, utenza, locazione, assicurazione, altro).
2. **Tre campi nuovi per contratto**: preavviso in mesi, durata di ogni rinnovo in mesi, regola della data di disdetta
   (fine del periodo, fine mese, fine trimestre, fine anno). Più un riferimento alla clausola.
3. **Calcolo dell'ultimo giorno per disdire**, anche con rinnovo tacito: il periodo viene fatto avanzare rinnovo dopo rinnovo
   fino alla prima data ancora utile. Accanto alla data di arrivo c'è l'**ultimo giorno per spedire** (7 giorni prima).
4. **Elenco nella scheda dell'edificio** (Manutenzione → Registrazioni avanzate → Contratti), in tre gruppi:
   con una data, senza dati sufficienti, scaduti. Nessun contratto sparisce dall'elenco.
5. **Dati mancanti nominati**: se manca il tipo di rinnovo, la durata del rinnovo o il preavviso, il programma lo scrive
   e non calcola alcuna data.
6. Nei moduli il contratto si sceglie **da un elenco**, non scrivendo un numero.
7. Ogni modifica del termine è registrata (chi, quando, valori).

Rotte nuove: `GET /api/fm/{pid}/contracts?building=`, `POST /api/fm/contract-notice`.
Codice: `src/SwissFm.Application/ContractService.cs`, `web/src/operations-ui.ts`.
Tabelle nuove create al primo uso (nessun aggiornamento del database): `fm_contract_notice_v048`, `fm_contract_notice_events_v048`.

## Prove eseguite sulla versione consegnata

| Prova | Esito |
|---|---|
| Compilazione C# con avvisi come errori | 0 avvisi, 0 errori |
| Controlli di contratto (`tests/SwissFm.ContractChecks`) | 83 superati, 0 falliti, 20 saltati (5 nuovi sui contratti) |
| Sicurezza dell'API (`tools/test_api_security_v0443.py`) | 213 su 213; 108 rotte, tutte coperte, le 2 nuove comprese |
| Utenti e quattro occhi | 29 su 29 |
| Prova funzionale completa | 96 su 96 |
| Registro federale in linea, installazione nuova | 34 su 34 |
| Prove del codice TypeScript (`tools/test_*.mjs`) | 20 file su 20 |
| Browser, scheda dell'edificio (`v48`) | 13 su 13 |
| Telefono 390 px | nessuno scorrimento orizzontale |

I 5 controlli nuovi: rinnovo tacito periodo dopo periodo; regole di calendario (fine mese, trimestre, anno);
contratto che finisce, da decidere, scaduto; dati insufficienti; elenco e modifica con ruoli e portafogli diversi.

## Limiti

- Il calcolo è **indicativo, non un parere legale**. Per le locazioni valgono termini e forma del Codice delle obbligazioni
  (art. 266a e seguenti); per le assicurazioni la LCA. Il programma lo scrive accanto al contratto.
- Il margine per la posta è fisso a 7 giorni.
- Un contratto riguarda un solo edificio.
- L'elenco è nella scheda dell'edificio, dentro «Registrazioni avanzate»: due clic per arrivarci.
- Non fatto: avvisi in «Oggi» (90/30/7 giorni), decisione Rinnova/Disdici/Rinegozia, lettera, scadenzario a 12 mesi, CSV.
- Non verificato: Windows; contratti reali (provato con due contratti di prova).
