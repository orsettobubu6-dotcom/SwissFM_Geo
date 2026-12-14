/** SwissFM v0.3.6 — pure rules for the Manutenzione screen (no DOM, testable in Node).
 *  The state machine mirrors OperationsService.Transition; the server remains the authority. */
import {plural,swissInt} from './ui-format.ts';
import type {LateDone,LateInvoices,LatePending} from './contract-model.ts';

export type OrderStatus='DRAFT'|'OPEN'|'ASSIGNED'|'IN_PROGRESS'|'DONE'|'CLOSED'|'CANCELLED';
export type Priority='LOW'|'NORMAL'|'HIGH'|'URGENT';
export type OrderType='PREVENTIVE'|'CORRECTIVE'|'INSPECTION';
export type Person={id:number;username:string;display_name?:string|null};
export type WorkOrder={id:number;title:string;priority:Priority|string;order_type:OrderType|string;status:OrderStatus|string;
  due_on:string|null;assignee:string;created_at?:string|null;recorded_minutes:number;materials_recorded:number;
  created_by?:Person|null;created_by_you?:boolean;
  building_id?:number;building_name?:string;building_municipality?:string;building_egid?:number|null;
  description?:string};
export type TransitionFlag={status:string;allowed:boolean;blocked_reason?:string|null};
export type OrderEvent={kind:string;at:string;from_status?:string|null;to_status?:string|null;note?:string|null;
  evidence_ref?:string;actor_username?:string;actor_display_name?:string|null;minutes?:number|null;technician?:string|null;filename?:string|null};
export type MaintenancePlan={id:number;title:string;interval_months:number;next_due_on:string;status:string;
  standard_ref?:string;building_id:number;building_name?:string;building_municipality?:string;building_egid?:number|null;overdue?:number};
export type MaintenanceControl={id:number;title:string;result:string;checked_on:string|null;due_on:string|null;
  standard_ref?:string;document_ref?:string;building_id:number;building_name?:string;building_municipality?:string;overdue?:number};
export type AlarmCase={id:number;rule_id:number;raised_at_utc:string;status:string;closed_at_utc?:string|null;
  rule_code:string;severity:string;procedure_ref?:string;building_id:number;building_name?:string;
  building_municipality?:string;point_label?:string;work_order_id?:number|null};
export type FilterKey='ALL'|'TODO'|'REVIEW'|'CLOSED';
export type Tone='neutral'|'info'|'warn'|'review'|'ok'|'muted';

export const STATUS_ORDER:OrderStatus[]=['DRAFT','OPEN','ASSIGNED','IN_PROGRESS','DONE','CLOSED','CANCELLED'];
const STATUS:Record<string,{label:string;tone:Tone}>={
  DRAFT:{label:'Bozza',tone:'muted'},OPEN:{label:'Aperto',tone:'neutral'},ASSIGNED:{label:'Assegnato',tone:'info'},
  IN_PROGRESS:{label:'In esecuzione',tone:'warn'},DONE:{label:'Da verificare',tone:'review'},
  CLOSED:{label:'Chiuso',tone:'ok'},CANCELLED:{label:'Annullato',tone:'muted'}};
const PRIORITY:Record<string,string>={LOW:'Bassa',NORMAL:'Normale',HIGH:'Alta',URGENT:'Urgente'};
const TYPE:Record<string,string>={PREVENTIVE:'Preventiva',CORRECTIVE:'Correttiva',INSPECTION:'Ispezione'};

export const statusLabel=(s:string)=>STATUS[s]?.label??s;
export const statusTone=(s:string):Tone=>STATUS[s]?.tone??'neutral';
export const priorityLabel=(p:string)=>PRIORITY[p]??p;
export const typeLabel=(t:string)=>TYPE[t]??t;
export const isStrongPriority=(p:string)=>p==='HIGH'||p==='URGENT';
export const orderCode=(id:number)=>'OL-'+String(id).padStart(4,'0');

