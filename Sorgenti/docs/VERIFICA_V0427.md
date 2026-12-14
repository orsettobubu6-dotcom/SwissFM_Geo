# Verifica v0.4.27 — Rifinitura di interfaccia e movimenti (skill di Emil Kowalski)

Data: 29.11.2026. Ambiente: Linux x64, .NET 10. **Il pacchetto Windows non è mai stato avviato.**

Richiesta: usare `emilkowalski/skills` su SwissFM. Tre letture senza contesto dell'interfaccia: animazioni (39 movimenti, 9 piani), critica del disegno (10 punti più due debiti di regola), prove di rottura (19 casi). Rapporti in `.scratch/emil/`.

## Che cosa cambia
- **Movimenti**: una sola durata per la camera della mappa (350 ms); con «riduci movimento» del sistema la camera salta. Tolto il lampeggio a intervallo dell'evidenziazione; riquadrature dovute al layout senza volo; un solo volo dopo il salvataggio di una posizione; card di Oggi ferme all'apertura; spostamento di una card 300 ms solo con anello; «riduci movimento» anche su pseudo-elementi e chevron.
- **Disegno**: Oggi più compatto (schede vuote in una riga, in fondo); tessere dei numeri neutre, colore solo dove serve; card con anello d'ombra; superfici della mappa nel tema scuro; il numero di un simbolo in capsula bianca (contrasto 15,4:1); aree di tocco di 44 px; pressione dei pulsanti `scale(.97)`; intestazione Costi su una riga, «Fattura per l'edificio».
- **Robustezza**: importi con i centesimi solo quando ci sono (CHF 0.05 non diventa più CHF 0); plurali corretti («1 voce», «1 edificio», «1 intervento nel portafoglio»); niente «1 di 25» quando tutto sta in una pagina; titoli troncati con il testo completo al passaggio; etichetta del grafico mensile non più tagliata; sul telefono campi a 16 px, righe di filtri con bordo sfumato, legenda «Dettagli» senza sovrapposizioni; effetti `:hover` solo con mouse; `100dvh` e aree sicure dell'iPhone.

## Correzioni dopo l'unione
- Il conteggio degli interventi senza filtro aveva perso la parola «portafoglio» (regola della v0.4.20): ripristinata, anche per l'edificio.
- La prova del simbolo «99+ dentro il triangolo» descriveva il disegno precedente: sostituita da «capsula fuori dalla forma e non tagliata dal bordo».

## Non fatto (aperto)
- Telefono: navigazione a 5 voci più «Altro» (F1/E2); piani animazione 008/009; punti 11–17 delle prove di rottura (allineamento righe, distintivo «99+» sulla mappa, segnaposto).

## Prove

| Prova | Esito |
|---|---|
| Compilazione Release (avvisi bloccanti), tipi TypeScript | pulita |
| Controlli di contratto | 178 superati, 0 falliti (20 saltati: Internet o Windows) |
| Prove dei modelli | 35 file su 35 (nuova: formati, plurali, conteggi) |
| Sicurezza dell'API · Utenti | 236 · 29 superati |
| Browser, prova d'insieme della mappa | 231 ok, 0 FAIL |
| Browser, correzioni · ultimi ritocchi · simboli e mappa | 143 · 66 · 80 ok, 0 FAIL |
| Funzionali | 96 superati, 0 falliti (binario Linux pubblicato) |
| Pacchetto: ricostruzione dai sorgenti dello zip | manifest verificato, compilazione Release senza avvisi, 178 controlli e 35 prove dei modelli ripassati, web compilato |
