/** Portfolio-scoped operational FM workbench. No REA public/estimated costs are written here. */
type Caller = <T>(url:string,init?:RequestInit)=>Promise<T>;
type Context = {portfolio:number|null;building:number|null;year:number;role:string|null;management:boolean};
type Order = {id:number;title:string;priority:string;order_type:string;status:string;due_on:string|null;assignee:string;recorded_minutes:number;materials_recorded:number};
type WorkData = {orders:Order[];order_total:number;page:number;has_more:boolean;plans:Array<{id:number;title:string;next_due_on:string;status:string}>;
  budgets:Array<{id:number;cost_type:string;amount_rappen:number;status:string}>;contracts:Array<{id:number;provider:string;contract_ref:string}>;evidences:Array<{id:number;filename:string;resource_kind:string;sha256:string;byte_length:number}>};
type QueueData = {work_orders_open:number;work_orders_overdue:number;maintenance_plans_due:number;
  contract_terms_90d:number;budgets_awaiting_approval:number};
import {decisionAuthor,decisionSummary,lateStatusText,renewedText,type Decision,type LateDone,type LateInvoices,type LatePending} from './contract-model';
import {decisionActions} from './contract-ui';
import {chf,fromRappen} from './ui-format';
import {options,placeholder,pick,truncatedNote,isOpenOrder,ORDER_STATUS,PLAN_STATUS,type ChoiceKind,type Choices} from './choice-model';
type Contract={late_pending?:LatePending|null;late?:LateDone|null;late_invoices?:LateInvoices|null;alert:string|null;options:string[];can_send:boolean;decision:Decision|null;renewed:{from:string;decision:string|null}|null;id:number;building:string;service_name:string|null;provider:string;contract_ref:string;valid_from:string;valid_to:string|null;contract_type:string|null;
  recurring_chf:string|null;renewal_type:string;notice_months:number|null;renewal_months:number|null;termination_rule:string|null;
  state:'TERMINABLE'|'DECIDE'|'ENDS'|'TERMINATED'|'ENDED'|'INSUFFICIENT';ends_on:string|null;notice_by:string|null;send_by:string|null;days_left:number|null;sentence:string;missing:string[];caveat:string};
