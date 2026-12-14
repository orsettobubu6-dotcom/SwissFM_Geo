# SwissFM Geo

Gestionale dei costi e della manutenzione degli edifici (facility management) per enti e proprietari in Svizzera, costruito attorno alla mappa: ogni dato appartiene a un **edificio** che ha una **posizione**.

## Patrimonio

**Portafoglio**:
Insieme di **edifici** gestiti dalle stesse persone, con i propri budget, contratti e permessi. Un utente vede solo i portafogli di cui è membro.
_Avoid_: progetto, cliente, patrimonio

**Edificio**:
Costruzione gestita in un **portafoglio**; può appartenere a più portafogli (edificio condiviso).
_Avoid_: immobile, stabile, oggetto, fabbricato

**EGID**:
Identificativo federale di un **edificio** nel **registro federale**.

**Registro federale**:
Il Registro federale degli edifici e delle abitazioni, da cui il programma legge EGID, indirizzo e **posizione** di origine. A schermo compare anche la sigla «REA» (pannelli e verifica del registro): nei testi nuovi preferire «registro federale».
_Avoid_: RegBL

**Dossier dell'edificio**:
Scheda che raccoglie tutto ciò che si sa di un **edificio**: dati del registro, superfici, posizione, interventi, contratti, energia.

## Posizione

**Posizione**:
Il punto dell'**edificio** sulla mappa; le sue coordinate sono LV95 (Est, Nord) o WGS84 (latitudine, longitudine). Un edificio senza posizione esiste ma non compare sulla mappa.
_Avoid_: georeferenziazione, localizzazione, sito

**Origine della posizione**:
Da dove viene la **posizione**: «registro federale» oppure «manuale».

**Posizione lontana**:
Una **posizione** a più di 20 km da ogni altro edificio del **portafoglio** o a più di 2 km da quella del **registro federale**; si salva solo dopo conferma.

**Storia delle posizioni**:
Le posizioni passate di un **edificio**, con chi le ha messe, quando e con quale nota.

## Mappa

**Tema**:
Il punto di vista con cui la mappa colora gli **edifici**: Oggi, Interventi, Contratti, Costi, Stato, Allarmi, Energia. Ogni pagina ha il suo tema (Piani periodici e Controlli usano Interventi; Diagnosi e Registro usano Oggi).
_Avoid_: filtro, vista

**Livello**:
Uno strato della mappa che si accende o spegne dal pannello a sinistra (per esempio i livelli privati del portafoglio); non colora gli edifici, a differenza del **tema**.

**Classe**:
Il giudizio di un **tema** su un **edificio**: CRIT, WARN, OK oppure NONE (senza dati), ciascuno con forma e colore propri.
_Avoid_: stato, semaforo, colore

**Parte libera**:
La porzione della mappa non coperta dallo **spazio di lavoro**, dove gli edifici vengono inquadrati.

**Spazio di lavoro**:
Il pannello delle pagine (Oggi, Interventi, Costi…) accanto alla mappa, in una delle tre larghezze: Mappa grande, Metà, Solo elenco.
_Avoid_: finestra, sidebar, pannello laterale

**Disposizione**:
Come stanno la mappa e lo **spazio di lavoro**: affiancati in una delle tre larghezze, oppure uno alla volta su finestra stretta (sotto 1’100 px), con l'interruttore «Mappa | Elenco».
_Avoid_: layout, split

## Lavoro e costi

**Intervento**:
Un lavoro su un **edificio** (guasto, manutenzione, ordine), dalla segnalazione alla verifica. Alcuni testi a schermo dicono ancora «ordine di lavoro»: nei testi nuovi usare «intervento».
_Avoid_: ticket, task

**Piano periodico**:
Regola che genera **interventi** a scadenze fisse.

**Controllo**:
Verifica obbligatoria o periodica su un impianto o un elemento dell'**edificio**.

**Fattura**:
Documento di costo registrato su un **edificio** o un **portafoglio**; vale nei costi solo dopo il **doppio controllo**.

**Doppio controllo**:
Regola per cui chi registra una **fattura** non può essere chi la verifica. A schermo la regola si vede come «Da approvare» e come approvazione da parte di un'altra persona.
_Avoid_: quattro occhi

**Budget**:
Importo previsto per un **esercizio** su un **edificio** o un **portafoglio**; il confronto con lo speso dà la **classe** del tema Costi.

**Esercizio**:
L'anno contabile a cui si riferiscono budget e fatture.
_Avoid_: anno fiscale, periodo

## Contratti

**Contratto**:
Accordo con un fornitore per un **edificio**, con durata, preavviso e termine di disdetta.

**Scadenzario**:
L'elenco dei **contratti** ordinati per termine di disdetta.

**Disdetta**:
L'atto con cui si chiude un **contratto** al suo termine; registrata in ritardo solo con la nota della prova di spedizione e finché il termine non è passato.

## Stato ed energia

**Valutazione dello stato**:
Il grado dato a un **edificio** o a un suo elemento: 1 Ottimo, 2 Buono, 3 Discreto, 4 Scadente, 5 Critico.

**Contatore**:
Strumento di misura del consumo (elettricità, acqua, calore) letto a mano.

**Canale**:
Serie di misure automatiche di un sensore (telemetria).

**Collegamento a un sensore**:
Legame fra un **canale** e l'indirizzo su cui un sensore pubblica le sue letture; da quel momento le letture arrivano da sole (v0.4.30).
_Avoid_: binding, sottoscrizione

**Punto di raccolta dei sensori**:
Il servizio (broker MQTT) a cui i sensori mandano le letture e a cui il programma si collega per riceverle.
_Avoid_: broker, server dei sensori (a schermo)

**Raccoglitore dei sensori**:
Programma a sé, sempre acceso, che riceve e conserva le letture dei sensori anche quando SwissFM Geo è chiuso; SwissFM Geo le recupera quando si apre (v0.4.31).
_Avoid_: collector, gateway (a schermo)

**Occupanti stimati**:
**Canale** calcolato dalla CO₂ di un locale con il volume e i ricambi d'aria dichiarati. È una stima, mai un conteggio; accesso riservato.

**Allarme**:
Segnalazione aperta quando una **regola d'allarme** è violata da un **canale**.

**Regola d'allarme**:
Soglia o condizione su un **canale** che apre un **allarme**.

## Persone

**Amministratore**:
Utente che gestisce utenti, portafogli e configurazione.

**Manager**:
Utente che lavora sui dati dei propri **portafogli**.

**Analista**:
Utente in sola lettura («Analista (sola lettura)» a schermo): vede, non scrive.
_Avoid_: lettore, ospite
