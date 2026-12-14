import {swissDayBounds,utcToSwiss} from './time-model';
import {swissMax} from './ui-format';
import {alarmWord} from './telemetry-text';
/** v0.4.18: the period "dal … al" is made of Swiss days; the end never goes past now. */
function periodUtc(from:string,to:string){
  const next=Date.parse(swissDayBounds(to).to)+1000;
  return {fromUtc:swissDayBounds(from).from,toUtc:new Date(Math.min(next,Date.now())).toISOString().slice(0,19)+'Z'};
}
/** Private v0.3.2/0.3.3: alarms + measured 15-minute energy analytics, no fabricated data. */
type Caller = <T>(url:string, init?:RequestInit)=>Promise<T>;
type Context = {portfolio:number|null;building:number|null;role:string|null;management:boolean};
type Rule = {id:number;point_id:number;rule_code:string;point_label:string;comparator:string;
  threshold_milli:number|null;unit_code:string;severity:string;state:string;last_outcome:string|null;created_by:number};
type AlarmCase = {id:number;rule_id:number;rule_code:string;severity:string;status:string;
  raised_at_utc:string;work_order_id:number|null};
type Alarms = {rules:Rule[];cases:AlarmCase[];rules_truncated:boolean;cases_truncated:boolean};
type Daily = {local_date:string;valid_intervals:number;observed_consumption:number;peak_rate_per_hour:number|null};
type Hourly = {local_hour:number;count:number;mean_rate_per_hour:number};
type Spike = {observed_at_utc:string;rate_per_hour:number;threshold_per_hour:number};
type Profile = {point_id:number;unit_code:string;reading_kind:string;interval_seconds:number;from_utc:string;to_utc:string;
  expected_intervals:number;valid_intervals:number;valid_samples:number;suspect_samples:number;rejected_samples:number;
  reset_samples:number;irregular_intervals:number;coverage_percent:number;observed_consumption:number|null;
  complete_period_consumption:number|null;consumption_unit:string|null;peak_rate_per_hour:number|null;
  peak_at_utc:string|null;rate_unit:string;mean_rate_per_hour:number|null;night_mean_rate_per_hour:number|null;
  p95_rate_per_hour:number|null;daily:Daily[];hourly:Hourly[];spikes:Spike[];quality_note:string};
