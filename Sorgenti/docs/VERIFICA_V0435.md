# Verifica v0.4.35 — Raccoglitore dei sensori, «Uso semplice»

Data: 02.12.2026. Base: i sorgenti v0.4.34 CORRETTI ricevuti dal proprietario il 02.12.2026 (`docs/VERIFICA_V0434.md`, «Integrazione del 02.12.2026»), non la v0.4.34 consegnata prima. SwissFM Geo non cambia e resta alla v0.4.34.

**Mai avviato su Windows. Confronto mai provato con un file prodotto da CityEnergyAnalyst. Nessun sensore vero, nessun Mosquitto.**

## Che cosa cambia (disegno `docs/designs/analisi-telemetria.md`, sezioni 16 e 17)

1. Sensori e punto di raccolta si impostano dalla pagina, con «Prova il collegamento» e «Prova» dell'indirizzo. Solo da questo computer.
2. Primo avvio senza `sensori.json`: il programma parte, apre il browser, la pagina guida i «Primi passi».
3. Avvio automatico su Windows: `Avvio_automatico_SI.cmd` e `Avvio_automatico_NO.cmd`.

Dettagli, protezioni delle scritture e limiti: `docs/RACCOGLITORE_V0431.md`, «v0.4.35 · Uso semplice».

## Misura

Dal primo avvio alla prima lettura visibile in «Adesso»: **9 azioni** (5 Invio, 4 campi riempiti), solo da tastiera, senza ricaricare la pagina, senza toccare file. Con la porta 1883 già proposta: 8. Nella v0.4.34 servivano un file JSON scritto a mano, `--controlla` e un riavvio.

## Esiti (Linux, 02.12.2026, rieseguiti dopo l'ultima modifica)

| Prova | Esito |
|---|---|
| Compilazione Release, `-warnaserror` | 0 avvisi, 0 errori |
| ContractChecks | 291 superati, 0 falliti, 20 saltati |
| `tools/test_uso_v0435.py` | 133 su 133 |
| `tools/test_correzioni_v0434.py` | 74 su 74 (4 corse di fila dopo la correzione qui sotto) |
| `tools/test_analisi_v0433.py` | 204 su 204 |
| `tools/test_analisi_v0432.py` | 134 su 134 |
| `tools/test_raccoglitore_v0431.py` | 111 su 111 |
| `tools/browser_raccoglitore_v0434.mjs` | 32 ok |
| `tools/browser_uso_v0435.mjs` | 93 ok |
| `tools/test_insieme_v0431.py` | 33 su 33 |
| `tools/test_live_mqtt_v0430.py` | 39 su 39 |
| `tools/test_collector_pull_v0431.py` | 48 su 49: vedi rilievo 1 |

## Due rilievi sui sorgenti corretti (non nascosti)

1. **`test_collector_pull_v0431.py`, «più pagine di seguito, subito».** La prova chiede la terza pagina entro 15 s. Su questa macchina (2 processori, carico basso) arriva a 15,4–17,7 s: sui sorgenti corretti intatti, su questa versione e anche sulla v0.4.34 consegnata prima. SwissFM Geo scrive qui circa 8 ms per lettura. La soglia NON è stata toccata: è un limite di velocità della macchina di prova o un rilievo sulle prestazioni dell'ingestione, da decidere dal proprietario.
2. **`test_correzioni_v0434.py`, «copertura CO2-A».** Falliva circa 1 corsa su 4: l'analisi taglia il periodo al secondo intero di «adesso», e la prova chiedeva la copertura 0,8 s dopo la lettura. Attesa portata a 1,6 s nella prova. Il programma non è cambiato: una lettura arrivata nel secondo in corso entra nei conti dal secondo dopo.

## Non provato

Windows (i tre `.cmd`, il collegamento in `shell:startup`, l'eseguibile, l'apertura del browser); macOS; browser diversi da Chrome; lettore di schermo vero; TLS; Mosquitto; «utente o password rifiutati» con un punto di raccolta vero.

## Ancora aperto dal proprietario

Conferma delle regole 15.1 (ora incerta, finestra di 30 s) e 15.2 (rifiutate a raffica); un file orario vero di CityEnergyAnalyst; una prova su Windows.
