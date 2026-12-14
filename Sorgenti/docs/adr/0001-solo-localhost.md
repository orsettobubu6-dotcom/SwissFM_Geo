# Il programma ascolta solo su localhost

SwissFM Geo gira sul computer di chi lo usa e accetta connessioni solo da `localhost` (verifica di Host e Origin, nessun CORS). Si è scelto così per non dover gestire un server esposto, certificati e attacchi di rete in enti piccoli senza informatica propria; più persone lavorano sullo stesso file SQLite a turno, non contemporaneamente da rete.

## Consequences

Un uso multiutente da rete richiede un'altra architettura (server, TLS, gestione delle sessioni remote), non un'opzione di configurazione.
