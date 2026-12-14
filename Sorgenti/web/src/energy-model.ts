/** Pure model of the "Energia" page (v0.3.14): types of the board read model, chart geometry,
 *  key figures, status sentence and the reading -> alarm -> intervention -> return path.
 *  No DOM here: everything is covered by tools/test_energy_model_v0314.mjs. */
import {swissMax} from './ui-format.ts';

export type PointState='CRIT'|'WARN'|'OK'|'NODATA';
export type BoardPoint={id:number;label:string;channel_code:string;unit_code:string;reading_kind:string;analysable:boolean;
  rate_unit:string|null;latest_value:number|null;latest_utc:string|null;data_state:string;state:PointState;open_cases:number;
  spark:Array<number|null>|null};
export type BoardHour={hour:number;measured:number|null;intervals:number;reference:number|null;reference_low:number|null;
  reference_high:number|null;reference_days:number;
  /** True for the hour that does not exist on the day the clocks go forward. */
  skipped?:boolean};
export type BoardDay={date:string;valid_intervals:number;consumption:number|null;peak_rate:number|null;mean_rate:number|null};
export type BoardRule={id:number;rule_code:string;comparator:string;threshold:number|null;unit_code:string;severity:string;status:string;
  last_outcome:string|null;evaluated_at_utc:string|null;open_case_id:number|null;stale_after_seconds:number|null;consecutive_samples:number};
export type BoardFlow={case_id:number;status:string;raised_at_utc:string;closed_at_utc:string|null;rule_id:number;rule_code:string;severity:string;
  comparator:string;threshold:number|null;raised_value:number|null;raised_sample_utc:string|null;rule_outcome:string|null;unit_code:string;
  work_order:{id:number;status:string;assignee:string|null;title:string}|null};
export type BoardThreshold={rule_id:number;rule_code:string;severity:string;value:number};
export type BoardQuality={expected_intervals:number;valid_intervals:number;coverage_percent:number;suspect:number;rejected:number;
  last_sample_utc:string|null;interval_seconds:number};
export type BoardSelected={point_id:number;analysable:boolean;reason?:string;rate_unit?:string;consumption_unit?:string|null;
  hours?:BoardHour[];days?:BoardDay[];observed_today?:number|null;reference_so_far?:number|null;delta_percent?:number|null;
  peak_rate?:number|null;peak_at_utc?:string|null;quality?:BoardQuality;thresholds?:BoardThreshold[];rules:BoardRule[];flow:BoardFlow|null;
  /** Every open case of the point (or the last closed one when none is open). */
  flows?:BoardFlow[];
  reference_basis?:{days:number;same_day_kind:string;holiday_today?:boolean;min_days:number;hours_with_reference:number}};
export type Board={portfolio_id:number;building_id:number;as_of_utc:string;evaluation_worker?:boolean;local_date:string;local_hour:number;timezone:string;
  points:BoardPoint[];selected:BoardSelected|null;note:string};

const SEVERITY_RANK:Record<string,number>={CRITICAL:3,HIGH:2,WARNING:1,INFO:0};
export const severityLabel=(s:string)=>s==='CRITICAL'?'Critico':s==='HIGH'?'Alto':s==='WARNING'?'Avviso':s==='INFO'?'Informativo':s;
export const POINT_STATE_LABEL:Record<PointState,string>={CRIT:'Allarme aperto',WARN:'Da controllare',OK:'Regolare',NODATA:'Senza dati recenti'};

