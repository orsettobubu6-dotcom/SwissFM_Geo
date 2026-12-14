import {initAlarmEnergy,refreshAlarmEnergy,resetAlarmEnergy,setAlarmChannels} from './alarm-energy-ui';
import {CSV_MAX_BYTES,parseReadingsCsv,swissDay,swissInputNow,swissPeriodUtc,swissToUtc,utcToSwissMarked} from './time-model';
import {swissMax} from './ui-format';
import {channelState,seriesCountText,telemetryWord} from './telemetry-text';
import {initLive,refreshLive,resetLive,setLiveChannels} from './live-ui';   // v0.4.30
/** Private, building-scoped telemetry. Nothing is sent to public REA endpoints. */
type Caller = <T>(url:string,init?:RequestInit)=>Promise<T>;
type Context = {portfolio:number|null;building:number|null;year:number;role:string|null;management:boolean};
type Point = {id:number;channel_code:string;label:string;sensor_family:number;metric_code:string;unit_code:string;
  reading_kind:string;origin:string;state?:string;data_state:string;latest_value?:number;latest_utc?:string;latest_quality?:string};
type Device = {id:number;device_code:string;protocol:string;status:string;manufacturer:string;model:string};
type Hdd = {station_code:string;method_version:string;base_temp_milli_c:number;days:number;degree_days_milli:number;latest_date:string};
type Dashboard = {portfolio_id:number;building_id:number;devices:Device[];points:Point[];degree_days:Hdd[];
  device_total:number;point_total:number;devices_truncated:boolean;points_truncated:boolean;acquisition:string};
