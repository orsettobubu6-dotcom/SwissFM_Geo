/** v0.4.15 · Long lists: the contract schedule and the pages of "Da approvare". No DOM here, so that it can be tested alone. */
import type {ContractAlert} from './maintenance-model';
import {swissInt} from './ui-format.ts';

/** The contracts that raise a reminder, the most urgent first: the same rule as in "Oggi" (kept here so that this file stands alone in the tests). */
const contractAlerts=(dated:ContractAlert[])=>dated.filter(c=>c.alert!==null&&c.alert!==undefined).sort((a,b)=>(a.days_left??0)-(b.days_left??0)||a.id-b.id);

export type ScheduleBoard={as_of:string;total:number;dated:ContractAlert[];insufficient:ContractAlert[];ended?:ContractAlert[]};
export type ScheduleFilter='SOON'|'RUNNING'|'FUTURE'|'MISSING'|'ENDED';
/** v0.4.19: "Da iniziare" lists the contracts that have not started yet (before they were counted as running). */
export const SCHEDULE_FILTERS:Array<[ScheduleFilter,string]>=[['SOON','Entro 90 giorni'],['RUNNING','In corso'],['FUTURE','Da iniziare'],['MISSING','Dati mancanti'],['ENDED','Terminati']];
const it=(iso:string|null)=>iso?`${iso.slice(8,10)}.${iso.slice(5,7)}.${iso.slice(0,4)}`:'';
/** v0.4.19 · "Inizia il …. " for a contract not started yet (the same words as maintenance-model's startsText; copied so that this file stands alone in the tests). */
const startsText=(c:ContractAlert,todayIso:string)=>c.valid_from&&c.valid_from>todayIso?`Inizia il ${it(c.valid_from)}. `:'';
const MONTHS=['Gennaio','Febbraio','Marzo','Aprile','Maggio','Giugno','Luglio','Agosto','Settembre','Ottobre','Novembre','Dicembre'];

/** The next date on which the contract asks for something or ends: the last day for a notice or a decision, else its end. */
export function scheduleDate(c:ContractAlert):string|null{
  return c.state==='TERMINABLE'||c.state==='DECIDE'?(c.notice_by??c.ends_on):c.ends_on;
}
/** v0.4.19 · Running today by the server's one rule (the invoice window's): contracts without enough data included, not started excluded.
 *  A server without the flag: the contracts with a date, as before. */
const isRunning=(c:ContractAlert)=>c.running===undefined?c.state!=='INSUFFICIENT'&&c.state!=='ENDED':c.running;
const running=(b:ScheduleBoard)=>[...b.dated,...b.insufficient].filter(isRunning);
const notStarted=(b:ScheduleBoard)=>[...b.dated,...b.insufficient].filter(c=>!!c.valid_from&&c.valid_from>b.as_of);
export function scheduleCounts(b:ScheduleBoard):Record<ScheduleFilter,number>{
  return {SOON:contractAlerts(b.dated).length,RUNNING:running(b).length,FUTURE:notStarted(b).length,MISSING:b.insufficient.length,ENDED:(b.ended??[]).length};
}
/** The contracts of one filter, in the order of the schedule, narrowed by the words typed. */
export function scheduleList(b:ScheduleBoard,filter:ScheduleFilter,query:string):ContractAlert[]{
  const byName=(x:ContractAlert,y:ContractAlert)=>x.building.localeCompare(y.building,'it')||x.provider.localeCompare(y.provider,'it')||x.id-y.id;
  const list=filter==='SOON'?contractAlerts(b.dated)
    :filter==='RUNNING'?running(b).sort((x,y)=>(scheduleDate(x)??'9999').localeCompare(scheduleDate(y)??'9999')||x.id-y.id)
    :filter==='FUTURE'?notStarted(b).sort((x,y)=>(x.valid_from??'').localeCompare(y.valid_from??'')||x.id-y.id)
    :filter==='MISSING'?[...b.insufficient].sort(byName):[...(b.ended??[])];
  const q=query.trim().toLocaleLowerCase('it');
  return q?list.filter(c=>[c.provider,c.contract_ref,c.building].some(v=>(v??'').toLocaleLowerCase('it').includes(q))):list;
}
/** One phrase for a contract in the schedule: what happens, and by when. */
export function scheduleText(c:ContractAlert,todayIso:string,alertText:(c:ContractAlert,todayIso:string)=>string):string{
  // v0.4.29: a late notice waiting for a second person is said on the line of the contract, whatever else the line says
  const pending=c.late_pending?`. Disdetta tardiva in attesa di conferma (ricevuta il ${it(c.late_pending.received_on)} per il termine del ${it(c.late_pending.term_end)})`:'';
  if(c.alert)return alertText(c,todayIso)+pending;
  return startsText(c,todayIso)+stateText(c)+pending;
}
function stateText(c:ContractAlert):string{
  const d=c.decision;
  switch(c.state){
    // v0.4.19: after a decision, only what still holds (no "send it by" once it was decided to let it renew)
    case 'TERMINABLE':return d?.code==='RENEW'?`Si rinnova da solo dopo il ${it(c.ends_on)}, come deciso: non c'è nulla da spedire`
      :`Si rinnova da solo. Prossima disdetta possibile fino al ${it(c.notice_by)}`+(c.send_by?`: spedirla entro il ${it(c.send_by)}`:'');
    case 'DECIDE':return d?.code==='RENEW'?`Deciso di rinnovare: registrare il rinnovo firmato, altrimenti termina il ${it(c.ends_on)}`
      :d?.code==='TERMINATE'?`Termina il ${it(c.ends_on)}, come deciso`:`Termina il ${it(c.ends_on)}: decidere entro il ${it(c.notice_by??c.ends_on)} se rinnovare`;
    case 'ENDS':return d?.code==='TERMINATE'?`Termina il ${it(c.ends_on)}, come deciso`:`Termina il ${it(c.ends_on)} e non si rinnova`;
    case 'TERMINATED':return `Disdetto: termina il ${it(c.ends_on)}`+(c.late?` (disdetta tardiva confermata, ricevuta il ${it(c.late.received_on)})`:d?.late?' (disdetta spedita in tempo, registrata dopo l\'ultimo giorno utile con la prova)':'');
    case 'ENDED':return `Terminato il ${it(c.ends_on)}`+(c.late?` per disdetta tardiva confermata (ricevuta il ${it(c.late.received_on)})`:d?.late?' per disdetta spedita in tempo, registrata dopo l\'ultimo giorno utile con la prova':'');
    default:return 'Mancano tipo di rinnovo o preavviso: nessun avviso possibile';
  }
}
/** "Dicembre 2026" for the heading of a group; empty for a contract without a date. */
export function monthLabel(iso:string|null):string{
  if(!iso||iso.length<7)return 'Senza data';
  const m=Number(iso.slice(5,7));return m>=1&&m<=12?`${MONTHS[m-1]} ${iso.slice(0,4)}`:'Senza data';
}
/** One page of a list held in memory. A page beyond the end becomes the last one. */
export function pageSlice<T>(items:ReadonlyArray<T>,page:number,size:number):{rows:T[];page:number;pages:number;total:number}{
  const pages=Math.max(1,Math.ceil(items.length/size));const p=Math.min(Math.max(1,Math.trunc(page)||1),pages);
  return {rows:items.slice((p-1)*size,p*size),page:p,pages,total:items.length};
}
export function pageLabel(page:number,pages:number):string{return pages<=1?'':`Pagina ${swissInt(page)} di ${swissInt(pages)}`;}
/** v0.4.19 · Pages of "Da approvare" by key: `after` is the key the page on screen was read from (null for the first page),
 *  `trail` the keys of the pages before it, `next` the key the server gave for the following page (null on the last one).
 *  Going forward asks for the lines after the last one seen, so lines approved meanwhile by someone else never make others skipped. */
