/** "Costi" page of the workspace (v0.3.15): approved budget next to confirmed spend, per building, per service,
 *  per month, with the invoice list and its CSV. DOM API only (CSP). Every figure comes from /costs/board. */
import {BUDGET_STATUS,INVOICE_LABEL,INVOICE_TONE,MONTH_BOX,STATE_LABEL,STATE_TONE,basisHint,budgetBar,budgetTitle,costState,elapsedShare,excludedSentence,countStates,dateLabel,filterInvoices,budgetCounts,filterBudgets,type BudgetFilter,invoicesCsv,
  monthChart,scopeBoard,totalsSentence,type CostBoard,type CostBudget,type InvoiceState} from './costs-model';
import {chf,chfFit,plural,swissInt,swissMax} from './ui-format';
import {invoiceActions} from './invoice-ui';
import {keepRows,mapScope,markRow,reportTally} from './page-map';
import {mapLink} from './map-link';
import {chartTable,nameScroller} from './a11y-ui';
import {monthRows} from './a11y-model';

export type CostsHooks={
  request:<T>(path:string,init?:RequestInit)=>Promise<T>;
  post:<T>(url:string,body:unknown)=>Promise<T>;
  portfolio:()=>number|null;building:()=>number|null;year:()=>number;
  chooseBuilding:(id:number|null)=>void;
  canAct:()=>boolean;evidence:()=>string;notice:(message:string,kind?:'error')=>void;
  fail:(error:unknown)=>void;errorText:(error:unknown)=>string;
  /** v0.4.19: a filter changed: the address is written again, so that a reload (F5) keeps it. */
  viewChanged?:()=>void;
  /** Opens one form of the building drawer on the map (the invoice form lives there). */
  openPanel:(building:number,anchor:string)=>void;
  /** v0.4.6: opens the invoice window above this page; the building is the one selected, if any. */
  newInvoice:(building:number|null)=>void;
  /** Opens the Stato e investimenti page, where the investment plan lives. */
  openState:()=>void;
  /** Closes the workspace and opens this building on the map. */
  showOnMap:(building:number)=>void;
};
let h:CostsHooks|null=null;let board:CostBoard|null=null;let seq=0;
let filter:InvoiceState|'ALL'='ALL';let query='';let shown=25;let approving:CostBudget|null=null;let withdrawing:CostBudget|null=null;

const SVG='http://www.w3.org/2000/svg';
const $=<T extends HTMLElement>(id:string)=>document.getElementById(id) as T;
function el<K extends keyof HTMLElementTagNameMap>(tag:K,cls='',text?:string):HTMLElementTagNameMap[K]{
  const n=document.createElement(tag);if(cls)n.className=cls;if(text!==undefined)n.textContent=text;return n;
}
function svg(tag:string,attrs:Record<string,string|number>,cls='',text?:string){
  const n=document.createElementNS(SVG,tag);for(const [k,v] of Object.entries(attrs))n.setAttribute(k,String(v));
  if(cls)n.setAttribute('class',cls);if(text!==undefined)n.textContent=text;return n;
}
function badge(text:string,tone:string){const b=el('span','mt-badge en-badge',text);b.dataset.tone=tone;return b;}
/** Bar parts are sized through CSSOM (allowed by the CSP), never through inline style attributes. */
function bar(spent:number,pending:number,budget:number|null,label:string,scale?:number){
  // Without a budget there is nothing to fill: the bar is drawn against the largest building, in a muted tone.
  const g=budget===null&&scale?{spent:Math.round(spent/scale*1000)/10,pending:Math.round(pending/scale*1000)/10,marker:null,over:false}:budgetBar(spent,pending,budget);const box=el('div','co-bar');box.setAttribute('role','img');box.setAttribute('aria-label',label);
  const s=el('span','co-bar-spent');s.style.width=`${g.spent}%`;if(g.over)s.dataset.over='true';
  if(budget===null)box.dataset.muted='true';
  const p=el('span','co-bar-pending');p.style.width=`${g.pending}%`;box.append(s,p);
  if(g.marker!==null&&g.marker<100){const m=el('span','co-bar-marker');m.style.left=`${g.marker}%`;box.append(m);}
  return box;
}
let budgetFilter:BudgetFilter='ALL',budgetsShown=25;
export function resetCosts(){board=null;++seq;filter='ALL';query='';shown=25;budgetFilter='ALL';budgetsShown=25;}
/** v0.4.15: arriving from "Da approvare" the budgets show the ones that wait. */
export function showDraftBudgets(){budgetFilter='DRAFT';budgetsShown=25;}
export function snapshotCosts(){return {invoiceFilter:filter==='ALL'?'all':filter.toLowerCase(),invoicePage:1,invoiceSelected:null as number|null,budgetFilter:budgetFilter.toLowerCase()};}
export function applyCostsSnapshot(s:{invoiceFilter?:string;budgetFilter?:string}){if(s.invoiceFilter){const f=s.invoiceFilter.toUpperCase();filter=(f==='CONFIRMED'||f==='PENDING'||f==='REJECTED'?f:'ALL') as typeof filter;}
  // v0.4.19: the budget filter is in the address too («bflt»): a reload no longer brings back «Tutti»
  if(s.budgetFilter){const f=s.budgetFilter.toUpperCase();budgetFilter=(f==='DRAFT'||f==='APPROVED'||f==='WITHDRAWN'?f:'ALL') as BudgetFilter;}}
