# Punto 18.4 su Windows · annullare un ascolto chiudendo la richiesta

Prova di sviluppo, non evidenza di gate. Sorgenti REV10 (`da30039a8878edfd52fafb4fcb8cb674e542bb727d747ff07a75932d5e82aad4`), nessun file del kit cambiato.

## Domanda

Nella prima esecuzione delle suite storiche su Windows, `test_uso_v0436` (punto 18.4) ha misurato 30,0 secondi invece di «pochi secondi» tra la chiusura della richiesta «Ascolta tutto» e il posto di nuovo libero. Difetto del prodotto su Windows o della suite?

## Prova

`QA/sonda_18_4_annulla_ascolto.py`: Collector vero (Release), broker amqtt vero, la stessa richiesta della suite, chiusa in quattro modi. Il posto è libero quando un secondo «Ascolta tutto» non è più rifiutato con 409 entro 1,5 secondi: un valore intorno a 1,5 s vuol dire «subito».

| Come finisce la richiesta | Linux | Windows (run 49618525040) |
|---|---|---|
| `close()`, come fa la suite | 1,75 s | 1,76 s |
| solo FIN (mezza chiusura) | 1,76 s | 1,50 s |
| RST (chiusura brusca) | 1,50 s | 1,51 s |
| `close()`, seconda volta | 1,75 s | 1,50 s |
| lasciata aperta (controllo) | 29,69 s | 29,64 s |

## Risposta

Su Windows il prodotto annulla l'ascolto subito, come su Linux, in tutti i modi di chiudere la richiesta. Il FAIL del punto 18.4 su Windows è della suite, non del prodotto.

La causa precisa nella suite non è stata cercata. La suite non misura il posto direttamente: aspetta che una «prova dell'indirizzo» riceva un messaggio MQTT pubblicato da un altro thread, e i 30,0 secondi coincidono con il tempo massimo di quell'attesa.

## Limiti

Un solo runner, una corsa, cinque misure per sistema. Non è la chiusura fatta da un browser vero: quella è coperta dai copioni del browser, non eseguiti su Windows.
