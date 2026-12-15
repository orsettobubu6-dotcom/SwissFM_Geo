# B01–B02 · Prima corsa su Windows · R0 REV7

**Prova di sviluppo, non evidenza di gate.** Runner GitHub `windows-2022`, flusso `.github/workflows/windows-rev7.yml`, run `49527845666` del 2026-12-15, commit `9e9e6c4`. SDK .NET 10.0.405 (il kit fissa 10.0.100 con `rollForward`).

Impronta dei sorgenti calcolata su Windows: `aa5745a4a1babe9ea08c37dfda13950673aa3199f9e56b7236cc23789831d660`, identica a Linux.

| Passo | Esito |
|---|---|
| Collector: build `-warnaserror`, file unico win-x64, prova di avvio | PASS |
| Geo: interfaccia web, restore, dipendenza SQLite nativa, build `-warnaserror` | PASS |
| Geo: controlli di contratto | **FAIL** · 518 superati, 6 falliti, 21 saltati (Linux: 524 / 0 / 21) |
| ExperimentalChecks (ricevute MQTT REV6–REV7 incluse) | PASS · 159 superati, 0 falliti (corretto il 15.12.2026: il 173 scritto prima sommava per errore le 14 prove di avvio del passo successivo) |
| Geo: file unico win-x64 e prova di avvio | PASS |

## I 6 controlli di contratto falliti su Windows

| Controllo | Errore | Lettura |
|---|---|---|
| FM 0.3.6 `display_name` | `IOException`: file SQLite in uso da un altro processo | Windows non lascia cancellare un file aperto |
| v0.4.43 SP-5 blocco sull'archivio | `IOException`: `sensori.sqlite` in uso | idem |
| v0.4.43 SP-6 destinazioni rifiutate | `IOException`: `sensori.sqlite` in uso | idem |
| v0.4.43.1 DB-006 lettore fermo in modo DELETE | ripristino rifiutato: «Access to the path is denied» | comportamento del prodotto diverso da Linux; archivio rimesso com'era |
| v0.4.43 N-7 pulizia `.ripristino-…` | tolto `sensori.sqlite.ripristino-AAAA…` che doveva restare | ipotesi: confronto dei nomi senza maiuscole/minuscole |
| v0.4.35 unione della configurazione | il blocco «ascolto» non è uguale carattere per carattere | ipotesi: fine riga |

Le ultime due letture sono ipotesi non verificate. Nessun controllo fallito riguarda il percorso MQTT. Non esiste una corsa Windows della REV5 con cui confrontare.

## Note sul flusso

- Il repository usa oggetti Git SHA-256: `actions/checkout` v4.2.2 non lo scarica e SourceLink rifiuta l'ID del commit. Il flusso scarica con git puro e compila senza `.git`, come il kit consegnato. I flussi del kit sotto `Sorgenti/.github/` hanno lo stesso problema e non sono stati modificati.
- Non eseguiti su Windows: suite Python, browser, installatore NSIS, Mosquitto, GeoPackage.

Log completo del job Geo: `QA/windows_rev7_ci/geo_windows_run49527845666.log`.