/** v0.4.19: chips are drawn again on every change; the keyboard focus goes back to the chip chosen instead of the page. */
function focusChip(selector:string){if(document.activeElement&&document.activeElement!==document.body&&document.activeElement.isConnected)return;document.querySelector<HTMLElement>(selector)?.focus();}

/** v0.4.20: the map moved or the switch «Solo edifici nella mappa» changed: draw the page again from what it has. */
export function redrawCostsForMap(){if(board)render();}
export async function loadCosts(){
  if(!h)return;const pid=h.portfolio();const empty=$('co-empty'),body=$('co-body');
  if(pid===null){empty.hidden=true;body.hidden=true;return;}
  const my=++seq;
  if(!board||board.portfolio_id!==pid||board.year!==h.year()){body.hidden=true;empty.hidden=false;
    empty.replaceChildren(...[0,1,2,0].map(w=>{const d=el('div','mt-skel');d.dataset.w=String(w);return d;}));}
  try{
    const data=await h.request<CostBoard>(`/api/fm/${pid}/costs/board?year=${h.year()}`);
    if(my!==seq)return;board=data;render();
  }catch(e){
    if(my!==seq)return;board=null;body.hidden=true;empty.hidden=false;
    const retry=el('button','mt-btn','Riprova');retry.type='button';retry.addEventListener('click',()=>void loadCosts());
    empty.replaceChildren(el('h2','en-empty-title','Costi non disponibili'),el('p','mt-muted',h.errorText(e)),retry);h.fail(e);
  }
}
function render(){
  if(!h||!board)return;
  $('co-empty').hidden=true;$('co-body').hidden=false;
  const selected=board.buildings.some(b=>b.id===h!.building())?h.building():null;
  const scope=scopeBoard(board,selected);
  const limited=mapScope()!==null;
  $('co-sub').textContent=`Esercizio ${board.year} · costi di esercizio · ${scope.name??plural(board.buildings.length,'edificio','edifici')}`+(limited?' · gli importi in alto, per prestazione e per mese riguardano tutto il portafoglio':'');
  $<HTMLButtonElement>('co-map').hidden=!(board.buildings.some(b=>b.id===h!.building()));
  $<HTMLButtonElement>('co-new').hidden=!h.canAct();$<HTMLButtonElement>('co-ledger').hidden=!h.canAct();
  renderHero(scope.totals,scope.name);renderBuildings(selected);renderServices(scope.services);renderMonths(scope.months);
  renderInvoices(selected);renderBudgets(selected);
  $('co-note').textContent=[board.note,excludedSentence(board.excluded),board.invoices_truncated?'Elenco fatture limitato alle 5000 righe più recenti.':''].filter(Boolean).join(' ');
  // Investments are compared with their own plan, on the Stato page: one click from here.
  $<HTMLButtonElement>('co-to-plan').hidden=!(board.excluded??[]).some(x=>x.cost_type==='CAPEX'&&x.rows>0);
}
function renderHero(t:ReturnType<typeof scopeBoard>['totals'],name:string|null){
  const hero=$('co-hero');hero.dataset.tone=STATE_TONE[t.state];hero.replaceChildren();
  const main=el('div','co-hero-main');
  main.append(el('span','co-eyebrow',name?`Speso · ${name}`:'Speso nel portafoglio'));
  const big=el('div','co-big');big.append(el('strong','',chfFit(t.spent_chf)));
  if(t.budget_chf!==null)big.append(el('span','',`su ${chfFit(t.budget_chf)}`));
  main.append(big,bar(t.spent_chf,t.pending_chf,t.budget_chf,`Speso ${chfFit(t.spent_chf)}, in attesa ${chfFit(t.pending_chf)}, budget ${chfFit(t.budget_chf)}`),
    el('p','co-sentence',totalsSentence(t)));
  const gone=elapsedShare(board!);
  if(gone!==null&&t.budget_chf!==null)main.append(el('p','co-elapsed',`Anno trascorso a oggi: ${swissMax(gone,1)}%.`));
  const kpis=el('div','co-kpis');
  const kpi=(label:string,value:string,note:string,tone='')=>{const d=el('div','co-kpi');if(tone)d.dataset.tone=tone;
    d.append(el('span','en-kpi-label',label),el('strong','',value),el('span','en-kpi-note',note));kpis.append(d);};
  kpi('Budget approvato',chfFit(t.budget_chf),t.budget_draft_chf>0?`+ ${chfFit(t.budget_draft_chf)} in bozza`:t.budget_chf===null?'nessuno':'esercizio in corso');
  kpi('Speso confermato',chfFit(t.spent_chf),t.used_percent!==null?`${swissMax(t.used_percent,1)}% del budget`:'fatture verificate',STATE_TONE[t.state]);
  kpi('In attesa di verifica',chfFit(t.pending_chf),t.pending_chf>0?'non ancora nel conto':'niente in sospeso',t.pending_chf>0?'warn':'');
  kpi('Residuo',chfFit(t.remaining_chf),t.remaining_chf===null?'serve un budget':t.remaining_chf<0?'oltre il budget':'ancora disponibile',t.remaining_chf!==null&&t.remaining_chf<0?'crit':'');
  hero.append(main,kpis);
}
function renderBuildings(selected:number|null){
  const list=$('co-buildings');list.replaceChildren();
  const order={OVER:0,NEAR:1,OK:2,NOBUDGET:3};
  const scale=Math.max(...board!.buildings.map(b=>Math.max(b.budget_chf??0,b.spent_chf+b.pending_chf)),1);
  const kept=keepRows(board!.buildings,b=>b.id,mapScope());reportTally(kept.tally); // v0.4.20: only the buildings inside the map, when asked
  for(const b of [...kept.rows].sort((x,y)=>order[x.state]-order[y.state]||y.spent_chf-x.spent_chf)){
    const row=el('button','co-row');row.type='button';markRow(row,b.id);row.setAttribute('aria-pressed',String(b.id===selected));
    const head=el('span','co-row-head');const name=el('span','co-row-name');name.append(el('strong','',b.name),el('span','',b.municipality));
    head.append(name,badge(STATE_LABEL[b.state],STATE_TONE[b.state]));
    const foot=el('span','co-row-foot');
    foot.append(el('span','',b.budget_chf===null?`${chfFit(b.spent_chf)} spesi`:`${chfFit(b.spent_chf)} di ${chfFit(b.budget_chf)}`),
      el('span','',b.remaining_chf===null?(b.budget_draft_chf>0?`budget in bozza ${chfFit(b.budget_draft_chf)}`:'nessun budget')
        :b.remaining_chf<0?`${chfFit(-b.remaining_chf)} oltre`:`restano ${chfFit(b.remaining_chf)}`));
    const hint=basisHint(b.budget_basis);if(hint)foot.firstElementChild!.textContent+=` · ${hint}`;
    row.append(head,bar(b.spent_chf,b.pending_chf,b.budget_chf,`${b.name}: speso ${chfFit(b.spent_chf)}, budget ${chfFit(b.budget_chf)}`,scale),foot);
    row.addEventListener('click',()=>h?.chooseBuilding(b.id===selected?null:b.id));list.append(row);
  }
  if(!kept.rows.length)list.append(el('p','mt-muted',board!.buildings.length?'Nessun edificio visibile sulla mappa.':'Nessun edificio in questo esercizio.'));
  $('co-buildings-hint').textContent=selected===null?'Tocca un edificio per vedere solo i suoi costi.':'Tocca di nuovo l’edificio per tornare al portafoglio.';
}
function renderServices(services:ReturnType<typeof scopeBoard>['services']){
  const list=$('co-services');list.replaceChildren();
  const top=Math.max(...services.map(s=>Math.max(s.spent_chf+s.pending_chf,s.budget_chf??0)),1);
  for(const s of services.filter(x=>x.spent_chf+x.pending_chf>0||x.budget_chf!==null).slice(0,8)){
    const li=el('li','co-service');const head=el('div','co-service-head');
    head.append(el('span','',s.name||'Senza prestazione'),el('strong','',chfFit(s.spent_chf)));
    const track=el('div','co-bar co-bar-thin');const sp=el('span','co-bar-spent');sp.style.width=`${Math.round(s.spent_chf/top*1000)/10}%`;
    if(s.budget_chf!==null&&s.spent_chf>s.budget_chf)sp.dataset.over='true';
    const pe=el('span','co-bar-pending');pe.style.width=`${Math.round(s.pending_chf/top*1000)/10}%`;track.append(sp,pe);
    if(s.budget_chf!==null){const m=el('span','co-bar-marker');m.style.left=`${Math.min(100,Math.round(s.budget_chf/top*1000)/10)}%`;track.append(m);}
    li.append(head,track);
    const bits=[s.pending_chf>0?`${chfFit(s.pending_chf)} da verificare`:'',s.budget_chf!==null?`budget ${chfFit(s.budget_chf)} · ${STATE_LABEL[costState(s.budget_chf,s.spent_chf,elapsedShare(board!))].toLowerCase()}`:''].filter(Boolean);
    if(bits.length)li.append(el('span','co-service-note',bits.join(' · ')));
    list.append(li);
  }
  if(!list.childElementCount)list.append(el('li','mt-muted','Nessuna fattura in questo esercizio.'));
}
function renderMonths(values:number[]){
  const host=$('co-months');host.replaceChildren();const c=monthChart(values,board!.year,board!.as_of);const B=MONTH_BOX;
  const root=svg('svg',{viewBox:'0 0 580 196',role:'img','aria-label':`Speso confermato per mese nel ${board!.year}`},'en-svg');
  c.ticks.forEach((t,i)=>{const y=B.y0-(B.y0-B.y1)*i/2;
    root.append(svg('line',{x1:B.x0,y1:y,x2:B.x1,y2:y},i===0?'en-axis':'en-grid-line'),svg('text',{x:B.x0-8,y:y+4,'text-anchor':'end'},'en-tick',t>=1000?`${Math.round(t/100)/10}k`:String(t)));});
  for(const b of c.bars){
    const cx=b.x+b.width/2;
    if(b.future)root.append(svg('rect',{x:b.x,y:B.y0-6,width:b.width,height:6,rx:2},'co-month-future'));
    else root.append(svg('rect',{x:b.x,y:b.value>0?b.y:B.y0-1,width:b.width,height:Math.max(b.height,1),rx:3},b.current?'en-bar en-bar-partial':'en-bar'));
    if(c.top&&b===c.top&&b.value>0){const edge=cx>B.x1-34;root.append(svg('text',{x:edge?B.x1:cx,y:b.y-6,'text-anchor':edge?'end':'middle'},'en-bar-value',chfFit(b.value).replace('CHF ','')));}
    root.append(svg('text',{x:cx,y:B.y0+16,'text-anchor':'middle'},b.current?'en-tick en-tick-strong':'en-tick',b.label));
  }
  host.append(root);
  nameScroller(host,`Speso confermato per mese nel ${board!.year}`);
  host.append(chartTable(`Speso confermato per mese nel ${board!.year}`,['Mese','Speso confermato'],monthRows(values,board!.year,board!.as_of)));
}
/** v0.4.20: the invoices of the buildings inside the map when the page is limited to it; all of them otherwise. */
function scopedInvoices(){return board?keepRows(board.invoices,i=>i.building_id,mapScope()).rows:[];}
function scopedBudgets(){return board?keepRows(board.budgets,g=>g.building_id,mapScope()).rows:[];}
function renderInvoices(selected:number|null){
  if(!board)return;
  const inv=scopedInvoices();
  const counts=countStates(inv,selected);const chips=$('co-chips');chips.replaceChildren();
  for(const [key,label] of [['ALL','Tutte'],['CONFIRMED','Confermate'],['PENDING','Da verificare'],['REJECTED','Respinte']] as Array<[InvoiceState|'ALL',string]>){
    if(key==='REJECTED'&&!counts.REJECTED)continue;
    const b=el('button','mt-chip');b.type='button';b.setAttribute('aria-pressed',String(filter===key));b.dataset.coInvoice=key;b.append(el('span','',label),el('span','mt-chip-count',swissInt(counts[key])));
    b.addEventListener('click',()=>{filter=key;shown=25;renderInvoices(selected);focusChip(`#co-chips [data-co-invoice="${key}"]`);h?.viewChanged?.();});chips.append(b);
  }
  const rows=filterInvoices(inv,{building:selected,state:filter,query});
  const body=$('co-invoices');body.replaceChildren();
  for(const i of rows.slice(0,shown)){
    const tr=el('tr');markRow(tr,i.building_id);
    const who=el('td','co-cell-main');who.append(el('strong','',i.supplier),el('span','',`${i.document_ref}${i.document_type==='CREDIT_NOTE'?' · nota di credito':''}`));
    const amount=el('td','co-cell-amount',chf(i.amount_chf,2));
    const st=el('td','co-cell-state');st.append(badge(INVOICE_LABEL[i.state],INVOICE_TONE[i.state]));
    if(i.state==='PENDING')st.append(invoiceActions({id:i.document_id,label:`Fattura ${i.document_ref} di ${i.supplier}`,created_by_you:i.created_by_you===true}));
    tr.append(el('td','co-cell-date',dateLabel(i.document_date)),who,el('td','co-cell-building',i.building),el('td','co-cell-service',i.service_name??'—'),amount,st);body.append(tr);
  }
  $('co-invoices-empty').hidden=rows.length>0;
  $('co-invoices-empty').textContent=inv.length?'Nessuna fattura con questi filtri.':board.invoices.length?'Nessuna fattura negli edifici visibili sulla mappa.':'Nessuna fattura registrata per questo esercizio.';
  const more=$<HTMLButtonElement>('co-more');more.hidden=rows.length<=shown;more.textContent=`Mostra altre ${Math.min(50,rows.length-shown)} (${swissInt(rows.length-shown)} rimanenti)`;
  const sum=rows.reduce((a,i)=>a+Math.round(i.amount_chf*100),0)/100;
  $('co-invoices-count').textContent=rows.length===1?`1 riga · ${chf(sum,2)}`:`${swissInt(rows.length)} righe · ${chf(sum,2)}`;
  $<HTMLButtonElement>('co-export').disabled=rows.length===0;
}
function renderBudgets(selected:number|null){
  const list=$('co-budgets');list.replaceChildren();
  // v0.4.15: a filter by state and 25 lines at a time (897 budgets made a page 63'000 px tall)
  const budgets=scopedBudgets();
  const counts=budgetCounts(budgets,selected);const chips=$('co-budget-chips');chips.replaceChildren();
  if(budgetFilter!=='ALL'&&!counts[budgetFilter])budgetFilter='ALL';
  if(counts.ALL>8)for(const [key,label] of [['ALL','Tutti'],['DRAFT','Da approvare'],['APPROVED','Approvati'],['WITHDRAWN','Ritirati']] as Array<[BudgetFilter,string]>){
    if(key!=='ALL'&&!counts[key])continue;
    const b=el('button','mt-chip');b.type='button';b.setAttribute('aria-pressed',String(budgetFilter===key));b.dataset.coBudget=key;b.append(el('span','',label),el('span','mt-chip-count',swissInt(counts[key])));
    b.addEventListener('click',()=>{budgetFilter=key;budgetsShown=25;renderBudgets(selected);focusChip(`#co-budget-chips [data-co-budget="${key}"]`);h?.viewChanged?.();});chips.append(b);
  }
  const rows=filterBudgets(budgets,selected,budgetFilter); // withdrawn lines stay visible, at the end
  $('co-budgets-count').textContent=rows.length>25?`${swissInt(rows.length)} righe`:'';
  const more=$<HTMLButtonElement>('co-budgets-more');more.hidden=rows.length<=budgetsShown;
  more.textContent=`Mostra altri ${Math.min(50,rows.length-budgetsShown)} (${swissInt(rows.length-budgetsShown)} rimanenti)`;
  for(const g of rows.slice(0,budgetsShown)){
    const li=el('li','co-budget');li.dataset.budget=String(g.id);markRow(li,g.building_id);const text=el('div','co-budget-text');if(g.status==='WITHDRAWN')li.dataset.withdrawn='true';
    text.append(el('strong','',budgetTitle(g)),el('span','',`${g.evidence_ref} · proposto da ${g.created_by_name??'—'} il ${dateLabel(g.created_at)}`));
    if(g.status==='WITHDRAWN')text.append(el('span','',`Ritirato il ${dateLabel(g.withdrawn_at)}: ${g.withdrawn_note??''}. Non conta più nei totali.`));
    const st=BUDGET_STATUS[g.status];
    const side=el('div','co-budget-side');side.append(el('strong','',chf(g.amount_chf,2)),badge(st.label,st.tone));
    // v0.4.19: each button says which budget it acts on (year, kind, place, amount): a list of identical «Approva» said nothing
    const which=`budget n. ${g.id} del ${board!.year} ${g.cost_type==='CAPEX'?'di investimento':'di esercizio'}, ${budgetTitle(g)}, ${chf(g.amount_chf,2)}`;
    if(g.can_approve&&h?.canAct()){const b=el('button','mt-btn','Approva');b.type='button';b.setAttribute('aria-label',`Approva ${which}`);b.addEventListener('click',()=>openApprove(g));side.append(b);}
    // v0.4.19: only who can approve is told that the draft waits for a second person; for read-only users the badge «In bozza» says it all
    else if(g.status==='DRAFT'&&h?.canAct())side.append(el('span','co-budget-wait','attende una seconda persona'));
    if(g.can_withdraw&&h?.canAct()){const b=el('button','mt-btn co-withdraw','Ritira');b.type='button';b.setAttribute('aria-label',`Ritira ${which}`);b.addEventListener('click',()=>openWithdraw(g));side.append(b);}
    li.append(text,side);list.append(li);
  }
  if(!rows.length)list.append(el('li','mt-muted',budgets.length<board!.budgets.length?'Nessun budget negli edifici visibili sulla mappa.':'Nessun budget per questo esercizio: senza budget si vede lo speso ma non il confronto.'));
}
/** v0.4.6: the invoice window opens above this page, with the selected building already chosen; nothing navigates. */
function registerInvoice(){
  if(!h||!board)return;
  const selected=board.buildings.find(b=>b.id===h!.building());
  h.newInvoice(selected?selected.id:null);
}
function exportCsv(){
  if(!board||!h)return;const selected=board.buildings.some(b=>b.id===h!.building())?h.building():null;
  const rows=filterInvoices(scopedInvoices(),{building:selected,state:filter,query});if(!rows.length)return;
  const url=URL.createObjectURL(new Blob(['﻿'+invoicesCsv(rows,board.year)],{type:'text/csv;charset=utf-8'}));
  const a=el('a');a.href=url;a.download=`swissfm_fatture_${board.year}${selected!==null?`_edificio_${selected}`:''}.csv`;document.body.append(a);a.click();a.remove();
  window.setTimeout(()=>URL.revokeObjectURL(url),1000);h.notice(`${rows.length} righe esportate in CSV`);
}
/* ---------- budget: proposed by one person, approved by another ---------- */
function openNew(){
  if(!h||!board)return;const b=$<HTMLSelectElement>('co-new-building'),s=$<HTMLSelectElement>('co-new-service');
  b.replaceChildren(new Option('Tutto il portafoglio',''),...board.buildings.map(x=>new Option(`${x.name} · ${x.municipality}`,String(x.id))));
  b.value=h.building()!==null&&board.buildings.some(x=>x.id===h!.building())?String(h.building()):'';
  s.replaceChildren(new Option('Tutte le prestazioni',''),...board.service_codes.map(x=>new Option(x.name,x.code)));
  $<HTMLInputElement>('co-new-amount').value='';$<HTMLInputElement>('co-new-evidence').value='';$('co-new-msg').textContent='';
  $('co-new-sub').textContent=`Esercizio ${board.year} · costi di esercizio. Nasce in bozza: lo approva una seconda persona.`;
  $<HTMLDialogElement>('co-new-dialog').showModal();
}
async function createBudget(ev:Event){
  ev.preventDefault();if(!h||!board)return;const pid=h.portfolio();if(pid===null)return;
  const amount=$<HTMLInputElement>('co-new-amount').value.trim().replace(/[’'\s]/g,'').replace(',','.');
  if(!/^\d+(\.\d{1,2})?$/.test(amount)||Number(amount)<=0){$('co-new-msg').textContent='Importo non valido: usa solo cifre, ad esempio 48000 o 48000.50.';return;}
  const button=$<HTMLButtonElement>('co-new-confirm');button.disabled=true;
  try{
    const bid=$<HTMLSelectElement>('co-new-building').value;
    await h.post('/api/fm/budgets',{portfolio_id:pid,building_id:bid?Number(bid):null,year:board.year,cost_type:'OPEX',
      service_code:$<HTMLSelectElement>('co-new-service').value||null,amount_chf:amount,evidence_ref:$<HTMLInputElement>('co-new-evidence').value.trim()});
    $<HTMLDialogElement>('co-new-dialog').close();h.notice('Budget creato in bozza: ora serve l’approvazione di una seconda persona');mapLink.refresh();await loadCosts();
  }catch(e){$('co-new-msg').textContent='Rifiutato: '+h.errorText(e);}finally{button.disabled=false;}
}
function openApprove(g:CostBudget){
  if(!h)return;approving=g;$('co-approve-sub').textContent=`${budgetTitle(g)} · ${chf(g.amount_chf,2)} · ${g.evidence_ref}`;
  $<HTMLInputElement>('co-approve-evidence').value=h.evidence();$('co-approve-msg').textContent='';$<HTMLDialogElement>('co-approve-dialog').showModal();
}
/** v0.4.19 (independent verification): after «Approva» or «Ritira» the list is drawn again and the focus fell on the page. It goes to the
 *  first button of the row that took the place, or to the list itself. */
function budgetRowIndex(id:number){return [...document.querySelectorAll<HTMLElement>('#co-budgets .co-budget')].findIndex(li=>li.dataset.budget===String(id));}
function focusBudgetRow(index:number){
  const a=document.activeElement;if(a&&a!==document.body&&a.isConnected&&!(a instanceof HTMLButtonElement&&a.disabled))return;
  const list=$('co-budgets');const rows=[...list.querySelectorAll<HTMLElement>('.co-budget')];
  const from=rows.slice(Math.max(0,index)).concat(rows.slice(0,Math.max(0,index)));
  const target=from.map(r=>r.querySelector<HTMLElement>('button:not(:disabled)')).find(Boolean);
  if(target){target.focus();return;}
  if(!list.hasAttribute('tabindex'))list.tabIndex=-1;list.focus();
}
async function approveBudget(ev:Event){
  ev.preventDefault();if(!h||!approving)return;const pid=h.portfolio();if(pid===null)return;
  const button=$<HTMLButtonElement>('co-approve-confirm');button.disabled=true;
  try{
    await h.post('/api/fm/budgets/approve',{portfolio_id:pid,budget_id:approving.id,evidence_ref:$<HTMLInputElement>('co-approve-evidence').value.trim()});
    const at=budgetRowIndex(approving.id);approving=null;$<HTMLDialogElement>('co-approve-dialog').close();h.notice('Budget approvato');mapLink.refresh();await loadCosts();focusBudgetRow(at);
  }catch(e){$('co-approve-msg').textContent='Rifiutato: '+h.errorText(e);}finally{button.disabled=false;}
}
function openWithdraw(g:CostBudget){
  if(!h)return;withdrawing=g;
  $('co-withdraw-sub').textContent=`${budgetTitle(g)} · ${chf(g.amount_chf,2)}. Il budget resta visibile come ritirato ma non conta più nei totali; l’operazione non si annulla.`;
  $<HTMLInputElement>('co-withdraw-reason').value='';$<HTMLInputElement>('co-withdraw-evidence').value=h.evidence();$('co-withdraw-msg').textContent='';
  $<HTMLDialogElement>('co-withdraw-dialog').showModal();
}
async function withdrawBudget(ev:Event){
  ev.preventDefault();if(!h||!withdrawing)return;const pid=h.portfolio();if(pid===null)return;
  const button=$<HTMLButtonElement>('co-withdraw-confirm');button.disabled=true;
  try{
    await h.post('/api/fm/budgets/withdraw',{portfolio_id:pid,budget_id:withdrawing.id,reason:$<HTMLInputElement>('co-withdraw-reason').value.trim(),
      evidence_ref:$<HTMLInputElement>('co-withdraw-evidence').value.trim()});
    const at=budgetRowIndex(withdrawing.id);withdrawing=null;$<HTMLDialogElement>('co-withdraw-dialog').close();h.notice('Budget ritirato: non conta più nei totali');mapLink.refresh();await loadCosts();focusBudgetRow(at);
  }catch(e){$('co-withdraw-msg').textContent='Rifiutato: '+h.errorText(e);}finally{button.disabled=false;}
}
export function initCosts(hooks:CostsHooks){
  h=hooks;
  $('co-withdraw-form').addEventListener('submit',ev=>void withdrawBudget(ev));
  $('co-withdraw-cancel').addEventListener('click',()=>{withdrawing=null;$<HTMLDialogElement>('co-withdraw-dialog').close();});
  $('co-export').addEventListener('click',exportCsv);$('co-new').addEventListener('click',openNew);
  $('co-more').addEventListener('click',()=>{shown+=50;render();});$('co-budgets-more').addEventListener('click',()=>{budgetsShown+=50;render();});$('co-ledger').addEventListener('click',registerInvoice);
  $('co-to-plan').addEventListener('click',()=>h?.openState());
  $('co-map').addEventListener('click',()=>{const b=h?.building();if(b!==null&&b!==undefined)h?.showOnMap(b);});
  $('co-pick-cancel').addEventListener('click',()=>$<HTMLDialogElement>('co-pick-dialog').close());
  let timer=0;$<HTMLInputElement>('co-search').addEventListener('input',ev=>{window.clearTimeout(timer);const v=(ev.target as HTMLInputElement).value;
    timer=window.setTimeout(()=>{query=v;shown=25;render();},150);});
  $('co-new-form').addEventListener('submit',ev=>void createBudget(ev));$('co-approve-form').addEventListener('submit',ev=>void approveBudget(ev));
  $('co-new-cancel').addEventListener('click',()=>$<HTMLDialogElement>('co-new-dialog').close());
  $('co-approve-cancel').addEventListener('click',()=>{approving=null;$<HTMLDialogElement>('co-approve-dialog').close();});
}