let api:Caller,context:()=>Context,notify:(msg:string)=>void;
let seq=0,energySeq=0;
const id=(name:string)=>{const e=document.getElementById(name);if(!e)throw new Error('Pannello allarmi: '+name+' mancante');return e;};
const input=(name:string)=>id(name) as HTMLInputElement|HTMLSelectElement;
const txt=(name:string,value:string)=>{id(name).textContent=value;};
const format=(x:number|null|undefined,digits=2)=>x==null?'—':swissMax(x,digits);
const sentence=(text:string)=>text.replaceAll('_',' ').toLowerCase();
const elem=(parent:HTMLElement,tag:string,text:string,cls?:string)=>{
  const e=document.createElement(tag);e.textContent=text;if(cls)e.className=cls;parent.append(e);return e;
};
function current(){const c=context();if(!c.portfolio||!c.building||!c.management)throw new Error('Seleziona un edificio nel gestionale');return c;}
function payloadForm(form:HTMLFormElement,name:string){return String((form.elements.namedItem(name) as HTMLInputElement|null)?.value??'').trim();}
function secure(){const c=context();return c.role!=='ANALYST'&&c.management&&!!c.portfolio&&!!c.building;}
function btn(parent:HTMLElement,label:string,fn:()=>Promise<void>,disabled=false){
  const button=elem(parent,'button',label,'ae-mini') as HTMLButtonElement;
  button.type='button';button.disabled=disabled;
  button.onclick=()=>{button.disabled=true;void fn().catch(e=>notify(String(e))).finally(()=>button.disabled=disabled);};
  return button;
}
function status(state:string){return state==='ACTIVE'?'ae-ready':state==='DISABLED'?'ae-muted': 'ae-draft';}
function renderAlarms(data:Alarms){
  const rules=id('ae-rules'),cases=id('ae-cases');rules.replaceChildren();cases.replaceChildren();
  const openCases=data.cases.filter(c=>c.status==='RAISED'||c.status==='ACKNOWLEDGED').length;
  txt('ae-alarm-summary',`${data.rules.length===1?'1 regola visibile':data.rules.length+' regole visibili'} · ${openCases===1?'1 allarme aperto':openCases+' allarmi aperti'}${data.rules_truncated||data.cases_truncated?' · elenchi parziali':''}`);
  if(!data.rules.length)elem(rules,'p','Nessuna regola configurata. Serve approvazione di un secondo utente prima dell’attivazione.','hint');
  for(const r of data.rules){
    const card=elem(rules,'article','', 'ae-item');
    const h=elem(card,'strong',`${r.rule_code} · ${r.point_label}`);
    h.title=`Canale #${r.point_id}`;
    const badge=elem(card,'span',`Gravità ${alarmWord(r.severity)} · ${alarmWord(r.state)}`,`ae-state ${status(r.state)}`);
    badge.setAttribute('aria-label',`Regola ${alarmWord(r.state)}, gravità ${alarmWord(r.severity)}`);
    elem(card,'small',`${COMPARE[r.comparator]??r.comparator}${r.threshold_milli!=null?' '+format(r.threshold_milli/1000,3)+' '+r.unit_code:''} · ultima valutazione: ${r.last_outcome?alarmWord(r.last_outcome):'mai eseguita'}`);
    if(secure()){
      const controls=elem(card,'div','', 'ae-actions');
      if(r.state==='DRAFT')btn(controls,'Approva (2° utente)',()=>ruleAction(r.id,'APPROVE'));
      else if(r.state==='ACTIVE')btn(controls,'Disattiva',()=>ruleAction(r.id,'DISABLE'));
      else if(r.state==='DISABLED')btn(controls,'Riattiva',()=>ruleAction(r.id,'ENABLE'));
    }
  }
  if(!data.cases.length)elem(cases,'p','Nessun evento d’allarme registrato.','hint');
  for(const c of data.cases){
    const card=elem(cases,'article','', 'ae-item');
    elem(card,'strong',`#${c.id} · ${c.rule_code}`);
    elem(card,'span',`Gravità ${alarmWord(c.severity)} · ${alarmWord(c.status)}`,`ae-state ${c.status==='RAISED'?'ae-danger':c.status==='ACKNOWLEDGED'?'ae-draft':'ae-muted'}`);
    elem(card,'small',`Segnalato: ${utcToSwiss(c.raised_at_utc)}${c.work_order_id?' · ordine #'+c.work_order_id:''}`);
    if(secure()&&(c.status==='RAISED'||c.status==='ACKNOWLEDGED')){
      const controls=elem(card,'div','','ae-actions');
      if(c.status==='RAISED')btn(controls,'Prendi in carico',()=>caseAction(c.id,'ACKNOWLEDGE'));
      else {btn(controls,'Risolto',()=>caseAction(c.id,'RESOLVE'));btn(controls,'Falso positivo',()=>caseAction(c.id,'FALSE_POSITIVE'));}
      if(!c.work_order_id)btn(controls,'Prepara ordine FM',()=>prepareWorkOrder(c.id));
    }
  }
}
/** v0.4.19: words for the codes shown in the cards and asked in the prompts. */
const COMPARE:Record<string,string>={GT:'maggiore di',GE:'maggiore o uguale a',LT:'minore di',LE:'minore o uguale a',EQ:'uguale a',NE:'diverso da',STALE:'dato non aggiornato'};
const RULE_ACTION:Record<string,string>={APPROVE:'approvare la regola',DISABLE:'disattivare la regola',ENABLE:'riattivare la regola',REJECT:'respingere la regola'};
const CASE_ACTION:Record<string,string>={ACKNOWLEDGE:'la presa in carico',RESOLVE:'la risoluzione',CLOSE:'la chiusura',REOPEN:'la riapertura'};
async function ruleAction(ruleId:number,action:string){
  const c=current();const proof=prompt(`Riferimento documentale per ${RULE_ACTION[action]??'questa decisione'}`)?.trim();if(!proof)return;
  await api('/api/fm/alarms/rules/action',{method:'POST',body:JSON.stringify({portfolio_id:c.portfolio,rule_id:ruleId,action,evidence_ref:proof})});
  notify('Decisione sulla regola registrata nel giornale eventi.');await refreshAlarmEnergy();
}
async function caseAction(caseId:number,action:string){
  const c=current();const note=prompt(`Motivazione per ${CASE_ACTION[action]??'questa azione'}`)?.trim();if(!note)return;
  const proof=prompt('Riferimento prova / intervento')?.trim();if(!proof)return;
  await api('/api/fm/alarms/cases/action',{method:'POST',body:JSON.stringify({portfolio_id:c.portfolio,case_id:caseId,action,note,evidence_ref:proof})});
  notify('Stato allarme aggiornato con evento non modificabile.');await refreshAlarmEnergy();
}
async function prepareWorkOrder(caseId:number){
  const c=current();const note=prompt('Motivo e indicazione per l’ordine FM in bozza')?.trim();if(!note)return;
  const proof=prompt('Riferimento documentale')?.trim();if(!proof)return;
  const v=await api<{work_order_id:number;created:boolean}>('/api/fm/alarms/cases/work-order',
    {method:'POST',body:JSON.stringify({portfolio_id:c.portfolio,case_id:caseId,note,evidence_ref:proof})});
  notify(`Ordine FM #${v.work_order_id} ${v.created?'creato in bozza':'già collegato'} (nessun intervento automatico).`);
  await refreshAlarmEnergy();
}
async function addRule(event:Event){
  event.preventDefault();if(!secure())return;
  const c=current(),form=event.currentTarget as HTMLFormElement;
  const get=(n:string)=>payloadForm(form,n);
  if(!channelsFor||channelsFor.portfolio!==c.portfolio||channelsFor.building!==c.building){notify('Gli elenchi di questo edificio si stanno ancora caricando: riprovare tra un istante.');return;}
  if(!Number(get('point_id'))){notify('Scegliere il canale della regola.');return;}
  const comparator=get('comparator');
  const body={portfolio_id:c.portfolio,point_id:Number(get('point_id')),rule_code:get('rule_code'),comparator,
    threshold:comparator==='STALE'?null:get('threshold'),consecutive_samples:comparator==='STALE'?1:Number(get('consecutive_samples')),
    max_gap_seconds:Number(get('max_gap_seconds')),stale_after_seconds:comparator==='STALE'?Number(get('stale_after_seconds')):null,
    severity:get('severity'),procedure_ref:get('procedure_ref'),evidence_ref:get('evidence_ref')};
  const submit=form.querySelector<HTMLButtonElement>('button[type=submit]');if(submit)submit.disabled=true;
  try{
    await api('/api/fm/alarms/rules',{method:'POST',body:JSON.stringify(body)});
    notify('Regola salvata in BOZZA. È necessaria una seconda persona per approvarla.');
    await refreshAlarmEnergy();
  }catch(e){notify('Regola non registrata: '+String(e));}
  finally{if(submit)submit.disabled=false;}
}
/** v0.4.19: the building the list of channels belongs to; a rule is sent only for it (the list alone was the guard). */
let channelsFor:{portfolio:number|null;building:number|null}|null=null;
export function setAlarmChannels(points:Array<{id:number;label:string;channel_code:string}>,ready=true){
  const now=ready&&context?context():null;channelsFor=now?{portfolio:now.portfolio,building:now.building}:null;   // before the start-up there is no context yet
  const select=input('ae-point-select') as HTMLSelectElement;const prev=select.value;
  select.replaceChildren(new Option('Seleziona un canale…',''));
  for(const point of points)select.add(new Option(`${point.label} · ${point.channel_code}`,String(point.id)));
  if(prev&&points.some(p=>String(p.id)===prev))select.value=prev;
}
export function resetAlarmEnergy(){++seq;++energySeq;
  for(const name of ['ae-rules','ae-cases','ae-energy-bars','ae-daily'])id(name).replaceChildren();
  txt('ae-alarm-summary',context&&context().building?'Caricamento…':'Nessun edificio selezionato');txt('ae-energy-summary','Seleziona un canale a 15 minuti');
  txt('ae-compare-state','Nessun confronto attivo');txt('ae-hdd-state','Nessun riepilogo dei gradi-giorno attivo');}