type MeterReading={id:number;observed_on:string;value:string;reset_documented:boolean;evidence_ref:string;recorded_by:string;in_future:boolean};
type MeterAnnulled={id:number;observed_on:string;value:string;reason:string;annulled_by:string;annulled_at_utc:string};
type MeterBlock={id:number;meter_code:string;vector:string;unit:string;readings:MeterReading[];reading_total:number;annulled:MeterAnnulled[];blocked:boolean};
type MeterReadings={as_of:string;can_edit:boolean;meters:MeterBlock[]};
const VECTORS:Record<string,string>={electricity:'elettricità',heat:'calore',water:'acqua',gas:'gas',oil:'olio'};
type ContractList={as_of:string;can_edit:boolean;total:number;dated:Contract[];insufficient:Contract[];ended:Contract[];types:Array<{code:string;label:string}>;notice:string};
let api:Caller,ctx:()=>Context,notice:(msg:string,kind?:'error')=>void;
let sequence=0,page=1;
let servicesLoaded=false;
const el=(id:string)=>{const node=document.getElementById(id);if(!node)throw new Error(`FM UI missing ${id}`);return node;};
const value=(form:HTMLFormElement,name:string)=>String((form.elements.namedItem(name) as HTMLInputElement | HTMLSelectElement | null)?.value??'').trim();
const optional=(s:string)=>s||null;
const addText=(parent:HTMLElement,tag:string,text:string)=>{const node=document.createElement(tag);node.textContent=text;parent.append(node);return node;};
const send=async (endpoint:string,payload:Record<string,unknown>,idempotent=false)=>{
  const key=crypto.randomUUID()+':swissfm-fm';
  return api<Record<string,unknown>>(endpoint,{method:'POST',headers:idempotent?{'Idempotency-Key':key}:undefined,body:JSON.stringify(payload)});
};
function lockActions(locked:boolean){el('fm-workbench').querySelectorAll<HTMLButtonElement>('form button[type=submit]').forEach(btn=>btn.disabled=locked);}
function contextRequired(){const c=ctx();if(!c.portfolio||!c.building||!c.management)throw new Error('Seleziona edificio e portafoglio in modalità Gestionale');return c;}
async function postForm(event:Event){
  event.preventDefault();const form=event.currentTarget as HTMLFormElement;
  let c:Context;
  try{c=contextRequired();}catch(err){notice(String(err),'error');return;}
  if(c.role==='ANALYST'){notice('Sola lettura: operazione non autorizzata','error');return;}
  // v0.4.19 · the lists of the form must be those of the building on screen: never send a choice made for another one
  if(!listsReady(c)){notice(listsFailed?'Gli elenchi di questo edificio non si sono caricati: premere «Aggiorna» e riprovare.':'Gli elenchi di questo edificio si stanno ancora caricando: riprovare tra un istante.');return;}
  const id=form.id, pid=c.portfolio!,bid=c.building!;
  const v=(field:string)=>value(form,field);
  const evidence=v('evidence_ref')||v('document_ref')||'';
  let endpoint='',payload:Record<string,unknown>={},idempotent=false;
  try{
    switch(id){
      case 'fm-order-form': endpoint='/api/fm/orders';idempotent=true;payload={portfolio_id:pid,building_id:bid,
        asset_id:optional(v('asset_id'))?Number(v('asset_id')):null,plan_id:optional(v('plan_id'))?Number(v('plan_id')):null,title:v('title'),description:v('description'),
        priority:v('priority'),order_type:v('order_type'),due_on:optional(v('due_on')),evidence_ref:evidence};break;
      case 'fm-time-form':endpoint='/api/fm/orders/time';payload={portfolio_id:pid,order_id:Number(v('order_id')),
        performed_on:v('performed_on'),technician:v('technician'),minutes:Number(v('minutes')),evidence_ref:evidence};break;
      case 'fm-material-form':endpoint='/api/fm/orders/material';payload={portfolio_id:pid,order_id:Number(v('order_id')),
        material_name:v('material_name'),quantity:v('quantity'),unit:v('unit'),evidence_ref:evidence};break;
      case 'fm-plan-form': endpoint='/api/fm/plans';payload={portfolio_id:pid,building_id:bid,
        asset_id:null,title:v('title'),interval_months:Number(v('interval_months')),next_due_on:v('next_due_on'),standard_ref:v('standard_ref'),evidence_ref:evidence};break;
      case 'fm-plan-action-form': endpoint='/api/fm/plans/action';payload={portfolio_id:pid,plan_id:Number(v('plan_id')),
        action:v('action'),work_order_id:optional(v('work_order_id'))?Number(v('work_order_id')):null,evidence_ref:evidence};break;
      case 'fm-supplier-form': endpoint='/api/fm/suppliers';payload={portfolio_id:pid,name:v('name'),identifier:v('identifier'),contact:v('contact'),evidence_ref:evidence};break;
      case 'fm-budget-form': endpoint='/api/fm/budgets';payload={portfolio_id:pid,building_id:bid,year:c.year,cost_type:v('cost_type'),
        service_code:optional(v('service_code')),amount_chf:v('amount_chf'),evidence_ref:evidence};break;
      case 'fm-control-form': endpoint='/api/controls';payload={portfolio_id:pid,building_id:bid,asset_id:optional(v('asset_id'))?Number(v('asset_id')):null,
        title:v('title'),checked_on:optional(v('checked_on')),due_on:optional(v('due_on')),result:v('result'),document_ref:v('document_ref'),
        standard_ref:v('standard_ref'),notes:''};break;
      case 'fm-contract-form': endpoint='/api/contracts';payload={portfolio_id:pid,building_id:bid,service_code:v('service_code'),provider:v('provider'),
        contract_ref:v('contract_ref'),valid_from:v('valid_from'),valid_to:optional(v('valid_to')),document_ref:v('document_ref'),notes:''};break;
      case 'fm-meter-form': endpoint='/api/meters';payload={portfolio_id:pid,building_id:bid,meter_code:v('meter_code'),vector:v('vector'),unit:v('unit'),source_ref:v('source_ref')};break;
      case 'fm-index-form': endpoint='/api/fm/meter-indexes';payload={portfolio_id:pid,meter_id:Number(v('meter_id')),observed_on:v('observed_on'),
        index_value:v('index_value'),reset_documented:v('reset_documented')==='true',evidence_ref:evidence};break;
      case 'fm-spec-form': endpoint='/api/fm/asset-specs';payload={portfolio_id:pid,asset_id:Number(v('asset_id')),manufacturer:v('manufacturer'),
        model:v('model'),serial_no:v('serial_no'),location:v('location'),installed_on:optional(v('installed_on')),
        warranty_until:optional(v('warranty_until')),criticality:v('criticality'),parent_asset_id:null,evidence_ref:evidence};break;
      case 'fm-terms-form':endpoint='/api/fm/contract-terms';payload={portfolio_id:pid,contract_id:Number(v('contract_id')),
        supplier_id:optional(v('supplier_id'))?Number(v('supplier_id')):null,recurring_chf:optional(v('recurring_chf')),
        billing_period:v('billing_period'),notice_days:optional(v('notice_days'))?Number(v('notice_days')):null,
        renewal_type:v('renewal_type'),sla_ref:v('sla_ref'),evidence_ref:evidence};break;
      case 'fm-evidence-form':{
        const file=(form.elements.namedItem('file') as HTMLInputElement).files?.[0];
        if(!file)throw new Error('Scegliere il file da allegare.');
        if(file.size<8)throw new Error('Il file scelto è vuoto o troppo piccolo per essere un documento: sceglierne un altro.');
        if(file.size>524288)throw new Error('Il file è troppo grande: al massimo 512 KiB.');
        const bytes=new Uint8Array(await file.arrayBuffer());
        const binary=Array.from(bytes,b=>String.fromCharCode(b)).join('');
        endpoint='/api/fm/evidence';payload={portfolio_id:pid,building_id:bid,kind:v('kind'),resource_id:Number(v('resource_id')),
          filename:file.name,media_type:file.type,base64:btoa(binary),evidence_ref:evidence};break;
      }
      case 'fm-invoice-form': {
        // Explicitly limited form: one line, one building, no VAT amount inferred. A second user must verify.
        endpoint='/api/documents';idempotent=true;
        const amount=v('gross_chf');const date=v('document_date');
        payload={portfolio_id:pid,document_type:'INVOICE',supplier:v('supplier'),document_ref:v('document_ref'),
          document_date:date,gross_chf:amount,evidence_ref:evidence,lines:[{line_no:1,cost_type:v('cost_type'),service_code:optional(v('service_code')),
          gross_chf:amount,period_start:`${c.year}-01-01`,period_end:`${c.year}-12-31`,
          allocations:[{building_id:bid,fiscal_year:c.year,allocated_chf:amount,allocation_method:'DIRECT_DOCUMENTED',evidence_ref:evidence}]}]};
        break;
      }
      case 'fm-verify-form':endpoint=`/api/documents/${Number(v('document_id'))}/verify`;idempotent=true;
        payload={portfolio_id:pid,verification_ref:v('verification_ref')};break;
      case 'fm-notice-form':endpoint='/api/fm/contract-notice';payload={portfolio_id:pid,contract_id:Number(v('contract_id')),contract_type:v('contract_type'),
        notice_months:optional(v('notice_months'))?Number(v('notice_months')):null,renewal_months:optional(v('renewal_months'))?Number(v('renewal_months')):null,
        termination_rule:v('termination_rule'),evidence_ref:evidence};break;
      case 'fm-approve-form':endpoint='/api/fm/budgets/approve';payload={portfolio_id:pid,budget_id:Number(v('budget_id')),evidence_ref:evidence};break;
      case 'fm-transition-form':endpoint='/api/fm/orders/transition';payload={portfolio_id:pid,order_id:Number(v('order_id')),
        new_status:v('new_status'),note:v('note'),evidence_ref:evidence,assignee:optional(v('assignee'))};break;
      default:throw new Error('Modulo non riconosciuto');
    }
    lockActions(true);
    const result=await send(endpoint,payload,idempotent);
    notice(doneMessage(form.id,result));
    if(form.id==='fm-order-form'&&result.id!==undefined)freshOrder=lastOrder=String(result.id);   // v0.4.19: chosen in the three forms, whatever was chosen before
    else if(form.id==='fm-transition-form'||form.id==='fm-time-form'||form.id==='fm-material-form'){const o=(form.elements.namedItem('order_id') as HTMLSelectElement).value;if(o)lastOrder=o;}
    form.reset();await refreshOperations();
  }catch(err){notice('Gestionale: '+String(err),'error');}
  finally{lockActions(!listsReady(ctx()));}
}
const itDay=(iso:string|null)=>{if(!iso)return '—';const [y,m,d]=iso.split('-');return `${d}.${m}.${y}`;};
/** v0.4.8 · every contract of the building with the last day to give notice; the ones that cannot be computed are listed apart. */
/** v0.4.14 · What was done, in words: no internal codes (DRAFT, ASSIGNED) and no "ID —". The number stays where another form still asks for it. */
const STATUS_WORDS:Record<string,string>={DRAFT:'in bozza',OPEN:'aperto',ASSIGNED:'assegnato',IN_PROGRESS:'in corso',DONE:'eseguito',CLOSED:'chiuso',CANCELLED:'annullato',
  APPROVED:'approvato',PENDING:'da verificare',VERIFIED:'verificata',ACTIVE:'attivo',SUSPENDED:'sospeso',WITHDRAWN:'ritirato'};