export const FILTERS:Array<{key:FilterKey;label:string}>=[
  {key:'ALL',label:'Tutti'},{key:'TODO',label:'Da fare'},{key:'REVIEW',label:'Da verificare'},{key:'CLOSED',label:'Chiuso'}];
export function matchesFilter(o:WorkOrder,f:FilterKey):boolean{
  switch(f){
    case 'ALL':return true;
    case 'TODO':return o.status==='DRAFT'||o.status==='OPEN'||o.status==='ASSIGNED'||o.status==='IN_PROGRESS';
    case 'REVIEW':return o.status==='DONE';
    case 'CLOSED':return o.status==='CLOSED'||o.status==='CANCELLED';
  }
}
export function matchesSearch(o:WorkOrder,q:string):boolean{
  const t=q.trim().toLowerCase();if(!t)return true;
  return [orderCode(o.id),String(o.id),o.title,o.assignee,typeLabel(o.order_type),priorityLabel(o.priority)]
    .some(v=>String(v??'').toLowerCase().includes(t));
}
export function visibleOrders(list:WorkOrder[],f:FilterKey,q:string,priority:string):WorkOrder[]{
  return list.filter(o=>matchesFilter(o,f)&&matchesSearch(o,q)&&(!priority||o.priority===priority));
}

/** Allowed next states, identical to the backend switch in OperationsService.Transition. */
export function nextStates(status:string):OrderStatus[]{
  switch(status){
    case 'DRAFT':return ['OPEN','CANCELLED'];
    case 'OPEN':return ['ASSIGNED','IN_PROGRESS','CANCELLED'];
    case 'ASSIGNED':return ['IN_PROGRESS','CANCELLED'];
    case 'IN_PROGRESS':return ['DONE'];
    case 'DONE':return ['CLOSED'];
    default:return [];
  }
}
const ACTION_LABEL:Record<string,string>={OPEN:'Apri ordine',ASSIGNED:'Assegna',IN_PROGRESS:'Avvia esecuzione',
  DONE:'Segna eseguito',CLOSED:'Chiudi con verifica',CANCELLED:'Annulla ordine'};
export const actionLabel=(next:string)=>ACTION_LABEL[next]??next;
/** Time and materials are accepted by the backend only for ASSIGNED, IN_PROGRESS and DONE. */
export const canRecordWork=(status:string)=>status==='ASSIGNED'||status==='IN_PROGRESS'||status==='DONE';
export const needsFourEyes=(status:string)=>status==='DONE';

