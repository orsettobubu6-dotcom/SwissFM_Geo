# Rapporto regressione visiva - v0.4.43.3 (fase G/J) e v0.4.43.2 (fase L)

## 0.4.43.3: che cosa e' cambiato nelle immagini (e che cosa no)
`tools/browser_visiva_v04432.mjs` e' lo stesso (nome invariato), con **una** modifica: la regione `.freschezza-frase` (la frase «Muto da … · Ultima lettura 250 giorni fa.» sotto lo stato di un sensore) e' ora **mascherata**. Motivo: la frase la scrive il programma con l'orologio VERO (non fissabile dalla pagina) e **cambia ogni giorno**; il riferimento del 07.12 mostrava «250 giorni fa» e l'8.12 la stessa immagine diceva «251 giorni fa»: i due riferimenti `elenco_struttura_largo_*` fallivano per un difetto del riferimento, non del disegno (le due `_stretto_*`, con la frase su un'altra riga e un blocco peggiore piu' piccolo, restavano sotto tolleranza). La frase e' un'altra regione dipendente dall'orologio, come quelle gia' mascherate; il testo della struttura dell'elenco resta confrontato.

**Immagini rigenerate (4 PNG e i loro 4 `.maschere.json`), solo con questo motivo:**
| immagine | motivo |
|---|---|
| `elenco_struttura_largo_chiaro.png` e `.maschere.json` | frase «giorni fa» ora mascherata (+1 regione); in piu' il numero di versione 0.4.43.3 |
| `elenco_struttura_largo_scuro.png` e `.maschere.json` | idem |
| `elenco_struttura_stretto_chiaro.png` e `.maschere.json` | idem |
| `elenco_struttura_stretto_scuro.png` e `.maschere.json` | idem |

**Le altre 8 immagini** (`verdetto_*`, `impostazioni_*`) **non sono state toccate** (stessi byte della 0.4.43.2) e restano uguali al riferimento entro la tolleranza dichiarata: l'unica differenza e' il numero di versione nell'intestazione («Versione 0.4.43.3», 50-52 pixel = 0,006-0,026 % dell'immagine, 4-5 % del blocco peggiore, sotto lo 0,20 % e lo 8 %). Il nuovo stato della vista Impostazioni (`data-stato`, la riga `#imp-vista`, vuota quando non c'e' nulla da dire) non cambia nessun pixel delle immagini `impostazioni_*`, che sono prese a vista caricata e pronta. Nessuna immagine del *caricamento* (campi fermi, `aria-busy`) e' stata aggiunta: il comportamento e' provato da `browser_impostazioni_v04433.mjs` con lo stato e gli attributi, non con pixel.

**Esito:** `browser_visiva_v04432.mjs` tre esecuzioni di seguito, 42 controlli, 0 falliti ciascuna (VIS-009 cerca la riga `# Qualificazione copertura (classi di copertura v1)`: la 0.4.43.3 la lascia identica e aggiunge solo la riga `# Regola di qualificazione`; nessuna asserzione e' stata cambiata).

---
# Rapporto regressione visiva - v0.4.43.2 (fase L, storia)

**Che cosa e' questo rapporto, in una riga: i riferimenti sono una BASE per le regressioni FUTURE, non una prova che il disegno di oggi sia giusto.** Sono stati prodotti dal programma stesso, il 07.12.2026, sulla stessa macchina che poi li confronta, e dicono soltanto «e' cambiato rispetto a oggi». Non e' stato confrontato nessun disegno approvato, nessun altro browser, nessun altro sistema operativo, nessuno schermo vero.

## Comando
```
SWISSFM_PUPPETEER=/tmp/browser0430/node_modules/puppeteer-core node tools/browser_visiva_v04432.mjs            # confronta (porte 18766 e 18886)
SWISSFM_PUPPETEER=... node tools/browser_visiva_v04432.mjs --aggiorna                                          # riscrive i riferimenti (solo per un cambiamento voluto, da dichiarare)
```
Senza `--aggiorna` un riferimento mancante e' un FAIL. Le immagini sono in `tests/riferimenti_visivi/` (24 file: 12 PNG e 12 `.maschere.json` con l'impronta SHA-256 e il numero di regioni mascherate), 1,2 MB in tutto.