export function formatNumber(v:number|null|undefined,digits?:number):string{
  if(v===null||v===undefined||!Number.isFinite(v))return '—';
  const d=digits??(Math.abs(v)>=100?0:Math.abs(v)>=10?1:2);
  return swissMax(v,d);
}
export const unitLabel=(u:string|null|undefined)=>u==='m3'?'m³':u==='m3/h'?'m³/h':u==='C'?'°C':u??'';
/** Local time (Europe/Zurich) of a UTC stamp, as "07:15"; "ieri 07:15" style is left to the caller. */
export function localTime(utc:string|null|undefined,timeZone='Europe/Zurich'):string{
  if(!utc)return '—';
  const d=new Date(utc);if(Number.isNaN(d.getTime()))return '—';
  return new Intl.DateTimeFormat('it-CH',{timeZone,hour:'2-digit',minute:'2-digit',hour12:false}).format(d);
}
export function localDay(utc:string|null|undefined,todayIso:string,timeZone='Europe/Zurich'):string{
  if(!utc)return '—';
  const d=new Date(utc);if(Number.isNaN(d.getTime()))return '—';
  const iso=new Intl.DateTimeFormat('sv-SE',{timeZone,year:'numeric',month:'2-digit',day:'2-digit'}).format(d);
  if(iso===todayIso)return `oggi ${localTime(utc,timeZone)}`;
  return `${iso.slice(8,10)}.${iso.slice(5,7)}.${iso.slice(0,4)} ${localTime(utc,timeZone)}`;
}
/** Fraction of the current local hour already elapsed (0..1), from the server clock. */
export function nowPosition(asOfUtc:string,localHour:number):number{
  const d=new Date(asOfUtc);const m=Number.isNaN(d.getTime())?0:d.getUTCMinutes();
  return Math.min(23,localHour+m/60);
}

/** The threshold the chart highlights: the most severe one, the lowest value on a tie. */
export function primaryThreshold(list:readonly BoardThreshold[]|undefined):BoardThreshold|null{
  if(!list||!list.length)return null;
  return [...list].sort((a,b)=>(SEVERITY_RANK[b.severity]??0)-(SEVERITY_RANK[a.severity]??0)||a.value-b.value)[0];
}
function niceMax(v:number):number{
  if(!(v>0))return 1;
  const exp=Math.pow(10,Math.floor(Math.log10(v)));const f=v/exp;
  const nice=f<=1?1:f<=2?2:f<=2.5?2.5:f<=4?4:f<=5?5:f<=8?8:10;
  return nice*exp;
}
export type ChartBox={x0:number;x1:number;y0:number;y1:number};
export const CHART_BOX:ChartBox={x0:52,x1:744,y0:232,y1:24};
export type DayChart={max:number;ticks:number[];segments:string[];band:string;reference:string;over:string[];
  thresholds:Array<{y:number;label:string;primary:boolean;severity:string}>;nowX:number;last:{x:number;y:number}|null;
  gaps:Array<{x:number;width:number}>;peak:{x:number;y:number;hour:number;value:number}|null};
/** Geometry of today's profile: measured line (broken where data is missing), usual range, thresholds, area above
 *  the primary threshold, hatched gaps for elapsed hours without readings. */