export function formatDate(iso:string|null|undefined):string{
  if(!iso)return '—';const m=/^(\d{4})-(\d{2})-(\d{2})/.exec(iso);return m?`${m[3]}.${m[2]}.${m[1]}`:iso;
}
export function isOverdue(o:WorkOrder,today:string):boolean{
  return !!o.due_on&&o.due_on<today&&!['DONE','CLOSED','CANCELLED'].includes(String(o.status));
}
export function formatMinutes(min:number):string{
  if(!min||min<=0)return 'Nessuno';const h=Math.floor(min/60),m=min%60;
  return h&&m?`${h} h ${m} min`:h?`${h} h`:`${m} min`;
}
export function countLabel(shown:number,total:number,pageTotal:number,building:boolean=false):string{
  // v0.4.20 (M9): filtered on a building, the numbers are the building's: never «nel portafoglio» for them
  // v0.4.27: everything fits on this page: the page size («di 25») is not a total and is not said; the scope word stays
  const all=shown===total&&total<=pageTotal;
  if(building)return all?(shown===0?'Nessun intervento di questo edificio':`${plural(shown,'intervento','interventi')} di questo edificio`)
    :`${swissInt(shown)} di ${swissInt(total)} interventi di questo edificio`;
  if(all)return shown===0?'Nessun intervento nel portafoglio':`${plural(shown,'intervento','interventi')} nel portafoglio`;
  const base=`${swissInt(shown)} di ${swissInt(pageTotal)} interventi in questa pagina`;
  return total!==pageTotal?`${base} · ${swissInt(total)} nel portafoglio`:base+' · elenco del portafoglio';
}
export const TODO_STATUSES='DRAFT,OPEN,ASSIGNED,IN_PROGRESS';
export function statusParam(f:FilterKey):string{
  switch(f){
    case 'ALL':return '';
    case 'TODO':return TODO_STATUSES;
    case 'REVIEW':return 'DONE';
    case 'CLOSED':return 'CLOSED,CANCELLED';
  }
}
export function buildOrderQuery(opts:{status?:string;priority?:string;building?:number|null;q?:string;overdue?:boolean;
  page:number;pageSize:number;sort?:string;dir?:string;mine?:string;dueFrom?:string;dueTo?:string}):string{
  const p=new URLSearchParams();
  p.set('page',String(opts.page));p.set('page_size',String(opts.pageSize));
  if(opts.status)p.set('status',opts.status);
  if(opts.priority)p.set('priority',opts.priority);
  if(opts.building)p.set('building',String(opts.building));
  if(opts.q?.trim())p.set('q',opts.q.trim());
  if(opts.overdue)p.set('overdue','1');
  if(opts.mine)p.set('mine',opts.mine);
  if(opts.dueFrom)p.set('due_from',opts.dueFrom);
  if(opts.dueTo)p.set('due_to',opts.dueTo);
  if(opts.sort)p.set('sort',opts.sort);
  if(opts.dir)p.set('dir',opts.dir);
  return p.toString();
}
export function personLabel(p?:{username?:string;display_name?:string|null}|null):string{
  // The username is unique and cannot be chosen freely: keep it visible next to the display name.
  const n=p?.display_name?.trim(),u=p?.username;
  if(n&&u&&n!==u)return `${n} (${u})`;
  return n||u||'—';
}
export function createdByLabel(o:{created_by?:Person|null;created_by_you?:boolean}):string{
  if(o.created_by_you)return 'Creato da te';
  return personLabel(o.created_by);
}
export function buildingLine(o:{building_name?:string;building_municipality?:string;building_egid?:number|null;name?:string;municipality?:string;egid?:number|null}):string{
  const name=o.building_name||o.name,mun=o.building_municipality||o.municipality,egid=o.building_egid??o.egid??null;
  return [name,mun,egid?`EGID ${egid}`:''].filter(Boolean).join(' · ')||'—';
}
export const eventKindLabel=(k:string)=>k==='status'?'Stato':k==='time'?'Tempo':k==='evidence'?'Prova':k==='material'?'Materiale':k;
export const planStatusLabel=(s:string)=>s==='ACTIVE'?'Attivo':s==='SUSPENDED'?'Sospeso':s==='CLOSED'?'Chiuso':s;
export const controlResultLabel=(s:string)=>s==='PASSED'?'Superato':s==='ISSUES_RECORDED'?'Non conformità':s==='NOT_ASSESSED'?'Non valutato':s;
export const alarmStatusLabel=(s:string)=>s==='RAISED'?'Aperto':s==='ACKNOWLEDGED'?'Preso in carico':s==='RESOLVED'?'Risolto':s==='FALSE_POSITIVE'?'Falso positivo':s;
export const alarmSeverityLabel=(s:string)=>s==='CRITICAL'?'Critica':s==='HIGH'?'Alta':s==='WARNING'?'Avviso':s==='INFO'?'Info':s;   // v0.4.22: the values the rules store
export const alarmSeverityTone=(s:string):Tone=>s==='CRITICAL'||s==='HIGH'||s==='WARNING'?'warn':s==='INFO'?'muted':'neutral';

/* ---------- v0.3.7: smart chips, board, quick form ---------- */
export type ChipKey='OPEN'|'ASSIGNED_ME'|'CREATED_ME'|'URGENT'|'OVERDUE'|'MONTH'|'REVIEW'|'CLOSED';
export type OrderCounts={open:number;created_by_me:number;assigned_to_me:number;urgent:number;overdue:number;this_month:number;
  to_verify:number;board:{todo:number;doing:number;review:number;done:number}};
