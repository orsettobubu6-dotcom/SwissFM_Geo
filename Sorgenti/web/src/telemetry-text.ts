/** v0.4.19 · Words on the telemetry screen for the codes the server keeps (VALID, STALE, MANUAL…). No DOM here.
 *  The codes stay what they are in the database and in the API; only what a person reads changes. */
const WORDS:Record<string,string>={
  // state of a channel and quality of a reading
  VALID:'valida',SUSPECT:'da verificare',REJECTED:'scartata',STALE:'non aggiornato',UNAVAILABLE:'nessuna lettura',
  // origin of a channel, protocol and status of a device
  MANUAL:'manuale',METER:'contatore',SENSOR:'sensore',FEDERAL_OPEN_DATA:'dati pubblici federali',CALCULATED:'calcolato',
  CSV:'file CSV',OTHER:'altro',ACTIVE:'attivo',PLANNED:'previsto',OUT_OF_SERVICE:'fuori servizio',RETIRED:'dismesso',
};
/** The word for a code; a code not known (REST, MQTT, MODBUS, BACNET are names of protocols) is shown as it is. */
const ALARM_WORDS:Record<string,string>={INFO:'informazione',WARNING:'avviso',HIGH:'alta',CRITICAL:'critica',
  DRAFT:'in bozza',ACTIVE:'attiva',DISABLED:'disattivata',RAISED:'aperto',ACKNOWLEDGED:'preso in carico',WORK_ORDER_LINKED:'con intervento',
  RESOLVED:'risolto',CLOSED:'chiuso',BREACH:'soglia superata',NORMAL:'nella norma',NO_DATA:'nessun dato',BAD_QUALITY:'letture non valide',INSUFFICIENT:'letture insufficienti',STALE:'dato non aggiornato'};
/** v0.4.19 · the word for a code of the alarm section (severity, state of a rule, state of a case, last outcome). */
export function alarmWord(code:string|null|undefined):string{return code?ALARM_WORDS[code]??code.toLowerCase().replace(/_/g,' '):'—';}
export function telemetryWord(code:string|null|undefined):string{return code?WORDS[code]??code:'—';}
/** The state of a channel in the list: the state of its latest reading, said of the channel. */
export function channelState(code:string):string{
  return code==='VALID'?'aggiornato':code==='SUSPECT'?'ultima lettura da verificare':code==='REJECTED'?'ultima lettura scartata':telemetryWord(code);
}
/** The line under the series. It says how many readings the period has and how many the table and the chart show, so the
 *  count is true (it said "500 letture mostrate" while the table showed 18, and "1 letture"). */
export function seriesCountText(total:number,valid:number,inTable:number,truncated:number|null):string{
  const word=(n:number,one:string,many:string)=>`${n} ${n===1?one:many}`;
  if(!total)return 'Nessuna lettura nel periodo scelto.';
  const head=truncated?`Più di ${truncated} letture nel periodo: sono mostrate le ${truncated} più recenti; restringere il periodo per vedere le precedenti.`
    :`${word(total,'lettura','letture')} nel periodo.`;
  const table=inTable<total?` La tabella mostra le ${inTable} più recenti (${inTable} di ${total}).`:'';
  const chart=!valid?' Nessuna lettura valida da mostrare nel grafico.'
    :valid<total?` Il grafico mostra solo ${valid===1?'la lettura valida':`le ${valid} letture valide`}.`:'';
  return head+table+chart;
}