export function dayChart(hours:readonly BoardHour[],thresholds:readonly BoardThreshold[]|undefined,now:number,unit:string,box:ChartBox=CHART_BOX):DayChart{
  const primary=primaryThreshold(thresholds);
  const values=[...hours.flatMap(h=>[h.measured,h.reference_high,h.reference]).filter((v):v is number=>v!==null),
    ...(thresholds??[]).map(t=>t.value)];
  const max=niceMax(Math.max(1e-9,...values)*1.08);
  const r=(v:number)=>Math.round(v*10)/10;
  const X=(h:number)=>r(box.x0+h*(box.x1-box.x0)/23);
  const Y=(v:number)=>r(box.y0-Math.min(v,max)/max*(box.y0-box.y1));
  const segments:string[]=[];let current:string[]=[];
  for(const h of hours){
    if(h.measured===null){if(current.length){segments.push(current.join(' '));current=[];}continue;}
    current.push(`${X(h.hour)},${Y(h.measured)}`);
  }
  if(current.length)segments.push(current.join(' '));
  const ref=hours.filter(h=>h.reference!==null&&h.reference_low!==null&&h.reference_high!==null);
  const band=ref.length>1?[...ref.map(h=>`${X(h.hour)},${Y(h.reference_high as number)}`),
    ...[...ref].reverse().map(h=>`${X(h.hour)},${Y(h.reference_low as number)}`)].join(' '):'';
  const reference=ref.length>1?ref.map(h=>`${X(h.hour)},${Y(h.reference as number)}`).join(' '):'';
  const over:string[]=[];
  if(primary){
    const th=primary.value;let poly:string[]=[];
    const close=()=>{if(poly.length>=3)over.push(poly.join(' '));poly=[];};
    for(let i=0;i<hours.length;i++){
      const a=hours[i],b=hours[i+1];
      if(a.measured===null){close();continue;}
      if(a.measured>th&&!poly.length)poly.push(`${X(a.hour)},${Y(th)}`,`${X(a.hour)},${Y(a.measured)}`);
      if(!b||b.measured===null){if(poly.length){poly.push(`${X(a.hour)},${Y(th)}`);close();}continue;}
      if(a.measured<=th&&b.measured>th){
        poly=[`${r(X(a.hour)+(X(b.hour)-X(a.hour))*(th-a.measured)/(b.measured-a.measured))},${Y(th)}`];
      }else if(a.measured>th&&b.measured<=th){
        poly.push(`${r(X(a.hour)+(X(b.hour)-X(a.hour))*(a.measured-th)/(a.measured-b.measured))},${Y(th)}`);close();
      }
      if(b.measured>th)poly.push(`${X(b.hour)},${Y(b.measured)}`);
    }
    close();
  }
  const measured=hours.filter(h=>h.measured!==null);
  const lastHour=measured.length?measured[measured.length-1]:null;
  const peakHour=measured.reduce<BoardHour|null>((best,h)=>best===null||(h.measured as number)>(best.measured as number)?h:best,null);
  const gaps:Array<{x:number;width:number}>=[];
  for(const h of hours){
    if(h.measured!==null||h.skipped||h.hour>=Math.floor(now))continue;
    const from=Math.max(box.x0,X(h.hour-0.5)),to=Math.min(box.x1,X(h.hour+0.5));
    const prev=gaps[gaps.length-1];
    if(prev&&Math.abs(prev.x+prev.width-from)<0.2)prev.width=r(to-prev.x);else gaps.push({x:from,width:r(to-from)});
  }
  return {max,ticks:[0,max/4,max/2,max*3/4,max],segments,band,reference,over,
    thresholds:(thresholds??[]).map(t=>({y:Y(t.value),label:`${t.rule_code} · ${formatNumber(t.value)} ${unitLabel(unit)}`,primary:t===primary,severity:t.severity})),
    nowX:X(now),last:lastHour?{x:X(lastHour.hour),y:Y(lastHour.measured as number)}:null,gaps,
    peak:peakHour?{x:X(peakHour.hour),y:Y(peakHour.measured as number),hour:peakHour.hour,value:peakHour.measured as number}:null};
}
export type WeekChart={max:number;ticks:number[];bars:Array<{x:number;y:number;width:number;height:number;label:string;value:number|null;today:boolean;partial:boolean}>};
/** Seven daily bars: consumption for a cumulative index, mean power for a spot reading. Missing days stay empty. */
export function weekChart(days:readonly BoardDay[],cumulative:boolean,todayIso:string,box:ChartBox=CHART_BOX):WeekChart{
  const values=days.map(d=>cumulative?d.consumption:d.mean_rate);
  const max=niceMax(Math.max(1e-9,...values.filter((v):v is number=>v!==null))*1.08);
  const slot=(box.x1-box.x0)/days.length,width=Math.round(slot*0.56);
  const names=['dom','lun','mar','mer','gio','ven','sab'];
  return {max,ticks:[0,max/4,max/2,max*3/4,max],bars:days.map((d,i)=>{
    const v=values[i];const height=v===null?0:Math.round(v/max*(box.y0-box.y1)*10)/10;
    const date=new Date(d.date+'T12:00:00Z');
    return {x:Math.round((box.x0+slot*i+(slot-width)/2)*10)/10,y:Math.round((box.y0-height)*10)/10,width,height,value:v,today:d.date===todayIso,
      partial:d.valid_intervals<96,label:d.date===todayIso?'oggi':`${names[date.getUTCDay()]} ${d.date.slice(8,10)}`};})};
}
/** Sparkline points inside a 100 x 36 box; null hours are skipped. */
export function sparkPoints(spark:ReadonlyArray<number|null>|null):string{
  if(!spark)return '';
  const pts=spark.map((v,i)=>({v,i})).filter((p):p is {v:number;i:number}=>p.v!==null);
  if(pts.length<2)return '';
  const max=Math.max(...pts.map(p=>p.v))||1;
  return pts.map(p=>`${Math.round(p.i*100/23*10)/10},${Math.round((33-p.v/max*30)*10)/10}`).join(' ');
}