const OPEN_STATUSES='DRAFT,OPEN,ASSIGNED,IN_PROGRESS,DONE';
export const SMART_CHIPS:Array<{key:ChipKey;label:string;count:(c:OrderCounts)=>number|null}>=[
  {key:'OPEN',label:'Tutti aperti',count:c=>c.open},
  {key:'ASSIGNED_ME',label:'Assegnati a me',count:c=>c.assigned_to_me},
  {key:'CREATED_ME',label:'Creati da me',count:c=>c.created_by_me},
  {key:'URGENT',label:'Urgenti',count:c=>c.urgent},
  {key:'OVERDUE',label:'In ritardo',count:c=>c.overdue},
  {key:'MONTH',label:'Questo mese',count:c=>c.this_month},
  {key:'REVIEW',label:'Da verificare',count:c=>c.to_verify},
  {key:'CLOSED',label:'Chiusi',count:()=>null}];
const iso=(d:Date)=>d.toISOString().slice(0,10);
const utc=(day:string)=>{const [y,mo,d]=day.split('-').map(Number);return new Date(Date.UTC(y,mo-1,d));};
export function monthRange(todayIso:string):{from:string;to:string}{
  const d=utc(todayIso);
  return {from:iso(new Date(Date.UTC(d.getUTCFullYear(),d.getUTCMonth(),1))),to:iso(new Date(Date.UTC(d.getUTCFullYear(),d.getUTCMonth()+1,0)))};
}
export type ChipQuery={status:string;priority?:string;overdue?:boolean;mine?:'created'|'assigned';dueFrom?:string;dueTo?:string};
/** Each chip is one server-side filter, so list, board and counters always agree. */
export function chipQuery(key:ChipKey,todayIso:string):ChipQuery{
  switch(key){
    case 'OPEN':return {status:OPEN_STATUSES};
    case 'ASSIGNED_ME':return {status:OPEN_STATUSES,mine:'assigned'};
    case 'CREATED_ME':return {status:OPEN_STATUSES,mine:'created'};
    case 'URGENT':return {status:OPEN_STATUSES,priority:'URGENT'};
    case 'OVERDUE':return {status:OPEN_STATUSES,overdue:true};
    case 'MONTH':{const r=monthRange(todayIso);return {status:OPEN_STATUSES,dueFrom:r.from,dueTo:r.to};}
    case 'REVIEW':return {status:'DONE'};
    case 'CLOSED':return {status:'CLOSED,CANCELLED'};
  }
}
export type BoardColumn='todo'|'doing'|'review'|'done';
export const BOARD_COLUMNS:Array<{key:BoardColumn;label:string}>=[
  {key:'todo',label:'Da fare'},{key:'doing',label:'In corso'},{key:'review',label:'In verifica'},{key:'done',label:'Completato'}];
export function boardColumn(status:string):BoardColumn|null{
  if(status==='DRAFT'||status==='OPEN'||status==='ASSIGNED')return 'todo';
  if(status==='IN_PROGRESS')return 'doing';
  if(status==='DONE')return 'review';
  if(status==='CLOSED')return 'done';
  return null;
}
/** Which server transitions a drop needs. The server stays the authority and re-checks every step. */
export function boardMove(o:{status:string;created_by_you?:boolean},to:BoardColumn):{steps:string[]}|{blocked:string}{
  const from=boardColumn(o.status);
  if(from===null)return {blocked:'Intervento annullato: non può essere spostato.'};
  const order:BoardColumn[]=['todo','doing','review','done'];
  const distance=order.indexOf(to)-order.indexOf(from);
  if(distance===0)return {steps:[]};
  if(distance<0)return {blocked:'Il flusso non prevede il ritorno a una fase precedente.'};
  if(distance>1)return {blocked:'Sposta l’intervento di una fase alla volta.'};
  if(to==='doing')return {steps:o.status==='DRAFT'?['OPEN','IN_PROGRESS']:['IN_PROGRESS']};
  if(to==='review')return {steps:['DONE']};
  if(o.created_by_you)return {blocked:'La chiusura spetta a un secondo utente: l’intervento è stato creato da te.'};
  return {steps:['CLOSED']};
}
const DUE_DAYS:Record<string,number>={URGENT:1,HIGH:3,NORMAL:14,LOW:30};
/** Proposed due date for the quick form; the user can always change it. */
export function defaultDueDate(priority:string,todayIso:string):string{
  const d=utc(todayIso);d.setUTCDate(d.getUTCDate()+(DUE_DAYS[priority]??14));return iso(d);
}
export function autoEvidence(name:string,todayIso:string):string{return `Segnalazione di ${name} del ${formatDate(todayIso)}`;}

