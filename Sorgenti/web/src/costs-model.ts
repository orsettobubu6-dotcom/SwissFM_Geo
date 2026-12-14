/** Pure model of the "Costi" page (v0.3.15): formatting, bar geometry, filters and CSV.
 *  No DOM here, so it can be tested with node. Nothing is forecast: figures are sums of what the server confirms. */
import {chfFit,swissInt,swissMax} from './ui-format.ts';

export type CostState='OVER'|'NEAR'|'OK'|'NOBUDGET';
export type InvoiceState='CONFIRMED'|'PENDING'|'REJECTED';
export type CostTotals={budget_chf:number|null;budget_draft_chf:number;budget_shared_chf:number;spent_chf:number;pending_chf:number;
  remaining_chf:number|null;used_percent:number|null;state:CostState};
export type CostBuilding={id:number;name:string;municipality:string;budget_chf:number|null;budget_draft_chf:number;budget_basis?:'GENERAL'|'GENERAL_WITH_SPLIT'|'SERVICES'|'NONE';spent_chf:number;pending_chf:number;
  remaining_chf:number|null;used_percent:number|null;state:CostState;ledger_coverage:string};
export type CostService={code:string;name:string;spent_chf:number;pending_chf:number;budget_chf:number|null};
export type CostInvoice={allocation_id:number;document_id:number;building_id:number;building:string;supplier:string;document_ref:string;document_type:string;
  document_date:string;service_code:string|null;service_name:string|null;amount_chf:number;document_gross_chf:number;state:InvoiceState;created_by_you?:boolean};
export type CostBudget={id:number;building_id:number|null;building:string|null;cost_type:string;service_code:string|null;service_name:string|null;amount_chf:number;
  status:'DRAFT'|'APPROVED'|'WITHDRAWN';withdrawn_note?:string|null;withdrawn_at?:string|null;can_withdraw?:boolean;evidence_ref:string;created_by_name:string|null;created_at:string;approved_at:string|null;can_approve:boolean};
export type CostBoard={portfolio_id:number;year:number;as_of:string;scope:string;year_elapsed_percent?:number;
  excluded?:Array<{cost_type:string;rows:number;amount_chf:number}>;totals:CostTotals;buildings:CostBuilding[];services:CostService[];
  months:Array<{month:number;spent_chf:number}>;invoices:CostInvoice[];invoices_truncated:boolean;budgets:CostBudget[];
  service_codes:Array<{code:string;name:string}>;note:string};