type Sample = {observed_at_utc:string;value_milli:number;quality:string;reset_flag:number;source_event_id:string};
type Series = {point_id:number;unit_code:string;reading_kind:string;samples:Sample[];has_more:boolean};
type Catalog = {categories:Array<{id:number;name:string;level:number}>;units:string[];protocols:string[]};
let api:Caller,context:()=>Context,notice:(s:string,kind?:'error')=>void;
let sequence=0,seriesSequence=0,loaded:Dashboard|null=null,selected:number|null=null;
let catalogLoaded=false;
const el=(id:string)=>{const x=document.getElementById(id);if(!x)throw new Error('Telemetria: elemento assente '+id);return x;};
const val=(f:HTMLFormElement,n:string)=>String((f.elements.namedItem(n) as HTMLInputElement|HTMLSelectElement|null)?.value??'').trim();
const control=<T extends HTMLInputElement|HTMLSelectElement>(id:string)=>el(id) as T;
const text=(id:string,s:string)=>{el(id).textContent=s;};
const fmt=(n:number)=>swissMax(n,3);
/** v0.4.18: times are shown as read on a Swiss clock; the database keeps UTC. */
const dt=(s:string)=>utcToSwissMarked(s);   // v0.4.19: the two 02:30 of the October night read differently
function ctx(){const c=context();if(!c.portfolio||!c.building||!c.management)throw new Error('Seleziona edificio e modalità Gestionale');return c;}
function node(parent:HTMLElement,tag:string,label:string,cls=''){
  const n=document.createElement(tag);n.textContent=label;if(cls)n.className=cls;parent.append(n);return n;
}
function setAccess(){
  const c=context();const unlocked=!!(c.portfolio&&c.building&&c.management);
  el('telemetry-workbench').hidden=!unlocked;
  el('telemetry-workbench').querySelectorAll<HTMLButtonElement>('form button[type=submit]').forEach(b=>b.disabled=c.role==='ANALYST');
}
function drawDashboard(data:Dashboard){
  const rows=el('tel-points');rows.replaceChildren();setAlarmChannels(data.points);setLiveChannels(data.points);   // v0.4.30
  proposeNow();
  text('tel-counter',`${data.point_total===1?'1 canale':data.point_total+' canali'} · ${data.device_total===1?'1 dispositivo':data.device_total+' dispositivi'} · acquisizione manuale o import documentato`);
  if(data.points_truncated||data.devices_truncated)node(rows,'p','Lista limitata; gli altri canali sono registrati ma non elencati.','hint');
  if(!data.points.length)node(rows,'p','Nessuna misura registrata. Crea un dispositivo e un canale o usa un canale manuale.','hint');
  for(const p of data.points){
    const item=document.createElement('button');item.type='button';item.className='tel-point';
    if(p.id===selected)item.classList.add('selected');
    const head=node(item,'strong',`${p.label} · ${p.channel_code}`);
    head.title=`Famiglia ${p.sensor_family} · ${p.metric_code}`;
    node(item,'span',p.latest_value===undefined?'—':`${fmt(p.latest_value)} ${p.unit_code}`,'tel-value');
    node(item,'small',`${channelState(p.data_state)} · ${p.latest_utc?dt(p.latest_utc):'nessuna lettura'} · ${telemetryWord(p.origin)}`);   // v0.4.19: words, not codes
    item.onclick=()=>{selected=p.id;control<HTMLSelectElement>('tel-sample-point').value=String(p.id);   // v0.4.19: the list follows the card (the analysis and the CSV import read the list)
      drawDashboard(data);void loadSeries();};rows.append(item);
  }
  // v0.4.16: device and channel are chosen from a list, not typed as a number
  for(const combo of document.querySelectorAll<HTMLSelectElement>('#telemetry-workbench select[data-tel-choice]')){
    const devices=combo.dataset.telChoice==='devices';const current=combo.value;
    const list=devices?data.devices.map(d=>({v:String(d.id),t:`${d.device_code} · ${telemetryWord(d.protocol)}`})):data.points.map(p=>({v:String(p.id),t:`${p.label} · ${p.channel_code} · ${p.unit_code}`}));
    combo.replaceChildren(new Option(list.length?(devices?'Nessuno':'Scegliere il canale'):(devices?'Nessun dispositivo registrato':'Nessun canale: registrarne uno qui sopra'),''));
    for(const o of list)combo.add(new Option(o.t,o.v));
    if(current&&list.some(o=>o.v===current))combo.value=current;else if(!devices&&selected!==null&&list.some(o=>o.v===String(selected)))combo.value=String(selected);
    else if(combo.required&&list.length===1)combo.value=list[0].v;
  }
  const deviceList=el('tel-device-list');deviceList.replaceChildren();
  for(const d of data.devices)node(deviceList,'div',`#${d.id} · ${d.device_code} · ${telemetryWord(d.protocol)} · ${telemetryWord(d.status)}`,'tel-device');
  const hdd=el('tel-hdd-list');hdd.replaceChildren();
  if(!data.degree_days.length)node(hdd,'small','Gradi-giorno non ancora registrati.','hint');
  for(const x of data.degree_days){
    node(hdd,'div',`${x.station_code} · ${x.method_version}: ${fmt(x.degree_days_milli/1000)} GG su ${x.days===1?'1 giorno':x.days+' giorni'}; base ${fmt(x.base_temp_milli_c/1000)} °C`,'tel-device');
  }
  const select=control<HTMLSelectElement>('tel-sample-point');
  const previous=select.value;select.replaceChildren(new Option('Seleziona canale…',''));
  for(const p of data.points)select.add(new Option(`#${p.id} · ${p.channel_code} · ${p.label}`,String(p.id)));
  select.value=previous && data.points.some(p=>String(p.id)===previous)?previous:selected?String(selected):'';
}
/** v0.4.19 (independent verification): the building the channel lists belong to. After a change of building nothing is sent until
 *  the lists of the new one are here: a reading was saved on the channel of the building left behind, and a reading cannot be deleted. */
let loadedFor:{portfolio:number;building:number}|null=null,loadFailed=false;
const listsReady=(c:{portfolio:number|null;building:number|null})=>loadedFor!==null&&loadedFor.portfolio===c.portfolio&&loadedFor.building===c.building;
const notReady=()=>loadFailed?'Gli elenchi di questo edificio non si sono caricati: premere «Aggiorna misure» e riprovare.':'Gli elenchi di questo edificio si stanno ancora caricando: riprovare tra un istante.';
/** Every list of channels and devices of the workbench shows one line and nothing to choose. */
function emptyLists(line:string){
  for(const combo of document.querySelectorAll<HTMLSelectElement>('#telemetry-workbench select[data-tel-choice],#tel-sample-point'))combo.replaceChildren(new Option(line,''));
}
export function resetTelemetry(keepOpen=false){resetAlarmEnergy();resetLive();++sequence;++seriesSequence;loaded=null;selected=null;loadedFor=null;loadFailed=false;
  if(!keepOpen)el('telemetry-workbench').hidden=true;
  emptyLists('Caricamento…');setAlarmChannels([],false);
  for(const id of ['tel-device-list','tel-hdd-list'])el(id).replaceChildren();
  el('tel-points').replaceChildren();el('tel-chart').replaceChildren();el('tel-table').replaceChildren();tableStop();text('tel-counter','Nessun edificio selezionato');}
