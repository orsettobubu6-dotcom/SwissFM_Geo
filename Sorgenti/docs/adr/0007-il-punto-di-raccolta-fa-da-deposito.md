# Letture MQTT: il punto di raccolta fa da deposito, non un secondo file

Stato: **proposta** (R0 REV11). La approva il titolare; fino ad allora il criterio G02-C01 della tabella di marcia resta aperto.

Il criterio G02-C01 chiede di «sostituire la coda volatile con uno spool durevole». Dalla R0 REV5 il Raccoglitore conferma
una lettura QoS 1 al punto di raccolta (broker MQTT) **solo dopo** averla scritta nella banca dati, nella stessa
transazione della sua ricevuta. Una lettura non ancora scritta non è confermata, quindi resta nel punto di raccolta, che la
rimanda. Per le letture QoS 1 la coda in memoria non c'è più: il deposito è il punto di raccolta.

Si propone di non aggiungere un secondo file di attesa per MQTT (coerente con l'ADR 0005, file unico) e di tenere lo spool
durevole solo come requisito per le sorgenti che non hanno un punto di raccolta che conserva (Modbus, M-Bus, BACnet: G05).

## Su cosa si basa

- Prove di sviluppo con Mosquitto 2.0.18 vero, su Linux e su Windows, sulla R0 REV10: 13 scenari, 19'170 letture, nessuna
  persa e nessuna doppia, con chiusura forzata sotto carico, punto di raccolta riavviato o chiuso di forza, banca dati
  bloccata, ripristino da copia. Non sono evidenza di gate.
- La modalità durevole sperimentale (`SWISSFM_EXPERIMENTAL_DURABLE_MQTT=1`), nelle misure riportate dalla master roadmap
  sulla 0.4.44.23, perdeva più letture della modalità ordinaria.

## Consequences

- La garanzia vale quanto il punto di raccolta: serve una sessione persistente, QoS 1 e una coda che non scarti. Sono
  impostazioni del punto di raccolta, non del programma, e vanno scritte nelle istruzioni di installazione.
- Le letture QoS 0 restano «al meglio»: aspettano in memoria (al massimo 10'000) e si perdono se il programma viene chiuso
  mentre la banca dati non è scrivibile. È dichiarato, come chiede G02-C02.
- Una lettura confermata dopo una copia di sicurezza sparisce con il ripristino di quella copia: il punto di raccolta non la
  rimanda. Chi ripristina deve saperlo.
- La modalità durevole sperimentale resta spenta e non qualificata. Toglierla dal codice è una decisione separata.
- Per i protocolli a interrogazione (G05) lo spool resta da progettare: lì non c'è nessuno che conserva al posto del programma.