/** Due date in words when it is close ("oggi", "tra 3 giorni", "in ritardo di 2 giorni"), as a date otherwise. */
export function dueLabel(dueIso:string|null|undefined,todayIso:string,late=false):string{
  if(!dueIso)return 'senza scadenza';
  const days=Math.round((utc(dueIso.slice(0,10)).getTime()-utc(todayIso).getTime())/86400000);
  if(Number.isNaN(days))return formatDate(dueIso);
  if(days<0)return late?`in ritardo di ${-days} ${days===-1?'giorno':'giorni'}`:formatDate(dueIso);
  if(days===0)return 'oggi';if(days===1)return 'domani';
  return days<=14?`tra ${days} giorni`:formatDate(dueIso);
}
export function greeting(hour:number):string{return hour<12?'Buongiorno':hour<18?'Buon pomeriggio':'Buonasera';}
/** One line for the top of "Oggi"; null when nothing needs attention. */
export function todaySummary(n:{alarms:number;due:number;approvals:number;contracts?:number}):string|null{
  const parts:string[]=[];
  if(n.alarms>0)parts.push(n.alarms===1?'1 allarme da gestire':`${swissInt(n.alarms)} allarmi da gestire`);
  if(n.due>0)parts.push(n.due===1?'1 intervento in scadenza':`${swissInt(n.due)} interventi in scadenza`);
  if(n.approvals>0)parts.push(n.approvals===1?'1 approvazione in sospeso':`${swissInt(n.approvals)} approvazioni in sospeso`);
  if((n.contracts??0)>0)parts.push(n.contracts===1?'1 contratto con un termine vicino':`${swissInt(n.contracts!)} contratti con un termine vicino`);
  return parts.length?parts.join(', '):null;
}

/* ---------- v0.4.1: quick actions, templates, board grouping ---------- */
export type QuickAction={steps:string[];label:string}|{blocked:string}|null;
/** The one obvious next step of an intervention, offered straight on its row. */
export function quickAction(o:{status:string;created_by_you?:boolean}):QuickAction{
  switch(o.status){
    case 'DRAFT':return {steps:['OPEN'],label:'Apri'};
    case 'OPEN':case 'ASSIGNED':return {steps:['IN_PROGRESS'],label:'Prendi in carico'};
    case 'IN_PROGRESS':return {steps:['DONE'],label:'Segna fatto'};
    case 'DONE':return o.created_by_you?{blocked:'In attesa di un secondo utente'}:{steps:['CLOSED'],label:'Verifica e chiudi'};
    default:return null;
  }
}
export type OrderTemplate={key:string;label:string;title:string;priority:string;order_type:string};
export const ORDER_TEMPLATES:OrderTemplate[]=[
  {key:'water',label:"Perdita d'acqua",title:"Perdita d'acqua",priority:'URGENT',order_type:'CORRECTIVE'},
  {key:'lift',label:'Ascensore fermo',title:'Ascensore fermo',priority:'URGENT',order_type:'CORRECTIVE'},
  {key:'heat',label:'Riscaldamento',title:'Riscaldamento non funzionante',priority:'HIGH',order_type:'CORRECTIVE'},
  {key:'light',label:'Lampada guasta',title:'Lampada guasta',priority:'NORMAL',order_type:'CORRECTIVE'},
  {key:'check',label:'Controllo periodico',title:'Controllo periodico',priority:'NORMAL',order_type:'INSPECTION'},
  {key:'clean',label:'Pulizia straordinaria',title:'Pulizia straordinaria',priority:'LOW',order_type:'PREVENTIVE'}];
