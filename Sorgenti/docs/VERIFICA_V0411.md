# Verifica v0.4.11 — Correzione: un solo portafoglio per mappa e gestionale

Data: 25.11.2026. Ambiente: Linux x64, .NET 10. **Il pacchetto Windows non è mai stato avviato.**
Corregge il difetto 1 (grave) del beta test della v0.4.10. Gli altri nove difetti restano aperti.

## Il difetto

Con due o più portafogli, le finestre aperte dal gestionale («Nuova fattura», «Verifica», «Respingi», decisione sul contratto)
usavano il portafoglio scelto sulla mappa e non quello a schermo nel gestionale. Presente dalla v0.4.6.

## Che cosa è cambiato

1. **Le finestre usano il portafoglio a schermo**: quello del gestionale quando il gestionale è aperto, quello della mappa altrimenti. Vale anche per l'elenco degli edifici proposti nella fattura.
2. **La mappa segue il gestionale**: cambiando portafoglio nel gestionale cambia anche sulla mappa. Il contrario valeva già. I due non mostrano più portafogli diversi.
3. **Il portafoglio è scritto in testa a ogni finestra**: «Portafoglio: …» in Nuova fattura, Respingi e nella decisione.
4. **Senza portafoglio**: «Verifica» e la decisione dicono «Scegliere prima un portafoglio»; prima non facevano nulla.

Solo codice dell'interfaccia: `web/src/main.ts` (`activePortfolio`, `activeBuildings`, `followWorkspacePortfolio`), `maintenance-ui.ts`, `invoice-ui.ts`, `contract-ui.ts`.
Il programma del server, le rotte e la banca dati non cambiano: l'eseguibile è lo stesso codice della v0.4.10.

## Prove eseguite

| Prova | Esito |
|---|---|
| Browser, due portafogli (`v411`): i casi del beta test e la sincronizzazione | 17 su 17 |
| Giro delle pagine con l'amministratore di due portafogli e l'utente di sola lettura | 80 visite, nessun errore |
| Browser, un portafoglio: avvisi (`v49`), decisioni (`v410`), fatture (`v46`, `v47`) | tutte superate, rieseguite |
| Controlli di contratto | 86 superati, 0 falliti, 20 saltati |
| Prove del codice TypeScript | 22 file su 22 |
| Controllo dei tipi e compilazione dell'interfaccia | senza errori |

Non rieseguite, perché il codice del server non è cambiato: sicurezza dell'API (213), utenti (29), prova funzionale (96), registro in linea (34).

Un errore mio corretto durante il lavoro: la prima versione faceva seguire la mappa ma, così facendo, azzerava il gestionale.
La prova a due portafogli lo ha mostrato subito; l'esito qui sopra è della versione corretta.

## Limiti

- Restano due menu «Portafoglio» (mappa e gestionale), ora sempre allineati. Il selettore unico della proposta di design non è fatto.
- Cambiando portafoglio nel gestionale, sulla mappa si chiude la scheda dell'edificio aperta.
- Non verificato: Windows; più di due portafogli; due schede del browser aperte insieme sullo stesso utente.
- Aperti dal beta test: difetti da 2 a 10.