function doneMessage(form:string,r:{id?:number;contract_id?:number;asset_id?:number;status?:string;next_due_on?:string;index_value?:string}):string{
  const n=r.id??r.contract_id??r.asset_id;const num=n===undefined?'':` n. ${n}`;const st=r.status?(STATUS_WORDS[r.status]??r.status.toLowerCase()):'';
  switch(form){
    case 'fm-order-form':return `Intervento${num} creato in bozza.`;
    case 'fm-transition-form':return `Intervento${num}: ora è ${st||'aggiornato'}.`;
    case 'fm-time-form':return 'Ore di lavoro registrate sull\'intervento.';
    case 'fm-material-form':return 'Materiale registrato sull\'intervento.';
    case 'fm-plan-form':return `Piano periodico${num} registrato.`;
    case 'fm-plan-action-form':return `Piano periodico${num}: ${st||'aggiornato'}`+(r.next_due_on?`, prossima scadenza ${itDay(r.next_due_on)}.`:'.');
    case 'fm-supplier-form':return `Fornitore${num} registrato.`;
    case 'fm-budget-form':return `Budget${num} creato in bozza: serve l'approvazione di un secondo utente.`;
    case 'fm-approve-form':return `Budget${num} approvato.`;
    case 'fm-control-form':return `Controllo${num} registrato.`;
    case 'fm-contract-form':return `Contratto${num} registrato: ora indicare il tipo di rinnovo e il termine di disdetta.`;
    case 'fm-terms-form':return 'Condizioni del contratto salvate.';
    case 'fm-notice-form':return 'Termine di disdetta salvato.';
    case 'fm-meter-form':return `Contatore${num} registrato.`;
    case 'fm-index-form':return `Lettura registrata${r.index_value?`: ${r.index_value}`:''}.`;
    case 'fm-spec-form':return 'Scheda tecnica del componente salvata.';
    case 'fm-evidence-form':return `Allegato${num} salvato.`;
    case 'fm-invoice-form':return `Fattura${num} registrata: entra nei costi dopo la verifica di un secondo utente.`;
    case 'fm-verify-form':return `Fattura${num} verificata: ora è nei costi.`;
    default:return `Registrazione completata${num}.`;
  }
}
/** v0.4.12 · The readings of each meter, the newest first, with "Annulla" next to each; the form chooses the meter from a list. */
function renderReadings(data:MeterReadings){
  const root=el('fm-reading-list');root.replaceChildren();
  if(!data.meters.length)addText(root,'p','Nessun contatore registrato per questo edificio.').className='hint';
  for(const m of data.meters){
    const box=document.createElement('div');box.className='fm-order-row fm-meter';box.dataset.blocked=String(m.blocked);
    addText(box,'strong',`${m.meter_code} · ${VECTORS[m.vector]??m.vector} · ${m.unit}`);
    addText(box,'small',m.reading_total===0?'nessuna lettura':m.reading_total===1?'1 lettura':`${m.reading_total} letture`+(m.reading_total>m.readings.length?` (le ultime ${m.readings.length})`:''));
    if(m.blocked)addText(box,'p','Questo contatore ha una lettura con la data nel futuro: finché resta, le letture nuove vengono rifiutate. Annullarla qui sotto.').className='fm-reading-warn';
    for(const r of m.readings){
      const row=document.createElement('div');row.className='fm-reading';row.dataset.future=String(r.in_future);
      addText(row,'span',itDay(r.observed_on)).className='fm-reading-date';
      addText(row,'span',`${r.value} ${m.unit}`).className='fm-reading-value';
      addText(row,'small',[r.in_future?'data nel futuro':null,r.reset_documented?'azzeramento documentato':null,r.recorded_by,r.evidence_ref].filter(Boolean).join(' · '));
      if(data.can_edit){
        const b=document.createElement('button');b.type='button';b.textContent='Annulla';b.className='fm-reading-annul';
        b.setAttribute('aria-label',`Annulla la lettura del ${itDay(r.observed_on)} di ${m.meter_code}`);
        b.addEventListener('click',()=>askAnnul(m,r,b));row.append(b);
      }
      box.append(row);
    }
    if(m.annulled.length){
      const d=document.createElement('details');d.className='fm-reading-annulled';addText(d,'summary',m.annulled.length===1?'1 lettura annullata':`${m.annulled.length} letture annullate`);
      for(const a of m.annulled)addText(d,'p',`${itDay(a.observed_on)} · ${a.value} ${m.unit} · annullata da ${a.annulled_by} il ${itDay(a.annulled_at_utc.slice(0,10))}: «${a.reason}»`).className='hint';
      box.append(d);
    }
    root.append(box);
  }
  for(const combo of document.querySelectorAll<HTMLSelectElement>('#fm-workbench select[data-fm-meters]')){
    const current=combo.value;combo.replaceChildren(new Option(data.meters.length?'Scegliere il contatore':'Nessun contatore: registrarne uno qui sopra',''));
    for(const m of data.meters)combo.add(new Option(`${m.meter_code} · ${VECTORS[m.vector]??m.vector} · ${m.unit}`,String(m.id)));
    if(current&&[...combo.options].some(o=>o.value===current))combo.value=current;else if(data.meters.length===1)combo.value=String(data.meters[0].id);
  }
  const day=(el('fm-index-form') as HTMLFormElement).elements.namedItem('observed_on') as HTMLInputElement|null;
  if(day){day.max=data.as_of;if(!day.value)day.value=data.as_of;}
}
let annulling:{id:number;from:HTMLElement}|null=null;
function askAnnul(m:MeterBlock,r:MeterReading,from:HTMLElement){
  annulling={id:r.id,from};
  el('mr-sub').textContent=`${m.meter_code}: lettura del ${itDay(r.observed_on)}, ${r.value} ${m.unit}. Esce dalle letture e resta tra le annullate con il motivo; il giorno torna libero per registrare il valore giusto.`;
  (el('mr-reason') as HTMLInputElement).value='';el('mr-msg').textContent='';(el('mr-ok') as HTMLButtonElement).disabled=false;
  (el('mr-dialog') as HTMLDialogElement).showModal();(el('mr-reason') as HTMLInputElement).focus();
}
async function confirmAnnul(ev:Event){
  ev.preventDefault();const c=ctx();if(!annulling||!c.portfolio)return;
  if(!listsReady(c)){el('mr-msg').textContent='La scheda è passata a un altro edificio: chiudere e riprovare.';return;}
  const ok=el('mr-ok') as HTMLButtonElement;ok.disabled=true;
  try{
    await api('/api/fm/meter-indexes/annul',{method:'POST',headers:{'Idempotency-Key':crypto.randomUUID()+':swissfm-mr'},
      body:JSON.stringify({portfolio_id:c.portfolio,index_id:annulling.id,reason:(el('mr-reason') as HTMLInputElement).value.trim()})});
    (el('mr-dialog') as HTMLDialogElement).close();notice('Lettura annullata.');await refreshOperations();
  }catch(e){el('mr-msg').textContent=e instanceof Error?e.message:String(e);ok.disabled=false;}
}
function renderContracts(list:ContractList){
  const root=el('fm-contract-list');root.replaceChildren();
  const next=list.dated.find(k=>k.state==='TERMINABLE'||k.state==='DECIDE');
  el('fm-contract-summary').textContent=list.total===0?'Contratti e termini di disdetta: nessun contratto'
    :`Contratti e termini di disdetta: ${list.total}${next&&next.notice_by?` · prossimo termine ${itDay(next.notice_by)}`:''}${list.insufficient.length?` · ${list.insufficient.length} senza dati sufficienti`:''}`;
  const types=new Map(list.types.map(t=>[t.code,t.label]));
  const group=(title:string,items:Contract[],empty?:string)=>{
    if(!items.length&&!empty)return;
    addText(root,'h4',`${title} (${items.length})`);
    if(!items.length){addText(root,'p',empty!).className='hint';return;}
    for(const k of items){
      const row=document.createElement('div');row.className='fm-order-row fm-contract';row.dataset.state=k.state;
      const tone=k.state==='INSUFFICIENT'?'missing':k.state==='ENDED'?'ended':k.state==='TERMINATED'||(k.decision&&!k.alert)?'done':k.days_left===null?'ok':k.days_left<=7?'crit':k.days_left<=30?'warn':k.days_left<=90?'soon':'ok';
      row.dataset.tone=tone;
      addText(row,'strong',`${k.provider} · ${k.contract_ref}`);
      addText(row,'small',[k.contract_type?types.get(k.contract_type):null,k.service_name,`dal ${itDay(k.valid_from)}${k.valid_to?` al ${itDay(k.valid_to)}`:''}`,k.recurring_chf?`CHF ${k.recurring_chf}`:null].filter(Boolean).join(' · '));
      const line=addText(row,'p',k.sentence);line.className='fm-contract-line';
      if(k.state==='TERMINABLE'||k.state==='DECIDE'){
        const badge=addText(row,'span',k.days_left===0?'oggi':k.days_left===1?'manca 1 giorno':`mancano ${k.days_left} giorni`);badge.className='fm-contract-badge';
      }
      if(k.state==='TERMINATED'||k.state==='ENDS'){
        const badge=addText(row,'span',k.days_left===0?'termina oggi':k.days_left===1?'termina domani':`termina tra ${k.days_left} giorni`);badge.className='fm-contract-badge';
      }
      const decided=decisionSummary(k);
      if(decided&&k.decision){const d=addText(row,'p',`${decided} · ${decisionAuthor(k.decision)}`);d.className='fm-contract-decision';d.dataset.code=k.decision.code;}
      // v0.4.29: a late notice waiting for a second person, or confirmed; and the invoices dated after its term
      const lateLine=lateStatusText(k);
      if(lateLine){const p=addText(row,'p',lateLine);p.className='fm-contract-late';p.dataset.late=k.late_pending?'PENDING':'CONFIRMED';}
      const li=k.late_invoices;
      if(li&&li.count>0){
        const box=document.createElement('div');box.className='fm-contract-invoices';box.setAttribute('role','group');
        const head=addText(box,'p',li.sentence);head.className='fm-contract-invoices-head';head.id=`fm-late-inv-${k.id}`;box.setAttribute('aria-labelledby',head.id);
        const ul=document.createElement('ul');
        for(const d of li.items)addText(ul,'li',`${itDay(d.document_date)} · ${d.document_ref} · ${chf(Number(d.gross_chf),2)} · ${d.status==='VERIFIED'?'verificata':'da verificare'}`);
        if(li.truncated)addText(ul,'li',`… e altre ${li.count-li.items.length}`);
        box.append(ul);row.append(box);
      }
      const renewed=renewedText(k,list.as_of);if(renewed)addText(row,'p',renewed).className='hint fm-contract-renewed';
      if(k.caveat)addText(row,'p',k.caveat).className='hint';
      if(list.can_edit){const acts=decisionActions(k);if(acts.childElementCount)row.append(acts);}
      if(list.can_edit&&k.state!=='ENDED'){
        const use=document.createElement('button');use.type='button';use.textContent=k.state==='INSUFFICIENT'?'Completa i dati':'Modifica il termine';
        use.addEventListener('click',()=>{
          const form=el('fm-notice-form') as HTMLFormElement;const set=(name:string,value:string)=>{const f=form.elements.namedItem(name) as HTMLInputElement|HTMLSelectElement|null;if(f)f.value=value;};
          set('contract_id',String(k.id));set('contract_type',k.contract_type??'SERVICE');set('notice_months',k.notice_months===null?'':String(k.notice_months));
          set('renewal_months',k.renewal_months===null?'':String(k.renewal_months));set('termination_rule',k.termination_rule??'TERM_END');
          form.scrollIntoView({block:'center'});(form.elements.namedItem('notice_months') as HTMLInputElement).focus();
          if(k.renewal_type==='UNKNOWN')notice('Per questo contratto manca anche il tipo di rinnovo: si imposta in «Condizioni economiche di un contratto esistente».');
        });
        row.append(use);
      }
      root.append(row);
    }
  };
  if(list.total===0){addText(root,'p','Nessun contratto registrato per questo edificio.').className='hint';}
  group('Con una data',list.dated);
  group('Senza dati sufficienti: nessun termine calcolato',list.insufficient);
  group('Terminati',list.ended); // v0.4.19: the same word as the schedule
  if(list.total>0)addText(root,'p',list.notice).className='hint';
  // the forms choose a contract from this list instead of asking for its number
  const all=[...list.dated,...list.insufficient,...list.ended];
  for(const combo of document.querySelectorAll<HTMLSelectElement>('#fm-workbench select[data-fm-contracts]')){
    const current=combo.value;combo.replaceChildren(new Option(all.length?'Scegliere il contratto':'Nessun contratto: registrarne uno qui sotto',''));
    for(const k of all)combo.add(new Option(`${k.provider} · ${k.contract_ref}${k.service_name?` · ${k.service_name}`:''}`,String(k.id)));
    if([...combo.options].some(o=>o.value===current))combo.value=current;
  }
}
function renderOrders(data:WorkData){
  const root=el('fm-orders');root.replaceChildren();
  const status=addText(root,'p',`Ordini di lavoro: ${data.order_total} · pagina ${data.page}${data.has_more?' · altri disponibili':''}`);
  status.className='hint';
  for(const order of data.orders){
    const row=document.createElement('div');row.className='fm-order-row';
    // v0.4.19 · the same words as the lists: no internal codes, dates as dd.mm.yyyy
    addText(row,'strong',`n. ${order.id} · ${order.title}`);
    addText(row,'small',`priorità ${PRIORITY[order.priority]??order.priority.toLowerCase()} · ${ORDER_STATUS[order.status]??order.status.toLowerCase()} · ${order.due_on?'scade il '+itDay(order.due_on):'senza scadenza'}${order.assignee?' · '+order.assignee:''} · ${order.recorded_minutes} min · ${order.materials_recorded===1?'1 materiale':order.materials_recorded+' materiali'}`);
    if(isOpenOrder({id:order.id,title:order.title,status:order.status,due_on:order.due_on,plan_id:null})){
      const use=document.createElement('button');use.type='button';use.textContent='Gestisci stato';
      use.addEventListener('click',()=>{choose((el('fm-transition-form') as HTMLFormElement).elements.namedItem('order_id') as HTMLSelectElement,String(order.id));
        (el('fm-transition-details') as HTMLDetailsElement).open=true;});
      row.append(use);
    }
    root.append(row);
  }
  const pagination=document.createElement('div');pagination.className='fm-page';
  const prev=document.createElement('button');prev.textContent='Precedenti';prev.type='button';prev.disabled=page<=1;
  const next=document.createElement('button');next.textContent='Successivi';next.type='button';next.disabled=!data.has_more;
  prev.onclick=()=>{--page;void refreshOperations();};next.onclick=()=>{++page;void refreshOperations();};pagination.append(prev,next);root.append(pagination);
}
async function loadServices(){
  if(servicesLoaded)return;
  try{
    const codes=await api<Array<{code:string;name:string}>>('/api/fm/service-codes');
    for(const combo of document.querySelectorAll<HTMLSelectElement>('#fm-workbench select[data-fm-services]')){
      const current=combo.value;const blank=combo.options[0];combo.replaceChildren(blank);
      for(const svc of codes)combo.add(new Option(`${svc.code} · ${svc.name}`,svc.code));
      combo.value=current;
    }
    servicesLoaded=true;
  }catch{/* Login not yet established or catalog temporarily unavailable. Retry on next refresh. */}
}
/* ---------- v0.4.16: lists to choose from in place of numbers typed by hand ---------- */
let choices:Choices|null=null,lastOrder:string|null=null;
/** v0.4.19 · the intervention just created: chosen in the step, hours and material forms at the next fill, over the choice made before. */
let freshOrder:string|null=null;
/** v0.4.19 · portfolio and building the lists on screen belong to; null while they are loading. */
let listsFor:{portfolio:number;building:number}|null=null;
let listsFailed=false;   // v0.4.19: the lists did not arrive (server error): said as it is, not as "still loading"
const listsReady=(c:Context)=>listsFor!==null&&listsFor.portfolio===c.portfolio&&listsFor.building===c.building&&c.management;
const PRIORITY:Record<string,string>={LOW:'bassa',NORMAL:'normale',HIGH:'alta',URGENT:'urgente'};
const RESOURCE_WORDS:Record<string,string>={work_order:'intervento',asset:'componente',contract:'contratto',control:'controllo',invoice:'fattura'};
/** v0.4.19 · a choice made by a button has the same effect as one made by hand. */
function choose(combo:HTMLSelectElement|null,v:string){if(!combo)return;combo.value=v;combo.dispatchEvent(new Event('change',{bubbles:true}));}
function fillChoice(combo:HTMLSelectElement){
  if(!choices)return;
  const kind=combo.dataset.fmChoice as ChoiceKind;const form=combo.form;
  const extra=kind==='orders-closed'?(form?.elements.namedItem('plan_id') as HTMLSelectElement|null)?.value??''
    :kind==='resource'?(form?.elements.namedItem('kind') as HTMLSelectElement|null)?.value??'':null;
  const list=options(choices,kind,extra);const current=combo.value;
  combo.replaceChildren(new Option(placeholder(kind,list.length,combo.required,extra,choices),''));
  for(const o of list){const opt=new Option(o.label,o.value);opt.disabled=!!o.disabled;combo.add(opt);}
  combo.value=pick(kind,list.filter(o=>!o.disabled).map(o=>o.value),current,combo.required,freshOrder,lastOrder);   // v0.4.19
}
function fillChoices(){
  for(const combo of document.querySelectorAll<HTMLSelectElement>('#fm-workbench select[data-fm-choice]'))fillChoice(combo);
  freshOrder=null;syncPlanAction();
  const note=el('fm-choice-note');const text=choices?truncatedNote(choices):'';note.textContent=text;note.hidden=!text;
}
/** The closed intervention is asked only to move a plan forward, and it must be one of the plan chosen. */
function syncPlanAction(){
  const form=el('fm-plan-action-form') as HTMLFormElement;
  const order=form.elements.namedItem('work_order_id') as HTMLSelectElement,action=form.elements.namedItem('action') as HTMLSelectElement;
  const advance=action.value==='ADVANCE';order.disabled=!advance;order.required=advance;if(!advance)order.value='';
}
function initChoices(){
  const planForm=el('fm-plan-action-form') as HTMLFormElement;
  (planForm.elements.namedItem('plan_id') as HTMLSelectElement).addEventListener('change',()=>{fillChoice(planForm.elements.namedItem('work_order_id') as HTMLSelectElement);syncPlanAction();});
  (planForm.elements.namedItem('action') as HTMLSelectElement).addEventListener('change',syncPlanAction);
  planForm.addEventListener('reset',()=>window.setTimeout(()=>{fillChoice(planForm.elements.namedItem('work_order_id') as HTMLSelectElement);syncPlanAction();},0));
  const evidence=el('fm-evidence-form') as HTMLFormElement;
  // v0.4.19 · another kind of thing: the number chosen meant something else, so the choice starts again
  (evidence.elements.namedItem('kind') as HTMLSelectElement).addEventListener('change',()=>{const r=evidence.elements.namedItem('resource_id') as HTMLSelectElement;r.value='';fillChoice(r);});
  // v0.4.19 · an intervention of a plan is due on the plan's date: choosing the plan proposes it (and the title, when empty)
  const orderForm=el('fm-order-form') as HTMLFormElement;
  (orderForm.elements.namedItem('plan_id') as HTMLSelectElement).addEventListener('change',ev=>{
    const plan=choices?.plans.find(p=>String(p.id)===(ev.currentTarget as HTMLSelectElement).value);if(!plan)return;
    const title=orderForm.elements.namedItem('title') as HTMLInputElement,due=orderForm.elements.namedItem('due_on') as HTMLInputElement;
    if(!title.value.trim())title.value=plan.title;due.value=plan.next_due_on;
  });
}
export async function refreshOperations(){
  const c=ctx(),current=++sequence;
  if(!c.portfolio||!c.building||!c.management){el('fm-workbench').hidden=true;return;}
  el('fm-workbench').hidden=false;
  if(!listsReady(c))lockActions(true);   // v0.4.19: nothing is sent until the lists of this building are here
  await loadServices();
  try{
    const [queue,data,contracts,readings,lists]=await Promise.all([
      api<QueueData>(`/api/fm/${c.portfolio}/queue`),
      api<WorkData>(`/api/fm/${c.portfolio}/building/${c.building}?year=${c.year}&page=${page}`),
      api<ContractList>(`/api/fm/${c.portfolio}/contracts?building=${c.building}`),
      api<MeterReadings>(`/api/fm/${c.portfolio}/meter-readings?building=${c.building}`),
      api<Choices>(`/api/fm/${c.portfolio}/choices?building=${c.building}`)
    ]);
    const now=ctx();if(current!==sequence||now.portfolio!==c.portfolio||now.building!==c.building||now.year!==c.year||!now.management)return;
    el('fm-queue').textContent=`Ordini aperti: ${queue.work_orders_open} · arretrati: ${queue.work_orders_overdue} · piani in scadenza: ${queue.maintenance_plans_due} · contratti con un termine entro 90 giorni: ${queue.contract_terms_90d} · budget da approvare: ${queue.budgets_awaiting_approval}`;
    renderOrders(data);renderContracts(contracts);renderReadings(readings);choices=lists;fillChoices();
    listsFor={portfolio:c.portfolio,building:c.building};listsFailed=false;lockActions(c.role==='ANALYST');
    const plans=el('fm-plan-list');plans.replaceChildren();
    if(data.plans.length){addText(plans,'h4',`Piani periodici (${data.plans.length} mostrati)`);}
    // v0.4.19 · same order as the lists: active plans first, then by next due date; same words, no codes
    const ranked=[...data.plans].sort((a,b)=>Number(a.status!=='ACTIVE')-Number(b.status!=='ACTIVE')||a.next_due_on.localeCompare(b.next_due_on)||a.id-b.id);
    for(const plan of ranked){
      const div=document.createElement('div');div.className='fm-order-row';
      addText(div,'strong',`n. ${plan.id} · ${plan.title}`);
      addText(div,'small',plan.status==='ACTIVE'?`attivo · prossima scadenza ${itDay(plan.next_due_on)}`:(PLAN_STATUS[plan.status]??plan.status.toLowerCase()));
      const btn=document.createElement('button');btn.type='button';btn.textContent='Gestisci piano';
      btn.onclick=()=>{choose((el('fm-plan-action-form') as HTMLFormElement).elements.namedItem('plan_id') as HTMLSelectElement,String(plan.id));
        (el('fm-plan-action-details') as HTMLDetailsElement).open=true;};div.append(btn);
      if(plan.status==='ACTIVE'){   // a new intervention only on an active plan, as the server checks
        const create=document.createElement('button');create.type='button';create.textContent='Crea ordine del piano';
        create.onclick=()=>{const form=el('fm-order-form') as HTMLFormElement;
          choose(form.elements.namedItem('plan_id') as HTMLSelectElement,String(plan.id));
          (form.elements.namedItem('title') as HTMLInputElement).value=plan.title;(form.elements.namedItem('due_on') as HTMLInputElement).value=plan.next_due_on;
          (el('fm-order-details') as HTMLDetailsElement).open=true;};div.append(create);
      }
      plans.append(div);
    }
    const docs=el('fm-evidence-list');docs.replaceChildren();
    for(const item of data.evidences){
      const row=document.createElement('div');row.className='fm-order-row';
      const link=document.createElement('a');link.href=`/api/fm/${c.portfolio}/evidence/${item.id}`;
      link.textContent=`${item.filename} · ${RESOURCE_WORDS[item.resource_kind]??item.resource_kind} · ${item.byte_length} byte`;
      link.setAttribute('download',item.filename);link.rel='noopener';row.append(link);
      const checksum=addText(row,'small',`SHA-256 ${item.sha256.slice(0,16)}…`);checksum.title=item.sha256;
      docs.append(row);
    }
    el('fm-budget-state').textContent=data.budgets.length?data.budgets.map(x=>`n. ${x.id} ${x.cost_type==='CAPEX'?'investimento':'esercizio'} ${chf(fromRappen(x.amount_rappen),2)} — ${STATUS_WORDS[x.status]??x.status.toLowerCase()}`).join(' · '):'Nessun budget registrato per l’anno selezionato.';
  }catch(err){if(current===sequence){el('fm-queue').textContent='Dati operativi non disponibili: '+String(err);
    if(!listsReady(ctx())){listsFailed=true;
      for(const combo of document.querySelectorAll<HTMLSelectElement>('#fm-workbench select[data-fm-choice],#fm-workbench select[data-fm-meters],#fm-workbench select[data-fm-contracts]'))
        if(combo.options.length===1&&combo.options[0].text==='Caricamento…')combo.options[0].text='Elenco non caricato: premere «Aggiorna»';}}}
}
/** Forget the building on screen. v0.4.19: the lists and the rows with buttons are emptied at once and nothing can be sent until
 *  refreshOperations brings the data of the new building; `keepOpen` leaves the workbench visible while that happens. */
