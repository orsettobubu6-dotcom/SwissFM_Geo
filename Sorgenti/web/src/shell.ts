/**
 * Map-first shell (v0.4 UX, phases 1-2).
 * The map fills the viewport; this module owns the three floating surfaces drawn over it:
 *  - the left panel (search, layers and tools, portfolio),
 *  - the right building drawer (three key facts, one-click actions, four tabs),
 *  - keyboard shortcuts (Ctrl/Cmd+K, Escape).
 * It never builds HTML from strings: every node is created with the DOM API.
 */
import {formatDate,orderCode,statusLabel} from './maintenance-model';
import {openPalette} from './palette';
import type {BuildingStatus} from './map-status';
import {swissInt} from './ui-format';
import {escAction} from './a11y-model';

export type ShellContext={loggedIn:boolean;role:string|null;portfolio:number|null;building:number|null;hasSelection:boolean;/** v0.4.20 (M9): false = the selected building of the portfolio has no position on the map */located?:boolean};
export type MaintenanceTarget={portfolio:number;building:number|null;order?:number|null;newOrder?:boolean;
  section?:'state'|'costs'|'energy'|'alarms'|'plans';overdue?:boolean};
type Hooks={
  request:<T>(path:string,init?:RequestInit)=>Promise<T>;
  context:()=>ShellContext;
  /** Load the private workbenches for the selected building (idempotent). */
  ensureManagement:()=>void;
  centerOnSelection:()=>void;
  openMaintenanceFor:(target:MaintenanceTarget)=>void;
  isMaintenanceOpen:()=>boolean;
  closeMaintenance:()=>void;
  /** Operational counters of a portfolio building, already loaded for the map (null while unknown). */
  buildingStatus:(building:number)=>BuildingStatus|null;
};
type Tab='dossier'|'energy'|'maintenance'|'telemetry';
type Pane='search'|'layers'|'portfolio';
type Tone='ok'|'warn'|'crit'|'neutral';
type IconName='check'|'alert'|'calendar'|'info'|'target'|'wrench'|'list';

let h:Hooks|null=null;
let tab:Tab='dossier';
let factsSeq=0,maintSeq=0;

const $=<T extends HTMLElement=HTMLElement>(id:string):T=>{
  const n=document.getElementById(id);if(!n)throw new Error('Interfaccia: manca '+id);return n as T;};
function el<K extends keyof HTMLElementTagNameMap>(tag:K,cls='',text?:string):HTMLElementTagNameMap[K]{
  const n=document.createElement(tag);if(cls)n.className=cls;if(text!==undefined)n.textContent=text;return n;}

const ICONS:Record<IconName,string[]>={
  check:['M20 6 9 17l-5-5'],
  alert:['M12 3 2 20h20L12 3Z','M12 10v4','M12 17v.5'],
  calendar:['M4 6h16v14H4z','M4 10h16','M8 3v4','M16 3v4'],
  info:['M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18Z','M12 11v5','M12 7.5v.5'],
  target:['M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18Z','M12 15a3 3 0 1 0 0-6 3 3 0 0 0 0 6Z','M12 1v4','M12 19v4','M1 12h4','M19 12h4'],
  wrench:['M14.5 6.5a4 4 0 0 0 5 5L11 20a2.1 2.1 0 0 1-3-3l8.5-8.5a4 4 0 0 1-2-2Z'],
  list:['M8 6h12','M8 12h12','M8 18h12','M4 6h.01','M4 12h.01','M4 18h.01']
};
function icon(name:IconName):SVGSVGElement{
  const ns='http://www.w3.org/2000/svg';
  const svg=document.createElementNS(ns,'svg');
  svg.setAttribute('viewBox','0 0 24 24');svg.setAttribute('width','18');svg.setAttribute('height','18');
  svg.setAttribute('fill','none');svg.setAttribute('stroke','currentColor');svg.setAttribute('stroke-width','2');
  svg.setAttribute('stroke-linecap','round');svg.setAttribute('stroke-linejoin','round');svg.setAttribute('aria-hidden','true');
  for(const d of ICONS[name]){const p=document.createElementNS(ns,'path');p.setAttribute('d',d);svg.append(p);}
  return svg;
}
function button(label:string,name:IconName|null,primary:boolean,onClick:()=>void):HTMLButtonElement{
  const b=el('button','sh-btn'+(primary?' sh-primary':''));b.type='button';
  if(name)b.append(icon(name));b.append(el('span','',label));b.addEventListener('click',onClick);return b;
}
/** One shared empty / error state: plain-language message and one way forward. */
function emptyState(title:string,detail:string,action?:{label:string;run:()=>void}):HTMLElement{
  const box=el('div','sh-empty');box.append(el('strong','',title),el('p','',detail));
  if(action)box.append(button(action.label,null,true,action.run));
  return box;
}
const errorText=(e:unknown)=>String(e instanceof Error?e.message:e).replace(/^Error:\s*/,'');

