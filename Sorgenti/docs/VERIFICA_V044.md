# Verifica della v0.4.4

Eseguita il 21.11.2026 su Linux x64 (.NET SDK 10, Node 22, Chrome senza schermo). Le prove online hanno interrogato `api3.geo.admin.ch`.

| Controllo | Esito |
|---|---|
| `tsc --noEmit` + `vite build`, `dotnet build` | nessun errore, 0 avvisi |
| Controlli di contratto | 41 superati, 0 falliti, 20 saltati |
| Test dei modelli | 18 eseguiti, 18 superati (uno non eseguibile qui, come nelle versioni precedenti) |
| Test SQL (3 file) | superati |
| `tools/test_users_four_eyes_v0321.py` | 29 su 29 |
| `tools/test_functional_v042.py` | 96 su 96 |
| `tools/test_online_registry_v043.py`, esteso con 13 controlli sulla data d'ingresso | 34 su 34 |
| Browser: inquadratura del portafoglio, riquadro «Nel portafoglio dal», aggiunta con data scelta | 9 su 9 |
| Confronto con la v0.4.3 sulla banca dati del beta test prolungato (20 edifici, 2 720 fatture): 14 risposte di Costi, quadro, Stato, mappa, conteggi | tutte identiche |
| Righe di registro prodotte dalla prova del registro online | 9 |

## Che cosa provano i 13 controlli nuovi

Data predefinita al 1° gennaio; budget e fattura dell'anno precedente rifiutati con la frase «non era in questo portafoglio (vi è dal …)»;
un MANAGER non cambia la data; data nel futuro rifiutata; l'amministratore anticipa la data e le stesse registrazioni vengono accettate e compaiono
nella pagina Costi di quell'anno; due anni prima resta rifiutato; posticipare la data oltre costi esistenti è rifiutato e la data resta com'era.

## Limiti e cose non verificate

- **Windows**: eseguibile e file `.cmd` mai avviati su Windows.
- La regola dell'esercizio vale per budget e fatture. Non è stata estesa a investimenti, letture dei contatori e misure.
- I costi registrati con le versioni precedenti per esercizi fuori dal periodo restano nella banca dati e restano invisibili finché l'amministratore non anticipa la data d'ingresso: il programma non li cerca e non li segnala da solo.
- Un edificio uscito dal portafoglio (data di fine) non si può ancora impostare dall'interfaccia.
- La data nel campo segue il formato del browser.
- Restano validi i limiti elencati in `docs/VERIFICA_V043.md`.
