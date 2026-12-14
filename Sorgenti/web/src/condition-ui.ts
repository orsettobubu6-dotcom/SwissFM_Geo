/** "Stato e investimenti" page of the workspace (v0.3.18): state of conservation of buildings and components, stated service
 *  lives, renewal fund and the multi-year investment plan. DOM API only (CSP). Every figure comes from /condition/board. */
import {chf} from './ui-format';
import {CRITICALITY_LABEL,GRADE_HINT,GRADE_LABEL,ITEM_STATUS,PLAN_BOX,PRIORITY_LABEL,PRIORITY_TONE,STATE_LABEL,STATE_TONE,axisLabel,boardKpis,buildingSentence,
  completionText,fundSentence,gradeSegments,gradeText,groupItems,lifeBar,lifeNote,lifeText,planChart,planCsv,planTotals,sortComponents,
  type CondBoard,type CondBuilding,type CondComponent,type CondElement,type FundRow,type PlanItem} from './condition-model';

import {keepRows,mapScope,markRow,reportTally} from './page-map';
import {mapLink} from './map-link';
import {chartTable,nameScroller} from './a11y-ui';
import {planRows} from './a11y-model';

export type ConditionHooks={
  request:<T>(path:string,init?:RequestInit)=>Promise<T>;
  post:<T>(url:string,body:unknown)=>Promise<T>;
  portfolio:()=>number|null;building:()=>number|null;
  chooseBuilding:(id:number|null)=>void;
  canAct:()=>boolean;evidence:()=>string;userName:()=>string;notice:(message:string)=>void;
  fail:(error:unknown)=>void;errorText:(error:unknown)=>string;
  /** Opens one form of the building drawer on the map (components are registered there). */
  openPanel:(building:number,anchor:string)=>void;
  /** Opens the new-intervention dialog already filled for one component. */
  newOrder:(building:number,title:string,description:string)=>void;
  /** Opens the Costi page. */
  openCosts:()=>void;
  /** Closes the workspace and opens this building on the map. */
  showOnMap:(building:number)=>void;
};
let h:ConditionHooks|null=null;let board:CondBoard|null=null;let seq=0;
let assessTarget:{asset:number|null;element:string|null}|null=null;let lifeTarget:CondComponent|null=null;
type ActionTarget={kind:'item';item:PlanItem;action:'APPROVE'|'WITHDRAW'|'COMPLETE'}|{kind:'fund';row:FundRow};
let itemTarget:ActionTarget|null=null;

const SVG='http://www.w3.org/2000/svg';
const $=<T extends HTMLElement>(id:string)=>document.getElementById(id) as T;
function el<K extends keyof HTMLElementTagNameMap>(tag:K,cls='',text?:string):HTMLElementTagNameMap[K]{
  const n=document.createElement(tag);if(cls)n.className=cls;if(text!==undefined)n.textContent=text;return n;
}
function svg(tag:string,attrs:Record<string,string|number>,cls='',text?:string){
  const n=document.createElementNS(SVG,tag);for(const [k,v] of Object.entries(attrs))n.setAttribute(k,String(v));
  if(cls)n.setAttribute('class',cls);if(text!==undefined)n.textContent=text;return n;
}
const dateIt=(iso:string|null|undefined)=>iso&&iso.length>=10?`${iso.slice(8,10)}.${iso.slice(5,7)}.${iso.slice(0,4)}`:'—';
function badge(text:string,tone:string){const b=el('span','mt-badge en-badge',text);b.dataset.tone=tone;return b;}
/** The grade is always a number plus a word, never a colour alone. */
function gradeBadge(grade:number|null){const b=el('span','st-grade',gradeText(grade));b.dataset.grade=grade===null?'none':String(grade);return b;}
function button(cls:string,text:string,run:()=>void){const b=el('button',cls,text);b.type='button';b.addEventListener('click',run);return b;}
const thisYear=()=>Number((board?.as_of??'').slice(0,4))||new Date().getFullYear();