export type KeyPages={after:string|null;trail:Array<string|null>;next:string|null};
export const keyPagesStart=():KeyPages=>({after:null,trail:[],next:null});
export function keyPagesForward(s:KeyPages):KeyPages|null{return s.next===null?null:{after:s.next,trail:[...s.trail,s.after],next:null};}
export function keyPagesBack(s:KeyPages):KeyPages|null{return s.trail.length?{after:s.trail[s.trail.length-1],trail:s.trail.slice(0,-1),next:null}:null;}
/** «Pagina 3»: the number of pages turned, without «di n», which would not hold once others approve lines. Empty for a single page. */
export function keyPagesLabel(s:KeyPages):string{return s.trail.length||s.next!==null?`Pagina ${swissInt(s.trail.length+1)}`:'';}
/** v0.4.19 · The heading of one page of "Da approvare", read "after the last line seen": the lines before it are counted by the server
 *  at the time of the reading, so the numbers stay true even when someone else approves lines in the meantime. */
export function approvalCountLabel(total:number,before:number,shown:number):string{
  if(total<=0)return '';
  return shown>0?`${swissInt(total)} in attesa · righe ${swissInt(before+1)}–${swissInt(before+shown)}`:`${swissInt(total)} in attesa`;
}

export type ApprovalKind='orders'|'invoices'|'budgets'|'investments';
export type ApprovalTotals={orders_total:number;orders:unknown[];invoices_total:number;invoices:unknown[];budgets_total:number;budgets:unknown[];investments_total?:number;investments?:unknown[]};
export const APPROVAL_TITLE:Record<ApprovalKind,string>={orders:'Interventi da verificare',invoices:'Fatture da verificare',budgets:'Budget da approvare',investments:'Investimenti da approvare'};
/** The buttons under "Da approvare": one for each kind that has more lines than the ones shown. */
export function approvalButtons(a:ApprovalTotals):Array<{kind:ApprovalKind;label:string}>{
  const n=swissInt;const out:Array<{kind:ApprovalKind;label:string}>=[];
  const add=(kind:ApprovalKind,total:number,shown:number,all:string)=>{if(total>shown)out.push({kind,label:`${all} (${n(total)})`});};
  add('orders',a.orders_total,a.orders.length,'Tutti gli interventi da verificare');
  add('invoices',a.invoices_total,a.invoices.length,'Tutte le fatture da verificare');
  add('budgets',a.budgets_total,a.budgets.length,'Tutti i budget da approvare');
  add('investments',a.investments_total??0,(a.investments??[]).length,'Tutti gli investimenti da approvare');
  return out;
}