export async function refreshAlarmEnergy(){
  const turn=++seq,c=context();if(!c.portfolio||!c.building||!c.management)return;
  const pid=c.portfolio,bid=c.building;txt('ae-alarm-summary','Aggiornamento regole e allarmi…');
  try{
    const data=await api<Alarms>(`/api/fm/${pid}/alarms/building/${bid}`);
    const now=context();if(turn!==seq||now.portfolio!==pid||now.building!==bid||!now.management)return;
    renderAlarms(data);
  }catch(e){if(turn===seq)txt('ae-alarm-summary','Allarmi non disponibili: '+String(e));}
}
async function evaluate(){
  const c=current();if(!secure())throw new Error('Servono permessi di modifica');
  const result=await api<{evaluated_count:number;results:Array<{raised:boolean}>}>('/api/fm/alarms/evaluate',
    {method:'POST',body:JSON.stringify({portfolio_id:c.portfolio,building_id:c.building})});
  const raised=result.results.filter(r=>r.raised).length;
  notify(`${result.evaluated_count===1?'1 regola approvata verificata':result.evaluated_count+' regole approvate verificate'} · ${raised===1?'1 nuovo caso':raised+' nuovi casi'}. Nessun comando agli impianti.`);
  await refreshAlarmEnergy();
}
function chosenRange(){
  const c=current(),pointId=Number(input('tel-sample-point').value);
  if(!pointId)throw new Error('Seleziona il canale dalla sezione Telemetria');
  const from=input('tel-from').value,to=input('tel-to').value;
  if(!/^\d{4}-\d{2}-\d{2}$/.test(from)||!/^\d{4}-\d{2}-\d{2}$/.test(to))
    throw new Error('Scegliere un intervallo di date.');   // v0.4.19: was "Date nel formato YYYY-MM-DD richieste"
  return {c,pointId,...periodUtc(from,to),from,to};
}
async function loadCompare(){
  const {c,pointId,fromUtc,toUtc}=chosenRange(),start=Date.parse(fromUtc),end=Date.parse(toUtc);
  if(end<=start)throw new Error('Intervallo scelto non valido');
  const previousTo=new Date(start).toISOString().slice(0,19)+'Z';
  const previousFrom=new Date(start-(end-start)).toISOString().slice(0,19)+'Z';
  const turn=++energySeq;
  txt('ae-compare-state','Confronto di due periodi della stessa durata…');
  const query=new URLSearchParams({point_id:String(pointId),from:previousFrom,to:previousTo,
    compare_from:fromUtc,compare_to:toUtc});
  try{
    const data=await api<{comparison_valid:boolean;consumption_delta:number|null;change_percent:number|null;reason:string;
      baseline:{coverage_percent:number};candidate:{coverage_percent:number}}>(`/api/fm/${c.portfolio}/energy/compare?${query}`);
    if(turn!==energySeq||context().portfolio!==c.portfolio||context().building!==c.building)return;
    txt('ae-compare-state',data.comparison_valid?
      `Variazione misurata ${format(data.consumption_delta)} · ${format(data.change_percent)}%. `+
      `Copertura: precedente ${format(data.baseline.coverage_percent)}%, attuale ${format(data.candidate.coverage_percent)}%. `+
      data.reason:`Confronto non disponibile. ${data.reason}`);
  }catch(e){if(turn===energySeq)txt('ae-compare-state','Confronto non disponibile: '+String(e));}
}
async function loadHdd(){
  const {c,from,to}=chosenRange(),station=input('ae-hdd-station').value.trim(),method=input('ae-hdd-method').value.trim();
  if(!station||!method)throw new Error('Indicare la stazione meteo e il metodo dei gradi-giorno.');
  const turn=++energySeq;
  const query=new URLSearchParams({building_id:String(c.building),from,to,station,method});
  try{
    const data=await api<{expected_days:number;observed_days:number;complete:boolean;
      heating_degree_days:number|null;base_temp_c:number|null;source_references:string[];note:string}>(
       `/api/fm/${c.portfolio}/energy/hdd-summary?${query}`);
    if(turn!==energySeq||context().portfolio!==c.portfolio||context().building!==c.building)return;
    txt('ae-hdd-state',`Copertura ${data.observed_days}/${data.expected_days} giorni · `+
      `Gradi-giorno: ${format(data.heating_degree_days)} · Base ${format(data.base_temp_c)} °C. `+
      `${data.complete?'Serie giornaliera completa':'Serie parziale: nessun totale attribuito.'} ${data.note} `+
      `Fonti: ${data.source_references.join(', ')||'non disponibili'}`);
  }catch(e){if(turn===energySeq)txt('ae-hdd-state','Gradi-giorno non disponibili: '+String(e));}
}
async function loadProfile(){
  const c=current();const pointId=Number(input('tel-sample-point').value);
  if(!pointId)throw new Error('Scegli il canale dall’elenco della telemetria');
  const from=input('tel-from').value,to=input('tel-to').value;
  if(!/^\d{4}-\d{2}-\d{2}$/.test(from)||!/^\d{4}-\d{2}-\d{2}$/.test(to))throw new Error('Scegliere un intervallo di date.');
  const turn=++energySeq,pid=c.portfolio,bid=c.building;
  txt('ae-energy-summary','Analisi in corso…');id('ae-energy-bars').replaceChildren();id('ae-daily').replaceChildren();
  try{
    const period=periodUtc(from,to);
    const params=new URLSearchParams({point_id:String(pointId),from:period.fromUtc,to:period.toUtc});
    const d=await api<Profile>(`/api/fm/${pid}/energy/profile?${params}`);
    const now=context();if(turn!==energySeq||now.portfolio!==pid||now.building!==bid||!now.management)return;
    const rate=d.rate_unit;
    txt('ae-energy-summary',`Copertura ${format(d.coverage_percent)}% (${d.valid_intervals}/${d.expected_intervals} intervalli) · `+
      `Picco ${format(d.peak_rate_per_hour)} ${rate} · Notte 00–06 ${format(d.night_mean_rate_per_hour)} ${rate} · `+
      `95% degli intervalli sotto ${format(d.p95_rate_per_hour)} ${rate} · `+
      (d.observed_consumption==null?'Energia non inferita':`Consumo misurato nei soli intervalli validi ${format(d.observed_consumption)} ${d.consumption_unit}`)+
      ` · Totale sull’intero periodo: ${d.complete_period_consumption==null?'non determinabile':format(d.complete_period_consumption)}`);
    // v0.4.19: words, not the codes VALID/SUSPECT/REJECTED/RESET
    txt('ae-quality',`Letture valide ${d.valid_samples} · da verificare ${d.suspect_samples} · scartate ${d.rejected_samples} · `+
      `azzeramenti del contatore ${d.reset_samples} · intervalli irregolari ${d.irregular_intervals}. ${d.quality_note}`);
    const bars=id('ae-energy-bars');
    if(!d.hourly.length)elem(bars,'p','Nessuna misura valida, impossibile costruire un profilo.','hint');
    const vmax=Math.max(0.001,...d.hourly.map(h=>h.mean_rate_per_hour));
    for(const h of d.hourly){const item=elem(bars,'div','','ae-hour');
      elem(item,'small',String(h.local_hour).padStart(2,'0'));
      const track=elem(item,'span','','ae-track');const fill=elem(track,'span','','ae-fill');
      fill.style.width=`${Math.max(0,Math.min(100,h.mean_rate_per_hour/vmax*100))}%`;
      elem(item,'small',`${format(h.mean_rate_per_hour)} ${rate}`);}
    const daily=id('ae-daily');
    for(const day of d.daily){elem(daily,'div',`${day.local_date} · ${day.valid_intervals} intervalli validi · `+
      `${format(day.observed_consumption)} ${d.consumption_unit??'unità non sommabili'} (parziale se mancano intervalli)`,'ae-day');}
    elem(daily,'p',d.spikes.length?`${d.spikes.length} possibili picchi molto sopra i valori abituali, da verificare manualmente.`:
      'Nessun picco statistico robusto individuato; ciò non certifica assenza di anomalie.','hint');
    for(const spike of d.spikes.slice(0,8))elem(daily,'p',
      `Possibile picco ${utcToSwiss(spike.observed_at_utc)}: ${format(spike.rate_per_hour)} ${rate}, soglia di confronto ${format(spike.threshold_per_hour)} ${rate}`,'ae-day');
  }catch(e){if(turn===energySeq){txt('ae-energy-summary','Analisi non disponibile: '+String(e));
    // v0.4.19 (independent verification): what was drawn for the period before is not of this one
    txt('ae-quality','');txt('ae-compare-state','Nessun confronto attivo');for(const name of ['ae-energy-bars','ae-daily'])id(name).replaceChildren();}}
}
export function initAlarmEnergy(work:Caller,getContext:()=>Context,showNotice:(s:string)=>void){
  api=work;context=getContext;notify=showNotice;
  id('ae-rule-form').addEventListener('submit',ev=>void addRule(ev));
  id('ae-evaluate').addEventListener('click',()=>void evaluate().catch(e=>notify(String(e))));
  id('ae-refresh').addEventListener('click',()=>void refreshAlarmEnergy());
  id('ae-load-energy').addEventListener('click',()=>void loadProfile().catch(e=>notify(String(e))));
  id('ae-compare-energy').addEventListener('click',()=>void loadCompare().catch(e=>notify(String(e))));
  id('ae-hdd-load').addEventListener('click',()=>void loadHdd().catch(e=>notify(String(e))));
  input('ae-rule-comparator').addEventListener('change',()=>{
    const stale=input('ae-rule-comparator').value==='STALE';
    input('ae-rule-threshold').disabled=stale;input('ae-rule-stale').disabled=!stale;
  });
}
