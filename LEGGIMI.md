# SwissFM Geo 0.4.44.24 DEV · R0 REV11

Candidato di sviluppo separato per provare la correzione MQTT. La versione applicativa rimane 0.4.44.24 DEV. Nella modalità ordinaria la conferma QoS 1 segue il commit SQLite. La modalità con coda persistente resta sperimentale e disattivata. Usare soltanto archivi di prova e un broker di laboratorio con sessioni persistenti. G00 e G02 restano aperti. La sequenza Linux svolta sulla REV3 non qualifica questa copia.

Dalla REV5 le riconsegne sono trattate con una ricevuta nella transazione SQLite. Usare ID stabili per ogni produttore e timestamp affidabili. In modalità ordinaria il limite è 100.000 identità registrate e non vi è eliminazione automatica. Gli eventi nuovi oltre il limite restano senza conferma. Per messaggi senza ID il recupero dipende dalla continuità di una sessione nota. Il numero di pacchetto può essere riutilizzato. La versione interna resta invariata per compatibilità.

La REV6 aggiunge le prove offline del registro delle ricevute introdotto dalla REV5, un avviso all'80 % del limite e la contropressione senza riconnessioni quando il registro è pieno. Documenta come limite noto il caso di un messaggio senza ID identico al precedente sullo stesso numero di pacchetto. Dettagli in `Sorgenti/docs/CHANGELOG_R0_REV6.md`. Le prove offline non sostituiscono la sequenza nativa con Mosquitto.

La REV7 sposta lo stato delle consegne MQTT dalla tabella dell'identità a una tabella propria, creata solo quando serve, e ripristina i testi storici dell'archivio occupato. Così le due suite storiche che la REV5 faceva fallire tornano verdi senza cambiare asserzioni. Gli archivi di prova REV5 e REV6 sono migrati alla prima sessione. Dettagli in `Sorgenti/docs/CHANGELOG_R0_REV7.md`.

La REV11 è una revisione unica di correzione: le ricevute MQTT scadono per età, la copia di sicurezza copre anche lo stato delle consegne MQTT, due strumenti di qualifica scrivono in UTF-8 anche su Windows, e gli strumenti calcolano una seconda impronta del solo codice. Dettagli in `Sorgenti/docs/CHANGELOG_R0_REV11.md`.

La REV10 cambia solo documenti: corregge i changelog delle REV7, REV8 e REV9 dopo una rilettura contro il codice e aggiunge un glossario. Il codice è identico alla REV9. Dettagli in `Sorgenti/docs/CHANGELOG_R0_REV10.md`.

La REV9 nasce dalla prima esecuzione su Windows del job di qualifica del kit e da una revisione del codice scritto dalla REV7 in poi. Corregge quattro strumenti di qualifica che fallivano solo su Windows e fa riprovare per mezzo secondo il controllo «archivio aperto da altri» prima di rifiutare un ripristino. Elenca le asserzioni storiche cambiate per Windows, che aspettano l'accettazione del titolare. Dettagli in `Sorgenti/docs/CHANGELOG_R0_REV9.md`.

La REV8 nasce dalla prima esecuzione su Windows. Su Windows il ripristino rifiuta subito, senza toccare nulla, quando un altro programma tiene aperto l'archivio. Cinque controlli di contratto che fallivano solo su Windows per difetti dei controlli stessi sono corretti. Dettagli in `Sorgenti/docs/CHANGELOG_R0_REV8.md`.

Usare copie distinte per modalità ordinaria e sperimentale. Una volta registrati i metadati MQTT della sessione ordinaria il passaggio allo spool sperimentale sullo stesso archivio è impedito. Non riutilizzare archivi di esercizio, non retrocedere a versioni precedenti sul database di questa prova e non usare due Collector per la stessa identità client.

## Ricostruzione

Estrarre in un nuovo percorso breve. Con Python 3.11 o superiore eseguire dalla cartella che contiene questo file

```text
python -B -I crea_windows.py
python -B -I crea_windows.py --crea ../pacchetti_R5
```

Il primo comando confronta le impronte. Il secondo ricompila in una directory temporanea e richiede SDK .NET 10.0.100, i pacchetti NuGet per win-x64, Node 24.22.3, npm, NSIS 3.11 con target amd64-unicode e makensis nel PATH. Le dipendenze devono essere già disponibili localmente o accessibili dalle fonti autorizzate. L'output contiene il programma autoestraente, il file portatile e SHA256.txt. La cartella di destinazione deve essere nuova. Percorsi e metadati di compilazione possono cambiare i byte di una ricompilazione. Il confronto con la consegna originale si effettua sui file scaricati prima di ricompilare.

## Vincoli

La sottocartella Sorgenti è la radice della soluzione. Il pacchetto non contiene il GeoPackage ufficiale. Per la prova nativa usare una VM Windows x64 con NTFS. Eseguire la build Release con avvisi come errori e verificare avvio, arresto, blocchi dei file e ripristino. Non usare il kit REV3 per certificare questi sorgenti. Il pacchetto include avvisi sulle dipendenze di terzi. La licenza del prodotto e la firma di rilascio richiedono la decisione del titolare.
