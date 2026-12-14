# SwissFM Geo v0.4.44.24 DEV — correzioni di compatibilità

Base: v0.4.44.23 DEV. Riferimento storico: v0.4.43.3. Nessun gate approvato.

- LettoreConfigurazione: ripristinate le firme Leggi(path) e Analizza(text,errors,cartella). Varianti con nome distinto evitano l'ambiguità della reflection. Ripristinato il campo Unita.
- Collector: DDL DEV soltanto in attivazione/ammissione esplicita. Nessuna cancellazione retroattiva. Schema legacy estratto identico. GET /api/letture normale torna a usare la connessione senza transazione esplicita, estensione checkpoint con transazione.
- Geo: nuove tabelle soltanto mediante attivazione esplicita del conflitto persistente (SWISSFM_EXPERIMENTAL_LIVE_CONFLICTS=1) o inizializzazione del checkpoint. Tabelle preesistenti mantenute. Lettura Building compatibile anche senza tabella dei conflitti. La preview non crea tabelle. Le modifiche pregresse del codice Geo giustificano il numero di versione 0.4.44.24, non 0.4.34; npm 0.4.44-dev.24 (SemVer).
- Spool: distinguere DUP non RETAIN con ID produttore valido alla prima ammissione, senza cambiare la politica di DUP anonimi/RETAIN. Prove native non eseguite; non promette zero perdite. Backup/ripristino legacy durevole resta bloccato. Il nuovo controllo non dimostra il comportamento con Mosquitto.
- Test di corruzione: selezione delle foglie popolata da dbstat, WAL creato prima della corruzione, pagine del WAL escluse; il test fallisce se la fixture WAL è mancante/vuota. REG431-012 riconosce soltanto SQLITE_CORRUPT come fallimento di integrità (altri errori propagati). Non cambiano i criteri di ripristino. La vecchia fixture sintetica non ha riprodotto r1, quindi la causa esatta del fallimento sul binario indipendente resta da confermare.
- I test di versione seguono il numero nuovo, senza ridurre gli altri predicati. Le prove storiche su backup con versione di esempio mantengono i valori di fixture. I test DEV di conflitto attivano esplicitamente lo schema; i test nativi aggiunti non sono considerati PASS.
- Il workflow nativo verifica il nuovo manifesto. La roadmap e il registro dei gate non sono modificati.

## File modificati rispetto a 44.23