export type Kpi={label:string;value:string;note:string;tone:'neutral'|'ok'|'warn'|'crit'};
const signed=(v:number)=>`${v>0?'+':''}${formatNumber(v,1)}%`;
/** Three figures next to the chart. A spot power reading is never turned into energy. */
export function boardKpis(s:BoardSelected):Kpi[]{
  if(!s.analysable||!s.hours||!s.quality)return [];
  const rate=unitLabel(s.rate_unit),out:Kpi[]=[];
  if(s.consumption_unit){
    const d=s.delta_percent??null;
    out.push({label:'Da mezzanotte',value:`${formatNumber(s.observed_today??null)} ${unitLabel(s.consumption_unit)}`,
      note:d===null?'Riferimento non disponibile':`${signed(d)} sul riferimento`,tone:d===null?'neutral':d>15?'crit':d>5?'warn':'ok'});
  }else{
    const measured=s.hours.filter(h=>h.measured!==null);
    const weight=measured.reduce((a,h)=>a+h.intervals,0);
    const mean=weight?measured.reduce((a,h)=>a+(h.measured as number)*h.intervals,0)/weight:null;
    const comparable=measured.filter(h=>h.reference!==null);const cw=comparable.reduce((a,h)=>a+h.intervals,0);
    const reference=cw&&comparable.length===measured.length?comparable.reduce((a,h)=>a+(h.reference as number)*h.intervals,0)/cw:null;
    const d=mean!==null&&reference?Math.round((mean/reference-1)*1000)/10:null;
    out.push({label:'Potenza media di oggi',value:`${formatNumber(mean)} ${rate}`,
      note:d===null?'Riferimento non disponibile':`${signed(d)} sul riferimento`,tone:d===null?'neutral':d>15?'crit':d>5?'warn':'ok'});
  }
  const primary=primaryThreshold(s.thresholds);const peak=s.peak_rate??null;
  const overThreshold=primary!==null&&peak!==null&&peak>primary.value;
  out.push({label:'Picco di oggi',value:`${formatNumber(peak)} ${rate}`,
    note:peak===null?'Nessuna lettura oggi':`alle ${localTime(s.peak_at_utc)}${primary?overThreshold?` · oltre la soglia di ${formatNumber(primary.value)} ${rate}`:' · sotto la soglia':''}`,
    tone:overThreshold?'crit':'neutral'});
  const q=s.quality;
  out.push({label:'Letture ricevute',value:`${q.valid_intervals} su ${q.expected_intervals}`,
    note:`${formatNumber(q.coverage_percent,1)}% · ultima ${localTime(q.last_sample_utc)}`,tone:q.coverage_percent>=95?'ok':q.coverage_percent>=90?'warn':'crit'});
  return out;
}

export type BannerAction='ACKNOWLEDGE'|'CREATE_ORDER'|'OPEN_ORDER'|'RESOLVE'|'EVALUATE';
export type Banner={tone:'crit'|'warn'|'ok'|'info';title:string;text:string;primary:{action:BannerAction;label:string}|null;
  secondary:{action:BannerAction;label:string}|null};