/* ---------- left panel ---------- */
function setPane(pane:Pane){
  $('sidebar').dataset.pane=pane;
  document.querySelectorAll<HTMLButtonElement>('[data-sh-pane-btn]').forEach(b=>
    b.setAttribute('aria-selected',String(b.dataset.shPaneBtn===pane)));
}
export function showReturnBar(page:string){
  const label='← Torna a '+page;
  const a=document.getElementById('sh-return-workspace');
  const b=document.getElementById('sh-return-workspace-map');
  const bar=document.getElementById('sh-return-bar');
  if(a){a.hidden=false;a.textContent=label;}
  if(b){b.textContent=label;}
  if(bar)bar.hidden=false;
}
export function hideReturnBar(){
  const a=document.getElementById('sh-return-workspace');
  const bar=document.getElementById('sh-return-bar');
  if(a)a.hidden=true;
  if(bar)bar.hidden=true;
}

export function openShellPanel(pane?:Pane,focusId?:string){
  if(pane)setPane(pane);
  $('sidebar').classList.add('sh-open');$('sh-panel-toggle').setAttribute('aria-expanded','true');
  if(focusId){const n=document.getElementById(focusId);
    if(n){n.scrollIntoView({block:'nearest'});if(n instanceof HTMLInputElement||n instanceof HTMLSelectElement)n.focus();}}
}
function closePanel(){$('sidebar').classList.remove('sh-open');$('sh-panel-toggle').setAttribute('aria-expanded','false');}
const panelOpen=()=>$('sidebar').classList.contains('sh-open');

/* ---------- right drawer ---------- */
const drawerOpen=()=>$('details').classList.contains('sh-open');
function openDrawer(){$('details').classList.add('sh-open');document.body.classList.add('sh-drawer-open');}
function closeDrawer(){$('details').classList.remove('sh-open');document.body.classList.remove('sh-drawer-open');}

function block(title:string,detail:string,action:{label:string;run:()=>void}){
  const note=$('sh-private-note');note.replaceChildren(emptyState(title,detail,action));note.hidden=false;
  $('details').dataset.blocked='1';
}
function setTab(next:Tab){
  if(!h)return;
  tab=next;const drawer=$('details');drawer.dataset.tab=next;
  document.querySelectorAll<HTMLButtonElement>('[data-sh-tab]').forEach(b=>{
    const on=b.dataset.shTab===next;b.setAttribute('aria-selected',String(on));b.tabIndex=on?0:-1;});
  const note=$('sh-private-note');note.hidden=true;note.replaceChildren();delete drawer.dataset.blocked;
  if(next==='dossier')return;
  const c=h.context();
  if(!c.hasSelection){
    block('Nessun edificio selezionato','Scegli un edificio sulla mappa oppure cercalo per indirizzo o EGID.',
      {label:'Cerca un edificio',run:()=>openShellPanel('search','egid-search')});return;}
  if(!c.loggedIn){
    block('Accedi per vedere i dati gestionali','Manutenzione, energia e telemetria sono dati privati del portafoglio.',
      {label:'Accedi',run:()=>openShellPanel('portfolio','username')});return;}
  if(c.portfolio===null){
    block('Scegli un portafoglio','I dati gestionali si aprono dopo aver selezionato il portafoglio di lavoro.',
      {label:'Apri portafoglio',run:()=>openShellPanel('portfolio','portfolio')});return;}
  if(c.building===null){
    block('Edificio non in portafoglio','Questo edificio è nel catalogo pubblico REA, ma non nel portafoglio selezionato: non ha ordini, misure né allarmi.',
      {label:'Vedi gli edifici del portafoglio',run:()=>openShellPanel('portfolio')});return;}
  h.ensureManagement();
  if(next==='maintenance')void loadMaintenance();
}

/** A notice of the drawer. With `go` it is a button that opens the page where the matter is handled. */
function fact(tone:Tone,name:IconName,textValue:string,go?:()=>void):HTMLElement{
  const row=el(go?'button':'div','sh-fact');row.dataset.tone=tone;row.append(icon(name),el('span','',textValue));
  if(go){(row as HTMLButtonElement).type='button';row.classList.add('sh-fact-link');row.append(el('span','sh-fact-go','Apri'));row.addEventListener('click',go);}
  return row;
}
type AlarmList={case_total:number};
type PlanList={plans:Array<{title:string;next_due_on:string|null;overdue:number}>;plan_total:number};
type OrderRow={id:number;title:string;status:string;priority:string;due_on:string|null};
type OrderList={orders:OrderRow[];order_total:number};

