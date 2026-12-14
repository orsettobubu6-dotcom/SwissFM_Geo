# Verifica v0.4.9 — Contratti: avvisi in «Oggi»

Data: 25.11.2026. Ambiente: Linux x64, .NET 10. **Il pacchetto Windows non è mai stato avviato.**

## Che cosa è stato fatto

1. In **Oggi** un riquadro nuovo, «Contratti: disdette e scadenze entro 90 giorni», tra le scadenze e le approvazioni.
2. Tre soglie: **90, 30 e 7 giorni**. 7 giorni in rosso, 30 in giallo, 90 neutro. Il più urgente è in cima.
3. Ogni riga dice che cosa fare ed entro quando, secondo il contratto:
   - rinnovo tacito: «Disdetta possibile fino al …: spedirla entro il …. Senza disdetta si rinnova»;
   - da rinnovare: «Rinnovare o lasciar scadere: decidere entro il …»;
   - a termine: «Termina il … e non si rinnova» (nessuna disdetta suggerita).
4. Un clic sulla riga apre la scheda dell'edificio direttamente sull'elenco dei contratti.
5. I contratti **senza dati sufficienti** sono contati in una riga a parte: per loro nessun avviso è possibile, e il programma lo dice.
6. La riga di saluto conta anche i contratti («3 contratti con un termine vicino»).
7. Se la lettura dei contratti fallisce, il riquadro mostra l'errore e «Riprova»; il resto della pagina funziona.

Nessuna rotta nuova e nessuna tabella nuova: `GET /api/fm/{pid}/contracts` restituisce in più `alert` per contratto e il riepilogo `alerts`.
Codice: `ContractDeadline.Stage` in `ContractService.cs`, `web/src/maintenance-model.ts`, `web/src/maintenance-ui.ts`.

## Prove eseguite sulla versione consegnata

| Prova | Esito |
|---|---|
| Compilazione C# con avvisi come errori | 0 avvisi, 0 errori |
| Controlli di contratto | 85 superati, 0 falliti, 20 saltati (2 nuovi sugli avvisi) |
| Sicurezza dell'API | 213 su 213; 108 rotte, tutte coperte |
| Utenti e quattro occhi | 29 su 29 |
| Prova funzionale completa | 96 su 96 |
| Registro federale in linea, installazione nuova | 34 su 34 |
| Prove del codice TypeScript | 21 file su 21 (nuovo: `test_contract_alerts_v049.mjs`, 20 verifiche) |
| Browser, pagina Oggi (`v49`) | 16 su 16, telefono 390 px compreso |

I 2 controlli nuovi: soglie esatte ai confini (91/90, 31/30, 8/7, 0, date passate) e un contratto annuale seguito giorno per giorno
per due anni (nessun avviso → 90 → 30 → 7 → nessun avviso dopo il rinnovo); conteggi per soglia, per edificio e per portafoglio.

Non rieseguita: la prova nel browser della v0.4.8 sulla scheda dell'edificio, perché richiede una banca dati senza contratti.
Il codice di quella scheda (`operations-ui.ts`) non è cambiato.

## Limiti

- L'avviso compare solo aprendo «Oggi»: **nessuna e-mail, nessuna notifica**.
- Le soglie sono fisse (90, 30, 7 giorni) e uguali per tutti i contratti.
- Per il rinnovo tacito i giorni sono contati fino al giorno in cui la disdetta deve arrivare; il giorno per spedire è 7 giorni prima.
- Passato il termine di un rinnovo tacito, l'avviso sparisce e il calcolo passa al periodo successivo: il programma non registra che il contratto si è rinnovato.
- Oltre 12 avvisi il riquadro mostra i primi 12 e il numero dei restanti; lo scadenzario completo non c'è ancora.
- Un avviso non si può segnare come «visto» o «deciso».
- Calcolo indicativo, non parere legale. Non verificato: Windows; contratti reali.

## Correzione al rapporto v0.4.8

I tipi di contratto sono cinque: servizio, utenza, locazione, assicurazione, altro (non «manutenzione» e «fornitura»).