export function resetCondition(){board=null;++seq;}
/** v0.4.20: the map moved or the switch «Solo edifici nella mappa» changed: draw the page again from what it has. */
export function redrawConditionForMap(){if(board)render();}
export async function loadCondition(){
  if(!h)return;const pid=h.portfolio();const empty=$('st-empty'),body=$('st-body');
  if(pid===null){empty.hidden=true;body.hidden=true;return;}
  const my=++seq;
  if(!board||board.portfolio_id!==pid){body.hidden=true;empty.hidden=false;
    empty.replaceChildren(...[0,1,2,0].map(w=>{const d=el('div','mt-skel');d.dataset.w=String(w);return d;}));}
  try{
    const bid=h.building();
    const data=await h.request<CondBoard>(`/api/fm/${pid}/condition/board${bid!==null?`?building=${bid}`:''}`);
    if(my!==seq)return;board=data;render();
  }catch(e){
    if(my!==seq)return;board=null;body.hidden=true;empty.hidden=false;
    empty.replaceChildren(el('h2','en-empty-title','Stato non disponibile'),el('p','mt-muted',h.errorText(e)),button('mt-btn','Riprova',()=>void loadCondition()));h.fail(e);
  }
}
function render(){
  if(!h||!board)return;const empty=$('st-empty'),body=$('st-body');
  if(!board.ready||!board.buildings||!board.plan||!board.horizon){
    body.hidden=true;empty.hidden=false;
    empty.replaceChildren(el('h2','en-empty-title','Funzione non ancora attiva su questo database'),
      el('p','mt-muted',board.reason??'Database da aggiornare.'),
      el('p','mt-muted','L’aggiornamento crea una nuova copia e non modifica quella attuale.'));return;
  }
  empty.hidden=true;body.hidden=false;
  const sel=board.selected??null;const act=h.canAct();
  $('st-sub').textContent=(sel?`${sel.name} · stato al ${dateIt(board.as_of)}`:`${board.buildings.length} edifici · stato al ${dateIt(board.as_of)}`)
    +(mapScope()?' · il riepilogo, il grafico e le cifre in alto riguardano tutto il portafoglio':'');
  $<HTMLButtonElement>('st-map').hidden=!(!!sel);
  $<HTMLButtonElement>('st-new-item').hidden=!act;$<HTMLButtonElement>('st-assess').hidden=!act||!sel;
  renderHero();renderBuildings();
  $('st-detail').hidden=!sel;
  if(sel){renderComponents(sel.components);renderElements(sel.elements);renderFund();}
  renderPlan();
  $('st-note').textContent=board.note??'';
}
function renderHero(){
  const hero=$('st-hero');hero.replaceChildren();if(!board?.buildings||!board.plan||!board.horizon)return;
  const sel=board.selected?board.buildings.filter(b=>b.id===board!.selected!.building_id):board.buildings;
  const k=boardKpis(sel,board.plan.years);
  const main=el('div','co-hero-main');
  main.append(el('span','co-eyebrow',board.selected?`Stato · ${board.selected.name}`:'Stato del portafoglio'));
  const big=el('div','co-big');big.append(el('strong','',String(k.bad)),el('span','',k.assessed?`${k.bad===1?'voce':'voci'} in stato scadente o critico su ${k.assessed} valutate`:'nessuna valutazione registrata'));
  // Components and building elements are two views of the same building: shown apart so nothing is counted twice.
  const bars=el('div','st-bars');
  const line=(label:string,grades:ReadonlyArray<number>)=>{const row=el('div','st-bar-row');const n=grades.reduce((a,b)=>a+b,0);
    row.append(el('span','st-bar-label',`${label} · ${n}`),gradeBar(grades,label));bars.append(row);};
  line('Componenti',k.grades);line('Elementi dell’edificio',k.elementGrades);
  main.append(big,bars,gradeLegend());
  const kpis=el('div','co-kpis');
  const kpi=(label:string,value:string,note:string,tone='')=>{const d=el('div','co-kpi');if(tone)d.dataset.tone=tone;
    d.append(el('span','en-kpi-label',label),el('strong','',value),el('span','en-kpi-note',note));kpis.append(d);};
  kpi('Oltre la vita utile dichiarata',String(k.past),!k.past?'nessun componente':k.pastUnchecked?`${k.pastUnchecked} da rivalutare`:'tutti già rivalutati',k.pastUnchecked?'warn':k.past?'':'ok');
  kpi('Da valutare o aggiornare',String(k.unassessed+k.stale),k.unassessed+k.stale?`${k.unassessed} mai valutati · ${k.stale} oltre ${board.review_after_years??5} anni`:`su ${k.components} componenti`,k.unassessed+k.stale?'warn':'');
  kpi(`Piano approvato ${board.horizon.from}–${board.horizon.to}`,chf(k.approved),k.approved?'investimenti decisi':'nessun investimento approvato');
  kpi('In bozza',chf(k.draft),k.draft?'attende una seconda persona':'niente in sospeso',k.draft?'warn':'');
  hero.append(main,kpis);
}
function gradeBar(grades:ReadonlyArray<number>,label:string){
  const box=el('div','st-bar');box.setAttribute('role','img');
  const segs=gradeSegments(grades);
  box.setAttribute('aria-label',segs.length?`${label}: ${segs.map(s=>`${s.count} ${GRADE_LABEL[s.grade].toLowerCase()}`).join(', ')}`:`${label}: nessuna valutazione`);
  for(const s of segs){const part=el('span','st-seg');part.dataset.grade=String(s.grade);part.style.width=`${s.percent}%`;part.title=`${GRADE_LABEL[s.grade]}: ${s.count}`;box.append(part);}
  return box;
}
function gradeLegend(){
  const box=el('div','en-legend');
  for(const g of [1,2,3,4,5]){const item=el('span','en-key');const dot=el('span','st-dot');dot.dataset.grade=String(g);item.append(dot,el('span','',`${g} ${GRADE_LABEL[g]}`));box.append(item);}
  return box;
}
function renderBuildings(){
  const list=$('st-buildings');list.replaceChildren();if(!board?.buildings||!h)return;
  const selected=board.selected?.building_id??null;const order={CRIT:0,WARN:1,OK:2,NODATA:3};
  const kept=keepRows(board.buildings,b=>b.id,mapScope());reportTally(kept.tally); // v0.4.20: only the buildings inside the map, when asked
  for(const b of [...kept.rows].sort((x,y)=>order[x.state]-order[y.state]||(y.worst_grade??0)-(x.worst_grade??0)||x.name.localeCompare(y.name,'it'))){
    const row=el('button','co-row');row.type='button';markRow(row,b.id);row.setAttribute('aria-pressed',String(b.id===selected));
    const head=el('span','co-row-head');const name=el('span','co-row-name');name.append(el('strong','',b.name),el('span','',b.municipality));
    head.append(name,badge(STATE_LABEL[b.state],STATE_TONE[b.state]));
    const foot=el('span','co-row-foot');foot.append(el('span','',buildingSentence(b)),el('span','',planHint(b)));
    const both=b.grades.map((n,i)=>n+(b.element_grades?.[i]??0));
    row.append(head,gradeBar(both,`${b.name}, voti di componenti ed elementi`),foot);
    row.addEventListener('click',()=>h?.chooseBuilding(b.id===selected?null:b.id));list.append(row);
  }
  if(!kept.rows.length)list.append(el('p','mt-muted',board.buildings.length?'Nessun edificio visibile sulla mappa.':'Nessun edificio in questo portafoglio.'));
  $('st-buildings-hint').textContent=selected===null?'Tocca un edificio per vedere componenti ed elementi.':'Tocca di nuovo l’edificio per tornare al portafoglio.';
}
const planHint=(b:CondBuilding)=>(b.plan_overdue_chf??0)>0?`in ritardo ${chf(b.plan_overdue_chf)}`:b.plan_approved_chf>0?`piano ${chf(b.plan_approved_chf)}`:b.plan_draft_chf>0?`in bozza ${chf(b.plan_draft_chf)}`:'nessun investimento';
function renderComponents(components:ReadonlyArray<CondComponent>){
  const body=$('st-components');body.replaceChildren();if(!h)return;const act=h.canAct();const year=thisYear();
  for(const c of sortComponents(components)){
    const tr=el('tr');
    const who=el('td','co-cell-main');who.append(el('strong','',c.name));
    const crit=CRITICALITY_LABEL[c.criticality]??'';if(crit)who.append(el('span','',crit));
    const state=el('td','st-cell-state');state.append(gradeBadge(c.grade));
    state.append(el('span','st-cell-sub',c.grade===null?'mai valutato':c.grade_source==='INITIAL'?`voto iniziale${c.assessed_on?` · ${dateIt(c.assessed_on)}`:''}`:`${dateIt(c.assessed_on)}${c.assessor?` · ${c.assessor}`:''}`));
    if(c.stale)state.append(el('span','st-flag',`valutazione di oltre ${board?.review_after_years??5} anni fa`));
    const life=el('td','st-cell-life');const bar=lifeBar(c);
    if(bar){const track=el('div','st-life');track.dataset.tone=bar.tone;const fill=el('span');fill.style.width=`${bar.percent}%`;track.append(fill);
      track.setAttribute('role','img');track.setAttribute('aria-label',`Vita utile consumata: ${c.life_used_percent}%`);life.append(track);}
    life.append(el('span','st-cell-sub',lifeText(c,year)));
    const note=lifeNote(c);if(note)life.append(el('span',c.life_status==='PAST_UNCHECKED'?'st-flag':'st-cell-sub',note));
    const cost=el('td','co-cell-amount',c.replacement_cost_chf===null?'—':chf(c.replacement_cost_chf));
    if(c.replacement_cost_chf===null)cost.title='Costo di sostituzione non dichiarato';
    const actions=el('td','st-cell-actions');
    if(act){
      actions.append(button('mt-btn st-mini','Valuta',()=>openAssess(c.asset_id,null)),button('mt-btn st-mini','Ciclo di vita',()=>openLife(c)));
      // From a component that needs attention straight to an intervention, with what is known already written in.
      if((c.severity??0)>=1)actions.append(button('mt-btn st-mini','Apri intervento',()=>h?.newOrder(c.building_id,
        `${(c.grade??0)>=4?'Verifica e offerta di sostituzione':'Rivalutazione dello stato'}: ${c.name}`,
        [`Stato: ${gradeText(c.grade)}${c.assessed_on?` (${dateIt(c.assessed_on)})`:''}`,lifeText(c,year),c.note??''].filter(Boolean).join('. '))));
    }
    tr.append(who,state,life,cost,actions);body.append(tr);
  }
  const none=$('st-components-empty');none.hidden=components.length>0;none.replaceChildren();
  if(!components.length){
    none.append(el('span','','Nessun componente registrato per questo edificio. '));
    const bid=board?.selected?.building_id;
    if(act&&bid)none.append(button('mt-link en-step-link','Registra il primo componente',()=>h?.openPanel(bid,'asset-form')));
  }
  $('st-components-count').textContent=components.length===1?'1 componente':`${components.length} componenti`;
}
function renderElements(elements:ReadonlyArray<CondElement>){
  const box=$('st-elements');box.replaceChildren();const act=h?.canAct()??false;
  for(const e of elements){
    const card=act?el('button','st-element'):el('div','st-element');
    if(card instanceof HTMLButtonElement){card.type='button';card.addEventListener('click',()=>openAssess(null,e.code));card.title='Registra una nuova valutazione';}
    card.dataset.grade=e.grade===null?'none':String(e.grade);
    card.append(el('span','st-element-name',e.label),gradeBadge(e.grade));
    if(e.stale)card.append(el('span','st-flag','da aggiornare'));
    if(e.grade!==null)card.append(el('span','st-cell-sub',`${dateIt(e.assessed_on)}${e.note?` · ${e.note}`:''}`));
    box.append(card);
  }
}
function renderFund(){
  const box=$('st-fund');box.replaceChildren();if(!board?.selected||!board.buildings||!board.horizon||!h)return;
  const b=board.buildings.find(x=>x.id===board!.selected!.building_id);if(!b)return;
  box.append(el('p','st-fund-text',fundSentence(b.fund_chf,b.fund_as_of,b.plan_approved_chf,board.horizon)));
  const history=board.selected.fund_history;
  if(history.length){const list=el('ul','st-fund-list');
    for(const f of history){
      const li=el('li','st-fund-row');if(f.withdrawn)li.dataset.withdrawn='true';
      const text=el('span','st-fund-what');text.append(el('span','',`${dateIt(f.as_of)} · ${f.document_ref}`));
      if(f.withdrawn)text.append(el('span','st-cell-sub',`Ritirato: ${f.withdrawn_reason??''}`));
      li.append(text,el('strong','',chf(f.balance_chf)));
      if(f.can_withdraw&&h.canAct())li.append(button('mt-link en-step-link','Ritira',()=>openFundWithdraw(f)));
      list.append(li);
    }
    box.append(list);}
  if(h.canAct())box.append(button('mt-btn st-mini','Registra un saldo',openFund));
}
function renderPlan(){
  if(!board?.plan||!board.horizon||!h)return;const plan=board.plan;const B=PLAN_BOX;
  $('st-plan-title').textContent=`Piano degli investimenti ${board.horizon.from}–${board.horizon.to}`;
  const t=planTotals(plan.years);
  $('st-plan-sub').textContent=`Approvato ${chf(t.approved)}`+(t.draft>0?` · in bozza ${chf(t.draft)}`:'')+((plan.overdue_chf??0)>0?` · in ritardo ${chf(plan.overdue_chf)}`:'');
  $<HTMLButtonElement>('st-export').disabled=plan.items.length===0;$<HTMLButtonElement>('st-print').disabled=plan.items.length===0;
  const host=$('st-plan-chart');host.replaceChildren();const c=planChart(plan.years);
  const root=svg('svg',{viewBox:'0 0 760 222',role:'img','aria-label':`Investimenti per anno dal ${board.horizon.from} al ${board.horizon.to}: approvati ${chf(t.approved)}, in bozza ${chf(t.draft)}`},'en-svg');
  const defs=svg('defs',{});const pat=svg('pattern',{id:'st-hatch',width:6,height:6,patternUnits:'userSpaceOnUse',patternTransform:'rotate(45)'});
  pat.append(svg('rect',{width:6,height:6},'st-hatch-bg'),svg('line',{x1:0,y1:0,x2:0,y2:6},'st-hatch-line'));defs.append(pat);root.append(defs);
  c.ticks.forEach((tick,i)=>{const y=B.y0-(B.y0-B.y1)*i/2;
    root.append(svg('line',{x1:B.x0,y1:y,x2:B.x1,y2:y},i===0?'en-axis':'en-grid-line'),svg('text',{x:B.x0-8,y:y+4,'text-anchor':'end'},'en-tick',axisLabel(tick)));});
  for(const b of c.bars){
    if(b.approved.height>0)root.append(svg('rect',{x:b.x,y:b.approved.y,width:b.width,height:b.approved.height,rx:3},'en-bar'));
    if(b.draft.height>0)root.append(svg('rect',{x:b.x,y:b.draft.y,width:b.width,height:b.draft.height,rx:3,fill:'url(#st-hatch)'},'st-draft'));
    if(b.total>0)root.append(svg('text',{x:b.center,y:Math.min(b.approved.y,b.draft.y)-6,'text-anchor':'middle'},'en-bar-value',axisLabel(b.total)));
    if(b.marker!==null)root.append(svg('line',{x1:b.x-7,y1:b.marker,x2:b.x+b.width+7,y2:b.marker},'st-marker'),svg('circle',{cx:b.x+b.width+7,cy:b.marker,r:3},'st-marker-dot'));
    root.append(svg('text',{x:b.center,y:B.y0+18,'text-anchor':'middle'},b.year===thisYear()?'en-tick en-tick-strong':'en-tick',String(b.year)));
  }
  host.append(root);
  nameScroller(host,`Investimenti per anno dal ${board.horizon.from} al ${board.horizon.to}`);
  host.append(chartTable(`Investimenti per anno dal ${board.horizon.from} al ${board.horizon.to}`,['Anno','Approvato','In bozza','Sostituzione dichiarata'],planRows(plan.years)));
  const legend=$('st-plan-legend');legend.replaceChildren();
  for(const [cls,label] of [['en-key-bar','Approvato'],['st-key-draft','In bozza'],['st-key-marker','Costo di sostituzione dichiarato dei componenti a fine vita']] as Array<[string,string]>){
    const item=el('span','en-key');item.append(el('span',cls),el('span','',label));legend.append(item);}
  $('st-plan-note').textContent=t.endOfLifeComponents
    ?`Nel periodo ${t.endOfLifeComponents===1?'1 componente raggiunge':`${t.endOfLifeComponents} componenti raggiungono`} la fine della vita utile dichiarata`+
      (t.endOfLifeCost>0?`, per ${chf(t.endOfLifeCost)} di costi di sostituzione dichiarati`:'')+(t.endOfLifeWithoutCost?` (${t.endOfLifeWithoutCost} senza costo dichiarato)`:'')+
      '. È un elenco di dati già registrati, non una previsione di spesa.'
    :'Nessun componente raggiunge nel periodo la fine della vita utile dichiarata.';
  const past=plan.already_past;
  if(past&&past.components>0)$('st-plan-note').textContent+=` ${past.components===1?'1 componente l’ha':`${past.components} componenti l’hanno`} già superata prima del ${board.horizon.from}`+
    (past.cost_chf>0?` (${chf(past.cost_chf)} di sostituzione dichiarati)`:'')+': non compaiono nel grafico.';
  // The bridge to the accounts: what the Costi page has on record as investment for the current year.
  const inv=board.capex_invoiced;const bridge=$('st-plan-bridge');bridge.replaceChildren();
  if(inv){bridge.append(el('span','',inv.rows>0?`Investimenti registrati in contabilità nel ${inv.year}: ${chf(inv.amount_chf)} (${inv.rows===1?'1 riga':`${inv.rows} righe`}).`
      :`Nessun investimento registrato in contabilità nel ${inv.year}.`),button('mt-link en-step-link','Apri Costi',()=>h?.openCosts()));}
  const list=$('st-items');list.replaceChildren();const act=h.canAct();
  const planItems=keepRows(plan.items,i=>i.building_id,mapScope()).rows; // v0.4.20: the list follows the map; the chart above stays the whole portfolio's
  for(const group of groupItems(planItems)){
    const head=el('li','st-year');const yl=el('strong','',String(group.year));head.append(yl,el('span','',chf(group.total)));
    if(group.overdue){const late=badge('In ritardo','crit');late.classList.add('st-late');yl.append(late);}
    list.append(head);
    for(const i of group.items){
      const li=el('li','co-budget');markRow(li,i.building_id);if(i.status==='WITHDRAWN')li.dataset.withdrawn='true';if(i.status==='COMPLETED')li.dataset.done='true';
      const text=el('div','co-budget-text');
      text.append(el('strong','',i.title),el('span','',[board.selected?null:i.building,i.asset,i.reason||null].filter(Boolean).join(' · ')||'—'),
        el('span','',`${i.evidence_ref} · proposto da ${i.created_by_name??'—'} il ${dateIt(i.created_at)}`));
      if(i.status==='WITHDRAWN')text.append(el('span','',`Ritirato: ${i.withdrawn_note??''}. Non conta più nel piano.`));
      if(i.status==='COMPLETED')text.append(el('span','st-done-text',`${completionText(i)}${i.completion_ref?` · ${i.completion_ref}`:''}`));
      if(i.overdue)text.append(el('span','st-flag',`previsto nel ${i.planned_year}, non ancora realizzato`));
      const side=el('div','co-budget-side');const st=ITEM_STATUS[i.status];
      side.append(el('strong','',chf(i.amount_chf)),badge(PRIORITY_LABEL[i.priority],i.status==='WITHDRAWN'?'neutral':PRIORITY_TONE[i.priority]),badge(st.label,st.tone));
      if(act&&i.can_approve)side.append(button('mt-btn st-mini','Approva',()=>openItem(i,'APPROVE')));
      else if(i.status==='DRAFT')side.append(el('span','co-budget-wait','attende una seconda persona'));
      if(act&&i.can_complete)side.append(button('mt-btn st-mini','Realizzato',()=>openItem(i,'COMPLETE')));
      if(act&&i.can_withdraw)side.append(button('mt-btn st-mini','Ritira',()=>openItem(i,'WITHDRAW')));
      li.append(text,side);list.append(li);
    }
  }
  if(!planItems.length)list.append(el('li','mt-muted',plan.items.length?'Nessuna voce del piano negli edifici visibili sulla mappa.':'Nessuna voce nel piano. Una voce nasce in bozza e viene approvata da una seconda persona.'));
}

