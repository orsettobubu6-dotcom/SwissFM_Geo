# SwissFM Geo v0.4.7 — Fattura: ricerca dell'edificio, proposte, doppioni, più edifici

Eseguita il 25.11.2026 su Linux x64 (.NET SDK 10, Chrome). Completa l'elenco «inserire la fattura da ovunque / verificare senza fatica / meno digitazione / fatture su più edifici», **tranne la lettura del codice QR**, lasciata fuori per scelta. Nessun aggiornamento della banca dati richiesto.

## Che cosa è nuovo nella finestra «Nuova fattura»

| Punto dell'elenco | Che cosa fa ora |
|---|---|
| Campo edificio con ricerca | Si scrive nome, indirizzo, Comune o EGID (anche più parole, senza badare a maiuscole e accenti). Invio sceglie il primo risultato. |
| Recenti in cima | Senza testo, gli edifici delle ultime fatture registrate dall'utente sono in cima, segnati «recente»; poi gli altri in ordine alfabetico. |
| Proposta dall'ultima fattura del fornitore | Scelto un fornitore già usato, **edificio e servizio** della sua ultima fattura sono proposti nei campi ancora vuoti; la finestra lo dice e indica la data. Una fattura ripartita su più edifici propone il servizio ma nessun edificio. |
| Avviso di doppione mentre si scrive | **Stesso fornitore e stesso numero**: avviso rosso con data, importo, edificio e stato della fattura esistente. **Stesso fornitore e stesso importo entro 10 giorni**: avviso giallo «possibile doppione», che non blocca. Le fatture respinte non contano. |
| Più edifici con una spunta | Si spuntano più edifici; compare il riparto: **parti uguali**, **per superficie** (superficie lorda registrata) o **a mano**. Gli importi e la frase del totale si aggiornano mentre si scrive. |

## Regole del riparto

- Gli importi sono calcolati in centesimi e **la somma è sempre l'importo della fattura**: i centesimi che avanzano vanno ai primi edifici (parti uguali) o a chi ha il resto maggiore (superficie).
- **Per superficie** è disponibile solo se ogni edificio scelto ha una superficie lorda registrata; altrimenti l'opzione è disattivata e la finestra dice quale edificio manca. Nessuna superficie è stimata.
- **A mano**: scrivendo un importo si passa a questa modalità. La frase dice quanto manca o quanto è di troppo; finché non torna, la fattura non si salva.
- Il metodo usato è scritto con ogni attribuzione (`EQUAL_SHARES`, `BY_GROSS_FLOOR_AREA`, `MANUAL_SPLIT`).
- In Costi una fattura ripartita compare una volta per edificio; «Verifica» conferma tutte le parti insieme.

## Riservatezza

Fornitori, edifici recenti e avvisi di doppione vengono solo dal portafoglio dell'utente. Chi è in un altro portafoglio non scopre, tramite l'avviso, che una fattura esiste (verificato).

## Prove

| Prova | Esito |
|---|---|
| `dotnet build -warnaserror` | 0 errori, 0 avvisi |
| Controlli di contratto | **78 superati**, 0 falliti, 20 saltati (GeoPackage). Nuovi: proposte dall'ultima fattura, edifici recenti, avviso di doppione (16 casi) |
| Modello della finestra (`tools/test_invoice_model_v047.mjs`) | **65 su 65**: importi scritti all'italiana, parti uguali e per superficie che tornano al centesimo, ricerca, frasi del totale |
| Modelli dell'interfaccia | 20 su 20 |
| Sicurezza dell'API (106 rotte) | **213 su 213**; 3 controlli nuovi sull'avviso di doppione |
| Browser, flusso nuovo | **27 su 27**: ricerca (5 modi), recenti, proposte, doppione esatto e possibile, tre riparti, riparto che non torna, salvataggio su tre edifici, verifica di una fattura ripartita, telefono |
| Browser, flusso della v0.4.6 | 30 su 30 con il nuovo campo edificio (nel rapporto della v0.4.6 avevo scritto 31: erano 30) |
| Prove funzionali · utenti · SQL | 96 su 96 · 29 su 29 · 23 / 16 / OK |

## Non fatto o limiti

- **Codice QR della QR-fattura**: non fatto, per scelta.
- **Edificio già compilato arrivando da un contratto**: non fatto. I contratti si trovano solo nella scheda dell'edificio sulla mappa, da cui l'edificio è già proposto. Il contratto propone il fornitore.
- **Pulsante «+»**: non esiste in questa versione; c'è «Nuova fattura» nell'intestazione di ogni pagina.
- Il riparto è per **una riga**: una fattura con servizi diversi per edificio va ancora registrata in più fatture o via API.
- «Recenti» sono gli edifici delle ultime fatture **registrate dall'utente**, al massimo 5; non contano gli edifici solo visitati.
- La proposta dal fornitore non sovrascrive mai un campo già compilato.
- **Windows**: eseguibile compilato, mai avviato.
