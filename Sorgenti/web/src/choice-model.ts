/** v0.4.16 · The lists offered by the forms of the building sheet in place of numbers typed by hand. No DOM here. */
import {chf,fromRappen} from './ui-format.ts';

export type ChoiceOrder={id:number;title:string;status:string;due_on:string|null;plan_id:number|null};
export type ChoicePlan={id:number;title:string;status:string;next_due_on:string};
export type ChoiceAsset={id:number;name:string};
export type ChoiceControl={id:number;title:string;due_on:string|null};
export type ChoiceContract={id:number;provider:string;contract_ref:string};
export type ChoiceSupplier={id:number;name:string;identifier:string};
export type ChoiceInvoice={id:number;supplier:string;document_ref:string;document_type:string;document_date:string;gross_rappen:number;verification_status:string;own:number};
export type ChoiceBudget={id:number;fiscal_year:number;cost_type:string;amount_rappen:number;building_id:number|null;own:number};
export type Choices={limit:number;truncated:string[];orders:ChoiceOrder[];plans:ChoicePlan[];assets:ChoiceAsset[];controls:ChoiceControl[];contracts:ChoiceContract[];
  suppliers:ChoiceSupplier[];invoices:ChoiceInvoice[];budgets:ChoiceBudget[]};
export type Option={value:string;label:string;disabled?:boolean};
/** The lists a select can ask for with data-fm-choice. */
export type ChoiceKind='orders-open'|'orders-work'|'orders-closed'|'plans'|'plans-active'|'assets'|'suppliers'|'invoices-pending'|'budgets-draft'|'resource';

const it=(iso:string|null)=>iso?`${iso.slice(8,10)}.${iso.slice(5,7)}.${iso.slice(0,4)}`:'';
export const ORDER_STATUS:Record<string,string>={DRAFT:'in bozza',OPEN:'aperto',ASSIGNED:'assegnato',IN_PROGRESS:'in corso',DONE:'eseguito',VERIFIED:'verificato',CLOSED:'chiuso',CANCELLED:'annullato'};
export const PLAN_STATUS:Record<string,string>={ACTIVE:'attivo',SUSPENDED:'sospeso',CLOSED:'chiuso'};

export function orderLabel(o:ChoiceOrder):string{return `n. ${o.id} · ${o.title} · ${ORDER_STATUS[o.status]??o.status.toLowerCase()}`+(o.due_on?` · scade il ${it(o.due_on)}`:'');}
export function planLabel(p:ChoicePlan):string{return `n. ${p.id} · ${p.title} · ${PLAN_STATUS[p.status]??p.status.toLowerCase()}`+(p.status==='ACTIVE'?` · prossima scadenza ${it(p.next_due_on)}`:'');}
export function invoiceLabel(d:ChoiceInvoice):string{return `${d.document_ref} · ${d.supplier} · ${chf(fromRappen(d.gross_rappen),2)} · ${it(d.document_date)}`+(d.document_type==='CREDIT_NOTE'?' · nota di credito':'');}
export function budgetLabel(g:ChoiceBudget):string{return `${g.fiscal_year} · ${g.cost_type==='CAPEX'?'investimento':'esercizio'} · ${chf(fromRappen(g.amount_rappen),2)} · ${g.building_id===null?'tutto il portafoglio':'questo edificio'}`;}

