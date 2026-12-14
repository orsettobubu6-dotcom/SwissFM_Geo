# Verifica v0.4.18 — Data e ora della telemetria, apertura del browser

Data: 26.11.2026. Ambiente: Linux x64, .NET 10. **Il pacchetto Windows non è mai stato avviato.**
Chiude i difetti 16 e 18 del beta test completo della v0.4.11.1. Gli allegati (difetto 15) restano da parte, come deciso.

## 1 · Data e ora della telemetria

| | Prima | Ora |
|---|---|---|
| Nuova lettura | Campo di testo «Timestamp UTC»: bisognava scrivere `2026-11-15T08:00:00Z`, togliendo a mano una o due ore | Campo a calendario «Data e ora della lettura (ora svizzera)»: propone l'ora di adesso e non accetta un'ora futura |
| Elenchi e tabella | `2026-11-15 08:00:00 UTC` | `15.11.2026 09:00` |
| Periodo «dal … al» | Giorni UTC: una lettura delle 00:30 finiva nel giorno prima | Giorni svizzeri |
| File CSV | Solo UTC con la Z | Ora svizzera (`15.11.2026 09:00` oppure `2026-11-15 09:00`) con l'intestazione `observed_at`; UTC come prima con `observed_at_utc` |
| Campo nel pannello stretto | Largo 161 px: data e ora non si leggevano intere | Largo quanto il modulo (360 px) |

**Regola.** La banca dati continua a contenere UTC: non cambia nulla nei dati salvati né nell'API. La conversione avviene nell'interfaccia, sempre sul fuso svizzero (Europe/Zurich), lo stesso che usa già la pagina Energia. Non dipende dall'orologio del computer: provato con il browser impostato su Zurigo, Los Angeles e Tokyo, con gli stessi risultati.

**Cambio dell'ora.**
- L'ora che non esiste (dalle 02:00 alle 03:00 dell'ultima domenica di marzo) è rifiutata con una frase: «Alle 02:30 del 29.03.2026 l'ora non esiste: quella notte gli orologi passano dalle 02:00 alle 03:00.»
- L'ora che si ripete (dalle 02:00 alle 03:00 dell'ultima domenica di ottobre) vale come la prima delle due, ancora ora legale.

Convertite allo stesso modo anche due date della sezione allarmi della scheda («Segnalato» e «Possibile picco»), che mostravano UTC.

## 2 · Il browser si apre quando il programma è pronto

Prima `2_Avvia_SwissFM.cmd` apriva il browser e poi avviava il programma: la pagina poteva mostrare un errore di connessione per qualche secondo.

Ora è il programma ad aprire il browser, nel momento in cui inizia a rispondere. Il file di avvio lo chiama con `--open` e non apre più nulla da sé.

- All'avvio il programma scrive «SwissFM Geo è pronto: http://localhost:8765/» e poi apre il browser.
- Se il programma è già avviato in un'altra finestra (doppio clic ripetuto), lo dice, apre il browser su quello ed esce senza errore.
- Se la porta è occupata da un altro programma, non apre nulla e lo dice come prima.
- Se il browser non si può aprire, il programma resta avviato e scrive l'indirizzo da aprire a mano.
- Senza `--open` il programma si avvia come prima, senza aprire nulla.

Tolte anche le righe in inglese del sistema all'avvio («Now listening on…», «Application started. Press Ctrl+C…») e le trenta righe di errore tecnico che precedevano la frase «la porta 8765 è già in uso».

## Prove eseguite sulla versione consegnata

| Prova | Esito |
|---|---|
| Compilazione C# con avvisi come errori | 0 avvisi, 0 errori |
| Controllo dei tipi TypeScript e compilazione dell'interfaccia | senza errori |
| Controlli di contratto | 96 superati, 0 falliti, 20 saltati |
| Sicurezza delle rotte | 213 su 213, 113 rotte |
| Utenti e doppio controllo | 29 su 29 |
| Funzionale | 96 su 96 |
| Registro federale in linea | 34 su 34 |
| Modelli dell'interfaccia | 25 file su 25 |
| Ora svizzera ↔ UTC (nuova) | 58 controlli, ripetuti con l'orologio del computer su 4 fusi: tutti superati |
| Browser, telemetria (nuova) | 21 su 21 con il browser su Zurigo; 14 su 14 su Los Angeles e su Tokyo |
| Apertura del browser (nuova, Linux) | 12 su 12 |
| Browser, regressioni dalla v0.4.6 alla v0.4.17 | tutte superate |
| Browser, catena dei 27 moduli e giro delle 80 pagine | come prima: 26 riusciti e 1 rifiutato apposta; nessun errore |

L'ultima modifica, la larghezza del campo data e ora, tocca solo l'aspetto. Dopo di essa ho rieseguito le prove del browser della telemetria, degli elenchi e della catena dei moduli, non tutte le altre.

Nella prova di apertura un programma finto prende il posto del browser e annota, nel momento in cui viene chiamato, se SwissFM risponde: stato 200 e pagina 200. È la misura che il browser non arriva prima del programma.

## Limiti

- **Windows mai avviato, e qui conta più del solito.** L'apertura del browser su Windows usa una chiamata diversa da quella provata su Linux (l'apertura dell'indirizzo con il programma predefinito). È la via normale, ma non l'ho vista funzionare. Se non si aprisse, il programma parte lo stesso e l'indirizzo è scritto nella finestra.
- `2_Avvia_SwissFM.cmd` è riscritto e mai eseguito.
- Il campo data e ora mostra il formato della lingua del browser: in un browser in italiano «26.11.2026, 14:34», in uno in inglese «11/26/2026, 02:34 PM». Il valore è lo stesso.
- Le letture si inseriscono al minuto. Per i secondi resta il file CSV.
- Nell'ora che si ripete a ottobre non si può indicare la seconda delle due dal modulo: serve un file in UTC.
- La colonna del file si chiama `observed_at`, in inglese come le altre.
- L'API non cambia: chi la usa da un proprio programma continua a mandare UTC.
