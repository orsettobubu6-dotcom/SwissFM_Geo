# Esito della R0 REV11

**Natura delle prove:** prove di sviluppo in ambienti non autorizzati (questo contenitore Linux e runner GitHub Windows).
Non sono evidenza di gate. G00 resta NO-GO.

- Candidato: commit `f67d16b`, impronta sorgenti `6aff313c4aabb17e5df031a3bc818ccd79571727686cc3f5a43cc07719575aa8`
- Impronta del solo codice (`manifest_sorgente.py . --codice`): `0045ffbf7da6232c4f9b76a056e5a2ca6049c9ba8697f3b65cd35d1b65e145e1`
- La stessa impronta dei sorgenti è stata calcolata da tutte le corse qui sotto.
- Cosa cambia nella revisione: `Sorgenti/docs/CHANGELOG_R0_REV11.md`

## Linux

| Verifica | Esito | REV10 |
|---|---|---|
| Sequenza G00, 54 passi | 47 superati, 2 falliti, 5 non eseguiti | uguale |
| Controlli di contratto | 525 superati, 0 falliti, 21 saltati | 524 / 0 / 21 |
| ExperimentalChecks | 308 su 308 | 159 |

I 2 falliti sono `browser_visiva_v04432` (immagini di riferimento ferme alla 0.4.43, Chromium diverso) e `REG431-020`, che ne
dipende. I 5 non eseguiti aspettano i sorgenti 0.4.41–0.4.43.2. File della corsa: `QA/g00_rev11_linux/`.

### Sonde con Mosquitto 2.0.18 vero (`QA/sonde_rev11_linux/`)

| Sonda | Scenari | Letture | Perse | Doppie |
|---|---|---|---|---|
| Consegna con guasti (B05–B06) | 8 su 8 | 16'770 | 0 | 0 |
| Ripristino (B07) | 5 su 5 | 2'400 | 0 | 0 |
| Disco pieno vero (G02-C05) | 3 su 3 | 5'496 | 0 | 0 |
| Archivio bloccato per 120 s (G02-C05) | 2 su 2 | 460 | 0 | 0 |
| `totali.csv` con istantanea fissa (G00-C05) | 3 su 3 | 60 confronti identici su 60; senza istantanea 20 diversi su 20 | — | — |

## Windows (runner `windows-2022`, log in `QA/windows_rev11_ci/`)

| Corsa | Esito | REV10 |
|---|---|---|
| Geo: build, controlli di contratto, ExperimentalChecks, file unico, avvio (run `49646027627`) | superata; 525 / 0 / 21 e 308 su 308 | 524 / 0 / 21 e 159 |
| Collector: build, file unico, avvio | superata | uguale |
| Job di qualifica del kit | superato | uguale |
| Sonde Mosquitto B05–B07 (run `49646024201`) | 13 scenari su 13, 19'170 letture, 0 perse, 0 doppie | uguale |
| Copioni del browser (run `49646028577`) | 9 superati, 2 falliti | uguale |
| Suite Python (run `49646027781`) | 16 superate, 9 fallite, 5 non eseguite, 5 non applicabili | 14 / 16 / 5 (misura sulla REV9) |

Confermato su Windows: `test_evidenze_v04432` e `test_verifica_roadmap` ora passano; il nuovo controllo «SP-5, la domanda a
SQLite» passa.

### Le 9 suite fallite su Windows

| Suite | Controlli falliti | Causa |
|---|---|---|
| `test_analisi_v0432`, `test_analisi_v0433`, `test_raccoglitore_v0431`, `test_correzioni_v0434` | 2, 3, 2, 1 | Attesa valida solo su Linux: uscita 0 dopo SIGTERM |
| `test_uso_v0438` | 4 su 159 | Attesa valida solo su Linux: frase dell'avvio automatico |
| `test_uso_v0436` | 1 su 96 | Punto 18.4: artefatto della suite (`QA/SONDA_18_4.md`) |
| `test_base_v0443`, `test_cybersecurity_v04431` | la suite si interrompe | Codifica dei caratteri: lo stesso difetto corretto in due strumenti sta in altri strumenti non toccati |
| `test_strumenti_v04432` | 22 su 125 | Quasi tutte chiamano `bash`; quattro hanno altre cause non analizzate |

I 2 copioni del browser falliti sono gli stessi della REV10: immagini di riferimento fatte su Linux e controllo 20.J che
attende la frase di Linux.

## Cosa non è provato sulla REV11

- La scadenza delle ricevute nel tempo reale: è provata con l'orologio del registro nei controlli, non con giorni veri.
- La pagina del Raccoglitore in un browser per le parti nuove (ricevute, avviso dei messaggi senza ID).
- Disco pieno, blocco lungo e `totali.csv` su Windows.
- Aggiornamento dalle versioni 0.4.41–0.4.43.2; GeoPackage (20 controlli critici saltati); installatore.
- Qualsiasi dispositivo o dato reale.

## Elenco dei difetti noti, non corretti (per la prossima revisione unica)

1. Altri strumenti di qualifica scrivono nella codifica locale su Windows (`evidenze_portabili.py`, `raccogli_evidenze.py`,
   `verifica_pacchetto.py`, `ci_provenienza.py`, `windows_log.py`): due suite si interrompono per questo.
2. `test_strumenti_v04432` su Windows: quattro prove fallite con causa non analizzata.
3. Avviso di archivio bloccato dopo circa 31 secondi invece di 5.
4. Il disco pieno non viene nominato sulla pagina né nel registro.
5. La pagina dice «1 letture aspettano» anche con molte letture in coda al punto di raccolta.
6. Una sola riga di registro per episodio, nessuna alla ripresa.
7. Ricevuta scaduta: un evento rimandato dal produttore senza ora (o con ora più vecchia di 7 giorni) viene scritto due volte.