/** v0.4.19: the table of readings scrolls, so the keyboard must reach it - but only when it has rows (empty, it was a stop on nothing). */
function tableStop(){const t=el('tel-table');if(t.childElementCount)t.tabIndex=0;else t.removeAttribute('tabindex');}
async function loadCatalogue(){
  if(catalogLoaded)return;
  try{
    const cat=await api<Catalog>('/api/fm/telemetry/catalog');
    const family=control<HTMLSelectElement>('tel-family');family.replaceChildren();
    for(const item of cat.categories)family.add(new Option(`L${item.level} · ${item.id}. ${item.name}`,String(item.id)));
    catalogLoaded=true;
  }catch{/* Not authenticated: retry when the management view is opened. */}
}
export async function refreshTelemetry(){
  setAccess();const c=context();if(!c.portfolio||!c.building||!c.management)return;
  void loadCatalogue();
  const turn=++sequence;const pid=c.portfolio,bid=c.building;
  text('tel-counter','Caricamento telemetria privata…');
  try{
    const data=await api<Dashboard>(`/api/fm/${pid}/telemetry/building/${bid}`);
    const now=context();if(turn!==sequence||now.portfolio!==pid||now.building!==bid||!now.management)return;
    loaded=data;loadedFor={portfolio:pid,building:bid};loadFailed=false;if(selected&&!data.points.some(p=>p.id===selected))selected=null;
    drawDashboard(data);void refreshAlarmEnergy();void refreshLive();   // v0.4.30
    if(selected)void loadSeries();
  }catch(e){if(turn===sequence){loadFailed=loadedFor===null;text('tel-counter','Dati telemetrici non disponibili: '+String(e));
    if(loadFailed)emptyLists('Elenco non caricato: premere «Aggiorna misure»');}}
}
const FUTURE='La data e l\'ora non possono essere future.',TOO_OLD='Sono accettate le letture dal 01.01.2000 in poi.';
const timeField=()=>(el('tel-sample-form') as HTMLFormElement).elements.namedItem('observed_at') as HTMLInputElement;
/** v0.4.19: our sentence in Italian for a time in the future or before 2000, not the browser's one (in its own language). */
function checkTime(field:HTMLInputElement,now:string){
  const v=field.value.slice(0,16);field.max=now;
  field.setCustomValidity(!v?'':v>now?FUTURE:v<'2000-01-01T00:00'?TOO_OLD:'');
  return field.validationMessage;
}
/** The field of a new reading proposes the minute that is running and does not accept a later one.
 *  v0.4.19: the limit moved only when the tab was drawn, so after a few minutes "now" was refused. It is renewed when the
 *  field gets the focus, before sending and every minute; while the field has not been touched, its value follows the clock. */