/** An intervention that still accepts a step. */
export const isOpenOrder=(o:ChoiceOrder)=>o.status!=='CLOSED'&&o.status!=='CANCELLED';
/** v0.4.19 · An intervention that accepts hours and material: from assigned to done, as the server checks. */
export const isWorkOrder=(o:ChoiceOrder)=>o.status==='ASSIGNED'||o.status==='IN_PROGRESS'||o.status==='DONE';
/** The closed interventions that may move a plan forward: of that plan, active, and for its current due date (the server's own rule). */
export function advanceOrders(c:Choices,planId:number|null):ChoiceOrder[]{
  const plan=c.plans.find(p=>p.id===planId);if(!plan||plan.status!=='ACTIVE')return [];   // v0.4.19: a suspended or closed plan does not move
  return c.orders.filter(o=>o.status==='CLOSED'&&o.plan_id===plan.id&&o.due_on===plan.next_due_on);
}
/** The options of one list. `extra` is the plan chosen (orders-closed) or the kind of thing an attachment belongs to (resource). */
export function options(c:Choices,kind:ChoiceKind,extra?:string|number|null):Option[]{
  const second=' — tua: serve un altro utente';
  switch(kind){
    case 'orders-open':return c.orders.filter(isOpenOrder).map(o=>({value:String(o.id),label:orderLabel(o)}));
    case 'orders-work':return c.orders.filter(isWorkOrder).map(o=>({value:String(o.id),label:orderLabel(o)}));
    case 'orders-closed':return advanceOrders(c,extra===null||extra===undefined||extra===''?null:Number(extra)).map(o=>({value:String(o.id),label:orderLabel(o)}));
    case 'plans':return c.plans.map(p=>({value:String(p.id),label:planLabel(p)}));
    case 'plans-active':return c.plans.filter(p=>p.status==='ACTIVE').map(p=>({value:String(p.id),label:planLabel(p)}));   // a new intervention only on an active plan
    case 'assets':return c.assets.map(a=>({value:String(a.id),label:a.name}));
    case 'suppliers':return c.suppliers.map(s=>({value:String(s.id),label:s.identifier?`${s.name} · ${s.identifier}`:s.name}));
    case 'invoices-pending':return c.invoices.filter(d=>d.verification_status==='PENDING').map(d=>({value:String(d.id),label:invoiceLabel(d)+(d.own?second:''),disabled:!!d.own}));
    case 'budgets-draft':return c.budgets.map(g=>({value:String(g.id),label:budgetLabel(g)+(g.own?second:''),disabled:!!g.own}));
    case 'resource':
      if(extra==='work_order')return c.orders.map(o=>({value:String(o.id),label:orderLabel(o)}));
      if(extra==='asset')return c.assets.map(a=>({value:String(a.id),label:a.name}));
      if(extra==='contract')return c.contracts.map(k=>({value:String(k.id),label:`${k.provider} · ${k.contract_ref}`}));
      if(extra==='control')return c.controls.map(k=>({value:String(k.id),label:`n. ${k.id} · ${k.title}`+(k.due_on?` · scade il ${it(k.due_on)}`:'')}));
      if(extra==='invoice')return c.invoices.map(d=>({value:String(d.id),label:invoiceLabel(d)}));
      return [];
  }
}
const EMPTY:Record<ChoiceKind,[string,string]>={
  'orders-open':['Scegliere l\'intervento','Nessun intervento aperto in questo edificio'],
  'orders-work':['Scegliere l\'intervento','Nessun intervento assegnato o in corso'],
  'orders-closed':['Scegliere l\'intervento chiuso','Nessun intervento chiuso di questo piano per la scadenza attuale'],
  'plans':['Scegliere il piano periodico','Nessun piano periodico in questo edificio'],
  'plans-active':['Scegliere il piano periodico','Nessun piano periodico attivo in questo edificio'],
  'assets':['Scegliere il componente','Nessun componente registrato in questo edificio'],
  'suppliers':['Scegliere il fornitore','Nessun fornitore nel catalogo del portafoglio'],
  'invoices-pending':['Scegliere la fattura','Nessuna fattura da verificare per questo edificio'],
  'budgets-draft':['Scegliere il budget','Nessun budget da approvare'],
  'resource':['Scegliere','Niente da scegliere in questo edificio'],
};
/** The first line of a list: what to do, or why there is nothing to choose. An optional field says "nessuno" instead. */
export function placeholder(kind:ChoiceKind,count:number,required:boolean,extra?:string|number|null,c?:Choices|null):string{
  if(kind==='orders-closed'&&(extra===null||extra===undefined||extra===''))return 'Scegliere prima il piano';
  // v0.4.19 · a plan that is not active cannot move forward: say so instead of "no closed intervention"
  if(kind==='orders-closed'&&c){const plan=c.plans.find(p=>String(p.id)===String(extra));if(plan&&plan.status!=='ACTIVE')return plan.status==='SUSPENDED'?'Il piano è sospeso: per farlo avanzare bisogna prima riprenderlo':'Il piano è chiuso: non avanza più';}
  if(count===0)return EMPTY[kind][1];
  return required?EMPTY[kind][0]:'Nessuno';
}
/** v0.4.19 · Which option a list keeps after it is filled again. `fresh` is the intervention just created: in the lists of
 *  interventions it wins over the choice made before, or leaves the list on its first line if it is not there (a draft takes no
 *  hours yet). Otherwise the current choice stays, then the intervention just moved, then the only option of a required field. */
export function pick(kind:ChoiceKind,usable:string[],current:string,required:boolean,fresh:string|null,last:string|null):string{
  const has=(v:string|null)=>!!v&&usable.includes(v);const orders=kind==='orders-open'||kind==='orders-work';
  if(orders&&fresh!==null)return has(fresh)?fresh!:'';
  if(has(current))return current;
  if(orders&&has(last))return last!;
  return required&&usable.length===1?usable[0]:'';
}
/** Which lists are cut at the limit, in words; empty when none is. */
export function truncatedNote(c:Choices):string{
  const names:Record<string,string>={orders:'interventi',plans:'piani',assets:'componenti',controls:'controlli',contracts:'contratti',suppliers:'fornitori',invoices:'fatture',budgets:'budget'};
  const cut=c.truncated.map(t=>names[t]??t);
  return cut.length?`Gli elenchi a scelta mostrano i ${c.limit} più recenti: non sono completi per ${cut.join(', ')}.`:'';
}