/* ---------- dialogs: every statement carries who, when and a reference ---------- */
function dialog(id:string){return $<HTMLDialogElement>(id);}
const value=(id:string)=>$<HTMLInputElement>(id).value.trim();
async function submit(ev:Event,dialogId:string,msgId:string,buttonId:string,run:()=>Promise<string>){
  ev.preventDefault();if(!h)return;const b=$<HTMLButtonElement>(buttonId);b.disabled=true;
  try{const done=await run();dialog(dialogId).close();h.notice(done);mapLink.refresh();await loadCondition();}
  catch(e){$(msgId).textContent='Rifiutato: '+h.errorText(e);}finally{b.disabled=false;}
}
function openAssess(asset:number|null,element:string|null){
  if(!h||!board?.selected)return;const sel=board.selected;
  const target=$<HTMLSelectElement>('st-assess-target');target.replaceChildren();
  const g1=el('optgroup');g1.label='Componenti';for(const c of sel.components)g1.append(new Option(c.name,`a:${c.asset_id}`));
  const g2=el('optgroup');g2.label='Elementi dell’edificio';for(const e of sel.elements)g2.append(new Option(e.label,`e:${e.code}`));
  if(sel.components.length)target.append(g1);target.append(g2);
  target.value=asset!==null?`a:${asset}`:element!==null?`e:${element}`:target.options[0]?.value??'';
  assessTarget={asset,element};
  const grades=$('st-assess-grades');grades.replaceChildren();
  for(const g of [1,2,3,4,5]){
    const label=el('label','st-grade-option');const input=el('input');input.type='radio';input.name='st-grade';input.value=String(g);input.required=true;
    const text=el('span','st-grade-text');text.append(gradeBadge(g),el('span','',GRADE_HINT[g]));label.append(input,text);grades.append(label);
  }
  $<HTMLInputElement>('st-assess-date').value=board.as_of;$<HTMLInputElement>('st-assess-date').max=board.as_of;
  $<HTMLInputElement>('st-assess-assessor').value=h.userName();$<HTMLInputElement>('st-assess-note').value='';
  $<HTMLInputElement>('st-assess-evidence').value=h.evidence();$('st-assess-msg').textContent='';
  $('st-assess-sub').textContent=`${sel.name}. La valutazione si aggiunge allo storico: quelle precedenti restano.`;
  dialog('st-assess-dialog').showModal();
}
function openLife(c:CondComponent){
  if(!h)return;lifeTarget=c;
  $('st-life-sub').textContent=`${c.name}. Anno e vita utile sono dichiarazioni: indica da dove vengono. Il programma non propone valori.`;
  $<HTMLInputElement>('st-life-year').value=String(c.installed_year??c.installed_year_from_sheet??'');$<HTMLInputElement>('st-life-year').max=String(thisYear());
  $<HTMLInputElement>('st-life-years').value=c.expected_life_years===null?'':String(c.expected_life_years);
  $<HTMLInputElement>('st-life-cost').value=c.replacement_cost_chf===null?'':String(c.replacement_cost_chf);
  $<HTMLInputElement>('st-life-basis').value=c.lifecycle_basis??'';$<HTMLInputElement>('st-life-evidence').value=h.evidence();$('st-life-msg').textContent='';
  dialog('st-life-dialog').showModal();
}
function openNewItem(){
  if(!h||!board?.buildings||!board.horizon)return;
  const b=$<HTMLSelectElement>('st-item-building');b.replaceChildren(...board.buildings.map(x=>new Option(`${x.name} · ${x.municipality}`,String(x.id))));
  if(board.selected)b.value=String(board.selected.building_id);
  fillItemAssets();
  $<HTMLInputElement>('st-item-title').value='';$<HTMLInputElement>('st-item-amount').value='';$<HTMLInputElement>('st-item-reason').value='';
  const y=$<HTMLInputElement>('st-item-year');y.min=String(board.horizon.from);y.max=String(board.horizon.from+30);y.value=String(board.horizon.from+1);
  $<HTMLSelectElement>('st-item-priority').value='NECESSARY';$<HTMLInputElement>('st-item-evidence').value='';$('st-item-msg').textContent='';
  dialog('st-item-dialog').showModal();
}
/** Components can be linked only for the building whose detail is loaded; for the others the line stays at building level. */
function fillItemAssets(){
  const sel=board?.selected;const chosen=Number($<HTMLSelectElement>('st-item-building').value);const a=$<HTMLSelectElement>('st-item-asset');
  a.replaceChildren(new Option('Nessuno (intero edificio o elemento)',''));
  if(sel&&sel.building_id===chosen)for(const c of sel.components)a.append(new Option(c.name,String(c.asset_id)));
  a.disabled=a.options.length===1;
}
function showAction(title:string,sub:string,confirm:string,need:{reason:boolean;done:boolean}){
  if(!h||!board)return;
  $('st-action-title').textContent=title;$('st-action-sub').textContent=sub;$('st-action-confirm').textContent=confirm;$('st-action-msg').textContent='';
  $('st-action-reason-row').hidden=!need.reason;$<HTMLInputElement>('st-action-reason').required=need.reason;$<HTMLInputElement>('st-action-reason').value='';
  $('st-action-done-row').hidden=!need.done;$('st-action-actual-row').hidden=!need.done;
  const d=$<HTMLInputElement>('st-action-done');d.required=need.done;d.value=need.done?board.as_of:'';d.max=board.as_of;$<HTMLInputElement>('st-action-actual').value='';
  $<HTMLInputElement>('st-action-evidence').value=h.evidence();dialog('st-action-dialog').showModal();
}
function openItem(item:PlanItem,action:'APPROVE'|'WITHDRAW'|'COMPLETE'){
  itemTarget={kind:'item',item,action};const what=`${item.title} · ${item.planned_year} · ${chf(item.amount_chf)}`;
  if(action==='APPROVE')showAction('Approva la voce del piano',what,'Approva',{reason:false,done:false});
  else if(action==='WITHDRAW')showAction('Ritira la voce del piano',`${what}. La voce resta visibile come ritirata ma non conta più; l’operazione non si annulla.`,'Ritira',{reason:true,done:false});
  else showAction('Segna come realizzato',`${what}. Il consuntivo è quello del conto finale: da quel momento la voce non pesa più sul piano e non si modifica.`,'Registra',{reason:false,done:true});
}
function openFundWithdraw(row:FundRow){
  itemTarget={kind:'fund',row};
  showAction('Ritira il saldo del fondo',`${dateIt(row.as_of)} · ${chf(row.balance_chf)} · ${row.document_ref}. Il saldo resta visibile come ritirato ma non conta più; poi si può registrare quello corretto.`,'Ritira',{reason:true,done:false});
}
function download(name:string,text:string){
  const url=URL.createObjectURL(new Blob(['\ufeff'+text],{type:'text/csv;charset=utf-8'}));
  const a=el('a');a.href=url;a.download=name;document.body.append(a);a.click();a.remove();window.setTimeout(()=>URL.revokeObjectURL(url),1000);
}
function exportPlan(){
  if(!board?.plan||!h)return;const items=board.plan.items;if(!items.length)return;
  download(`swissfm_piano_investimenti_${board.as_of}${board.selected?`_edificio_${board.selected.building_id}`:''}.csv`,planCsv(items));
  h.notice(`${items.length} voci esportate in CSV`);
}
/** Printable plan: built apart in the print-only container, so the paper shows a document and not a screen. */
function printPlan(){
  if(!board?.plan||!board.horizon)return;const box=$('mt-print');box.replaceChildren();
  const head=el('div','mp-head');const brand=el('div','mp-brand');brand.append(el('strong','','SwissFM Geo'),el('span','','Piano degli investimenti'));
  const code=el('div','mp-code');code.append(el('strong','',`${board.horizon.from}–${board.horizon.to}`),el('span','',`Stampato il ${dateIt(board.as_of)}`));head.append(brand,code);
  const t=planTotals(board.plan.years);
  box.append(head,el('h1','mp-title',board.selected?board.selected.name:'Portafoglio'),
    el('p','mp-lead',`Approvato ${chf(t.approved)} · in bozza ${chf(t.draft)}`+((board.plan.overdue_chf??0)>0?` · in ritardo ${chf(board.plan.overdue_chf)}`:'')+'.'));
  const table=el('table','mp-table');const thead=el('thead');const hr=el('tr');
  for(const c of ['Anno','Edificio','Intervento','Priorità','Stato','Importo CHF'])hr.append(el('th','',c));thead.append(hr);table.append(thead);
  const body=el('tbody');
  for(const g of groupItems(board.plan.items))for(const i of g.items){
    if(i.status==='WITHDRAWN')continue;const tr=el('tr');
    const what=el('td');what.append(el('strong','',i.title));const extra=[i.asset,i.reason,i.status==='COMPLETED'?completionText(i):''].filter(Boolean).join(' · ');if(extra)what.append(el('span','',extra));
    tr.append(el('td','',String(i.planned_year)),el('td','',i.building),what,el('td','',PRIORITY_LABEL[i.priority]),
      el('td','',i.overdue?'Approvato, in ritardo':ITEM_STATUS[i.status].label),el('td','mp-num',chf(i.amount_chf).replace('CHF ','')));body.append(tr);
  }
  table.append(body);box.append(table,el('div','mp-foot',board.note??''));
  document.documentElement.classList.add('mt-printing');window.print();
}
function openFund(){
  if(!h||!board)return;
  $<HTMLInputElement>('st-fund-date').value='';$<HTMLInputElement>('st-fund-date').max=board.as_of;$<HTMLInputElement>('st-fund-balance').value='';
  $<HTMLInputElement>('st-fund-doc').value='';$('st-fund-msg').textContent='';dialog('st-fund-dialog').showModal();
}
const amount=(raw:string)=>raw.replace(/[’'\s]/g,'').replace(',','.');
export function initCondition(hooks:ConditionHooks){
  h=hooks;
  $('st-new-item').addEventListener('click',openNewItem);
  $('st-map').addEventListener('click',()=>{const b=h?.building();if(b!==null&&b!==undefined)h?.showOnMap(b);});
  $('st-assess').addEventListener('click',()=>openAssess(null,null));
  $('st-export').addEventListener('click',exportPlan);$('st-print').addEventListener('click',printPlan);
  $('st-item-building').addEventListener('change',fillItemAssets);
  for(const id of ['st-assess','st-life','st-item','st-action','st-fund'])
    $(`${id}-cancel`).addEventListener('click',()=>dialog(`${id}-dialog`).close());
  $('st-assess-form').addEventListener('submit',ev=>void submit(ev,'st-assess-dialog','st-assess-msg','st-assess-confirm',async()=>{
    const pid=h!.portfolio(),sel=board?.selected;if(pid===null||!sel||!assessTarget)throw new Error('Nessun edificio selezionato');
    const target=$<HTMLSelectElement>('st-assess-target').value;const grade=document.querySelector<HTMLInputElement>('input[name="st-grade"]:checked')?.value;
    await h!.post('/api/fm/condition/assess',{portfolio_id:pid,building_id:sel.building_id,asset_id:target.startsWith('a:')?Number(target.slice(2)):null,
      element_code:target.startsWith('e:')?target.slice(2):null,grade:Number(grade),assessed_on:value('st-assess-date'),assessor:value('st-assess-assessor'),
      note:value('st-assess-note'),evidence_ref:value('st-assess-evidence')});
    return 'Valutazione registrata';}));
  $('st-life-form').addEventListener('submit',ev=>void submit(ev,'st-life-dialog','st-life-msg','st-life-confirm',async()=>{
    const pid=h!.portfolio();if(pid===null||!lifeTarget)throw new Error('Nessun componente selezionato');
    await h!.post('/api/fm/condition/lifecycle',{portfolio_id:pid,asset_id:lifeTarget.asset_id,installed_year:Number(value('st-life-year')),
      expected_life_years:Number(value('st-life-years')),replacement_cost_chf:amount(value('st-life-cost'))||null,basis:value('st-life-basis'),evidence_ref:value('st-life-evidence')});
    return 'Ciclo di vita registrato';}));
  $('st-item-form').addEventListener('submit',ev=>void submit(ev,'st-item-dialog','st-item-msg','st-item-confirm',async()=>{
    const pid=h!.portfolio();if(pid===null)throw new Error('Nessun portafoglio selezionato');const asset=$<HTMLSelectElement>('st-item-asset').value;
    await h!.post('/api/fm/investments',{portfolio_id:pid,building_id:Number($<HTMLSelectElement>('st-item-building').value),asset_id:asset?Number(asset):null,
      title:value('st-item-title'),planned_year:Number(value('st-item-year')),amount_chf:amount(value('st-item-amount')),
      priority:$<HTMLSelectElement>('st-item-priority').value,reason:value('st-item-reason'),evidence_ref:value('st-item-evidence')});
    return 'Voce creata in bozza: ora serve l’approvazione di una seconda persona';}));
  $('st-action-form').addEventListener('submit',ev=>void submit(ev,'st-action-dialog','st-action-msg','st-action-confirm',async()=>{
    const pid=h!.portfolio();if(pid===null||!itemTarget)throw new Error('Nessuna voce selezionata');const t=itemTarget;
    if(t.kind==='fund'){
      await h!.post('/api/fm/renewal-fund/withdraw',{portfolio_id:pid,balance_id:t.row.id,reason:value('st-action-reason'),evidence_ref:value('st-action-evidence')});
      return 'Saldo ritirato: non conta più';}
    await h!.post('/api/fm/investments/action',{portfolio_id:pid,item_id:t.item.id,action:t.action,reason:value('st-action-reason')||null,evidence_ref:value('st-action-evidence'),
      completed_on:t.action==='COMPLETE'?value('st-action-done'):null,actual_chf:t.action==='COMPLETE'?amount(value('st-action-actual'))||null:null,work_order_id:null});
    return t.action==='APPROVE'?'Voce approvata':t.action==='COMPLETE'?'Investimento segnato come realizzato':'Voce ritirata: non conta più nel piano';}));
  $('st-fund-form').addEventListener('submit',ev=>void submit(ev,'st-fund-dialog','st-fund-msg','st-fund-confirm',async()=>{
    const pid=h!.portfolio(),sel=board?.selected;if(pid===null||!sel)throw new Error('Nessun edificio selezionato');
    await h!.post('/api/fm/renewal-fund',{portfolio_id:pid,building_id:sel.building_id,as_of:value('st-fund-date'),balance_chf:amount(value('st-fund-balance')),document_ref:value('st-fund-doc')});
    return 'Saldo del fondo registrato';}));
}