export const STATE_LABEL:Record<CostState,string>={OVER:'Budget superato',NEAR:'Vicino al limite',OK:'Nei limiti',NOBUDGET:'Senza budget'};
export const STATE_TONE:Record<CostState,'crit'|'warn'|'ok'|'neutral'>={OVER:'crit',NEAR:'warn',OK:'ok',NOBUDGET:'neutral'};
export const INVOICE_LABEL:Record<InvoiceState,string>={CONFIRMED:'Confermata',PENDING:'Da verificare',REJECTED:'Respinta'};
export const INVOICE_TONE:Record<InvoiceState,'ok'|'warn'|'crit'>={CONFIRMED:'ok',PENDING:'warn',REJECTED:'crit'};
export const MONTHS=['gen','feb','mar','apr','mag','giu','lug','ago','set','ott','nov','dic'];
export function dateLabel(iso:string|null|undefined):string{
  if(!iso||iso.length<10)return '—';return `${iso.slice(8,10)}.${iso.slice(5,7)}.${iso.slice(0,4)}`;
}
/** `elapsed` is the share of the year already gone (current year only): 85% spent at the end of November is not "near the limit". */
export function costState(budget:number|null,spent:number,elapsed:number|null=null):CostState{
  return budget===null?'NOBUDGET':spent>budget?'OVER':budget>0&&spent*100>=budget*85&&(elapsed===null||spent*100>budget*elapsed)?'NEAR':'OK';
}
/** Elapsed share to use for the states, or null when the board is not about the current year. */
export function elapsedShare(board:{year:number;as_of:string;year_elapsed_percent?:number}):number|null{
  return board.year===Number(board.as_of.slice(0,4))&&typeof board.year_elapsed_percent==='number'?board.year_elapsed_percent:null;
}
const COST_TYPE:Record<string,string>={CAPEX:'investimenti',FINANCING:'costi finanziari',OTHER:'altri costi'};
/** What the page leaves out of the comparison, said in words. Empty when nothing is left out. */
export function excludedSentence(excluded:ReadonlyArray<{cost_type:string;rows:number;amount_chf:number}>|undefined):string{
  const parts=(excluded??[]).filter(x=>x.rows>0).map(x=>`${COST_TYPE[x.cost_type]??x.cost_type.toLowerCase()} ${chfFit(x.amount_chf)} (${x.rows===1?'1 riga':`${swissInt(x.rows)} righe`})`);
  return parts.length?`Fuori da questo confronto: ${parts.join(', ')}.`:'';
}
/** One bar, three parts: confirmed, pending (on top of it) and where the budget sits. All in % of the bar width. */
export function budgetBar(spent:number,pending:number,budget:number|null){
  const scale=Math.max(budget??0,spent+pending,1);
  const pct=(v:number)=>Math.round(Math.max(0,v)/scale*1000)/10;
  return {spent:pct(spent),pending:pct(pending),marker:budget===null?null:pct(budget),over:budget!==null&&spent>budget};
}
export function totalsSentence(t:{budget_chf:number|null;spent_chf:number;pending_chf:number;remaining_chf:number|null;used_percent:number|null}):string{
  if(t.budget_chf===null)return t.spent_chf>0||t.pending_chf>0?'Nessun budget approvato: il confronto non è possibile.':'Nessun budget e nessuna fattura per questo esercizio.';
  if((t.remaining_chf??0)<0)return `Budget superato di ${chfFit(-(t.remaining_chf??0))}.`;
  const tail=t.pending_chf>0?` Altri ${chfFit(t.pending_chf)} attendono la verifica.`:'';
  return `Usato il ${swissMax(t.used_percent??0,1)}% del budget: restano ${chfFit(t.remaining_chf)}.${tail}`;
}
export type CostFilter={building:number|null;state:InvoiceState|'ALL';query:string};
export function filterInvoices(list:ReadonlyArray<CostInvoice>,f:CostFilter):CostInvoice[]{
  const q=f.query.trim().toLocaleLowerCase('it');
  return list.filter(i=>(f.building===null||i.building_id===f.building)&&(f.state==='ALL'||i.state===f.state)&&
    (!q||[i.supplier,i.document_ref,i.building,i.service_name??'',i.service_code??''].some(v=>v.toLocaleLowerCase('it').includes(q))));
}
export function countStates(list:ReadonlyArray<CostInvoice>,building:number|null){
  const out={ALL:0,CONFIRMED:0,PENDING:0,REJECTED:0};
  for(const i of list){if(building!==null&&i.building_id!==building)continue;out.ALL++;out[i.state]++;}
  return out;
}
/** Per-service and per-month sums for one building, from the same invoice rows the table shows. */
export function scopeBoard(board:CostBoard,building:number|null){
  if(building===null)return {totals:board.totals,services:board.services,months:board.months.map(m=>m.spent_chf),name:null as string|null};
  const b=board.buildings.find(x=>x.id===building);
  const services=new Map<string,CostService>();const months=new Array<number>(12).fill(0);
  const cents=(v:number)=>Math.round(v*100);const acc=new Map<string,{s:number;p:number}>();const mc=new Array<number>(12).fill(0);
  for(const i of board.invoices){
    if(i.building_id!==building||i.state==='REJECTED')continue;
    const code=i.service_code??'';const a=acc.get(code)??{s:0,p:0};
    if(i.state==='CONFIRMED'){a.s+=cents(i.amount_chf);const m=Number(i.document_date.slice(5,7));
      if(i.document_date.startsWith(String(board.year))&&m>=1&&m<=12)mc[m-1]+=cents(i.amount_chf);}
    else a.p+=cents(i.amount_chf);
    acc.set(code,a);if(!services.has(code))services.set(code,{code,name:i.service_name??code,spent_chf:0,pending_chf:0,budget_chf:null});
  }
  for(const [code,a] of acc){const s=services.get(code)!;s.spent_chf=a.s/100;s.pending_chf=a.p/100;}
  for(const g of board.budgets)if(g.building_id===building&&g.status==='APPROVED'&&g.cost_type==='OPEX'&&g.service_code){
    const s=services.get(g.service_code)??{code:g.service_code,name:g.service_name??g.service_code,spent_chf:0,pending_chf:0,budget_chf:null};
    s.budget_chf=(s.budget_chf??0)+g.amount_chf;services.set(g.service_code,s);}
  mc.forEach((v,i)=>{months[i]=v/100;});
  const totals=b?{budget_chf:b.budget_chf,budget_draft_chf:b.budget_draft_chf,budget_shared_chf:0,spent_chf:b.spent_chf,pending_chf:b.pending_chf,
    remaining_chf:b.remaining_chf,used_percent:b.used_percent,state:b.state}:board.totals;
  return {totals,services:[...services.values()].sort((x,y)=>y.spent_chf+y.pending_chf-(x.spent_chf+x.pending_chf)),months,name:b?.name??null};
}
function niceMax(v:number):number{
  if(v<=0)return 1000;const p=Math.pow(10,Math.floor(Math.log10(v)));
  for(const m of [1,2,2.5,5,10])if(m*p>=v)return m*p;return 10*p;
}
export const MONTH_BOX={x0:52,x1:560,y0:170,y1:18};
/** Twelve bars; months after `asOf` are marked future (empty slot, not a zero). */
export function monthChart(values:ReadonlyArray<number>,year:number,asOf:string){
  const B=MONTH_BOX;const max=niceMax(Math.max(...values,0));const slot=(B.x1-B.x0)/12;const width=Math.round(slot*0.62*10)/10;
  const nowYear=Number(asOf.slice(0,4)),nowMonth=Number(asOf.slice(5,7));
  const bars=values.slice(0,12).map((v,i)=>{
    const h=Math.round(v/max*(B.y0-B.y1)*10)/10;
    return {x:Math.round((B.x0+slot*i+(slot-width)/2)*10)/10,y:Math.round((B.y0-h)*10)/10,width,height:h,value:v,label:MONTHS[i],
      future:year>nowYear||(year===nowYear&&i+1>nowMonth),current:year===nowYear&&i+1===nowMonth};
  });
  const top=bars.reduce((a,b)=>b.value>(a?.value??0)?b:a,null as (typeof bars)[number]|null);
  return {max,ticks:[0,max/2,max],bars,top};
}
const csvCell=(v:string|number|null)=>{const raw=v===null?'':String(v);const s=/^[=+\-@\t\r]/.test(raw)?`'${raw}`:raw;return /[";\n\r]/.test(s)?`"${s.replace(/"/g,'""')}"`:s;};
/** Semicolon CSV for Excel in Swiss locale; amounts with a dot and two decimals. Leading =,+,-,@ are neutralised. */
export function invoicesCsv(list:ReadonlyArray<CostInvoice>,year:number):string{
  const head=['esercizio','data_fattura','fornitore','numero_fattura','tipo','edificio','codice_prestazione','prestazione','importo_ripartito_chf','totale_fattura_chf','stato'];
  const rows=list.map(i=>[year,i.document_date,i.supplier,i.document_ref,i.document_type==='CREDIT_NOTE'?'Nota di credito':'Fattura',i.building,i.service_code,i.service_name,
    i.amount_chf.toFixed(2),i.document_gross_chf.toFixed(2),INVOICE_LABEL[i.state]].map((v,k)=>k===8||k===9?String(v):csvCell(v as string|number|null)).join(';'));
  return [head.join(';'),...rows].join('\r\n')+'\r\n';
}
/** v0.4.15 · The budgets of the year for one building (or all), by state; withdrawn lines last. */
export type BudgetFilter='ALL'|CostBudget['status'];
export function budgetCounts(list:ReadonlyArray<CostBudget>,building:number|null):Record<BudgetFilter,number>{
  const out={ALL:0,DRAFT:0,APPROVED:0,WITHDRAWN:0};
  for(const g of list){if(building!==null&&g.building_id!==building&&g.building_id!==null)continue;out.ALL++;out[g.status]++;}
  return out;
}
export function filterBudgets(list:ReadonlyArray<CostBudget>,building:number|null,state:BudgetFilter):CostBudget[]{
  return list.filter(g=>(building===null||g.building_id===building||g.building_id===null)&&(state==='ALL'||g.status===state))
    .sort((x,y)=>Number(x.status==='WITHDRAWN')-Number(y.status==='WITHDRAWN'));
}
export function budgetTitle(g:CostBudget):string{
  return `${g.building??'Tutto il portafoglio'}${g.service_name?` · ${g.service_name}`:''}${g.cost_type==='CAPEX'?' · investimento':''}`;
}
export const BUDGET_STATUS:Record<CostBudget['status'],{label:string;tone:'ok'|'warn'|'neutral'}>={APPROVED:{label:'Approvato',tone:'ok'},DRAFT:{label:'In bozza',tone:'warn'},WITHDRAWN:{label:'Ritirato',tone:'neutral'}};
/** Says how the building budget was formed when it is not a single general line. */
export function basisHint(basis:CostBuilding['budget_basis']):string{
  return basis==='SERVICES'?'somma dei budget per prestazione':basis==='GENERAL_WITH_SPLIT'?'di cui una parte assegnata per prestazione':'';
}