## Che cosa si confronta
12 immagini: tre viste (Misure contro modello su un periodo fisso, Impostazioni, struttura dell'elenco dei sensori) x 1280x800 e 390x844 x tema chiaro e scuro. Sono schermate del VIEWPORT (non della pagina intera), a scala 1.
- **Orologio:** nella pagina la `Date` e' fissata al 02.04.2026 10:00 UTC (poi avanza di quanto passa); fuso Europe/Zurich, lingua it-CH, animazioni spente (`prefers-reduced-motion`), colore sRGB forzato, antialiasing LCD spento.
- **Il programma ha pero' il suo orologio VERO:** quello non si puo' fissare dalla pagina. Le regioni che ne dipendono sono **mascherate** (e restano nell'immagine, ma non contano nel confronto): il collegamento, la riga di riepilogo, «Aggiornato alle…», lo stato delle impostazioni, gli avvisi e gli elementi `<time>`. **Dalla correzione dopo l'audit (G-14) il modulo delle impostazioni (`#imp-corpo`) e la tabella (`#tabella`) NON sono piu' mascherati**: i dati della prova sono fissi (archivio di date fisse, orologio della pagina fissato), il modulo non mostra percorsi ne' versioni, e l'ultima lettura della tabella e' calcolata dall'orologio fissato della pagina. Le regioni mascherate sono 4 o 5 per immagine.
- **Dati fissi:** archivio di date fisse (01.01 - 31.03.2026, un buco dal 10 al 13.02), cosi' il verdetto «Personalizzato» e' sempre lo stesso.
- **Pagina ferma:** prima di ogni immagine si aspettano due schermate uguali di seguito (fino a 12 tentativi).
- **Confronto in puro JavaScript:** decodifica PNG a 8 bit (non interlacciato) con `node:zlib`, nessuna libreria di immagini, nessuna dipendenza nuova. L'autoprova del confronto (6 controlli: uguali, un pixel, un quadrato 60x60, maschera, dimensione, codifica/decodifica) gira a ogni esecuzione.

## Tolleranza dichiarata
Un pixel e' «diverso» se un canale (R, G, B, A) differisce di piu' di 16/255. L'immagine e' «uguale» se i pixel diversi fuori dalle maschere sono al massimo lo **0,20 %** e in nessun blocco 32x32 oltre l'**8 %**. Una dimensione diversa e' sempre una differenza. Alla prima esecuzione di confronto (due volte di fila): 0 pixel diversi su 12 immagini.

## Prova che un cambio di CSS viene visto (correzione dopo l'audit, G-14)
Prima: con `#imp-corpo` e `#tabella` mascherati, i campi del modulo magenta con bordo rosso di 4 px e altezza di 64 px davano **0 pixel diversi** in tutte le 4 immagini `impostazioni_*`: le immagini provavano solo la cornice. Ora, in una COPIA temporanea dell'albero (non nell'albero consegnato), con quella stessa regola CSS e un colore verde per `#tabella th, #tabella td`, ricompilata (`dotnet build -c Release`) e confrontata con i riferimenti inalterati: **6 immagini su 12 diventano FAIL** (`impostazioni_largo_chiaro` 8,32 % di pixel diversi, `impostazioni_largo_scuro` 8,33 %, e le quattro `elenco_struttura_*` fra 0,61 % e 0,78 %, tutte oltre la soglia dello 0,20 %); le sei viste del verdetto e le due `impostazioni_stretto_*` restano uguali (nel formato stretto la prima schermata non mostra il modulo). Sull'albero consegnato: **0 pixel diversi su 12 immagini in tre esecuzioni pulite**. **Riferimenti rigenerati: nessuno** (i 12 PNG e i 12 `.maschere.json` sono quelli di prima: restringendo le maschere non e' cambiato nemmeno un pixel).

## Che cosa NON e' coperto
- **Grafici nel tempo e elenco dei sensori con dati di oggi:** non hanno un'immagine intera (i dati dipendono dall'ora del programma); si guardano con i controlli funzionali (A) e dell'elenco si confronta la sola struttura (la tabella non e' mascherata, salvo la frase «Ultima lettura n giorni fa» dalla 0.4.43.3: contano righe, colonne, caratteri e colori). Un grafico che cambiasse aspetto non sarebbe rilevato da un'immagine.
- Un colore, un carattere o un allineamento cambiato **dentro** una regione mascherata (ora solo i testi che dipendono dall'orologio del programma). **`impostazioni_*` ed `elenco_struttura_*` provano l'aspetto della prima schermata, non il contenuto delle viste intere**: oltre la prima schermata (viewport) nulla e' confrontato.
- Altri caratteri, altre schede video, altri browser, altri sistemi (Windows, macOS), altre scale dello schermo, stampa.
- La regressione rispetto alla 0.4.43.1: i riferimenti nascono dalla 0.4.43.2 e **non** sono stati confrontati con una versione precedente (nessuna immagine della 0.4.43.1 esisteva). Se la 0.4.43.2 avesse un difetto di disegno, e' dentro i riferimenti.
- Contrasto, accessibilita' e uso da tastiera: sono nelle suite `browser_*` esistenti, non qui.

## Controlli funzionali (A): ID, prova, esito
| ID | Che cosa si controlla | Esito |
|---|---|---|
| VIS-001 | le sette viste esistono e si aprono (pulsante premuto, vista visibile), senza errori | PASS |
| VIS-002 | grafici nel tempo: uno per sensore, con una linea, un nome accessibile, una dimensione | PASS |
| VIS-003 | l'elenco dei sensori: nome, ultimo valore e unita' | PASS |
| VIS-004 | tabelle: intestazioni, una cella per colonna visibile | PASS |
| VIS-005 | stato del collegamento: forma (triangolo) e frase, non solo colore | PASS |
| VIS-006 | qualita' in parole («da verificare», con il motivo); nei grafici un triangolo per il valore sospetto | PASS |
| VIS-007 | buchi: la tabella della copertura dice la classe e la fascia «25-168 ore» del buco di 3 giorni | PASS |
| VIS-008 | il verdetto si calcola su un periodo fisso e mostra NMBE e CV(RMSE) | PASS |
| VIS-009 | esportazione CSV del verdetto: 200, text/csv, righe `#` del metodo e della qualificazione | PASS |
| VIS-010 | esportazione ZIP del rapporto: 200, application/zip, `PK` | PASS |
| VIS-011 | unita' accanto ai numeri (kWh, %) | PASS |
| VIS-012 | separatore decimale: il punto, ovunque nella tabella del verdetto | PASS |
| VIS-013 | ridimensionamento a 1280, 900, 390, 320 px: nessuna barra orizzontale | PASS |
| VIS-014 | nessun errore JavaScript, nessuna finestra di dialogo, nessuna richiesta fuori da questo computer | PASS |
| VIS-015 | caricamento senza dati (archivio vuoto): nessun errore, nessun «undefined», «NaN» o «null» | PASS |
| VIS-016 | le 12 immagini sono pronte e uguali ai riferimenti | PASS (42 controlli, 0 falliti, due esecuzioni) |

Limite di VIS-015: controlla l'assenza di errori e di testo rotto; non controlla la frase esatta della vista vuota.