async function loadFacts(){
  if(!h)return;
  const seq=++factsSeq;const c=h.context();
  const facts=$('sh-facts'),actions=$('sh-actions');
  if(c.building!==null&&c.located===false){
    // v0.4.20 (M9): a building without a position cannot be centred: the card says so, and whoever can write gets «Posiziona»
    const none=el('p','sh-nopos','Senza posizione: non compare sulla mappa.');actions.replaceChildren(none);
    if(c.loggedIn&&c.role!=='ANALYST'){const place=button('Posiziona','target',true,()=>window.dispatchEvent(new CustomEvent('swissfm:position-open',{detail:{buildingId:c.building}})));
      place.setAttribute('aria-label',`Posiziona l’edificio selezionato`);actions.append(place);}
  }else actions.replaceChildren(button('Centra sulla mappa','target',false,()=>h?.centerOnSelection()));
  renderKeyFacts(c.loggedIn&&c.portfolio!==null&&c.building!==null?h.buildingStatus(c.building):null);
  if(!c.hasSelection){facts.replaceChildren();actions.replaceChildren();return;}
  if(!c.loggedIn||c.portfolio===null||c.building===null){
    facts.replaceChildren(fact('neutral','info',c.loggedIn&&c.portfolio!==null
      ?'Edificio del catalogo pubblico: non è nel portafoglio selezionato'
      :'Edificio del catalogo pubblico REA'));
    return;
  }
  const pid=c.portfolio,bid=c.building;
  // The drawer is the hub of the building: one button per page of the workspace, opened on this building.
  const hub=el('div','sh-hub');hub.setAttribute('role','group');hub.setAttribute('aria-label','Apri nel gestionale');
  hub.append(el('span','sh-hub-label','Apri nel gestionale'));
  for(const [label,section] of [['Interventi',undefined],['Costi','costs'],['Energia','energy'],['Stato','state']] as Array<[string,MaintenanceTarget['section']]>){
    const b=el('button','sh-hub-btn',label);b.type='button';b.addEventListener('click',()=>h?.openMaintenanceFor({portfolio:pid,building:bid,section}));hub.append(b);}
  actions.append(hub);
  if(c.role!=='ANALYST')actions.prepend(button('Segnala guasto','wrench',true,()=>h?.openMaintenanceFor({portfolio:pid,building:bid,newOrder:true})));
  facts.replaceChildren(fact('neutral','info','Caricamento dello stato dell’edificio…'));
  const [alarms,plans]=await Promise.allSettled([
    h.request<AlarmList>(`/api/fm/${pid}/alarms?building=${bid}&status=RAISED,ACKNOWLEDGED&page_size=1`),
    h.request<PlanList>(`/api/fm/${pid}/plans?building=${bid}&status=ACTIVE&page_size=1`)]);
  if(seq!==factsSeq)return;
  const rows:HTMLElement[]=[];
  if(alarms.status==='fulfilled'){
    const n=alarms.value.case_total;
    rows.push(n>0?fact('crit','alert',n===1?'1 allarme aperto':`${n} allarmi aperti`,()=>h?.openMaintenanceFor({portfolio:pid,building:bid,section:'alarms'})):fact('ok','check','Nessun allarme aperto'));
  }else rows.push(fact('neutral','info','Stato allarmi non disponibile'));
  if(plans.status==='fulfilled'){
    const p=plans.value.plans[0];
    if(!p||!p.next_due_on)rows.push(fact('neutral','calendar','Nessuna manutenzione periodica pianificata'));
    else if(p.overdue)rows.push(fact('crit','calendar',`Manutenzione in ritardo dal ${formatDate(p.next_due_on)}: ${p.title}`,()=>h?.openMaintenanceFor({portfolio:pid,building:bid,section:'plans'})));
    else rows.push(fact('warn','calendar',`Prossima manutenzione il ${formatDate(p.next_due_on)}: ${p.title}`,()=>h?.openMaintenanceFor({portfolio:pid,building:bid,section:'plans'})));
  }else rows.push(fact('neutral','info','Scadenze di manutenzione non disponibili'));
  if(alarms.status==='rejected'||plans.status==='rejected'){
    const retry=el('button','sh-link','Riprova');retry.type='button';retry.addEventListener('click',()=>void loadFacts());rows.push(retry);
  }
  facts.replaceChildren(...rows);
}