function proposeNow(refill=true){
  const field=timeField();const now=swissInputNow(Date.now());
  if(refill&&(!field.value||field.dataset.touched!=='1'))field.value=now;
  checkTime(field,now);
}
function svgChart(series:Series){
  const root=el('tel-chart');root.replaceChildren();
  const samples=series.samples.filter(x=>x.quality==='VALID');
  if(!samples.length){node(root,'p','Nessuna lettura valida nel periodo.','hint');return;}
  const values=samples.map(x=>x.value_milli/1000),min=Math.min(...values),max=Math.max(...values);
  const width=780,height=235,left=72,right=15,top=23,bottom=40;
  const lo=min===max?min-1:min,hi=min===max?max+1:max;
  const first=Date.parse(samples[0].observed_at_utc),last=Date.parse(samples[samples.length-1].observed_at_utc);
  const x=(v:string)=>left+(Date.parse(v)-first)/(last>first?last-first:1)*(width-left-right);
  const y=(v:number)=>top+(hi-v)/(hi-lo)*(height-top-bottom);
  const ns='http://www.w3.org/2000/svg';const svg=document.createElementNS(ns,'svg');
  svg.setAttribute('viewBox',`0 0 ${width} ${height}`);svg.setAttribute('role','img');
  svg.setAttribute('aria-label',`Andamento di ${samples.length} letture valide in ${series.unit_code}`);
  svg.classList.add('tel-svg');
  for(let k=0;k<=4;k++){
    const py=top+(height-top-bottom)*(k/4),label=hi-(hi-lo)*k/4;
    const line=document.createElementNS(ns,'line');line.setAttribute('x1',String(left));line.setAttribute('x2',String(width-right));
    line.setAttribute('y1',String(py));line.setAttribute('y2',String(py));line.setAttribute('class','tel-grid');svg.append(line);
    const t=document.createElementNS(ns,'text');t.setAttribute('x','64');t.setAttribute('y',String(py+4));
    t.setAttribute('text-anchor','end');t.setAttribute('class','tel-label');t.textContent=fmt(label);svg.append(t);
  }
  // Do not connect across suspect/rejected observations or resets.
  let segment:Sample[]=[];const segments:Sample[][]=[];
  for(const point of series.samples){
    if(point.quality!=='VALID'||point.reset_flag===1){if(segment.length)segments.push(segment);segment=[];}
    if(point.quality==='VALID')segment.push(point);
  }
  if(segment.length)segments.push(segment);
  for(const group of segments){
    if(group.length>=2){const path=document.createElementNS(ns,'polyline');
      path.setAttribute('points',group.map(p=>`${x(p.observed_at_utc)},${y(p.value_milli/1000)}`).join(' '));
      path.setAttribute('class','tel-line');svg.append(path);}
    for(const p of group){const dot=document.createElementNS(ns,'circle');dot.setAttribute('cx',String(x(p.observed_at_utc)));
      dot.setAttribute('cy',String(y(p.value_milli/1000)));dot.setAttribute('r','3.2');dot.setAttribute('class','tel-dot');
      const title=document.createElementNS(ns,'title');title.textContent=`${dt(p.observed_at_utc)} · ${fmt(p.value_milli/1000)} ${series.unit_code}`;
      dot.append(title);svg.append(dot);}
  }
  for(const [at,time] of [[left,samples[0].observed_at_utc],[width-right,samples[samples.length-1].observed_at_utc]] as const){
    const t=document.createElementNS(ns,'text');t.setAttribute('x',String(at));t.setAttribute('y',String(height-11));
    t.setAttribute('text-anchor',at===left?'start':'end');t.setAttribute('class','tel-label');t.textContent=dt(time).slice(0,16);svg.append(t);
  }
  root.append(svg);
}
async function loadSeries(){
  const c=context();if(!c.portfolio||!c.building||!c.management||!selected)return;
  const id=selected,turn=++seriesSequence;
  text('tel-series-state','Caricamento serie storica…');
  try{
    // v0.4.19: inside the try (an empty "dal" was an unhandled page error); when the last day is today the end is now
    const {from,to}=swissPeriodUtc(control<HTMLInputElement>('tel-from').value,control<HTMLInputElement>('tel-to').value,Date.now());
    const query=new URLSearchParams({point_id:String(id),from,to,limit:'500'});
    // v0.4.19: the difference of indices exists only for a cumulative meter; asked for every channel it was a 400 each time
    const cumulative=loaded?.points.find(p=>p.id===id)?.reading_kind==='CUMULATIVE';
    const [data,delta]=await Promise.all([
      api<Series>(`/api/fm/${c.portfolio}/telemetry/series?${query}`),
      cumulative?api<{consumption:number|null;reason:string;unit_code:string;actual_start_utc?:string;actual_end_utc?:string}>(`/api/fm/${c.portfolio}/telemetry/consumption?${new URLSearchParams({point_id:String(id),from,to})}`).catch(()=>null):Promise.resolve(null)
    ]);
    const now=context();if(turn!==seriesSequence||selected!==id||now.portfolio!==c.portfolio||now.building!==c.building)return;
    drawDashboard(loaded!);const inTable=drawChartRows(data);
    text('tel-series-state',seriesCountText(data.samples.length,data.samples.filter(x=>x.quality==='VALID').length,inTable,data.has_more?data.samples.length:null)+' '+
      (delta?.consumption!=null?`Differenza indici: ${fmt(delta.consumption)} ${delta.unit_code} (${dt(delta.actual_start_utc??'')} – ${dt(delta.actual_end_utc??'')}). `:'')+
      (delta?.reason??''));
  }catch(e){
    if(turn!==seriesSequence)return;
    // v0.4.19: the chart and the table of the previous period stayed on screen under the error
    el('tel-chart').replaceChildren();el('tel-table').replaceChildren();tableStop();
    text('tel-series-state','Serie non disponibile: '+(e instanceof Error?e.message:String(e)));
  }
}
/** Draws the chart and the table; returns how many readings the table shows. */
function drawChartRows(series:Series){
  svgChart(series);const table=el('tel-table');table.replaceChildren();
  const head=node(table,'div','Data e ora (ora svizzera)       Valore          Qualità','tel-table-head');head.title='Una riga per campione, senza ricostruzione dei valori mancanti';
  const rows=series.samples.slice(-18);
  for(const sample of rows){
    node(table,'div',`${dt(sample.observed_at_utc)}  ·  ${fmt(sample.value_milli/1000)} ${series.unit_code}  ·  ${telemetryWord(sample.quality)}${sample.reset_flag?' · contatore azzerato':''}`,'tel-table-row');
  }
  tableStop();
  return rows.length;
}
async function postForm(event:Event){
  event.preventDefault();const form=event.currentTarget as HTMLFormElement;
  let c:Context;try{c=ctx();if(c.role==='ANALYST')throw new Error('Account in sola lettura');}catch(e){notice(String(e),'error');return;}
  if(!listsReady(c)){notice(notReady());return;}
  const v=(x:string)=>val(form,x),pid=c.portfolio!,bid=c.building!;
  let url='',payload:Record<string,unknown>={};
  try{
    switch(form.id){
      case 'tel-device-form': url='/api/fm/telemetry/devices';payload={portfolio_id:pid,building_id:bid,asset_id:null,
        device_code:v('device_code'),protocol:v('protocol'),manufacturer:v('manufacturer'),model:v('model'),
        serial_number:v('serial_number'),status:'ACTIVE',commissioned_on:null,evidence_ref:v('evidence_ref')};break;
      case 'tel-point-form': url='/api/fm/telemetry/points';payload={portfolio_id:pid,building_id:bid,asset_id:null,
        device_id:v('device_id')?Number(v('device_id')):null,channel_code:v('channel_code'),label:v('label'),
        sensor_family:Number(v('sensor_family')),metric_code:v('metric_code'),unit_code:v('unit_code'),
        reading_kind:v('reading_kind'),origin:v('origin'),sampling_seconds:v('sampling_seconds')?Number(v('sampling_seconds')):null,
        privacy_class:v('privacy_class'),evidence_ref:v('evidence_ref')};break;
      case 'tel-sample-form':{
        const field=timeField(),wrong=checkTime(field,swissInputNow(Date.now()));if(wrong)throw new Error(wrong);   // v0.4.19
      }url='/api/fm/telemetry/samples';payload={portfolio_id:pid,point_id:Number(v('point_id')),
        samples:[{observed_at_utc:swissToUtc(v('observed_at')),value:v('value'),quality:v('quality'),reset_flag:v('reset_flag')==='true',
          source_event_id:v('source_event_id'),evidence_ref:v('evidence_ref')}]};break;
      case 'tel-hdd-form': url='/api/fm/telemetry/degree-days';payload={portfolio_id:pid,building_id:bid,
        weather_date:v('weather_date'),station_code:v('station_code'),temp_avg_c:v('temp_avg_c'),base_temp_c:v('base_temp_c'),
        method_version:v('method_version'),source_ref:v('source_ref')};break;
      default:return;
    }
    form.querySelectorAll<HTMLButtonElement>('button[type=submit]').forEach(b=>b.disabled=true);
    const result=await api<{id?:number;imported?:number}>(url,{method:'POST',body:JSON.stringify(payload)});
    if(context().portfolio!==pid||context().building!==bid)return;
    // v0.4.14: each form says what it registered (it said "Misura gestionale registrata" for a device too)
    const num=result.id===undefined?'':` n. ${result.id}`;
    notice(form.id==='tel-device-form'?`Dispositivo${num} registrato.`:form.id==='tel-point-form'?`Canale di misura${num} registrato.`
      :form.id==='tel-sample-form'?'Lettura registrata.':form.id==='tel-hdd-form'?'Gradi giorno registrati.'
      :result.imported!==undefined?`Letture importate: ${result.imported}.`:`Registrazione completata${num}.`);
    if(form.id==='tel-sample-form'){form.querySelector<HTMLInputElement>('[name=source_event_id]')!.value='';
      timeField().dataset.touched='';proposeNow();}   // v0.4.19: after a reading the field goes back to now
    await refreshTelemetry();
  }catch(e){notice('Telemetria: '+String(e),'error');}
  finally{form.querySelectorAll<HTMLButtonElement>('button[type=submit]').forEach(b=>b.disabled=false);setAccess();}
}
async function importSemicolonCsv(){
  let c:Context;try{c=ctx();if(c.role==='ANALYST')throw new Error('Account in sola lettura');}catch(e){notice(String(e),'error');return;}
  if(!listsReady(c)){notice(notReady());return;}
  const file=control<HTMLInputElement>('tel-csv-file').files?.[0];const id=Number(control<HTMLSelectElement>('tel-sample-point').value);
  if(!file||!id){notice('Scegliere un canale di misura e un file CSV.');return;}
  if(file.size>CSV_MAX_BYTES){notice('Il file CSV è troppo grande: al massimo 128 KiB.');return;}
  // v0.4.18: the first column is Swiss time (header observed_at) or UTC (header observed_at_utc)
  const parsed=parseReadingsCsv(await file.text());
  if('error' in parsed){notice(parsed.error);return;}
  const samples=parsed.samples;
  try{
    const r=await api<{imported:number}>('/api/fm/telemetry/samples',{
      method:'POST',body:JSON.stringify({portfolio_id:c.portfolio,point_id:id,samples})});
    notice(r.imported===1?'File importato: 1 lettura.':`File importato: ${r.imported} letture.`);await refreshTelemetry();
  }catch(e){notice('Importazione CSV annullata: '+String(e),'error');}
}
export function initTelemetry(work:Caller,getContext:()=>Context,alert:(s:string)=>void){
  api=work;context=getContext;notice=alert;initAlarmEnergy(work,getContext,alert);initLive(work,getContext,alert);   // v0.4.30
  
  control<HTMLInputElement>('tel-from').value=swissDay(Date.now(),-30);
  control<HTMLInputElement>('tel-to').value=swissDay(Date.now());
  (el('tel-sample-form') as HTMLFormElement).addEventListener('reset',()=>{timeField().dataset.touched='';window.setTimeout(proposeNow,0);});
  (el('tel-sample-form') as HTMLFormElement).closest('details')?.addEventListener('toggle',()=>proposeNow());
  // v0.4.19: the limit is renewed when it is used: focus, before the browser checks the form (click on the button), every minute
  const field=timeField();
  field.addEventListener('focus',()=>proposeNow());
  for(const kind of ['input','change'])field.addEventListener(kind,()=>{field.dataset.touched='1';checkTime(field,swissInputNow(Date.now()));});
  el('tel-sample-form').querySelector('button[type=submit]')?.addEventListener('click',()=>proposeNow());
  const tick=()=>{proposeNow(document.activeElement!==field);window.setTimeout(tick,60000-Date.now()%60000+50);};   // at each new minute
  window.setTimeout(tick,60000-Date.now()%60000+50);
  for(const f of document.querySelectorAll<HTMLFormElement>('#telemetry-workbench form'))f.addEventListener('submit',ev=>void postForm(ev));
  el('tel-refresh').addEventListener('click',()=>void refreshTelemetry());
  el('tel-load-series').addEventListener('click',()=>void loadSeries());
  control<HTMLSelectElement>('tel-sample-point').addEventListener('change',ev=>{selected=Number((ev.target as HTMLSelectElement).value)||null;
    if(loaded)drawDashboard(loaded);if(selected)void loadSeries();});
  el('tel-csv-import').addEventListener('click',()=>void importSemicolonCsv());
}
