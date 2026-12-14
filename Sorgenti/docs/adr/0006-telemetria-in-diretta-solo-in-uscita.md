# Telemetria in diretta: il programma si collega, non si fa raggiungere

Le letture dei sensori arrivano perché il programma apre una connessione **in uscita** verso un punto di raccolta (broker MQTT) e vi si abbona in sola lettura. Non apre nessuna porta per i sensori: l'ADR 0001 («solo localhost») resta valida. Si è scartato un broker dentro il programma, che avrebbe esposto il computer di chi lo usa alla rete dell'impianto.

Le letture automatiche entrano nei canali esistenti (`fm_telemetry_samples_v031`, solo aggiunta) con la qualità decisa da regole fisse e dichiarate; chi collega un canale a un sensore ne risponde (una riga nel registro per collegamento creato o tolto, non per ogni lettura). Indirizzo e password del punto di raccolta stanno nell'ambiente di avvio, mai nella banca dati.

## Consequences

- Serve un punto di raccolta gestito da altri (Mosquitto sullo stesso computer, o il gateway dell'impianto): il programma non lo installa e non lo protegge.
- Il programma non pubblica mai: nessun comando agli impianti passa di qui.
- A programma chiuso le letture si conservano solo se il punto di raccolta le tiene (sessione persistente, QoS 1): è una proprietà del punto di raccolta, non del programma.
- Una lettura che non si riesce a scrivere aspetta in memoria; va persa se il programma viene chiuso mentre la banca dati non è scrivibile. Non si è aggiunto un secondo file di attesa (ADR 0005).
- La stima degli occupanti è un canale calcolato e riservato: una stima dichiarata come tale, mai un conteggio.

## v0.4.31 · Raccoglitore dei sensori

SwissFM Geo è un programma da scrivania: a programma chiuso non riceve nulla. Per questo esiste un secondo programma, il Raccoglitore dei sensori, che resta acceso e conserva le letture; SwissFM Geo le va a prendere (di nuovo una connessione **in uscita**, HTTP) quando si apre. Il Raccoglitore ascolta solo su localhost, salvo scelta esplicita con una chiave di almeno 24 caratteri. Le qualità riproducibili sono sempre ricalcolate da SwissFM Geo con le sue regole. Il solo fatto d'arrivo `ORA_INCERTA`, non ricostruibile in un secondo momento, è trasferito dal Raccoglitore aggiornato con la tripletta `SUSPECT / ORA_INCERTA / ARRIVO`: non attenua mai una qualità più specifica o grave e lascia traccia del motivo in `evidence_ref`.