const orderStatus=(s:string)=>({DRAFT:'in bozza',OPEN:'aperto',ASSIGNED:'assegnato',IN_PROGRESS:'in corso',DONE:'da verificare',CLOSED:'chiuso',CANCELLED:'annullato'} as Record<string,string>)[s]??s;
const code=(id:number)=>`OL-${String(id).padStart(4,'0')}`;
/** One sentence on what happened and the one thing to do next. */
/** Whether the active rules have looked at the newest reading. With the background check on, one cycle of delay is normal. */
export function evaluationState(point:BoardPoint,s:BoardSelected,worker=false):{state:'NONE'|'NEVER'|'BEHIND'|'CURRENT';checkedUtc:string|null}{
  const active=s.rules.filter(r=>r.status==='ACTIVE');
  if(!active.length)return {state:'NONE',checkedUtc:null};
  if(active.some(r=>!r.evaluated_at_utc))return {state:'NEVER',checkedUtc:null};
  const oldest=active.map(r=>r.evaluated_at_utc as string).sort()[0];
  const latest=point.latest_utc?Date.parse(point.latest_utc):NaN;
  const behind=Number.isFinite(latest)&&latest-Date.parse(oldest)>(worker?6*60_000:0);
  return {state:behind?'BEHIND':'CURRENT',checkedUtc:oldest};
}
export function boardBanner(point:BoardPoint,s:BoardSelected,todayIso:string,options:{flow?:BoardFlow|null;worker?:boolean}={}):Banner{
  const f=options.flow===undefined?s.flow:options.flow;
  if(f&&(f.status==='RAISED'||f.status==='ACKNOWLEDGED')){
    const unit=unitLabel(f.unit_code);
    const what=f.comparator==='STALE'?`Nessuna lettura valida dalle ${localTime(f.raised_sample_utc)}.`
      :`${capital(localDay(f.raised_sample_utc??f.raised_at_utc,todayIso))}: ${formatNumber(f.raised_value)} ${unit} contro una soglia di ${formatNumber(f.threshold)} ${unit}.`;
    const back=f.comparator!=='STALE'&&f.rule_outcome==='NORMAL'?' Il valore è rientrato.':'';
    const o=f.work_order;
    const state=f.status==='RAISED'?' Nessuno l’ha ancora preso in carico.'
      :o?` Intervento ${code(o.id)} ${orderStatus(o.status)}${o.assignee?`, ${o.assignee}`:''}.`:' Preso in carico: manca l’intervento.';
    const primary:Banner['primary']=f.status==='RAISED'?{action:'ACKNOWLEDGE',label:'Prendi in carico'}
      :o?{action:'OPEN_ORDER',label:'Apri intervento'}:{action:'CREATE_ORDER',label:'Crea intervento'};
    const secondary:Banner['secondary']=f.status==='RAISED'?{action:'CREATE_ORDER',label:'Crea intervento'}
      :f.rule_outcome==='NORMAL'||f.comparator==='STALE'&&point.data_state==='VALID'?{action:'RESOLVE',label:'Chiudi allarme'}:null;
    return {tone:(SEVERITY_RANK[f.severity]??0)>=2?'crit':'warn',title:`Allarme ${f.rule_code} · ${severityLabel(f.severity)}`,text:what+back+state,primary,secondary};
  }
  if(point.data_state==='STALE'||point.data_state==='UNAVAILABLE')
    return {tone:'warn',title:'Nessuna lettura recente',text:point.latest_utc?`Ultima lettura ${localDay(point.latest_utc,todayIso)}. Senza dati non si può dire se il punto è regolare.`
      :'Questo punto non ha ancora ricevuto letture.',primary:null,secondary:null};
  // "All fine" is said only when the rules have actually looked at the newest reading.
  const ev=evaluationState(point,s,options.worker);
  const check:Banner['primary']={action:'EVALUATE',label:'Verifica soglie ora'};
  if(ev.state==='NONE')return {tone:'info',title:'Punto non sorvegliato',text:'Nessuna regola di allarme attiva: le letture arrivano, ma qui non può scattare alcun allarme.',primary:null,secondary:null};
  if(ev.state==='NEVER')return {tone:'warn',title:'Soglie mai verificate',text:'Le regole di questo punto non sono ancora state confrontate con le letture: non si può dire che sia regolare.',primary:check,secondary:null};
  if(ev.state==='BEHIND')return {tone:'warn',title:'Soglie da verificare',
    text:`Ultima verifica ${localDay(ev.checkedUtc,todayIso)}, ultima lettura ${localDay(point.latest_utc,todayIso)}: le letture più recenti non sono state controllate.`,primary:check,secondary:null};
  return {tone:'ok',title:'Tutto regolare su questo punto',text:`Soglie verificate ${localDay(ev.checkedUtc,todayIso)}, nessun allarme aperto.`+
    (f?` Ultimo allarme chiuso ${localDay(f.closed_at_utc??f.raised_at_utc,todayIso)} (${f.rule_code}).`:''),primary:null,secondary:null};
}
const capital=(t:string)=>t.charAt(0).toUpperCase()+t.slice(1);

