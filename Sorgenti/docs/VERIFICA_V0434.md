# Verifica v0.4.34 — Correzioni dalle revisioni con le skill

Data: 30.11.2026. Ambiente: Linux x64, .NET 10. **Mai avviato su Windows. Confronto mai provato con un file prodotto da CityEnergyAnalyst.**

Richiesta del proprietario: usare le skill dell'elenco VoltAgent/awesome-agent-skills. Come per la v0.4.28 si sono usate, solo come metodo, le skill già copiate e verificate in `.claude/skills/` (provenienza in `PROVENIENZA.txt`); nessuna skill nuova è stata aggiunta e nessuno script delle skill è stato eseguito.

## Le revisioni (rapporti in `.scratch/volt33/`)

| Revisione | Skill | Alti | Medi | Bassi |
|---|---|---|---|---|
| Sicurezza (`minacce.md`) | security-threat-model | 0 | 5 | 7 |
| ASP.NET Core (`aspnet.md`) | aspnet-core | 0 | 4 | 11 |
| Accessibilità e testi (`accessibilita.md`) | accessibility, best-practices | 2 | 5 | 6 |
| Prestazioni (`prestazioni.md`) | performance, core-web-vitals | 0 | 2 | 3 |

Ogni revisione ha lavorato su una copia, senza conoscere il lavoro precedente, e ha dimostrato i difetti dove poteva.

## Corretto (regole in `docs/designs/analisi-telemetria.md`, sezione 15)
1. **Ora della lettura**: colonna `ora_fonte` (sensore / arrivo), conteggio nella base di ogni analisi; lettura senza ora del sensore nei 30 secondi dopo un collegamento = «da verificare», motivo «ora incerta». *Regola sui dati, da confermare dal proprietario.*
2. **Rifiutate a raffica**: la seconda lettura rifiutata troppo vicina è uno scarto; una valida non è mai bloccata da una rifiutata. Anche in SwissFM Geo. *Regola sui dati, da confermare dal proprietario.*
3. **Carico**: una analisi pesante alla volta, 8 in attesa, poi 503 con «riprovare»; richiesta abbandonata interrotta; al massimo 2’000’000 di letture per analisi; registro degli scarti potato ogni 5’000 righe.
4. **In chiaro solo con consenso scritto** (`consenti_password_in_chiaro`, `consenti_ascolto_in_chiaro`); controllo dell'indirizzo richiesto anche per la pagina in ascolto in rete.
5. **Una sola copia accesa**: porta occupata = uscita con codice 4 prima di collegarsi al punto di raccolta.
6. **Rapporto CSV**: ogni file dichiara la sua famiglia; celle di testo che iniziano con `= + - @` neutralizzate; nomi dei file sicuri su Windows.
7. **Pagina**: durata negativa («−5 min (5 min in meno)», prima «23 h»); fuoco da tastiera conservato dopo ogni ridisegno; tabella leggibile a 390 px; testi del grafico a 12 px; zone che scorrono con nome; al massimo un decimale; errori di rete in italiano; nessuna richiesta a scheda nascosta; una sola richiesta per la vista delle escluse.
8. Errore del modello senza dettagli del file nella risposta; `/confronto` con date antiche = 400; arresto entro 5 secondi; la pagina dice se la ricezione si è fermata.

## Prove (rifatte dall'orchestratore dopo le correzioni, una dopo l'altra)

| Prova | Esito |
|---|---|
| Compilazione Release dell'intera soluzione (avvisi bloccanti) | pulita |
| Controlli di contratto | 273 superati, 0 falliti (10 nuovi) |
| `test_correzioni_v0434.py` (nuova) | 74 superati |
| `test_analisi_v0433.py` · `test_analisi_v0432.py` · `test_raccoglitore_v0431.py` | 204 · 134 · 108 superati |
| I due programmi insieme `test_insieme_v0431.py` | 28 superati |
| SwissFM Geo: `test_live_mqtt_v0430.py` · `test_collector_pull_v0431.py` · `test_api_security_v0443.py` | 39 · 48 · 239 superati |
| Browser `browser_raccoglitore_v0434.mjs` (nuova) | 32 ok, 0 FAIL |

Dopo queste prove è cambiato solo il numero di versione di SwissFM Geo (0.4.31 → 0.4.34); rifatti compilazione e controlli di contratto.

## Integrazione del 02.12.2026 — rimedio dei sei rilievi della revisione del Raccoglitore

La tabella precedente conserva gli esiti della verifica iniziale del 30.11.2026. Questa integrazione riguarda soltanto i sei rilievi della revisione tecnica successiva; gli identificativi delle letture non sono cambiati.

