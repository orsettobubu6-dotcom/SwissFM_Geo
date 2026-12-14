# SwissFM Geo 0.4.44.13 DEV — Carbon Intelligence

Base 0.4.44.12: manifest 780/780. Nuovo `tools/emissioni_ch_dev.py`, senza BIM/IFC o dipendenze nuove. Non modifica gli archivi. Python 3.9+ con tzdb per il confronto tariffario. Solo consumo elettrico CH (kWh cumulativi).

## Modello
Piano legato a identità stabile del contatore, sito e perimetro; metodi alternativi `GRID_CONSUMPTION_OPERATIONAL`, `GRID_CONSUMPTION_LIFECYCLE`, `SUPPLIER_OPERATIONAL`. Non sommabili, non equivalgono a dichiarazioni Scope 2 certificate. Base GWP, fonte, versione, periodo di riferimento, evidenza e fornitore (se pertinente) dichiarati, non autenticati. Nessun fattore ufficiale o predefinito. Non mescolare fattori sintetici e documentali. Fattori in gCO2e/kWh o kgCO2e/kWh, Decimal a 60 cifre, fattore zero esplicito ammesso, negativi rifiutati, massimo tecnico 100 kg/kWh non normativo. Validità UTC non sovrapposte, copertura intera, nessun fallback; max 32 giorni, confini a 15 minuti, max 4096 versioni, 2018–2100. Validità applicativa non verificata rispetto alla pubblicazione originale.

## Calcolo
E = somma(q_i * f_i), q in kWh e f in kg CO2e/kWh; totale anche in t. Fattore medio solo con quantità positiva e dati completi. Bilancio e segmenti da una transazione SQLite read-only, nessuna interpolazione: se manca la lettura al cambio di fattore il totale ambientale è null anche se il totale energetico è noto. Subtotale dei soli segmenti completi. Reset, rollover, qualità e lacune delegati al motore contatori. Con fattore costante nessun confine orario artificiale. Report con fattori dichiarati, hash piano, mapping, configurazione, letture e output; hash non firme.

Con `--contract`, rapporto congiunto tramite motore tariffario 0.4.44.12. Le due transazioni sono separate: accettazione solo con bilancio completo (oggetto di evidenza), hash delle letture/configurazione e identità di perimetro coincidenti; per metodo contrattuale anche fornitore coincidente. Nessun totale congiunto se una parte è incompleta. Non aggregare perimetri sovrapposti. Non è una fattura.

## Uso
```
python -B -I tools/emissioni_ch_dev.py collector_synthetic.sqlite fixtures/tariffe_dev/mapping_synthetic.json fixtures/emissioni_dev/factors_synthetic.json --contract fixtures/tariffe_dev/contract_synthetic.json --start 2026-12-01T06:00:00Z --end 2026-12-01T09:00:00Z
```
DB sintetico nelle evidenze. Exit 0 = stima completa; 2 = incompleta; 1 = input o coerenza non validi. Proteggere report e DB. Conservare software e input originali.

## Riferimenti concettuali
UFAM https://www.bafu.admin.ch/de/klima-q-a e https://www.bafu.admin.ch/de/treibhausgasinventar (mix di consumo distinto da produzione e inventario territoriale); GHG Protocol https://ghgprotocol.org/blog/top-ten-questions-about-scope-2-guidance (rete vs strumenti contrattuali). Non costituisce implementazione integrale dello standard.

## Limiti
Nessun download o verifica indipendente del documento fonte, nessuna verifica dei certificati di origine, confini lifecycle, GWP o incertezze fisiche. Niente gas, calore, acqua, produzione, accumulo, esportazione, confronti fra edifici, crediti, emissioni evitate, Scope 1/3 completi. API/UI, .NET e qualificazione G00–G11 non eseguiti. VersionPrefix identifica il pacchetto DEV.
