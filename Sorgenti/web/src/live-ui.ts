import './live.css';
import {utcToSwissMarked} from './time-model';
import {OCCUPANCY_NOTE,OFF_HELP,STATUS_SHAPE,STATUS_WORD,airChangesText,checkTopic,checkValueKey,co2ChannelsWithoutEstimate,countText,estimateText,
  linkableChannels,positiveNumberText,statusClass,volumeText} from './live-model';
import type {Channel} from './live-model';
/** v0.4.30 · «Sensori in diretta»: thin DOM over live-model.ts. Same caller, errors and CSRF as the other telemetry sections (the `work` function). */
type Caller = <T>(url:string,init?:RequestInit)=>Promise<T>;
type Context = {portfolio:number|null;building:number|null;role:string|null;management:boolean};
type Binding={id:number;point_id:number;channel_code:string;label:string;unit_code:string;topic:string;value_key:string|null;state:string;latest_utc:string|null;conflict_count?:number};
type Live={connection:{state:string;sentence:string;last_message_utc:string|null};bindings:Binding[];can_edit:boolean};
type Model={id:number;co2_point_id:number;volume_milli_m3:number;air_changes_milli_h:number;state:string;co2_label:string;latest_milli:number|null;latest_utc:string|null};
type Occupancy={models:Model[];restricted:boolean;note?:string};
let api:Caller,context:()=>Context,notice:(s:string,kind?:'error')=>void;
let turn=0,channels:Channel[]=[],live:Live|null=null,occupancy:Occupancy|null=null,failure='',channelSignature='';
const host=()=>{const x=document.getElementById('live-workbench');if(!x)throw new Error('Sensori in diretta: elemento assente live-workbench');return x;};
function node<K extends keyof HTMLElementTagNameMap>(parent:HTMLElement,tag:K,label='',cls=''):HTMLElementTagNameMap[K]{
  const n=document.createElement(tag);if(label)n.textContent=label;if(cls)n.className=cls;parent.append(n);return n;
}
const when=(utc:string|null|undefined)=>utc?utcToSwissMarked(utc):'';
const canEdit=()=>!!live?.can_edit&&context().role!=='ANALYST';
/** Called by the telemetry panel each time its channels are drawn; the form is redrawn only when the channels that matter changed. */
export function setLiveChannels(points:Channel[]){
  channels=points.map(p=>({id:p.id,label:p.label,origin:p.origin,state:p.state,unit_code:p.unit_code,reading_kind:p.reading_kind}));
  const sig=JSON.stringify(channels);if(sig===channelSignature)return;channelSignature=sig;
  if(live)draw();
}
export function resetLive(){++turn;live=null;occupancy=null;failure='';channels=[];channelSignature='';host().replaceChildren();}
export async function refreshLive(){
  const c=context();if(!c.portfolio||!c.building||!c.management)return;
  const mine=++turn,pid=c.portfolio,bid=c.building;
  try{
    const [l,o]=await Promise.all([api<Live>(`/api/fm/${pid}/telemetry/live/building/${bid}`),api<Occupancy>(`/api/fm/${pid}/telemetry/occupancy/building/${bid}`)]);
    const now=context();if(mine!==turn||now.portfolio!==pid||now.building!==bid||!now.management)return;
    live=l;occupancy=o;failure='';
  }catch(e){if(mine!==turn)return;live=null;occupancy=null;failure=e instanceof Error?e.message:String(e);}
  draw();
}
function draw(){
  const root=host();root.replaceChildren();
  node(root,'h4','Sensori in diretta');
  if(!live){node(root,'p',failure?'I sensori in diretta non sono disponibili: '+failure:'Caricamento dei sensori in diretta…','live-note'+(failure?' live-error':''));return;}
  const cls=statusClass(live.connection.state);
  const status=node(root,'div','','live-status');status.setAttribute('role','status');
  const shape=node(status,'span',STATUS_SHAPE[cls],'live-shape live-'+cls.toLowerCase());shape.setAttribute('aria-hidden','true');
  node(status,'span',STATUS_WORD[cls]+'.','live-sub');
  node(status,'span',live.connection.sentence,'live-line');
  if(live.connection.last_message_utc)node(status,'span','Ultimo messaggio: '+when(live.connection.last_message_utc),'live-sub');
  if(live.connection.state==='OFF')node(root,'p',OFF_HELP,'live-note');
  drawBindings(root);
  drawOccupancy(root);
}
/** A button that asks for a reason (required) before it sends. */
function reasonButton(parent:HTMLElement,label:string,what:string,send:(reason:string)=>Promise<void>){
  const wrap=node(parent,'div');
  const open=node(wrap,'button',label,'live-btn');open.type='button';open.setAttribute('aria-label',`${label}: ${what}`);
  open.onclick=()=>{
    open.hidden=true;
    const form=node(wrap,'form','','live-form');
    const lab=node(form,'label','Motivo (obbligatorio)');const input=node(lab,'input');input.required=true;input.maxLength=240;input.name='reason';
    const ok=node(form,'button','Conferma','live-btn');ok.type='submit';
    const no=node(form,'button','Annulla','live-btn');no.type='button';
    no.onclick=()=>{form.remove();open.hidden=false;open.focus();};
    form.onsubmit=ev=>{ev.preventDefault();const reason=input.value.trim();if(!reason){input.setCustomValidity('Indicare il motivo.');input.reportValidity();input.setCustomValidity('');return;}
      ok.disabled=true;void send(reason).finally(()=>{ok.disabled=false;});};
    input.focus();
  };
}
/** Sends a write, says what happened, then reloads the section. */
async function write(url:string,body:Record<string,unknown>,done:string|((r:any)=>string)){
  const c=context();if(!c.portfolio||!c.building)return;
  try{
    const r=await api<any>(url,{method:'POST',body:JSON.stringify({portfolio_id:c.portfolio,...body})});
    notice(typeof done==='string'?done:done(r));
    await refreshLive();
  }catch(e){notice('Sensori in diretta: '+(e instanceof Error?e.message:String(e)),'error');}
}
function drawBindings(root:HTMLElement){
  const active=live!.bindings.filter(b=>b.state==='ACTIVE');
  node(root,'h4',active.length?countText(active.length,'canale collegato a un sensore','canali collegati a un sensore'):'Canali collegati ai sensori');
  const list=node(root,'div','','live-list');
  if(!active.length)node(list,'p','Nessun canale è collegato a un sensore.','live-note');
  for(const b of active){
    const item=node(list,'div','','live-item');const text=node(item,'div');
    node(text,'strong',b.label);
    node(text,'small',`Indirizzo del sensore: ${b.topic}${b.value_key?` · valore: ${b.value_key}`:''}`);
    node(text,'small',`Ultima lettura: ${b.latest_utc?when(b.latest_utc):'nessuna lettura'}`);
    if(typeof b.conflict_count==='number'&&b.conflict_count>0)
      node(text,'small',`Attenzione: ${b.conflict_count} valori discordanti registrati; misura originale conservata.`,'live-note');
    if(canEdit())reasonButton(item,'Scollega',`canale ${b.label}`,reason=>write(`/api/fm/telemetry/live/bindings/${b.id}/retire`,{evidence_ref:reason},'Il canale è stato scollegato dal sensore.'));
  }
  if(!canEdit())return;
  const options=linkableChannels(channels,live!.bindings);
  const form=node(root,'form','','live-form');form.setAttribute('aria-label','Collega un canale a un sensore');
  node(form,'h4','Collega un canale a un sensore','live-wide');
  const sel=node(node(form,'label','Canale'),'select');sel.name='point_id';sel.required=true;
  sel.add(new Option(options.length?'Scegliere il canale':'Nessun canale di sensore o contatore libero',''));
  for(const p of options)sel.add(new Option(`${p.label} · ${p.unit_code}`,String(p.id)));
  const topic=node(node(form,'label','Indirizzo del sensore'),'input');topic.name='topic';topic.required=true;topic.maxLength=200;topic.autocomplete='off';
  const key=node(node(form,'label','Nome del valore nel messaggio (facoltativo)'),'input');key.name='value_key';key.maxLength=80;key.autocomplete='off';
  const proof=node(node(form,'label','Prova'),'input');proof.name='evidence_ref';proof.required=true;proof.maxLength=240;
  const err=node(form,'p','','live-note live-error live-wide');err.setAttribute('role','alert');
  const go=node(form,'button','Collega','live-btn');go.type='submit';
  form.onsubmit=ev=>{ev.preventDefault();
    const t=topic.value.trim(),k=key.value.trim(),wrong=checkTopic(t)||checkValueKey(k);err.textContent=wrong;if(wrong)return;
    go.disabled=true;
    void write('/api/fm/telemetry/live/bindings',{point_id:Number(sel.value),topic:t,value_key:k,min_interval_seconds:null,evidence_ref:proof.value.trim()},'Il canale è stato collegato al sensore.').finally(()=>{go.disabled=false;});};
}
function drawOccupancy(root:HTMLElement){
  const occ=occupancy;if(!occ||occ.restricted)return;
  node(root,'h4','Occupanti stimati');
  node(root,'p',OCCUPANCY_NOTE,'live-note');
  const active=occ.models.filter(m=>m.state==='ACTIVE');
  const list=node(root,'div','','live-list');
  if(!active.length)node(list,'p','Nessuna stima degli occupanti è attiva.','live-note');
  for(const m of active){
    const item=node(list,'div','','live-item');const text=node(item,'div');
    node(text,'strong',`Canale di CO₂: ${m.co2_label}`);
    node(text,'small',`Volume del locale: ${volumeText(m.volume_milli_m3)} · ${airChangesText(m.air_changes_milli_h)}`);
    node(text,'small',`Ultima stima: ${estimateText(m.latest_milli)}${m.latest_utc?' · '+when(m.latest_utc):''}`);
    if(canEdit())reasonButton(item,'Togli',`stima del canale ${m.co2_label}`,reason=>write(`/api/fm/telemetry/occupancy-models/${m.id}/retire`,{evidence_ref:reason},'La stima degli occupanti è stata tolta.'));
  }
  if(!canEdit())return;
  const options=co2ChannelsWithoutEstimate(channels,occ.models);
  const form=node(root,'form','','live-form');form.setAttribute('aria-label','Aggiungi una stima degli occupanti');
  node(form,'h4','Aggiungi una stima degli occupanti','live-wide');
  const sel=node(node(form,'label','Canale di CO₂'),'select');sel.name='co2_point_id';sel.required=true;
  sel.add(new Option(options.length?'Scegliere il canale':'Nessun canale di CO₂ libero',''));
  for(const p of options)sel.add(new Option(p.label,String(p.id)));
  const vol=node(node(form,'label','Volume del locale (m³)'),'input');vol.name='volume_m3';vol.required=true;vol.inputMode='decimal';vol.autocomplete='off';
  const air=node(node(form,'label','Ricambi d’aria all’ora'),'input');air.name='air_changes_per_hour';air.required=true;air.inputMode='decimal';air.autocomplete='off';
  const proof=node(node(form,'label','Prova'),'input');proof.name='evidence_ref';proof.required=true;proof.maxLength=240;
  const err=node(form,'p','','live-note live-error live-wide');err.setAttribute('role','alert');
  const go=node(form,'button','Aggiungi la stima','live-btn');go.type='submit';
  form.onsubmit=ev=>{ev.preventDefault();
    const v=positiveNumberText(vol.value),a=positiveNumberText(air.value);
    err.textContent=!v?'Il volume del locale deve essere un numero maggiore di zero, per esempio 120.':!a?'I ricambi d’aria all’ora devono essere un numero maggiore di zero, per esempio 1.5.':'';
    if(!v||!a)return;go.disabled=true;
    void write('/api/fm/telemetry/occupancy-models',{co2_point_id:Number(sel.value),volume_m3:v,air_changes_per_hour:a,evidence_ref:proof.value.trim()},
      r=>String(r?.warning??'La stima degli occupanti è stata aggiunta.')).finally(()=>{go.disabled=false;});};
}
export function initLive(work:Caller,getContext:()=>Context,alert:(s:string,kind?:'error')=>void){
  api=work;context=getContext;notice=alert;
}