1. **Recupero dopo reinstallazione.** Il servizio crea o legge un GUID persistente `archivio_id` nella tabella `archivio_meta`; i rapporti di sola lettura non creano né migrano l'archivio. SwissFM Geo conserva l'associazione fra identità e cursore soltanto in memoria: al cambio di identità riparte da `dopo=0` e dalla finestra dell'ultima settimana. Una pagina vuota normale non azzera il cursore. Alla prima risposta di un Raccoglitore appena aggiornato, se il cursore era già positivo e l'identità non era ancora nota, rilegge una volta la finestra per prudenza. Resta il recupero prudente dei vecchi Raccoglitori senza identità.
2. **Ora incerta.** `/api/letture` espone anche `motivo` e `ora_fonte`. SwissFM Geo trasferisce il solo fatto d'arrivo `ORA_INCERTA` quando trova esattamente `qualita=SUSPECT`, `motivo=ORA_INCERTA`, `ora_fonte=ARRIVO`; i campi assenti restano ammessi. Ricalcola tutte le qualità riproducibili: un risultato `VALID` diventa `SUSPECT`, mentre `SUSPECT` o `REJECTED` non vengono attenuati. Il motivo è aggiunto a `evidence_ref` senza migrazione dello schema SwissFM.
3. **Credenziali MQTT.** Una password non vuota senza nome utente è rifiutata prima della connessione; l'errore nomina entrambi i campi e non contiene il segreto.
4. **Esportazione.** `--esporta` scrive in streaming, al massimo 500 righe per file, senza accumulare le righe di un sensore. Una transazione di lettura mantiene conteggio, sensori e righe sullo stesso snapshot SQLite. Nomi, ordinamento, colonne, UTF-8 senza BOM e newline LF restano invariati.
5. **Budget delle analisi.** Nel confronto con il modello il limite di 2'000'000 letture comprende anche le al massimo due letture precedenti usate come contesto; il controllo dopo ogni sensore impedisce un residuo negativo.
6. **Host.** Sulla porta 80 `Host: localhost` e `Host: localhost:80` sono equivalenti; sulle altre porte la porta esplicita resta obbligatoria e la whitelist dei nomi non cambia.

### Prove ripetute sul codice corretto

| Prova | Esito riprodotto |
|---|---|
| Compilazione Release dell'intera soluzione con avvisi bloccanti | 0 avvisi, 0 errori |
| Controlli di contratto | 277 superati, 0 falliti, 20 saltati per GeoPackage fiduciario assente |
| `test_correzioni_v0434.py` | 74 superati, 0 falliti |
| `test_analisi_v0432.py` | 121 superati, 0 falliti; Chrome non rieseguito |
| `test_raccoglitore_v0431.py` | 111 superati, 0 falliti |
| `test_collector_pull_v0431.py` | 49 superati, 0 falliti; comprese pagina vuota realistica, nuova identità e ID ripartiti da 1 |
| I due programmi reali `test_insieme_v0431.py`, con broker amqtt | 33 superati, 0 falliti; `ORA_INCERTA` e reinstallazione verificate da capo a capo |
| Confronto differenziale dei CSV, archivio con 1.223 letture | 9 file, byte per byte identici all'esportazione originale |
| Esportazione in streaming di 400.000 letture | 800 file da 500 righe, tutte le righe presenti; picco RSS del processo circa 56,5 MiB; circa 1,0 s su Linux x64 |

## Non provato
- Windows; un file vero di CityEnergyAnalyst; Mosquitto e sensori veri; TLS verso il punto di raccolta.
- Lettore di schermo vero. La durata negativa, il servizio fermato e la scheda nascosta sono provati con condizioni simulate nella prova, non nate dal programma.
- «Ordinamento una sola volta» è verificato solo leggendo il codice.
- Le prove del browser e HTTP di SwissFM Geo delle versioni 0.4.28–0.4.30 non rifatte qui (rifatte: sicurezza, telemetria in diretta, recupero dal raccoglitore).

## Lasciato aperto (con il numero del rilievo)
- Sicurezza: B3 il campo `file` del modello non è confinato a una cartella; B5 un messaggio MQTT enorme è ricevuto per intero prima del controllo (va limitato nel punto di raccolta); B7 password e chiave in chiaro in `sensori.json`.
- ASP.NET Core: 8, 10, 11, 13, 14, 15 (fra cui: indice inutilizzato, `/api/serie` troncata a 2’000 punti, risposte 404/405 non uniformi, una regola del contatore non scritta nel disegno, fuso del browser diverso dal fuso svizzero).
- Accessibilità: 9, 10, 12, 13. Prestazioni: 3, 4, 5.
- In ascolto in rete la chiave viaggia comunque in chiaro (ora solo con consenso): manca HTTPS.
- Restano gli aperti delle versioni precedenti (`VERIFICA_V0430.md` – `VERIFICA_V0433.md`).
