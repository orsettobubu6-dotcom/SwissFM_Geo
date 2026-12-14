# Verifica v0.4.24 — Formato dei numeri: una primitiva sola, regole fisse

Data: 29.11.2026. Ambiente: Linux x64, .NET 10. **Il pacchetto Windows non è mai stato avviato.**

Ticket 11, disegno `docs/designs/formato-numeri.md` (inventario di circa 30 punti, revisione EGM con zoom out e dettagli del codice, disegno riscritto), realizzato su richiesta del responsabile del prodotto.

## Che cosa cambia a schermo
- Separatore delle migliaia `’` anche a quattro cifre (energia, telemetria, soglie degli allarmi, dossier, superfici, misura: prima `1493`), punto decimale (distanze `3.2 km`, percentuali del budget `76.5%`, asse dei grafici `2.5 mio`: prima con la virgola), segno meno `−`; testi del server con `’` e `−` (prima apostrofo dritto e `-`).
- Esportazioni (CSV, GeoJSON, appunti) e campi di inserimento invariati: numeri semplici.

## Nel codice
- Web: `ui-format.ts` con `swissNumber`, `swissMax`, `swissInt`, `fromRappen`, un solo `chf` (franchi). Tolte sei implementazioni CHF, dieci copie dell'espressione delle migliaia, tutti i `toLocaleString`/`Intl.NumberFormat` numerici, `formatSwissChf`. Ogni importo in rappen passa da `fromRappen`.
- Server: `SwissFormat.Integer/Chf/Measure` con `’` e `−`.
- `tools/format-cases.json`: tabella di casi letta dalla prova del web e dal controllo di contratto del server.

## Revisione del codice
- Unità degli importi: ogni chiamata a `chf` tracciata fino al campo del server e confrontata con il codice precedente: **nessuno scambio rappen/franchi**.
- Corretti subito: tre percentuali e l'asse dei grafici che scrivevano ancora la virgola. Annotati nel disegno: arrotondamento con `toFixed` (al più un'unità sull'ultima cifra in casi limite), numeri con zeri iniziali nelle frasi.

## Prove

| Prova | Esito |
|---|---|
| Compilazione `-warnaserror`, tipi TypeScript | pulita |
| Controlli di contratto | 151 superati, 0 falliti (20 saltati: Internet o Windows) |
| Prove dei modelli | 33 file su 33 (nuova: formati, 84 controlli) |
| Sicurezza dell'API · Utenti | 218 · 29 superati |
| Funzionali | 96 superati, 0 falliti (binario Linux pubblicato) |
| Browser: correzioni · insieme · telefono e posizione · disposizione | 143 · 231 · 66 · 25, tutti superati |
| Browser, versioni precedenti | v412, v413, v411, v4111, bt10 superate; v417 (1) e v418 (2) attese cambiate di proposito nella v0.4.19; v49, v410, v46, v47 falliscono **identiche sulla v0.4.21**: le loro banche dati hanno date fisse e i termini sono usciti dalle finestre del calendario (prove da rifare, non difetti di questa versione) |
| Pacchetto: ricostruzione dai sorgenti dello zip | manifest verificato, compilazione senza avvisi, 151 controlli e 33 prove dei modelli ripassati, web compilato |
