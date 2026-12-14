# Verifica v0.4.12 — Letture dei contatori: niente date future, annullamento

Data: 25.11.2026. Ambiente: Linux x64, .NET 10. **Il pacchetto Windows non è mai stato avviato.**
Corregge il difetto 1 del beta test completo della v0.4.11.1. Gli altri restano aperti.

## Il difetto

Una lettura con la data nel futuro (per esempio 2036 invece di 2026) veniva accettata. Da quel momento ogni lettura vera
era rifiutata come «incoerente con la lettura successiva», e non c'era modo di correggere o togliere una lettura.

## Che cosa è cambiato

1. **Date future rifiutate**: «La data della lettura non può essere futura.» Il campo data propone oggi e non va oltre.
2. **«Annulla» accanto a ogni lettura**, con motivo obbligatorio. La lettura esce dall'elenco e resta tra le annullate con chi, quando e perché. Il giorno torna libero per il valore giusto.
3. **Elenco delle letture** nella scheda dell'edificio, per contatore, la più recente in cima. Prima le letture non si vedevano.
4. **Contatore scelto da un elenco**, non più scrivendo il suo numero. Se ce n'è uno solo è già scelto.
5. **Contatori già bloccati**: una lettura futura rimasta da prima è segnalata in rosso, con l'avviso che blocca il contatore; annullandola il contatore riprende.
6. **Messaggi più chiari**: «Il valore è più alto della lettura successiva, del 22.11.2036 (5000): controllare il valore, oppure annullare quella lettura»; «Per questo giorno c'è già una lettura: per correggerla, annullarla e registrare quella giusta».

Rotte nuove: `GET /api/fm/{pid}/meter-readings?building=`, `POST /api/fm/meter-indexes/annul`.
Tabella nuova creata al primo uso (nessun aggiornamento del database): `fm_meter_index_annulled_v0412`.
Codice: `OperationsService.AddMeterIndex`, `AnnulMeterIndex`, `MeterReadings`; `web/src/operations-ui.ts`.

## Prove eseguite sulla versione consegnata

| Prova | Esito |
|---|---|
| Compilazione C# con avvisi come errori | 0 avvisi, 0 errori |
| Controlli di contratto | 88 superati, 0 falliti, 20 saltati (2 nuovi sulle letture) |
| Sicurezza dell'API | 213 su 213; 111 rotte, tutte coperte, le 2 nuove comprese |
| Utenti e quattro occhi | 29 su 29 |
| Prova funzionale completa | 96 su 96 |
| Registro federale in linea | 34 su 34 |
| Prove del codice TypeScript | 22 file su 22 |
| Browser, letture (`v412`, nuova) | 16 su 16, utente di sola lettura e telefono compresi |
| Browser, catena dei moduli della scheda edificio | 26 su 27 come prima (il ventisettesimo è un valore inventato dalla prova) |
| Browser, rieseguite: due portafogli, indirizzi, avvisi, decisioni, fatture | tutte superate |

I 2 controlli nuovi: date future rifiutate senza alcuna modifica; contatore bloccato da una lettura futura che riprende dopo
l'annullamento, con 9 rifiuti (sola lettura, altro portafoglio, lettura inesistente, motivo mancante o troppo lungo).

Tre correzioni fatte durante il lavoro, prima dell'esito qui sopra: il contatore unico non veniva scelto da solo;
una seconda lettura nello stesso giorno dava un messaggio tecnico; due errori nella mia prova del browser.

## Limiti

- Una lettura non si modifica: si annulla e si registra di nuovo.
- L'annullamento non richiede un secondo utente.
- L'elenco mostra le ultime 24 letture e le ultime 24 annullate per contatore.
- Le letture si vedono solo nella scheda dell'edificio, non nella pagina Energia del gestionale.
- Vale per le letture a indice dei contatori. I consumi mensili e le misure di telemetria non sono cambiati.
- Non verificato: Windows; letture reali.
- Aperti: difetti da 2 a 18 del beta test completo, e i 16 precedenti.
