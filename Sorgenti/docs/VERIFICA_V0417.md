# Verifica v0.4.17 — Controlli sui dati inseriti

> **Correzione (v0.4.19):** questa nota diceva che il controllo dei testi non si aggira. Era falso: un corpo con BOM o in UTF-16, e il metodo scritto in minuscolo, lo saltavano. Chiuso con la v0.4.19 (`VERIFICA_V0419.md`).

Data: 26.11.2026. Ambiente: Linux x64, .NET 10. **Il pacchetto Windows non è mai stato avviato.**
Chiude i difetti 6, 7, 8 e 9 del beta test completo della v0.4.11.1 e i difetti 7 e 10 del beta test della v0.4.10.

## Cosa cambia

| Difetto | Prima | Ora |
|---|---|---|
| 9 · Caratteri di controllo | Un byte nullo o un a capo erano accettati in 55 campi | Rifiutati ovunque: «Carattere non ammesso nel campo «titolo»: togliere a capo, tabulazioni e caratteri di controllo.» |
| 8 · Testi senza limite | 10’000 caratteri accettati in 9 campi (produttore, modello, matricola, posizione, norma, numero d'impresa, contatto, livello di servizio) | Al massimo 240 caratteri in quei campi; 4’000 in qualunque testo che non abbia un limite proprio |
| 7 · Date lontanissime | Scadenze, periodi e inizi nell'anno 9999 accettati | Al massimo 30 anni da oggi; la fine di un contratto 100. «Data troppo lontana: scadenza (al massimo il 26.11.2056).» |
| 6 · Metodo di riparto | «PIZZA» accettato e salvato | Solo i cinque metodi previsti: diretto (due nomi), parti uguali, per superficie, manuale |
| Contratto con scadenza 31.12.9999 | Accettato | Rifiutato; un contratto fino al 2110 resta possibile |
| Data di spedizione della disdetta | Una spedizione del 2020 era accettata per il termine del 2026 | Rifiutata: «Data di spedizione troppo vecchia per il termine del 31.12.2026: al più presto il 01.12.2025.» |

## Come funziona

**Un solo controllo per tutti i testi.** Ogni richiesta di scrittura passa da un punto solo prima di arrivare alla sua regola: lì ogni testo, a qualunque livello della richiesta, viene controllato. Prima ogni campo andava protetto uno per uno, e 55 erano rimasti scoperti. Un campo aggiunto domani è protetto senza fare nulla.

- Rifiutati: caratteri di controllo, a capo e tabulazioni nei campi su una riga, e i caratteri che invertono il verso di lettura (fanno leggere un nome diverso da quello salvato).
- Ammessi: accenti, virgolette, apostrofi, emoji, altri alfabeti.
- A capo e tabulazioni restano ammessi in descrizione e note.
- L'allegato è escluso dal limite di lunghezza, non dal controllo dei caratteri.
- L'accesso è escluso: una password non è un testo da ripulire.
- Il controllo non si aggira dichiarando un altro tipo di contenuto.

**Date.** Una data futura arriva al massimo a 30 anni da oggi; la fine di un contratto a 100, perché una locazione può durare decenni. Lo stesso vale per gli anni: un budget per il 2199 è rifiutato. Nell'interfaccia i campi data hanno lo stesso limite, così il browser ferma l'anno sbagliato prima che la richiesta parta.

**Data di spedizione.** Una disdetta spedita un certo giorno vale per il primo termine il cui ultimo giorno utile non è ancora passato. Quindi la spedizione per un termine è successiva all'ultimo giorno utile del termine precedente: tutto ciò che è più vecchio è un errore di battitura. Un contratto con dieci anni di preavviso si disdice oggi per il 2036 senza problemi (provato).

## Prove eseguite sulla versione consegnata

| Prova | Esito |
|---|---|
| Compilazione C# con avvisi come errori | 0 avvisi, 0 errori |
| Controllo dei tipi TypeScript e compilazione dell'interfaccia | senza errori |
| Controlli di contratto | 96 superati, 0 falliti, 20 saltati (3 nuovi) |
| Sicurezza delle rotte | 213 su 213, 113 rotte |
| Utenti e doppio controllo | 29 su 29 |
| Funzionale | 96 su 96 |
| Registro federale in linea | 34 su 34 |
| Modelli dell'interfaccia | 24 file su 24 |
| Regole via HTTP sul programma avviato (nuova) | 28 su 28 |
| Browser, controlli sui dati (nuova) | 8 su 8 |
| Browser, elenchi (v0.4.16) e catena dei 27 moduli | 29 su 29; 27 inviati, 26 riusciti (il 27° è rifiutato apposta) |
| Browser, liste e scadenzario (v0.4.15) | 13 su 13, 14 su 14 |
| Browser, messaggi (v0.4.14) | 10 su 10 |
| Browser, due portafogli, letture, regola contratti | 17, 11, 16 e 8: tutte superate |
| Browser, promemoria, decisione, fatture | tutte superate |
| Browser, giro delle pagine | 80 pagine, nessun errore |

### La stessa prova che aveva trovato i difetti

Ho rieseguito la prova del beta test che modifica un campo alla volta in tutte le scritture: 5’048 richieste.

| Modifica | Accettate prima | Accettate ora |
|---|---|---|
| Byte nullo | 55 campi | 0 su 165 |
| 10’000 caratteri | 9 campi | 0 su 165 |
| Anno 9999 | diverse | 0 su 28 |
| Carattere che inverte la lettura | 55 | 0 su 165 |
| A capo | — | 5 su 165, tutte in descrizione o note |
| Errori interni (500) | 0 | 0 |

## Limiti

- Windows mai avviato.
- **I dati già salvati non vengono toccati.** Una data nel 9999 o un testo con caratteri di controllo registrati con una versione precedente restano come sono; il programma li mostra e non li corregge.
- Un testo con codice HTML è accettato come testo: l'interfaccia lo mostra così com'è, senza interpretarlo. Non è cambiato.
- Il limite di 30 anni ferma 9999, 3026 e 2206. Non ferma un anno sbagliato di poco, per esempio 2062 al posto di 2026.
- A capo ammesso anche nelle note, che nell'interfaccia sono campi su una riga.
- La prova via HTTP e la prova che modifica un campo alla volta non sono nel pacchetto: dipendono dal mio ambiente di prova. Nel pacchetto ci sono i controlli di contratto, che provano le stesse regole senza il server.
- Chi usa l'API da un proprio programma: un testo con a capo in un campo su una riga, o una data oltre il limite, ora riceve 400.
