# Sonde di guasto sulla REV10: disco pieno, blocco lungo, `totali.csv`

**Sono sonde di sviluppo, non prove di approvazione.** Dicono che cosa è stato misurato una volta, su Linux, con dati finti.

- Sorgenti provati (impronta dell'albero): `da30039a8878edfd52fafb4fcb8cb674e542bb727d747ff07a75932d5e82aad4`
- Programma: Raccoglitore 0.4.44.24, costruito in Release, **non modificato**. Modo MQTT ordinario.
- Punto di raccolta: Mosquitto 2.0.18 vero. Data della corsa: 15.12.2026. Seme: 20261215.
- Ogni lettura attesa è stata cercata una per una nell'archivio. Un numero uguale da solo non basta.

Come rifarle (da `Sorgenti/` costruito, cartella di uscita nuova e fuori dai sorgenti):

```
python3 -B QA/sonda_disco_pieno.py  --root Sorgenti --out <cartella nuova>     (serve root: monta un tmpfs)
python3 -B QA/sonda_blocco_lungo.py --root Sorgenti --out <cartella nuova>
python3 -B QA/sonda_totali_csv.py   --root Sorgenti --out <cartella nuova>
```

## 1. Disco pieno vero (`sonda_disco_pieno.py`, criterio G02-C05)

**Che cosa fa.** Mette l'archivio su un disco piccolo dedicato (un `tmpfs` di 16 MB montato dalla sonda e smontato alla fine).
Scrive 300 letture. Poi riempie il disco fino all'ultimo byte con un file di zavorra (0 byte liberi, controllato ogni secondo).
A disco pieno manda 1532 letture QoS 1 e aspetta 40 secondi. Poi cancella la zavorra.
Configurazione, registri e Mosquitto stanno fuori dal disco pieno.

| Misura | D1 con ID | D2 con ID, `kill -9` a disco pieno | D3 senza ID |
|---|---|---|---|
| Esito | PASS | PASS | PASS |
| Disco pieno per | 40,3 s | 40,3 s | 40,3 s |
| Letture mandate a disco pieno | 1532 | 1532 | 1532 |
| Scritte lo stesso a disco pieno | 51 | 51 | 109 |
| Conferme date al punto di raccolta a disco pieno | 51 | 51 | 109 |
| Confermate ma non scritte | 0 | 0 | 0 |
| Programma vivo per tutto il tempo | sì | sì (poi ucciso apposta) | sì |
| Prima riga nel registro dopo | 1,0 s | 1,0 s | 1,0 s |
| Prima frase nella pagina dopo | 1,0 s | 1,0 s | 1,0 s |
| Archivio integro (`integrity_check`) | ok | ok (anche prima del riavvio) | ok |
| Coda smaltita dopo lo spazio liberato | 2,4 s | 1,1 s (riavvio compreso) | 2,2 s |
| Letture attese / trovate | 1832 / 1832 | 1832 / 1832 | 1832 / 1832 |
| Perse / doppie | 0 / 0 | 0 / 0 | 0 / 0 |
| Riconsegne DUP del punto di raccolta | 0 | 20 | 0 |

Riga del registro (una sola per tutto l'episodio):
`fail: SwissFm.Collector.Acquisizione.ServizioMqtt[0] A reading could not be stored (SQLite 13): the MQTT acknowledgement is withheld, it stays at the broker and is written again shortly; waiting now: 1`

Frase di `/api/stato` (in tutti i 40 campioni):
`Collegato, ma l'archivio non si lascia scrivere: 1 letture aspettano e vengono scritte appena possibile.`

**Che cosa prova.** Con il disco davvero pieno il programma resta vivo. Non conferma ciò che non ha scritto. Le letture restano al punto di raccolta.
Liberato lo spazio, arrivano tutte una volta sola, senza riavvio (D1, D3) e anche dopo un `kill -9` a disco pieno (D2). L'archivio resta integro.

**Che cosa si è visto e va saputo.**
- La pagina non dice la parola «disco» né «spazio». Dice solo che l'archivio non si lascia scrivere. Il registro dice «SQLite 13» e basta. Chi legge non sa che il disco è pieno.
- La pagina dice «1 letture aspettano». In realtà aspettavano più di 1400 letture al punto di raccolta. Il numero conta solo la lettura ferma dentro il programma.
- Il registro ha una sola riga per tutto l'episodio. Non c'è una riga che dice quando la scrittura è tornata.
- Alcune letture (51 o 109) sono state scritte a disco già pieno. È normale: SQLite riusa lo spazio che il suo file di appoggio (`-wal`, circa 4 MB) aveva già. Sono state confermate solo dopo la scrittura.

**Che cosa non prova.** Non è Windows e non è un disco vero (NTFS, ext4): un `tmpfs` non ha scrittura ritardata né blocchi riservati.
Solo l'archivio era sul disco pieno, non i registri né la configurazione. Un solo episodio di 40 secondi per scenario. Nessuna copia di sicurezza o rapporto chiesti a disco pieno. Il punto di raccolta aveva coda senza limite.

Evidenze: `QA/g02_c05_disco_pieno_rev10/` (in tutte le cartelle di evidenze il percorso della cartella di lavoro è scritto `<scratch>`; i registri di Mosquitto sono compressi).

## 2. Archivio bloccato a lungo (`sonda_blocco_lungo.py`, criterio G02-C05)

**Che cosa fa.** Un altro processo tiene un blocco di scrittura sull'archivio (`BEGIN IMMEDIATE`) per 120 secondi.
Intanto arrivano 210 letture QoS 1 (100 subito, poi una al secondo). Poi il blocco viene tolto.

Il tempo di attesa: nei sorgenti c'è `PRAGMA busy_timeout=5000` (5 s, `Archivio.cs`). **La prima segnalazione è però arrivata dopo 31 secondi, non dopo 5.**
La libreria SQLite di .NET rimette l'attesa al suo valore di base (30 s) prima di ogni comando; i sorgenti stessi lo dicono in `Copia.cs`. Il blocco di 120 s è quindi 4 volte l'attesa vera.

| Misura | L1 con ID | L2 senza ID |
|---|---|---|
| Esito | PASS | PASS |
| Blocco tenuto per | 120,4 s | 120,4 s |
| Letture mandate durante il blocco | 210 | 210 |
| Scritte durante il blocco | 0 | 0 |
| Conferme date al punto di raccolta durante il blocco | 0 | 0 |
| Letture consegnate al programma e ferme (in volo) | 20 | 20 |
| Programma vivo, pagina che risponde | sì | sì |
| Riga nel registro dopo | 31,2 s | 31,1 s |
| Frase nella pagina dopo | 31,2 s | 31,1 s |
| Nuovi collegamenti al punto di raccolta durante il blocco | 0 | 0 |
| Segnali di vita (PINGREQ) durante il blocco | 4 | 4 |
| Coda smaltita dopo il rilascio | 0,4 s | 0,4 s |
| Letture attese / trovate | 230 / 230 | 230 / 230 |
| Perse / doppie | 0 / 0 | 0 / 0 |

Riga del registro (una sola):
`fail: SwissFm.Collector.Acquisizione.ServizioMqtt[0] A reading could not be stored (SQLite 5): the MQTT acknowledgement is withheld, it stays at the broker and is written again shortly; waiting now: 1`

Frase di `/api/stato`:
`Collegato, ma l'archivio non si lascia scrivere: 1 letture aspettano e vengono scritte appena possibile.`

Dopo il rilascio: `Collegato al punto di raccolta dei sensori: le letture arrivano da sole.`

**Che cosa prova.** Con un blocco più lungo dell'attesa, la riga del registro e la frase della pagina compaiono davvero (con il blocco di 12 s della sonda S6 non comparivano mai).
Il programma resta vivo, non conferma nulla, non si ricollega (quindi nessun danno da ricollegamento), e dopo il rilascio ogni lettura arriva una volta sola.

**Che cosa si è visto e va saputo.**
- Per i primi 31 secondi di un blocco né la pagina né il registro dicono nulla. I 5 secondi scritti nei sorgenti non valgono.
- Anche qui la pagina dice «1 letture aspettano» mentre ne aspettavano 210 (20 in volo, 190 in coda al punto di raccolta).

**Che cosa non prova.** Un solo blocco per scenario. Non prova un blocco di ore, né un blocco con il programma ucciso nel mezzo, né Windows (dove un antivirus o una copia possono bloccare il file in un altro modo).

Evidenze: `QA/g02_c05_blocco_lungo_rev10/`.

## 3. L'intermittente di `totali.csv` (`sonda_totali_csv.py`, criterio G00-C05)

**Che cosa fa.** Un Raccoglitore con quattro sensori (un contatore, due valori, un sensore le cui letture arrivano in ritardo con un'ora passata).
Tre giorni di storia, e un periodo che finisce oggi: giorno e mese sono ancora in corso.
**Per tutta la prova arrivano letture** (circa 4 al secondo). Il programma resta acceso mentre il comando gira.
- A, 60 giri: zip del rapporto dalla pagina; poi `--rapporto … --istantanea <quella dello zip>`; poi di nuovo la pagina con `?istantanea=`. Tutti i 9 file confrontati byte per byte.
- B, 20 giri di controllo: lo stesso **senza** passare l'istantanea.
- C, 10 giri: fra lo zip e il comando arriva un messaggio illeggibile (uno scarto).

| Misura | Risultato |
|---|---|
| A · comando con istantanea fissata: identici / diversi / rifiutati | **60 / 0 / 0** |
| A · `totali.csv`: identico / diverso | **60 / 0** |
| A · pagina richiesta di nuovo con la stessa istantanea: identica / diversa | 60 / 0 |
| A · letture arrivate fra lo zip e il comando (minimo–massimo per giro) | 4–8 |
| B · senza istantanea: identici / diversi al byte | 0 / 20 |
| B · diversi anche tolte le tre righe con l'istante | 20 su 20 |
| B · `totali.csv` diverso nei dati | 20 su 20 |
| C · scarto nel mezzo: identici / rifiutati con frase / diversi in silenzio | 10 / 0 / 0 (10 scarti registrati) |

Esempio di differenza nel controllo B (`totali.csv`, riga del contatore, giorno in corso):
pagina `…;calcolabile;100.0;90.6;;;;228;0;0;` · comando `…;calcolabile;100.0;90.62;;;;230;0;0;`

**Che cosa prova.** La sonda vede il fenomeno: senza istantanea i file differiscono sempre quando arrivano letture nel mezzo (è il comportamento atteso: due rapporti, due momenti).
Con l'istantanea fissata, 60 volte su 60 tutti i file sono uguali al byte, `totali.csv` compreso. L'intermittente della v0.4.41 non si è riprodotto. Nessun rifiuto, nessuna differenza silenziosa.

**Che cosa non prova.** 60 giri non sono una dimostrazione: un caso raro può sfuggire. Non è stato attraversato il cambio di giorno, di mese o dell'ora legale durante la prova.
Configurazione e modelli non sono stati cambiati nel mezzo, quindi il rifiuto «non si può rifare uguale» non è stato provato. Solo Linux. Sensori finti del programma non usati.

Evidenze: `QA/g00_c05_totali_csv_rev10/` (in `differences/` i due `totali.csv` del controllo B).