export type BoardGroup='none'|'building'|'assignee';
export type Lane<T>={key:string;label:string;orders:T[]};
/** Swimlanes for the board: one per building or per assignee, unassigned last. */
export function groupOrders<T extends {building_id?:number|null;building_name?:string|null;assignee?:string|null}>(
  orders:T[],group:BoardGroup,assigneeName:(v:string)=>string=v=>v):Lane<T>[]{
  if(group==='none')return [{key:'',label:'',orders}];
  const lanes=new Map<string,Lane<T>>();
  for(const o of orders){
    const who=(o.assignee??'').trim();
    const key=group==='building'?String(o.building_id??0):who.toLowerCase();
    const label=group==='building'?(o.building_name||'Edificio non indicato'):(who?assigneeName(who):'Da assegnare');
    const lane=lanes.get(key)??{key,label,orders:[]};lane.orders.push(o);lanes.set(key,lane);
  }
  return [...lanes.values()].sort((a,b)=>(a.key===''||a.key==='0'?1:0)-(b.key===''||b.key==='0'?1:0)||a.label.localeCompare(b.label,'it'));
}

/* ---------- v0.4.9: contract reminders in "Oggi" ---------- */
export type ContractAlert={id:number;building_id:number;building:string;provider:string;contract_ref:string;state:string;
  ends_on:string|null;notice_by:string|null;send_by:string|null;days_left:number|null;alert:string|null;
  options:string[];can_send:boolean;decision:{code:'RENEW'|'TERMINATE'|'RENEGOTIATE';term_end:string;sent_on:string|null;note:string;by:string;at_utc:string;late?:boolean}|null;
  /** v0.4.19: the start of the contract, and the server's one rule "running today" (the one of the invoice window) */
  valid_from?:string;running?:boolean;
  /** v0.4.29: a late notice waiting for a second person / confirmed, and the invoices dated after its term */
  late_pending?:LatePending|null;late?:LateDone|null;late_invoices?:LateInvoices|null};
const itDate=(iso:string|null)=>iso?`${iso.slice(8,10)}.${iso.slice(5,7)}.${iso.slice(0,4)}`:'';
/** The contracts that raise a reminder, the most urgent first. */
export function contractAlerts<T extends ContractAlert>(dated:T[]):T[]{
  return dated.filter(c=>c.alert!==null&&c.alert!==undefined).sort((a,b)=>(a.days_left??0)-(b.days_left??0)||a.id-b.id);
}
/** What to do and by when, in one phrase. todayIso is the server's date. */
export function contractAlertText(c:ContractAlert,todayIso:string):string{
  return startsText(c,todayIso)+alertWords(c,todayIso);
}
/** v0.4.19 · "Inizia il …. " in front of a contract that has not started yet: it is not running. */
export function startsText(c:{valid_from?:string},todayIso:string):string{return c.valid_from&&c.valid_from>todayIso?`Inizia il ${itDate(c.valid_from)}. `:'';}
function alertWords(c:ContractAlert,todayIso:string):string{
  const n=c.days_left??0;const when=n===0?'oggi':n===1?'domani':`tra ${n} giorni`;
  if(c.state==='TERMINABLE'){
    const post=c.send_by&&c.send_by<todayIso?'consegnarla subito, il margine per la posta è passato':c.send_by===todayIso?'spedirla oggi':`spedirla entro il ${itDate(c.send_by)}`;
    return `Disdetta possibile fino al ${itDate(c.notice_by)} (${when}): ${post}. Senza disdetta si rinnova`;
  }
  if(c.state==='DECIDE')return `Rinnovare o lasciar scadere: decidere entro il ${itDate(c.notice_by)} (${when})`+(c.ends_on&&c.ends_on!==c.notice_by?`. Termina il ${itDate(c.ends_on)}`:', giorno in cui termina');
  return `Termina il ${itDate(c.ends_on)} (${when}) e non si rinnova`;
}
export function contractAlertTone(alert:string|null):'crit'|'warn'|undefined{return alert==='D7'?'crit':alert==='D30'?'warn':undefined;}