async function loadMaintenance(){
  if(!h)return;
  const seq=++maintSeq;const c=h.context();const box=$('sh-maint');
  if(c.portfolio===null||c.building===null){box.replaceChildren();return;}
  const pid=c.portfolio,bid=c.building;
  box.replaceChildren(el('p','sh-muted','Caricamento degli ordini aperti…'));
  try{
    const data=await h.request<OrderList>(`/api/fm/${pid}/orders?building=${bid}&status=DRAFT,OPEN,ASSIGNED,IN_PROGRESS,DONE&sort=due_on&dir=asc&page_size=8`);
    if(seq!==maintSeq)return;
    box.replaceChildren();
    const head=el('div','sh-section-head');
    head.append(el('h3','',data.order_total===1?'1 ordine aperto':`${data.order_total} ordini aperti`));
    head.append(button('Tutti gli ordini','list',false,()=>h?.openMaintenanceFor({portfolio:pid,building:bid})));
    box.append(head);
    if(data.orders.length===0){
      box.append(emptyState('Nessun ordine aperto','Per questo edificio non ci sono interventi in corso.',
        c.role==='ANALYST'?undefined:{label:'Segnala guasto',run:()=>h?.openMaintenanceFor({portfolio:pid,building:bid,newOrder:true})}));
      return;
    }
    const list=el('ul','sh-order-list');
    for(const o of data.orders){
      const item=el('li');const open=el('button','sh-order');open.type='button';
      const line=el('span','sh-order-main');line.append(el('strong','',orderCode(o.id)),el('span','',o.title));
      const meta=el('span','sh-order-meta',[statusLabel(o.status),o.due_on?'scadenza '+formatDate(o.due_on):'senza scadenza'].join(' · '));
      open.append(line,meta);
      open.addEventListener('click',()=>h?.openMaintenanceFor({portfolio:pid,building:bid,order:o.id}));
      item.append(open);list.append(item);
    }
    box.append(list);
    if(data.order_total>data.orders.length)box.append(el('p','sh-muted',`Mostrati i primi ${data.orders.length} per scadenza.`));
  }catch(e){
    if(seq!==maintSeq)return;
    box.replaceChildren(emptyState('Ordini non disponibili',errorText(e),{label:'Riprova',run:()=>void loadMaintenance()}));
  }
}

/* ---------- called by main.ts ---------- */
/** A building was selected (public REA point or private portfolio building). */
/** Three numbers at the top of the drawer: what is open, what is late, what is alarming. */
function renderKeyFacts(s:BuildingStatus|null){
  const box=$('sh-keyfacts');box.replaceChildren();
  if(!s)return;
  const c=h?.context();const g=s.condition_worst_grade??null;
  const where=c&&c.portfolio!==null&&c.building!==null?{portfolio:c.portfolio,building:c.building}:null;
  // Each figure is a way in: the count opens the list it counts, already filtered on this building.
  const cell=(value:number,label:string,tone:Tone,target:Partial<MaintenanceTarget>)=>{
    const d=el(where?'button':'div','sh-keyfact');d.dataset.tone=value>0?tone:'neutral';
    d.append(el('strong','',swissInt(value)),' ',el('span','',label));/* v0.4.19: space so the visible text is contained in the accessible name */
    if(where&&d instanceof HTMLButtonElement){d.type='button';d.setAttribute('aria-label',`${value} ${label}: apri l’elenco`);
      d.addEventListener('click',()=>h?.openMaintenanceFor({...where,...target}));}
    return d;};
  box.append(cell(s.orders_open,s.orders_open===1?'intervento aperto':'interventi aperti','neutral',{}),
    cell(s.orders_overdue,'in ritardo','crit',{overdue:true}),cell(s.alarms_open,s.alarms_open===1?'allarme aperto':'allarmi aperti','crit',{section:'alarms'}));
  // State of conservation: its own line and its own page. The map colour keeps meaning "something to do today".
  if(c&&c.portfolio!==null&&c.building!==null){
    const pid=c.portfolio,bid=c.building;
    const link=el('button','sh-condition');link.type='button';link.dataset.grade=g===null?'none':String(g);
    link.append(el('span','',g===null?'Stato di conservazione: non valutato':`Stato di conservazione: voto peggiore ${g} · ${['','ottimo','buono','discreto','scadente','critico'][g]??''}`),el('span','sh-condition-go','Apri'));
    link.addEventListener('click',()=>h?.openMaintenanceFor({portfolio:pid,building:bid,section:'state'}));box.append(link);
  }
}
/** The map reloaded the building states: refresh the numbers of the open drawer. */
/** The selection is gone (year or territory changed and the building is not there any more): the drawer goes with it. */
export function shellCloseDrawer(){closeDrawer();}
export function shellStatusChanged(){
  if(!h)return;const c=h.context();
  renderKeyFacts(c.loggedIn&&c.portfolio!==null&&c.building!==null?h.buildingStatus(c.building):null);
}
export function shellSelectionChanged(){
  if(!h)return;
  openDrawer();setTab(h.context().building===null&&tab!=='dossier'?'dossier':tab);void loadFacts();
}
/** Session or portfolio changed: re-evaluate what the drawer may show without opening it. */
export function shellContextChanged(){
  if(!h)return;
  const c=h.context();
  $('sh-login-open').hidden=c.loggedIn;$('whoami').hidden=!c.loggedIn;
  if(!c.hasSelection){closeDrawer();return;}
  setTab(tab);void loadFacts();
}
/** Bring an existing control into view, opening the surface that contains it. */
export function shellReveal(id:string){
  const n=document.getElementById(id);if(!n)return;
  if($('sidebar').contains(n)){
    const pane=(n.closest<HTMLElement>('[data-sh-pane]')?.dataset.shPane??'search').split(' ')[0] as Pane;
    openShellPanel(pane,id);return;
  }
  if($('details').contains(n)){
    const panel=n.closest<HTMLElement>('[data-sh-tabpanel]')?.dataset.shTabpanel??'dossier';
    // The shared energy/telemetry panel shows the analytics under "Energia" and every form under "Telemetria".
    const shared=panel.split(' ').includes('telemetry');
    openDrawer();setTab(id==='telemetry-workbench'?'energy':shared?(n.closest('.ae-analytics')?'energy':'telemetry'):panel.split(' ')[0] as Tab);
    if(!$('details').dataset.blocked)n.scrollIntoView({block:'start'});
  }
}