export function resetOperations(keepOpen=false){
  ++sequence;page=1;choices=null;lastOrder=null;freshOrder=null;listsFor=null;listsFailed=false;
  if(!keepOpen)el('fm-workbench').hidden=true;
  lockActions(true);
  for(const id of ['fm-orders','fm-plan-list','fm-reading-list','fm-evidence-list','fm-contract-list'])el(id).replaceChildren();
  for(const combo of document.querySelectorAll<HTMLSelectElement>('#fm-workbench select[data-fm-choice],#fm-workbench select[data-fm-meters],#fm-workbench select[data-fm-contracts]'))
    combo.replaceChildren(new Option('Caricamento…',''));
  el('fm-queue').textContent='Caricamento dei dati dell’edificio…';
}
export function initOperations(work:Caller,context:()=>Context,notification:(s:string)=>void){
  api=work;ctx=context;notice=notification;
  el('mr-form').addEventListener('submit',ev=>void confirmAnnul(ev));
  el('mr-cancel').addEventListener('click',()=>(el('mr-dialog') as HTMLDialogElement).close());
  el('mr-dialog').addEventListener('close',()=>{annulling?.from.focus();annulling=null;});
  for(const form of document.querySelectorAll<HTMLFormElement>('#fm-workbench form'))form.addEventListener('submit',ev=>void postForm(ev));
  el('fm-ops-refresh').addEventListener('click',()=>void refreshOperations());
  initChoices();
}