| File | Motivo |
|---|---|
| `.github/workflows/native-stability-dev.yml` | Allineamento versione e riferimento del manifesto; storico preservato. |
| `Directory.Build.props` | Allineamento versione e riferimento del manifesto; storico preservato. |
| `README.md` | Allineamento versione e riferimento del manifesto; storico preservato. |
| `packaging/raccoglitore/Avvia_Raccoglitore.cmd` | Allineamento versione e riferimento del manifesto; storico preservato. |
| `packaging/raccoglitore/Avvio_automatico_NO.cmd` | Allineamento versione e riferimento del manifesto; storico preservato. |
| `packaging/raccoglitore/Avvio_automatico_SI.cmd` | Allineamento versione e riferimento del manifesto; storico preservato. |
| `packaging/raccoglitore/LEGGIMI.txt` | Allineamento versione e riferimento del manifesto; storico preservato. |
| `packaging/windows/1_Primo_avvio.cmd` | Allineamento versione e riferimento del manifesto; storico preservato. |
| `packaging/windows/2_Avvia_SwissFM.cmd` | Allineamento versione e riferimento del manifesto; storico preservato. |
| `packaging/windows/3_Aggiorna_database.cmd` | Allineamento versione e riferimento del manifesto; storico preservato. |
| `packaging/windows/4_Utenti_e_permessi.cmd` | Allineamento versione e riferimento del manifesto; storico preservato. |
| `packaging/windows/5_Copia_di_sicurezza.cmd` | Allineamento versione e riferimento del manifesto; storico preservato. |
| `packaging/windows/6_Password_dimenticata.cmd` | Allineamento versione e riferimento del manifesto; storico preservato. |
| `packaging/windows/LEGGIMI.txt` | Allineamento versione e riferimento del manifesto; storico preservato. |
| `src/SwissFm.Analisi/SwissFm.Analisi.csproj` | Correzione specifica descritta sopra; vedere diff. |
| `src/SwissFm.Application/CollectorCheckpointStore.cs` | Correzione specifica descritta sopra; vedere diff. |
| `src/SwissFm.Application/LiveTelemetryService.cs` | Correzione specifica descritta sopra; vedere diff. |
| `src/SwissFm.Collector/Acquisizione/Servizi.cs` | Correzione specifica descritta sopra; vedere diff. |
| `src/SwissFm.Collector/Archivio/Archivio.cs` | Correzione specifica descritta sopra; vedere diff. |
| `src/SwissFm.Collector/Archivio/Spool.cs` | Correzione specifica descritta sopra; vedere diff. |
| `src/SwissFm.Collector/Configurazione.cs` | Correzione specifica descritta sopra; vedere diff. |
| `src/SwissFm.Collector/Presentazione/Web.cs` | Correzione specifica descritta sopra; vedere diff. |
| `src/SwissFm.Collector/Program.cs` | Correzione specifica descritta sopra; vedere diff. |
| `src/SwissFm.Collector/SwissFm.Collector.csproj` | Correzione specifica descritta sopra; vedere diff. |
| `src/SwissFm.Infrastructure/Database.cs` | Correzione specifica descritta sopra; vedere diff. |
| `tests/SwissFm.ContractChecks/V0431Checks1.cs` | Setup esplicito schema conflitti, asserzioni invariate. |
| `tests/SwissFm.ContractChecks/V0435Checks1.cs` | Solo attese letterali di versione e relativo testo. |
| `tests/SwissFm.ContractChecks/V0436Checks1.cs` | Solo attese letterali di versione e relativo testo. |
| `tests/SwissFm.ContractChecks/V0437Checks1.cs` | Solo attese letterali di versione e relativo testo. |
| `tests/SwissFm.ContractChecks/V0438Checks1.cs` | Solo attese letterali di versione e relativo testo. |
| `tests/SwissFm.ContractChecks/V0439Checks1.cs` | Solo attese letterali di versione e relativo testo. |
| `tests/SwissFm.ContractChecks/V0440Checks1.cs` | Solo attese letterali di versione e relativo testo. |
| `tests/SwissFm.ContractChecks/V0441Checks1.cs` | Solo attese letterali di versione e relativo testo. |
| `tests/SwissFm.ContractChecks/V0442Checks1.cs` | Solo attese letterali di versione e relativo testo. |
| `tests/SwissFm.ContractChecks/V044416Checks.cs` | Due asserzioni aggiuntive: assenza tabelle nella preview. |
| `tests/SwissFm.ExperimentalChecks/Program.cs` | Nuova chiamata esplicita variante configurazione; ulteriori controlli schema e DUP. |
| `tools/browser_uso_v0438.mjs` | Attese letterali di versione corrente; invariati gli altri predicati. |
| `tools/test_analisi_v0432.py` | Attese letterali di versione corrente; invariati gli altri predicati. |
| `tools/test_analisi_v0433.py` | Attese letterali di versione corrente; invariati gli altri predicati. |
| `tools/test_analisi_v0439.py` | Attese letterali di versione corrente; invariati gli altri predicati. |
| `tools/test_base_v0443.py` | Attese letterali di versione corrente; invariati gli altri predicati. |
| `tools/test_collegare_v0441.py` | Attese letterali di versione corrente; invariati gli altri predicati. |
| `tools/test_correzioni_v0437.py` | Attese letterali di versione corrente; invariati gli altri predicati. |
| `tools/test_grafici_v0440.py` | Attese letterali di versione corrente; invariati gli altri predicati. |
| `tools/test_raccoglitore_v0431.py` | Attese letterali di versione corrente; invariati gli altri predicati. |
| `tools/test_regressioni_v04432.py` | Fixture corruzione deterministica; invariati i criteri di restore. |
| `tools/test_riserve_v04431.py` | Fixture corruzione deterministica; invariati i criteri di restore. |
| `tools/test_uso_v0436.py` | Attese letterali di versione corrente; invariati gli altri predicati. |
| `tools/test_uso_v0438.py` | Attese letterali di versione corrente; invariati gli altri predicati. |
| `tools/test_verdetto_v0442.py` | Attese letterali di versione corrente; invariati gli altri predicati. |
| `web/package-lock.json` | Allineamento versione e riferimento del manifesto; storico preservato. |
| `web/package.json` | Allineamento versione e riferimento del manifesto; storico preservato. |

## Nuovi file

- `tools/fixture_corruzione_v044424.py`: fixture deterministica.
- `tools/verifica_compatibilita_v044424.py`: 5 prove offline mirate con ZIP storico come argomento.
- `docs/CHANGELOG_V044424.md`: questo changelog.
- `MANIFEST_V044424.txt`: manifesto.

Nessun file eliminato.