export function initShell(hooks:Hooks){
  h=hooks;
  $('sh-panel-toggle').addEventListener('click',()=>{if(panelOpen())closePanel();else openShellPanel();});
  $('sh-panel-close').addEventListener('click',closePanel);
  $('sh-search-open').addEventListener('click',openPalette);
  $('sh-login-open').addEventListener('click',()=>openShellPanel('portfolio','username'));
  document.querySelectorAll<HTMLButtonElement>('[data-sh-pane-btn]').forEach(b=>
    b.addEventListener('click',()=>setPane(b.dataset.shPaneBtn as Pane)));
  $('sh-drawer-close').addEventListener('click',closeDrawer);
  $('sh-drawer-wide').addEventListener('click',()=>{
    const wide=$('details').classList.toggle('sh-wide');
    $('sh-drawer-wide').setAttribute('aria-pressed',String(wide));});
  const tabs=[...document.querySelectorAll<HTMLButtonElement>('[data-sh-tab]')];
  tabs.forEach((b,i)=>{
    b.addEventListener('click',()=>setTab(b.dataset.shTab as Tab));
    b.addEventListener('keydown',ev=>{
      if(ev.key!=='ArrowRight'&&ev.key!=='ArrowLeft')return;
      ev.preventDefault();
      const next=tabs[(i+(ev.key==='ArrowRight'?1:tabs.length-1))%tabs.length];
      next.focus();setTab(next.dataset.shTab as Tab);});
  });
  document.addEventListener('keydown',ev=>{
    if((ev.ctrlKey||ev.metaKey)&&!ev.altKey&&ev.key.toLowerCase()==='k'){
      ev.preventDefault();openPalette();return;}
    if(ev.key!=='Escape'||document.querySelector('dialog[open]'))return;
    if(h?.isMaintenanceOpen()){
      // v0.4.28 · in a field or a select the first Esc only leaves it (the text stays, a search field is not cleared); then the next one goes back to the map
      const act=escAction({target:ev.target as HTMLElement|null,dialogOpen:false,defaultPrevented:ev.defaultPrevented});
      if(act==='blur'){ev.preventDefault();const f=ev.target as HTMLElement;f.blur();if(f.closest('#maint-view'))document.querySelector<HTMLElement>('#maint-view .mt-head h1')?.focus({preventScroll:true});}
      else if(act==='close')h.closeMaintenance();
      return;}   // v0.4.20: Esc already used on the map beside the workspace (split-layout.ts) does not close it
    if(panelOpen()){closePanel();return;}
    if(drawerOpen())closeDrawer();
  });
  setPane('search');setTab('dossier');shellContextChanged();
}