export type FlowStep={state:'done'|'now'|'todo';title:string;meta:string;link:'ORDER'|null};
/** The path from a reading to the verified return, with what is done, what is in progress and what is left. */
export function flowSteps(f:BoardFlow|null,todayIso:string):FlowStep[]{
  if(!f)return [
    {state:'todo',title:'Lettura fuori soglia',meta:'nessuna',link:null},{state:'todo',title:'Allarme',meta:'nessuno aperto',link:null},
    {state:'todo',title:'Intervento',meta:'nessuno collegato',link:null},{state:'todo',title:'Rientro verificato',meta:'non necessario',link:null}];
  const unit=unitLabel(f.unit_code);const closed=f.status==='RESOLVED'||f.status==='FALSE_POSITIVE';
  const o=f.work_order;const orderDone=!!o&&(o.status==='CLOSED'||o.status==='DONE');
  const reading:FlowStep={state:'done',title:f.comparator==='STALE'?'Dati interrotti':'Lettura fuori soglia',
    meta:f.comparator==='STALE'?`ultima lettura ${localDay(f.raised_sample_utc,todayIso)}`
      :`${localDay(f.raised_sample_utc??f.raised_at_utc,todayIso)} · ${formatNumber(f.raised_value)} ${unit}`,link:null};
  const alarm:FlowStep={state:f.status==='RAISED'?'now':'done',title:f.status==='RAISED'?'Allarme da prendere in carico':'Allarme preso in carico',
    meta:`${localDay(f.raised_at_utc,todayIso)} · regola ${f.rule_code}`,link:null};
  const order:FlowStep=o?{state:orderDone||closed?'done':'now',title:`Intervento ${code(o.id)}`,meta:`${orderStatus(o.status)}${o.assignee?` · ${o.assignee}`:''}`,link:'ORDER'}
    :{state:closed?'done':f.status==='ACKNOWLEDGED'?'now':'todo',title:'Intervento',meta:closed?'non necessario':'da creare',link:null};
  const back:FlowStep=closed?{state:'done',title:f.status==='FALSE_POSITIVE'?'Chiuso come falso allarme':'Rientro verificato',meta:localDay(f.closed_at_utc,todayIso),link:null}
    :{state:f.rule_outcome==='NORMAL'&&f.status==='ACKNOWLEDGED'&&order.state!=='now'?'now':'todo',title:'Rientro verificato',
      meta:f.rule_outcome==='NORMAL'?'valore rientrato: si può chiudere l’allarme':'in attesa che il valore rientri',link:null};
  return [reading,alarm,order,back];
}
/** Minutes between the raised alarm and its intervention are not stored: the note says only what is known. */
export function ruleSentence(r:BoardRule):string{
  const unit=unitLabel(r.unit_code);
  if(r.comparator==='STALE')return `nessuna lettura per ${formatDuration(r.stale_after_seconds??0)}`;
  const op=({GT:'oltre',GE:'da',LT:'sotto',LE:'fino a',EQ:'uguale a',NE:'diverso da'} as Record<string,string>)[r.comparator]??r.comparator;
  return `${op} ${formatNumber(r.threshold)} ${unit}${r.consecutive_samples>1?` per ${r.consecutive_samples} letture consecutive`:''}`;
}
export function formatDuration(seconds:number):string{
  if(seconds%3600===0){const h=seconds/3600;return h===1?'1 ora':`${h} ore`;}
  const m=Math.round(seconds/60);return m===1?'1 minuto':`${m} minuti`;
}
export function ruleState(r:BoardRule):{label:string;tone:'crit'|'warn'|'ok'|'neutral'}{
  if(r.status!=='ACTIVE')return {label:r.status==='DRAFT'?'In attesa di approvazione':'Disattivata',tone:'neutral'};
  if(r.open_case_id!==null)return {label:'Allarme aperto',tone:(SEVERITY_RANK[r.severity]??0)>=2?'crit':'warn'};
  if(r.last_outcome===null)return {label:'Mai verificata',tone:'neutral'};
  if(r.last_outcome==='NORMAL')return {label:'Regolare',tone:'ok'};
  if(r.last_outcome==='BREACH'||r.last_outcome==='STALE')return {label:'Fuori soglia',tone:'warn'};
  return {label:'Dati insufficienti',tone:'neutral'};
}
