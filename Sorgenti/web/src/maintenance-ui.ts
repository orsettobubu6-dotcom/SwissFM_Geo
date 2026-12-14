/** SwissFM v0.3.6 — Manutenzione: portfolio-wide orders, timeline, plans, controls, alarms.
 *  Rules (state machine, four-eyes, scope) stay enforced by the backend. */
import {FILTERS,actionLabel,alarmSeverityLabel,alarmSeverityTone,alarmStatusLabel,buildingLine,
  buildOrderQuery,canRecordWork,controlResultLabel,countLabel,createdByLabel,eventKindLabel,formatDate,personLabel,
  formatMinutes,isOverdue,isStrongPriority,orderCode,planStatusLabel,priorityLabel,statusLabel,
  statusParam,statusTone,typeLabel,type AlarmCase,type FilterKey,type MaintenanceControl,
  type MaintenancePlan,type OrderEvent,type TransitionFlag,type WorkOrder} from './maintenance-model';
import {decisionActions} from './contract-ui';
import {decisionSummary,lateStatusText} from './contract-model';
import {TODO_STATUSES,dueLabel,greeting,todaySummary,contractAlerts,contractAlertText,contractAlertTone,type ContractAlert} from './maintenance-model';
import {initEnergy,loadEnergy,resetEnergy,snapshotEnergy,applyEnergySnapshot,redrawEnergyForMap} from './energy-ui';
import {initCosts,loadCosts,resetCosts,snapshotCosts,applyCostsSnapshot,showDraftBudgets,redrawCostsForMap} from './costs-ui';
import {initListWindow,openApprovals,openSchedule,refreshListWindow,redrawListWindowForMap} from './list-window';
import {approvalButtons} from './list-model';
import {initCondition,loadCondition,resetCondition,redrawConditionForMap} from './condition-ui';
import {addTally,countOf,initPageMap,keepRows,mapScope,markRow,noteBuilding,onRedrawWindow,reportTally,resetHover,showOnMap,syncBar,syncListening,syncMap,type Tally} from './page-map';
import {mapLink} from './map-link';
import {initDiagnostics,loadDiagnostics,loadRegistry,resetDiagnostics} from './diagnostics-ui';
import {invoiceActions} from './invoice-ui';
import {opsToneClass} from './ops-tone';
import {approvalsTotal,kpiItems,kpiItemsForBuilding,type BuildingFigures,type KpiItem,type KpiQueue} from './kpi-model';
import {chf,personInitials,swissInt,swissNumber} from './ui-format';
import {BASE_TITLE,SHORTCUTS_KEY,accountLabel,shortcutAllowed,shortcutsOn,undoHold,undoRelease,undoStart,undoWait,viewTitle,type UndoClock} from './a11y-model';
import {cloneViewState,defaultViewState,pageTitle,parseStoredViewState,parseViewState,serializeViewState,
  type ViewSection,type WorkspaceViewState} from './workspace-view-state';
import {ORDER_TEMPLATES,groupOrders,quickAction,type BoardGroup} from './maintenance-model';
import {BOARD_COLUMNS,SMART_CHIPS,autoEvidence,boardColumn,boardMove,chipQuery,defaultDueDate,
  type BoardColumn,type ChipKey,type ChipQuery,type OrderCounts} from './maintenance-model';

type Caller=<T>(url:string,init?:RequestInit)=>Promise<T>;
type Session={id:number;username:string;role:string;display_name?:string|null;csrf?:string}|null;
type Hooks={request:Caller;session:()=>Session;notice:(m:string,kind?:'error')=>void;
  showMap:(mode:'strategy'|'management',focus?:string)=>void;logout:()=>Promise<void>;toggleTheme:()=>void;
  updateSession:(patch:Partial<NonNullable<Session>>)=>void;
  /** Close the sheet, centre the building on the map and open its drawer. */
  showBuilding:(portfolio:number,building:number)=>void;
  /** Close the sheet and open one form of the building drawer, unfolded and optionally pre-filled. */
  openBuildingPanel:(portfolio:number,building:number,anchor:string,fill?:Record<string,string>)=>void;
  /** v0.4.6: opens the invoice window above the current page. */
  newInvoice:(building:number|null)=>void;
  /** The sheet was closed: what the map shows may be out of date. The context says which building and year the user was on. */
  closed?:(context:WorkspaceContext)=>void;
  /** What the map is on right now. Read every time the workspace opens, whatever opens it (button, search, address). */
  mapContext?:()=>WorkspaceContext;
  /** v0.4.11: the workspace changed portfolio: the map follows, so that the two never show different portfolios. */
  portfolioChanged?:(portfolio:number|null)=>void;
  showReturn?:(label:string)=>void;hideReturn?:()=>void};
/** v0.3.20: one building and one fiscal year shared by the map and the workspace. */
export type WorkspaceContext={portfolio:number|null;building:number|null;year:number};
type Building={id:number;name:string;municipality:string;egid:number|null;/** v0.4.20: null = the building has no position yet */lat?:number|null;lon?:number|null};
type Evidence={id:number;filename:string;resource_kind:string;resource_id:number;sha256:string;byte_length:number;evidence_ref?:string};
type ListData={orders:WorkOrder[];order_total:number;page:number;page_size:number;has_more:boolean};
type OrderDetail=WorkOrder&{description?:string;evidence_ref?:string;notes?:Array<{note:string;to_status:string;at_utc:string;actor_username:string}>;
  evidences?:Evidence[];time_entries?:Array<{id:number;performed_on:string;technician:string;minutes:number;evidence_ref:string;actor_username:string}>;
  next_transitions?:TransitionFlag[];four_eyes_required?:boolean;four_eyes_blocked?:boolean;read_only?:boolean;closed_by?:{id:number;username:string}|null};
type Queue={work_orders_open:number;work_orders_overdue:number;maintenance_plans_due:number;contract_terms_90d:number};
type Section=ViewSection;
type Assignee={id:number;username:string;display_name?:string|null;role:string;you:boolean};
type BoardData={open:WorkOrder[];openTotal:number;closed:WorkOrder[];closedTotal:number};
type InboxOrder={id:number;title:string;priority:string;status:string;due_on:string|null;assignee:string|null;building_id:number;
  building_name:string|null;building_municipality:string|null;overdue:boolean;created_by_you:boolean};
type Inbox={due:{total:number;orders:InboxOrder[]};approvals:{orders_total:number;orders:InboxOrder[];invoices_total:number;
  invoices:Array<{id:number;building_id?:number|null;supplier:string;document_ref:string;document_type:string;document_date:string;gross_chf:string;created_by_you:boolean}>;
  budgets_total:number;budgets:Array<{id:number;building_id?:number|null;fiscal_year:number;cost_type:string;amount_chf:string;building_name:string|null;created_by_you:boolean}>;
  investments_total?:number;investments?:Array<{id:number;building_id:number;building_name:string|null;title:string;planned_year:number;amount_chf:string;created_by_you:boolean}>}};

let h:Hooks;
const st={portfolio:null as number|null,building:null as number|null,year:new Date().getFullYear(),page:1,pageSize:25,
  filter:'ALL' as FilterKey,search:'',priority:'',overdue:false,data:null as ListData|null,selected:loadUi().selected,
  detail:null as OrderDetail|null,events:[] as OrderEvent[],buildings:[] as Building[],buildingsFor:null as number|null,seq:0,
  section:'today' as Section,planPage:1,plans:[] as MaintenancePlan[],planTotal:0,planMore:false,planSelected:null as number|null,
  controlPage:1,controls:[] as MaintenanceControl[],controlTotal:0,controlMore:false,controlSelected:null as number|null,
  alarmPage:1,alarms:[] as AlarmCase[],alarmTotal:0,alarmMore:false,alarmStatus:'',alarmSeverity:'',
  alarmSelected:null as number|null,canCreateWo:false,
  chip:loadUi().chip,counts:null as OrderCounts|null,view:loadView(),group:loadGroup(),board:null as BoardData|null,assignees:[] as Assignee[]};
const $=<T extends HTMLElement=HTMLElement>(id:string)=>{const n=document.getElementById(id);if(!n)throw new Error('Manutenzione: manca '+id);return n as T;};
function el<K extends keyof HTMLElementTagNameMap>(tag:K,cls='',text?:string):HTMLElementTagNameMap[K]{
  const n=document.createElement(tag);if(cls)n.className=cls;if(text!==undefined)n.textContent=text;return n;}
const today=()=>{const d=new Date();return `${d.getFullYear()}-${String(d.getMonth()+1).padStart(2,'0')}-${String(d.getDate()).padStart(2,'0')}`;};
const isUnauthorized=(e:unknown)=>/HTTP 401|MissingSession/i.test(String(e));
const errText=(e:unknown)=>String(e instanceof Error?e.message:e).replace(/^Error:\s*/,'');
async function post<T>(url:string,body:unknown,idempotent=false):Promise<T>{
  const headers:Record<string,string>={};if(idempotent)headers['Idempotency-Key']=crypto.randomUUID()+':swissfm-mt';
  return h.request<T>(url,{method:'POST',headers,body:JSON.stringify(body)});
}
function roleLabel(r:string){return r==='ADMIN'?'Amministratore':r==='MANAGER'?'Manager':r==='ANALYST'?'Analista (sola lettura)':r;}
function handleError(e:unknown,where:string){
  if(isUnauthorized(e)){h.notice('Sessione scaduta: accedi di nuovo.','error');$('mt-login').hidden=false;$('mt-work').hidden=true;return;}
  renderEmpty(`${where}: ${errText(e)}`);
}
export function isMaintenanceOpen(){return !$('maint-view').hidden;}
/** v0.4.11: the portfolio and the buildings the workspace is showing. Windows opened from the workspace act on these,
 *  never on whatever the map underneath happens to have selected. */
export function workspacePortfolio():number|null{return st.portfolio;}
export function workspaceBuildings():readonly Building[]{return st.buildingsFor===st.portfolio?st.buildings:[];}
export function workspacePortfolioName():string{const o=$<HTMLSelectElement>('mt-portfolio').selectedOptions[0];return o&&o.value?(o.textContent??''):'';}
/** v0.4.20: the filter by building changed (menu, label, a click on the map): same effect everywhere: first page, read again, the map told. */
function applyBuilding(id:number|null){
  addressBuilding=null;st.building=id;$<HTMLSelectElement>('mt-building').value=id===null?'':String(id);
  st.page=1;st.planPage=1;st.controlPage=1;st.alarmPage=1;st.selected=null;
  setHash();noteBuilding();void loadSection();
}
/** v0.4.20: a building was clicked on the map: the page filters on it; the same building again takes the filter off; an id that is not
 *  of the portfolio on screen (or not read yet) is ignored. */
function pickBuilding(id:number){
  if(st.portfolio===null||st.buildingsFor!==st.portfolio||!st.buildings.some(b=>b.id===id))return;
  applyBuilding(id===st.building?null:id);
}
/** v0.4.20: the page that is open is drawn again from what it has (the map moved, or the switch changed): no request to the server. */
function redrawForMap(){
  if(!isMaintenanceOpen())return;
  if(st.section==='today')renderToday();
  else if(st.section==='costs')redrawCostsForMap();
  else if(st.section==='state')redrawConditionForMap();
  else if(st.section==='energy')redrawEnergyForMap();
  resetHover();
}
/** v0.4.6: the building the user is working on — the one chosen at the top, or the one of the order that is open. */
export function contextBuilding():number|null{
  if(st.building!==null)return st.building;
  if(st.section==='orders'&&st.selected!==null&&st.detail)return (st.detail as {building_id?:number|null}).building_id??null;
  return null;
}
/** v0.4.6: reloads what the open page shows, staying on it. */
export function reloadMaintenancePage(){if(isMaintenanceOpen()&&st.portfolio!==null){void loadSection();void refreshKpis();}refreshListWindow();
  mapLink.refresh();} // v0.4.20: the figures changed on the server: the map reads them again
/** v0.4.13: after an action from a window (invoice, verification, contract decision) the numbers at the top are read again:
 *  they stayed as they were until the portfolio was changed. */
async function refreshKpis(){
  const pid=st.portfolio;if(pid===null)return;
  const [queue,inbox]=await Promise.all([
    h.request<Queue>(`/api/fm/${pid}/queue?as_of=${today()}`).catch(()=>null),
    h.request<Inbox>(`/api/fm/${pid}/inbox`).catch(()=>null)]);
  if(st.portfolio!==pid||(!queue&&!inbox))return;
  renderKpis(queue,inbox);
}
/** v0.4.3: amounts waiting for approval written like everywhere else (CHF 60’000.00). v0.4.19: the same function as Costi and the window (de-CH wrote a straight apostrophe). */
let returnTo:Section|null=null;
let returnView:WorkspaceViewState|null=null; // v0.4.11.1: the whole address asked for while signed out, not only its page
/** v0.4.28 · Focus: opening the workspace puts it on the page title, closing it gives it back to the button that opened it (never the body). */
let openerBack:HTMLElement|null=null;
function focusHeading(){const t=document.querySelector<HTMLElement>('#maint-view .mt-head h1');if(t){t.tabIndex=-1;t.focus({preventScroll:true});}}
function rememberOpener(){const a=document.activeElement as HTMLElement|null;openerBack=a&&a!==document.body&&!$('maint-view').contains(a)?a:null;}
export function openMaintenance(section?:Section){
  // The map stays mounted underneath: maintenance is a sheet above it, not a separate page.
  const wasOpen=isMaintenanceOpen();
  if(!wasOpen){rememberOpener();if(h?.mapContext)adoptMapContext(h.mapContext());}
  $('maint-view').hidden=false;
  if(!wasOpen)focusHeading();
  if(section)st.section=section;
  setHash();syncTheme();void refreshMaintenance();
}
export function closeMaintenance(opts?:{keepHash?:boolean}){
  flushDeferred();
  $('maint-view').hidden=true;$('app').hidden=false;document.title=BASE_TITLE;
  {const back=openerBack;openerBack=null;
   queueMicrotask(()=>{const a=document.activeElement;if(a&&a!==document.body&&!$('maint-view').contains(a))return;   // something on the map already took the focus
     const t=back&&back.isConnected&&!back.closest('[hidden],[inert]')?back:document.getElementById('mode-maintenance');
     if(t&&!t.closest('[hidden],[inert]'))t.focus({preventScroll:true});});}
  if(!opts?.keepHash && location.hash.startsWith('#manutenzione'))
    quietly(()=>history.replaceState(history.state??null,'',location.pathname+location.search));
  h?.closed?.(workspaceContext());
}
let restoring=false;
let ignoreHash=false;
function quietly(fn:()=>void){ignoreHash=true;try{fn();}finally{queueMicrotask(()=>{ignoreHash=false;});}}
// v0.4.28: the scroll of the page is kept from a passive «scroll» listener instead of being read (a forced layout) at every change of page.
let scrollNode:HTMLElement|null=null;let scrollCached=0;
function shellNode(){return document.querySelector('#maint-view .mt-shell') as HTMLElement|null;}
function shellScroll(){
  const n=shellNode();if(!n)return 0;
  if(n!==scrollNode){scrollNode=n;scrollCached=n.scrollTop;n.addEventListener('scroll',()=>{scrollCached=n.scrollTop;},{passive:true});}
  return scrollCached;
}
function setShellScroll(v:number){const n=shellNode();if(n){n.scrollTop=v;if(n===scrollNode)scrollCached=n.scrollTop;}}
function currentViewState():WorkspaceViewState{
  const costs=snapshotCosts();const energy=snapshotEnergy();
  return defaultViewState({
    section:st.section,portfolio:st.portfolio,building:st.building,year:st.year,
    filter:st.filter,chip:st.chip,search:st.search,priority:st.priority,overdue:st.overdue,
    page:st.page,view:st.view,selected:st.selected,
    planPage:st.planPage,planSelected:st.planSelected??null,
    controlPage:st.controlPage,controlSelected:st.controlSelected??null,
    alarmPage:st.alarmPage,alarmStatus:st.alarmStatus,alarmSeverity:st.alarmSeverity,alarmSelected:st.alarmSelected,
    invoiceFilter:costs.invoiceFilter,invoicePage:costs.invoicePage,invoiceSelected:costs.invoiceSelected,budgetFilter:costs.budgetFilter,
    energySelected:energy.energySelected,scroll:shellScroll()});
}
function applyViewToState(view:WorkspaceViewState){
  // v0.4.11.1: an address that names no portfolio keeps the one on screen instead of falling back to the first of the list
  st.section=view.section;if(view.portfolio!==null)st.portfolio=view.portfolio;st.building=view.building;
  adoptYear(view.year);
  st.filter=view.filter as FilterKey;st.chip=view.chip as ChipKey;st.search=view.search;
  st.priority=view.priority;st.overdue=view.overdue;st.page=view.page;st.view=view.view;
  st.selected=view.selected;st.planPage=view.planPage;st.planSelected=view.planSelected;
  st.controlPage=view.controlPage;st.controlSelected=view.controlSelected;
  st.alarmPage=view.alarmPage;st.alarmStatus=view.alarmStatus;st.alarmSeverity=view.alarmSeverity;st.alarmSelected=view.alarmSelected;
  applyCostsSnapshot(view);applyEnergySnapshot({energySelected:view.energySelected});
  const search=document.getElementById('mt-search') as HTMLInputElement|null;if(search)search.value=view.search;
  // v0.4.11.1: the building menu shows what the address says (it kept the previous building while the page showed all of them)
  const bsel=document.getElementById('mt-building') as HTMLSelectElement|null;
  if(bsel){const want=st.building!==null?String(st.building):'';if([...bsel.options].some(o=>o.value===want))bsel.value=want;}
}
export function snapshotAndPushMap():WorkspaceViewState{
  const view=currentViewState();
  st.seq++;
  const packed=cloneViewState(view);
  quietly(()=>{
    history.replaceState({swissfmView:packed},'',serializeViewState(view));
    history.pushState({swissfmView:packed,swissfmOnMap:true},'','#mappa');
  });
  try{sessionStorage.setItem('swissfm-return-view',JSON.stringify(packed));}catch{/* private mode */}
  return view;
}
export async function restoreViewState(view:WorkspaceViewState){
  restoring=true;ignoreHash=true;
  try{
    applyViewToState(view);
    $('maint-view').hidden=false;
    syncTheme();
    await refreshMaintenance();
    setShellScroll(view.scroll);
    const packed=cloneViewState({...currentViewState(),scroll:view.scroll});
    history.replaceState({swissfmView:packed},'',serializeViewState(packed));
    h.hideReturn?.();
  }finally{
    queueMicrotask(()=>{restoring=false;ignoreHash=false;});
  }
}
export function returnPageTitle(){return pageTitle(st.section);}
async function onHashChange(){
  if(restoring||ignoreHash)return;
  if(location.hash.startsWith('#manutenzione')){
    const fromHash=parseViewState(location.hash);
    const fromState=parseStoredViewState((history.state as {swissfmView?:unknown}|null)?.swissfmView);
    const snap=fromState&&fromHash&&fromState.section===fromHash.section?fromState:fromHash;
    if(snap){if(!isMaintenanceOpen()){rememberOpener();$('maint-view').hidden=false;focusHeading();}await restoreViewState(snap);h.hideReturn?.();return;}
    // v0.4.28: an address of the workspace that names no readable view (it was the second listener): only the section counts
    st.section=sectionFromHash();
    if(!isMaintenanceOpen())openMaintenance(st.section);else{showSection(st.section);void loadSection();}
    return;
  }
  if(location.hash==='#mappa'||(history.state as {swissfmOnMap?:boolean}|null)?.swissfmOnMap){
    if(isMaintenanceOpen())closeMaintenance({keepHash:true});
    return;
  }
  if(isMaintenanceOpen())closeMaintenance();
}

/** Open the sheet on one building, optionally on one order or straight on the new-order dialog. */
export function workspaceContext():WorkspaceContext{return {portfolio:st.portfolio,building:st.building,year:st.year};}
/** Map → workspace: what is selected on the map (portfolio, building, fiscal year) is what the workspace opens on. */
export function adoptMapContext(context:WorkspaceContext){
  if(context.portfolio===null)return;
  if(st.portfolio!==context.portfolio){st.portfolio=context.portfolio;st.page=1;st.selected=null;}
  st.building=context.building;adoptYear(context.year);
}
function adoptYear(year:number){
  const sel=$<HTMLSelectElement>('mt-year');
  if(!Number.isFinite(year)||![...sel.options].some(o=>o.value===String(year)))return; // a year the workspace does not offer stays as it is
  sel.value=String(year);st.year=year;
}
export function openMaintenanceFor(target:{portfolio:number;building:number|null;order?:number|null;newOrder?:boolean;
  section?:'state'|'costs'|'energy'|'alarms'|'plans';overdue?:boolean;year?:number}){
  st.portfolio=target.portfolio;st.building=target.building;st.section=target.section??'orders';
  if(target.year!==undefined)adoptYear(target.year);
  st.page=1;st.filter='ALL';st.chip=target.overdue?'OVERDUE':'OPEN';st.search='';st.priority='';st.overdue=false;st.selected=target.order??null;
  $<HTMLInputElement>('mt-search').value='';$<HTMLSelectElement>('mt-priority').value='';$<HTMLInputElement>('mt-overdue').checked=false;
  $('maint-view').hidden=false;setHash();syncTheme();renderChips();
  void refreshMaintenance().then(()=>{
    if(!target.newOrder||$<HTMLButtonElement>('mt-new').disabled)return;
    openNewDialog();
  });
}
export function syncTheme(){
  const dark=document.documentElement.dataset.theme==='dark';
  const label=dark?'Tema chiaro':'Tema scuro';
  $('mt-theme').textContent=label;$('mt-theme').setAttribute('aria-pressed',String(dark));
  const acc=document.getElementById('mt-account-theme');
  if(acc){acc.textContent=label;acc.setAttribute('aria-pressed',String(dark));}
}
/** v0.4.27: a long option text is cut by the menu: every option and the closed menu carry the full text as a tooltip. */
export function titleSelect(sel:HTMLSelectElement){
  const paint=()=>{for(const o of Array.from(sel.options))o.title=o.value?o.textContent??'':'';sel.title=sel.selectedOptions[0]?.value?sel.selectedOptions[0].textContent??'':'';};
  if(!sel.dataset.titled){sel.dataset.titled='1';sel.addEventListener('change',paint);}
  paint();
}
export function resetMaintenance(){resetEnergy();resetCosts();resetCondition();resetDiagnostics();
  st.seq++;st.portfolio=null;st.building=null;st.data=null;st.selected=null;st.detail=null;st.events=[];st.buildings=[];st.page=1;
  st.plans=[];st.controls=[];st.alarms=[];st.alarmSelected=null;
  const p=$<HTMLSelectElement>('mt-portfolio');p.replaceChildren(new Option('—',''));
  $<HTMLSelectElement>('mt-building').replaceChildren(new Option('Tutti gli edifici',''));
  $('mt-rows').replaceChildren();$('mt-detail').replaceChildren();$('mt-kpis').replaceChildren();
  todayData=null;syncListening();
  if(isMaintenanceOpen())void refreshMaintenance();
}
export async function refreshMaintenance(){
  const session=h.session();
  // Asked for a page while signed out: once signed in, go back there instead of leaving the user on the map.
  if(session&&returnTo&&!isMaintenanceOpen()){const section=returnTo;returnTo=null;const view=returnView;returnView=null;if(view)applyViewToState(view);openMaintenance(section);return;}
  if(session)returnTo=null;
  const chip=$<HTMLButtonElement>('mt-user-chip');const guest=$('mt-whoami-guest');
  if(session){
    $('mt-whoami').textContent=`${personLabel(session)} · ${roleLabel(session.role)}`;
    paintAccountAvatar();
    chip.hidden=false;guest.hidden=true;
  }else{
    $('mt-whoami').textContent='Accesso richiesto';
    chip.hidden=true;guest.hidden=false;
  }
  $('mt-logout').hidden=!session;$('mt-login').hidden=!!session;$('mt-work').hidden=!session;
  syncListening(); // v0.4.20: the map is listened to only while someone is signed in
  ($<HTMLButtonElement>('mt-new')).disabled=true;
  if(!session)return;
  // After login the map is in front: do not fetch overview/queue/inbox or render hidden workspace pages.
  // That stampede contended with the first map portfolio load (browser connection limit and main-thread MapLibre work) and could leave the pane on "Caricamento...".
  // openMaintenance already calls refreshMaintenance once the sheet is actually shown.
  if(!isMaintenanceOpen()){st.seq++;return;}
  const seq=++st.seq;
  try{
    const portfolios=await h.request<Array<{id:number;name:string}>>('/api/portfolios');
    // v0.4.11.1: the menu is filled even when a newer load has started meanwhile (a page opened from its address):
    // before, that page showed its data under an empty "Portafoglio" menu.
    const stale=seq!==st.seq;
    const sel=$<HTMLSelectElement>('mt-portfolio');sel.replaceChildren(new Option(portfolios.length?'Seleziona portafoglio':'Nessun portafoglio autorizzato',''));
    portfolios.forEach(p=>sel.add(new Option(p.name,String(p.id))));
    const known=(id:number|null)=>id!==null&&portfolios.some(p=>p.id===id);
    if(st.portfolio!==null&&!known(st.portfolio)){
      // an address naming a portfolio this user cannot see: say so instead of showing an empty page
      st.portfolio=null;st.building=null;h.notice('Il portafoglio indicato nell\'indirizzo non è disponibile: sceglierne uno dall\'elenco.');
      if(stale){void loadBuildings(++st.seq).catch(e=>handleError(e,'Edifici'));return;}
    }
    let picked=false;
    if(st.portfolio===null&&portfolios.length){
      // the address wins over "the first of the list": a reload or a bookmark stays on its portfolio
      const wanted=parseViewState(location.hash)?.portfolio??null;
      st.portfolio=known(wanted)?wanted:portfolios[0].id;picked=true;
    }
    if(st.portfolio!==null)sel.value=String(st.portfolio);
    titleSelect(sel);
    h.portfolioChanged?.(st.portfolio);
    // the building list on screen must be the one of this portfolio: a portfolio changed from the address reloads it
    if(stale){if(picked||st.buildingsFor!==st.portfolio)void loadBuildings(++st.seq).catch(e=>handleError(e,'Edifici'));return;}
    await loadBuildings(seq);
  }catch(e){handleError(e,'Portafogli');}
}
async function loadBuildings(seq:number){
  const bsel=$<HTMLSelectElement>('mt-building');bsel.replaceChildren(new Option('Tutti gli edifici',''));st.buildings=[];st.buildingsFor=null;
  if(st.portfolio===null){renderKpis(null,null);renderEmpty('Seleziona un portafoglio per vedere gli interventi.');showSection(st.section);return;}
  assigneesReady=loadAssignees();   // asked together with the lists below, not after them
  if(st.section==='today')todayPrefetch={pid:st.portfolio,building:st.building,at:Date.now(),reqs:todayRequests(st.portfolio,st.building)};
  const [ov,queue,inbox]=await Promise.all([
    h.request<{buildings:Building[]}>(`/api/portfolio/${st.portfolio}/overview?year=${st.year}&region=TI`),
    h.request<Queue>(`/api/fm/${st.portfolio}/queue?as_of=${today()}`).catch(()=>null),
    h.request<Inbox>(`/api/fm/${st.portfolio}/inbox`).catch(()=>null)]);
  if(seq!==st.seq)return;
  renderKpis(queue,inbox);
  st.buildings=ov.buildings??[];st.buildingsFor=st.portfolio;
  for(const b of st.buildings)bsel.add(new Option(buildingLine(b),String(b.id)));
  if(addressBuilding&&(Date.now()>addressBuilding.until||st.portfolio!==addressBuilding.portfolio))addressBuilding=null;
  if(addressBuilding&&st.building===null&&st.buildings.some(b=>b.id===addressBuilding!.building))st.building=addressBuilding.building;
  if(st.building!==null&&!st.buildings.some(b=>b.id===st.building))st.building=null;
  if(st.building!==null)bsel.value=String(st.building);
  const nb=$<HTMLSelectElement>('mt-new-building');nb.replaceChildren();
  st.buildings.forEach(b=>nb.add(new Option(buildingLine(b),String(b.id))));
  if(st.building)nb.value=String(st.building);
  showSection(st.section);
  // v0.4.28: «Oggi» does not wait for the list of assignees to ask for its own data; it waits for it only to write names (see loadToday).
  if(st.section==='today'){await Promise.all([assigneesReady,loadSection()]);}
  else{await assigneesReady;await loadSection();}
}
let assigneesReady:Promise<void>=Promise.resolve();
async function loadSection(){
  if(kpiFor!==st.building&&(kpiQueue||kpiInbox))renderKpis(kpiQueue,kpiInbox);   // v0.4.20 (M9): the strip of numbers follows the filter by building
  noteBuilding();syncBar(); // v0.4.20: the building filter may have changed since the last drawing
  if(st.section==='today')await loadToday();
  else if(st.section==='orders')await loadOrders();
  else if(st.section==='plans')await loadPlans();
  else if(st.section==='controls')await loadControls();
  else if(st.section==='energy')await loadEnergy();
  else if(st.section==='costs')await loadCosts();
  else if(st.section==='state')await loadCondition();
  else if(st.section==='diagnostics')await loadDiagnostics();
  else if(st.section==='registry')await loadRegistry();
  else await loadAlarms();
}
function showSection(section:Section){
  st.section=section;
  document.querySelectorAll<HTMLButtonElement>('[data-mt-nav]').forEach(b=>{
    b.removeAttribute('aria-current');
    const inbox=section==='today'||section==='alarms';
    const active=section==='energy'?'energy':section==='costs'?'costs':section==='state'?'state':section==='diagnostics'?'diagnostics':section==='registry'?'registry':inbox?'today':'maintenance';
    if(b.dataset.mtNav===active)b.setAttribute('aria-current','page');
  });
  document.querySelectorAll<HTMLButtonElement>('[data-mt-tab]').forEach(b=>{
    const on=section!=='alarms'&&b.dataset.mtTab===section;
    b.setAttribute('aria-selected',String(on));
  });
  document.querySelectorAll<HTMLElement>('[data-mt-panel]').forEach(p=>{p.hidden=p.dataset.mtPanel!==section;});
  const page=section==='energy'||section==='costs'||section==='state'||section==='diagnostics'||section==='registry';
  const ysel=$<HTMLSelectElement>('mt-year');ysel.disabled=section==='energy'||section==='state'||section==='diagnostics'||section==='registry';
  ysel.title=section==='energy'?'La telemetria mostra sempre la giornata di oggi':section==='state'?'Lo stato è quello di oggi; il piano copre i prossimi dieci anni':'';
  $('mt-tabs').hidden=section==='alarms'||section==='today'||page;
  $('mt-kpis').hidden=section==='today'||page;$('mt-subtitle').hidden=section==='today';
  $('mt-subtitle').textContent=section==='today'
    ?'Che cosa richiede attenzione adesso nel portafoglio selezionato.'
    :section==='diagnostics'
    ?'Regole statistiche spiegabili sui dati già registrati. Ogni segnalazione riporta valore, riferimento e soglia.'
    :section==='registry'
    ?'Differenze tra i dati salvati e il registro federale degli edifici. Le modifiche sono proposte, mai applicate da sole.'
    :section==='state'
    ?'Stato di conservazione, vita utile dichiarata e piano degli investimenti. Nessun voto e nessun costo stimato dal programma.'
    :section==='costs'
    ?'Budget approvato e fatture verificate, per edificio. Nessuna previsione, nessun costo stimato.'
    :section==='energy'
    ?'Telemetria dell’edificio: letture, soglie e allarmi. Nessun comando verso gli impianti.'
    :section==='alarms'
    ?'Casi di allarme del portafoglio. Nessun comando verso gli impianti: solo casi già registrati.'
    :section==='plans'?'Piani di manutenzione periodica del portafoglio, distinti dagli interventi.'
    :section==='controls'?'Controlli documentati del portafoglio (esiti e scadenze).'
    :'Interventi di tutto il portafoglio. Dati gestionali privati, separati dal catasto REA.';
  const title=document.querySelector('#maint-view .mt-head h1'); if(title) title.textContent=section==='today'?'Oggi':section==='alarms'?'Allarmi':section==='energy'?'Energia':section==='costs'?'Costi':section==='state'?'Stato e investimenti':section==='diagnostics'?'Diagnostica':section==='registry'?'Registro REA':'Interventi';
  document.title=viewTitle(title?.textContent);
  ($<HTMLButtonElement>('mt-new')).hidden=section!=='orders'&&section!=='today';
  {const who=h.session();($<HTMLButtonElement>('mt-new-invoice')).hidden=!(st.portfolio!==null&&who&&who.role!=='ANALYST'&&st.buildings.length>0);}
  if(section==='orders')syncView();
  setHash();
  syncDetailOpen();
  syncMap();noteBuilding(); // v0.4.20: the map follows the page and knows the building filter
}
function setHash(){
  if(restoring)return;
  if(!isMaintenanceOpen())return;
  if(location.hash==='#mappa'||(history.state as {swissfmOnMap?:boolean}|null)?.swissfmOnMap)return;
  const view=currentViewState();
  const hash=serializeViewState(view);
  // v0.4.28: the same address with a view already stored is left alone (replaceState costs 12-23 ms on a phone)
  if(location.hash===hash&&(history.state as {swissfmView?:unknown}|null)?.swissfmView)return;
  const data={swissfmView:cloneViewState(view)};
  quietly(()=>history.replaceState(data,'',hash));
}
function sectionFromHash():Section{
  return parseViewState(location.hash)?.section??'orders';
}
/** v0.4.20 (M9): the building named by the address at the start (F5, a bookmark): applied once the buildings of its portfolio are known, for a short time and
 *  until the person chooses another building or portfolio. */
let addressBuilding:{portfolio:number;building:number;until:number}|null=null;
let kpiQueue:KpiQueue|null=null,kpiInbox:Inbox|null=null,kpiFor:number|null=null,kpiToken=0;
/** v0.4.20 (M9): the figures of one building, read when the page is filtered on it (counts, a list of due orders, plans, contract alerts). */
async function buildingFigures(pid:number,b:number):Promise<BuildingFigures>{
  const t=today();
  const [counts,due,plans,board]=await Promise.all([
    h.request<OrderCounts>(`/api/fm/${pid}/orders/counts?building=${b}`).catch(()=>null),
    h.request<{order_total:number}>(`/api/fm/${pid}/orders?${buildOrderQuery({building:b,status:TODO_STATUSES,dueTo:t,page:1,pageSize:1})}`).catch(()=>null),
    h.request<{plans:MaintenancePlan[]}>(`/api/fm/${pid}/plans?building=${b}&page=1&page_size=100`).catch(()=>null),
    h.request<ContractBoard>(`/api/fm/${pid}/contracts`).catch(()=>null)]);
  return {overdue:counts?.overdue??0,toVerify:counts?.to_verify??0,due:due?.order_total??0,
    plansDue:(plans?.plans??[]).filter(p=>!!p.overdue).length,
    contracts:board?contractAlerts(board.dated).filter(c=>c.building_id===b).length:0};
}
function renderKpis(queue:KpiQueue|null,inbox:Inbox|null){
  kpiQueue=queue;kpiInbox=inbox;kpiFor=st.building;
  const box=$('mt-kpis');
  if(st.building!==null&&st.portfolio!==null){
    // filtered on a building: its own figures, and the strip says whose they are
    const pid=st.portfolio,b=st.building,token=++kpiToken;
    void buildingFigures(pid,b).then(f=>{
      if(token!==kpiToken||st.building!==b||st.portfolio!==pid)return;
      box.replaceChildren();drawKpis(kpiItemsForBuilding(f));
      const name=workspaceBuildings().find(x=>x.id===b)?.name??'';
      const note=el('p','mt-kpi-note',`Numeri dell’edificio «${name}», non di tutto il portafoglio.`);box.append(note);
    });
    return;
  }
  kpiToken++;box.replaceChildren();
  drawKpis(kpiItems(queue,inbox?{dueTotal:inbox.due.total,approvalsTotal:approvalsTotal(inbox.approvals)}:null));
}
function drawKpis(items:KpiItem[]){
  const box=$('mt-kpis');
  for(const k of items){
    const node=k.section?el('button','mt-kpi '+opsToneClass(k.tone)):el('div','mt-kpi '+opsToneClass(k.tone));
    if(node instanceof HTMLButtonElement){
      node.type='button';
      node.addEventListener('click',()=>{
        st.section=k.section==='today'?'today':k.section==='plans'?'plans':'orders';
        if(k.chip)st.chip=k.chip;
        showSection(st.section);void loadSection();
      });
    }
    node.append(el('span','',k.caption),el('strong','',swissInt(k.value)),el('span','',k.label));
    box.append(node);
  }
}
function renderEmpty(text:string){
  $('mt-rows').replaceChildren(rowMessage('mt-rows',text,10));$('mt-count').textContent='—';$('mt-page').textContent='Pagina —';
  ($<HTMLButtonElement>('mt-prev')).disabled=true;($<HTMLButtonElement>('mt-next')).disabled=true;
  $('mt-detail').replaceChildren(el('p','mt-muted','Nessun intervento selezionato.'));
}
function rowMessage(tbodyId:string,text:string,cols:number){const tr=el('tr','mt-row-msg');const td=el('td','',text);td.colSpan=cols;tr.append(td);return tr;}
function chip(status:string){return el('span','mt-badge mt-tone-'+statusTone(status),statusLabel(status));}

async function loadOrders(){
  const session=h.session();
  ($<HTMLButtonElement>('mt-new')).disabled=!(st.portfolio&&session&&session.role!=='ANALYST'&&st.buildings.length>0);
  ($<HTMLButtonElement>('mt-new-invoice')).hidden=!(st.portfolio&&session&&session.role!=='ANALYST'&&st.buildings.length>0);
  if(st.portfolio===null){st.data=null;renderEmpty('Seleziona un portafoglio per vedere gli interventi.');return;}
  const seq=++st.seq;$('mt-rows').replaceChildren(...skeletonRows(6));
  try{
    // One chip = one server-side filter, shared by the list, the board and the counters.
    const cq=chipQuery(st.chip,today());
    const base={priority:cq.priority,building:st.building,q:st.search,overdue:cq.overdue,mine:cq.mine,dueFrom:cq.dueFrom,dueTo:cq.dueTo};
    void loadCounts();
    if(st.view==='board'){await loadBoard(seq,cq,base);return;}
    const qs=buildOrderQuery({...base,status:cq.status,page:st.page,pageSize:st.pageSize,sort:'id',dir:'desc'});
    const data=await h.request<ListData>(`/api/fm/${st.portfolio}/orders?${qs}`);
    if(seq!==st.seq)return;
    st.data=data;
    if(st.selected!==null&&!data.orders.some(o=>o.id===st.selected))st.selected=null;
    if(st.selected===null&&data.orders.length)st.selected=data.orders[0].id;
    renderList();
    await loadDetail();
  }catch(e){if(seq===st.seq)handleError(e,'Interventi');}
}
function renderChips(){
  const box=$('mt-chips');box.replaceChildren();
  for(const f of SMART_CHIPS){
    const b=el('button','mt-chip');b.type='button';b.setAttribute('aria-pressed',String(st.chip===f.key));
    b.append(el('span','',f.label));
    const n=st.counts?f.count(st.counts):null;
    if(n!==null)b.append(el('span','mt-chip-count',swissInt(n)));
    b.addEventListener('click',()=>{st.chip=f.key;st.page=1;st.selected=null;saveUi();renderChips();void loadOrders();});box.append(b);}
  renderSavedFilters(box);
}
function renderList(){
  const data=st.data;if(!data)return;
  const tbody=$('mt-rows');tbody.replaceChildren();
  if(!data.orders.length)tbody.append(rowMessage('mt-rows',data.order_total?'Nessun intervento corrisponde al filtro scelto.':'Ancora nessun intervento: creane uno con «Nuovo intervento».',10));
  const t=today();
  for(const o of data.orders){
    const tr=el('tr','mt-row'+(o.id===st.selected?' mt-row-selected':''));tr.dataset.orderId=String(o.id);markRow(tr,o.building_id);
    const c1=el('td','mt-code');const btn=el('button','mt-link',orderCode(o.id));btn.type='button';
    btn.setAttribute('aria-pressed',String(o.id===st.selected));btn.addEventListener('click',()=>{st.selected=o.id;renderList();void loadDetail();});c1.append(btn);const cM=el('td','mt-col-map');cM.append(mapButton(o.building_id));
    const c2=el('td','mt-col-title');c2.append(withTitle(el('div','mt-title',o.title),o.title),el('div','mt-sub',[typeLabel(o.order_type),createdByLabel(o)].filter(Boolean).join(' · ')));
    const cB=el('td','mt-col-optional mt-sub',o.building_name||buildingLine(o));
    const c3=el('td','mt-col-priority');const pb=priorityBadge(o.priority);if(pb)c3.append(pb);else c3.append(el('span','mt-prio-plain',priorityLabel(o.priority)));
    const c4=el('td','mt-col-status');c4.append(chip(o.status));
    const you=!!o.created_by_you;const cC=el('td','mt-col-person'+(you?' mt-you':''),createdByLabel(o));
    const c5=el('td','mt-col-optional',assigneeLabel(o.assignee));
    const late=isOverdue(o,t);const c6=el('td','mt-right mt-due'+(late?' mt-late':''));
    const due=el('div','',dueText(o,t,late));if(o.due_on)due.title=formatDate(o.due_on);c6.append(due);
    const cA=el('td','mt-col-act');const act=actionButton(o);if(act)cA.append(act);
    tr.append(c1,c2,cB,c3,c4,cC,c5,c6,cA,cM);tbody.append(tr);
  }
  $('mt-count').textContent=countLabel(data.orders.length,data.order_total,data.page_size,st.building!==null);
  const pages=Math.max(1,Math.ceil(data.order_total/data.page_size));
  $('mt-page').textContent=`Pagina ${data.page} / ${pages}`;
  ($('mt-page').parentElement as HTMLElement).hidden=pages<=1; // v0.4.27: one page only: nothing to turn
  ($<HTMLButtonElement>('mt-prev')).disabled=data.page<=1;($<HTMLButtonElement>('mt-next')).disabled=!data.has_more;
  syncDetailOpen();
}
function syncDetailOpen(){
  const open=(st.section==='orders'&&st.selected!==null)||(st.section==='alarms'&&st.alarmSelected!==null);
  $('maint-view').classList.toggle('mt-detail-open',open);
}
async function loadDetail(){saveUi();
  const box=$('mt-detail');
  if(st.portfolio===null||st.selected===null){st.detail=null;st.events=[];box.replaceChildren(el('p','mt-muted','Seleziona un codice ordine per aprire il dettaglio.'));return;}
  box.replaceChildren(el('p','mt-muted','Caricamento dettaglio…'));
  const id=st.selected,seq=st.seq;
  try{
    const [detail,ev]=await Promise.all([
      h.request<OrderDetail>(`/api/fm/${st.portfolio}/orders/${id}`),
      h.request<{events:OrderEvent[]}>(`/api/fm/${st.portfolio}/orders/${id}/events`)]);
    if(seq!==st.seq||st.selected!==id)return;
    st.detail=detail;st.events=ev.events??[];
    renderDetail();
  }catch(e){if(isUnauthorized(e)){handleError(e,'');return;}box.replaceChildren(el('p','mt-error','Dettaglio: '+errText(e)));}
}
function field(dl:HTMLElement,label:string,value:string,cls=''){const d=el('div');d.append(el('dt','',label),el('dd',cls,value));dl.append(d);}
function renderDetail(){
  const box=$('mt-detail');box.replaceChildren();box.scrollTop=0;
  const o=st.detail;if(!o){box.append(el('p','mt-muted','Seleziona un codice ordine per aprire il dettaglio.'));return;}
  const head=el('div','mt-detail-head');const top=el('div','mt-detail-top');top.append(el('span','mt-detail-code',orderCode(o.id)),chip(o.status));
  head.append(top,el('h2','',o.title),detailActions(o));box.append(head);
  announceOnce(`Dettaglio ${orderCode(o.id)} aperto`);
  const dl=el('dl','mt-fields');
  field(dl,'Tipo',typeLabel(o.order_type));field(dl,'Priorità',priorityLabel(o.priority),isStrongPriority(o.priority)?'mt-prio-strong':'');
  const late=isOverdue(o,today());field(dl,'Scadenza',formatDate(o.due_on)+(late?' · in ritardo':''),late?'mt-late':'');
  field(dl,'Assegnatario',o.assignee||'Da assegnare');
  field(dl,'Creato da',createdByLabel(o),o.created_by_you?'mt-you':'');
  field(dl,'Edificio',buildingLine(o));
  field(dl,'Creato il',formatDate(o.created_at));field(dl,'Tempo registrato',formatMinutes(o.recorded_minutes));
  if(o.closed_by)field(dl,'Chiuso da',personLabel(o.closed_by));
  box.append(dl);
  if(o.description){const d=el('div','mt-block');d.append(el('h3','','Descrizione'),el('p','',o.description));box.append(d);}
  const ev=(o.evidences??[]);
  const evBox=el('div','mt-block');evBox.append(el('h3','','Prove allegate'));
  if(ev.length){const ul=el('ul','mt-evidence');for(const e of ev){const li=el('li');const a=el('a','',e.filename);
      a.href=`/api/fm/${st.portfolio}/evidence/${e.id}`;a.setAttribute('download',e.filename);
      li.append(a,el('span','mt-sub',` · ${swissNumber(e.byte_length/1024,1)} KiB`));ul.append(li);}evBox.append(ul);}
  else evBox.append(el('p','mt-muted mt-small-text','Nessuna prova allegata a questo intervento.'));
  box.append(evBox);
  const tl=el('div','mt-block');tl.append(el('h3','','Avanzamento'));
  if(st.events.length){
    const ol=el('ol','mt-timeline');
    for(const e of st.events){
      const li=el('li','mt-tl-item');
      const dot=el('span','mt-tl-dot'+(e.kind==='status'?' mt-tl-accent':''),'');
      const body=el('div');
      body.append(el('strong','',eventKindLabel(e.kind)+(e.to_status?` · ${statusLabel(e.to_status)}`:'')));
      const meta=[personLabel({username:e.actor_username,display_name:e.actor_display_name}),formatDate(e.at),e.minutes?formatMinutes(e.minutes):'',e.filename,e.technician].filter(Boolean).join(' · ');
      body.append(el('div','mt-sub',meta));
      if(e.note)body.append(el('p','mt-tl-note',e.note));
      li.append(dot,body);ol.append(li);
    }
    tl.append(ol);
  }else tl.append(el('p','mt-muted mt-small-text','Nessun evento registrato.'));
  box.append(tl);
  if(o.four_eyes_required){const n=el('div','mt-note');n.setAttribute('role','note');
    const msg=o.four_eyes_blocked||o.created_by_you
      ?'La chiusura richiede un secondo utente: l’ordine è stato creato da te. Il controllo è eseguito dal server.'
      :'La chiusura richiede un secondo utente: chi ha creato l’ordine non può chiuderlo. Il controllo è eseguito dal server.';
    n.append(el('span','mt-note-icon','!'),el('span','',msg));box.append(n);}
  if(o.read_only){box.append(el('p','mt-muted','Sola lettura: il tuo ruolo non consente modifiche.'));return;}
  const nexts=o.next_transitions??[];
  if(nexts.length)box.append(transitionForm(o,nexts));
  if(canRecordWork(o.status))box.append(timeForm(o));
  box.append(evidenceForm(o));
  if(!nexts.length)box.append(el('p','mt-muted mt-small-text','Ordine concluso: nessun ulteriore passaggio di stato.'));
}
function input(name:string,placeholder:string,type='text',required=true){const i=el('input');i.name=name;i.type=type;i.placeholder=placeholder;i.required=required;i.setAttribute('aria-label',placeholder);return i;}
function transitionForm(o:OrderDetail,nexts:TransitionFlag[]){
  const f=el('form','mt-form mt-block');f.append(el('h3','','Passaggio di stato'));
  const note=input('note','Nota (obbligatoria)');note.maxLength=1000;
  const evidence=input('evidence_ref','Riferimento prova (obbligatorio)');evidence.maxLength=200;
  const assignee=input('assignee','Assegnatario (per «Assegna»)','text',false);assignee.maxLength=160;
  f.append(note,evidence);if(nexts.some(n=>n.status==='ASSIGNED'))f.append(assignee);
  const msg=el('p','mt-form-msg');msg.setAttribute('role','status');
  const actions=el('div','mt-actions');
  nexts.forEach((n,i)=>{const b=el('button','mt-btn '+(i===0&&n.status!=='CANCELLED'?'mt-primary':''),actionLabel(n.status));b.type='submit';b.value=n.status;
    if(n.status==='CANCELLED')b.classList.add('mt-quiet');
    if(!n.allowed){b.disabled=true;b.title=n.blocked_reason||'Operazione non consentita';}
    actions.append(b);});
  f.append(actions,msg);
  f.addEventListener('submit',async ev=>{
    ev.preventDefault();const next=((ev as SubmitEvent).submitter as HTMLButtonElement|null)?.value??nexts[0]?.status;
    if(!next)return;
    if(next==='ASSIGNED'&&!assignee.value.trim()){msg.textContent='Indica l’assegnatario.';msg.className='mt-form-msg mt-error';return;}
    setBusy(f,true);msg.textContent='Invio…';msg.className='mt-form-msg';
    try{
      await post('/api/fm/orders/transition',{portfolio_id:st.portfolio,order_id:o.id,new_status:next,note:note.value.trim(),
        evidence_ref:evidence.value.trim(),assignee:next==='ASSIGNED'?assignee.value.trim():null});
      h.notice(`${orderCode(o.id)}: ${statusLabel(next)}`);mapLink.refresh();await loadOrders();
    }catch(e){
      if(isUnauthorized(e)){handleError(e,'');return;}
      msg.textContent=(next==='CLOSED'?'Chiusura rifiutata dal server: ':'Operazione rifiutata: ')+errText(e);msg.className='mt-form-msg mt-error';
      msg.dataset.testid='mt-refusal';
    }finally{setBusy(f,false);}
  });
  return f;
}
function timeForm(o:WorkOrder){
  const f=el('form','mt-form mt-block');f.append(el('h3','','Registra tempo'));
  const row=el('div','mt-form-row');const day=input('performed_on','Data','date');day.value=today();
  const tech=input('technician','Tecnico');tech.maxLength=160;const min=input('minutes','Minuti','number');min.min='1';min.max='1440';
  row.append(day,tech,min);const evidence=input('evidence_ref','Riferimento prova');evidence.maxLength=200;
  const b=el('button','mt-btn','Registra tempo');b.type='submit';const msg=el('p','mt-form-msg');msg.setAttribute('role','status');
  f.append(row,evidence,b,msg);
  f.addEventListener('submit',async ev=>{ev.preventDefault();setBusy(f,true);
    try{await post('/api/fm/orders/time',{portfolio_id:st.portfolio,order_id:o.id,performed_on:day.value,technician:tech.value.trim(),
        minutes:Number(min.value),evidence_ref:evidence.value.trim()});h.notice('Tempo registrato');await loadOrders();}
    catch(e){msg.textContent='Registrazione rifiutata: '+errText(e);msg.className='mt-form-msg mt-error';}finally{setBusy(f,false);}});
  return f;
}
function evidenceForm(o:WorkOrder){
  const f=el('form','mt-form mt-block');f.append(el('h3','','Allega prova'));
  const file=el('input');file.type='file';file.accept='application/pdf,image/png,image/jpeg';file.required=true;file.setAttribute('aria-label','File PDF, PNG o JPEG fino a 512 KiB');
  const ref=input('evidence_ref','Riferimento documento');ref.maxLength=200;
  const b=el('button','mt-btn','Allega prova');b.type='submit';const msg=el('p','mt-form-msg');msg.setAttribute('role','status');
  f.append(file,ref,b,el('p','mt-muted mt-small-text','PDF, PNG o JPEG, massimo 512 KiB. Il file resta privato e viene scaricato come allegato.'),msg);
  f.addEventListener('submit',async ev=>{ev.preventDefault();const fl=file.files?.[0];if(!fl)return;
    if(fl.size>512*1024){msg.textContent='File oltre 512 KiB.';msg.className='mt-form-msg mt-error';return;}
    setBusy(f,true);
    try{const b64=await toBase64(fl);
      const bid=o.building_id??st.building;if(!bid){msg.textContent='Edificio mancante.';return;}
      await post('/api/fm/evidence',{portfolio_id:st.portfolio,building_id:bid,kind:'work_order',resource_id:o.id,
        filename:fl.name,media_type:fl.type,base64:b64,evidence_ref:ref.value.trim()});h.notice('Prova allegata');await loadOrders();}
    catch(e){msg.textContent='Allegato rifiutato: '+errText(e);msg.className='mt-form-msg mt-error';}finally{setBusy(f,false);}});
  return f;
}
function toBase64(file:File):Promise<string>{return new Promise((res,rej)=>{const r=new FileReader();
  r.onload=()=>res(String(r.result).split(',')[1]??'');r.onerror=()=>rej(r.error);r.readAsDataURL(file);});}
function setBusy(f:HTMLFormElement,busy:boolean){f.querySelectorAll<HTMLButtonElement|HTMLInputElement>('button,input,select,textarea').forEach(x=>x.disabled=busy);}
async function createOrder(ev:Event){
  ev.preventDefault();const form=ev.currentTarget as HTMLFormElement;const v=(n:string)=>String((form.elements.namedItem(n) as HTMLInputElement|null)?.value??'').trim();
  const bid=Number(v('building_id')||st.building||0);
  if(st.portfolio===null||!bid){h.notice('Seleziona un edificio per il nuovo intervento.');return;}
  const choice=v('assignee');const assignee=choice==='__external'?v('assignee_external'):choice;
  if(choice==='__external'&&!assignee){h.notice('Indica la ditta o il tecnico esterno.');return;}
  setBusy(form,true);
  try{const r=await post<{id:number}>('/api/fm/orders',{portfolio_id:st.portfolio,building_id:bid,asset_id:null,plan_id:null,
      title:v('title'),description:v('description'),priority:v('priority'),order_type:v('order_type'),due_on:v('due_on')||null,evidence_ref:v('evidence_ref'),assignee:assignee||null},true);
    ($<HTMLDialogElement>('mt-dialog')).close();st.page=1;st.selected=r.id??null;st.filter='ALL';st.chip='OPEN';st.search='';
    $<HTMLInputElement>('mt-search').value='';renderChips();
    h.notice(`Intervento ${orderCode(r.id)} creato in bozza`);mapLink.refresh();
    if(st.section!=='orders'){st.section='orders';showSection('orders');}
    await loadOrders();}
  catch(e){h.notice('Creazione rifiutata: '+errText(e),'error');}finally{setBusy(form,false);}
}

async function loadPlans(){
  if(st.portfolio===null)return;
  const seq=++st.seq;const body=$('mt-plan-rows');body.replaceChildren(rowMessage('mt-plan-rows','Caricamento…',5));
  try{
    const qs=new URLSearchParams({page:String(st.planPage),page_size:String(st.pageSize)});
    if(st.building)qs.set('building',String(st.building));
    const data=await h.request<{plans:MaintenancePlan[];plan_total:number;page:number;page_size:number;has_more:boolean}>(`/api/fm/${st.portfolio}/plans?${qs}`);
    if(seq!==st.seq)return;
    st.plans=data.plans??[];st.planTotal=data.plan_total;st.planMore=data.has_more;
    body.replaceChildren();
    if(!st.plans.length)body.append(rowMessage('mt-plan-rows','Nessun piano periodico in questo portafoglio.',5));
    for(const p of st.plans){
      const tr=el('tr');markRow(tr,p.building_id);
      const late=!!p.overdue;
      tr.append(withTitle(el('td','mt-title',p.title),p.title),el('td','mt-col-optional mt-sub',p.building_name||'—'),
        el('td','',`${p.interval_months} mesi`),el('td','',planStatusLabel(p.status)),
        el('td','mt-right'+(late?' mt-late':''),formatDate(p.next_due_on)+(late?' · in ritardo':'')));
      body.append(tr);
    }
    $('mt-plan-count').textContent=`${st.plans.length} di ${st.planTotal} piani nel portafoglio`;
    const pages=Math.max(1,Math.ceil((st.planTotal||1)/st.pageSize));
    $('mt-plan-page').textContent=`Pagina ${data.page} / ${pages}`;
    ($<HTMLButtonElement>('mt-plan-prev')).disabled=data.page<=1;($<HTMLButtonElement>('mt-plan-next')).disabled=!data.has_more;
  }catch(e){if(seq===st.seq)body.replaceChildren(rowMessage('mt-plan-rows',errText(e),5));}
}
async function loadControls(){
  if(st.portfolio===null)return;
  const seq=++st.seq;const body=$('mt-control-rows');body.replaceChildren(rowMessage('mt-control-rows','Caricamento…',5));
  try{
    const qs=new URLSearchParams({page:String(st.controlPage),page_size:String(st.pageSize)});
    if(st.building)qs.set('building',String(st.building));
    const data=await h.request<{controls:MaintenanceControl[];control_total:number;page:number;page_size:number;has_more:boolean}>(`/api/fm/${st.portfolio}/controls?${qs}`);
    if(seq!==st.seq)return;
    st.controls=data.controls??[];st.controlTotal=data.control_total;st.controlMore=data.has_more;
    body.replaceChildren();
    if(!st.controls.length)body.append(rowMessage('mt-control-rows','Nessun controllo documentato in questo portafoglio.',5));
    for(const c of st.controls){
      const tr=el('tr');markRow(tr,c.building_id);const late=!!c.overdue;
      tr.append(withTitle(el('td','mt-title',c.title),c.title),el('td','mt-col-optional mt-sub',c.building_name||'—'),
        el('td','',controlResultLabel(c.result)),el('td','',formatDate(c.checked_on)),
        el('td','mt-right'+(late?' mt-late':''),formatDate(c.due_on)+(late?' · in ritardo':'')));
      body.append(tr);
    }
    $('mt-control-count').textContent=`${st.controls.length} di ${st.controlTotal} controlli nel portafoglio`;
    const pages=Math.max(1,Math.ceil((st.controlTotal||1)/st.pageSize));
    $('mt-control-page').textContent=`Pagina ${data.page} / ${pages}`;
    ($<HTMLButtonElement>('mt-control-prev')).disabled=data.page<=1;($<HTMLButtonElement>('mt-control-next')).disabled=!data.has_more;
  }catch(e){if(seq===st.seq)body.replaceChildren(rowMessage('mt-control-rows',errText(e),5));}
}
const ALARM_FILTERS=[{key:'',label:'Tutti'},{key:'RAISED',label:'Aperti'},{key:'ACKNOWLEDGED',label:'Presi in carico'},{key:'RESOLVED,FALSE_POSITIVE',label:'Chiusi'}];
function renderAlarmChips(){
  const box=$('mt-alarm-chips');box.replaceChildren();
  for(const f of ALARM_FILTERS){const b=el('button','mt-chip',f.label);b.type='button';b.setAttribute('aria-pressed',String(st.alarmStatus===f.key));
    b.addEventListener('click',()=>{st.alarmStatus=f.key;st.alarmPage=1;renderAlarmChips();void loadAlarms();});box.append(b);}
}
async function loadAlarms(){
  if(st.portfolio===null)return;
  const seq=++st.seq;const body=$('mt-alarm-rows');body.replaceChildren(rowMessage('mt-alarm-rows','Caricamento…',7));
  try{
    const qs=new URLSearchParams({page:String(st.alarmPage),page_size:String(st.pageSize)});
    if(st.alarmStatus)qs.set('status',st.alarmStatus);
    if(st.alarmSeverity)qs.set('severity',st.alarmSeverity);
    if(st.building)qs.set('building',String(st.building));
    const data=await h.request<{cases:AlarmCase[];case_total:number;page:number;page_size:number;has_more:boolean;can_create_work_order?:boolean}>(`/api/fm/${st.portfolio}/alarms?${qs}`);
    if(seq!==st.seq)return;
    st.alarms=data.cases??[];st.alarmTotal=data.case_total;st.alarmMore=data.has_more;st.canCreateWo=!!data.can_create_work_order;
    if(st.alarmSelected!==null&&!st.alarms.some(a=>a.id===st.alarmSelected))st.alarmSelected=null;
    if(st.alarmSelected===null&&st.alarms.length)st.alarmSelected=st.alarms[0].id;
    renderAlarms();
  }catch(e){if(seq===st.seq)body.replaceChildren(rowMessage('mt-alarm-rows',errText(e),7));}
}
function renderAlarms(){
  const body=$('mt-alarm-rows');body.replaceChildren();
  if(!st.alarms.length)body.append(rowMessage('mt-alarm-rows',st.alarmTotal?'Nessun caso corrisponde ai filtri.':'Nessun caso di allarme in questo portafoglio.',7));
  for(const a of st.alarms){
    const tr=el('tr','mt-row'+(a.id===st.alarmSelected?' mt-row-selected':''));markRow(tr,a.building_id);
    const btn=el('button','mt-link','AL-'+String(a.id).padStart(4,'0'));btn.type='button';
    btn.addEventListener('click',()=>{st.alarmSelected=a.id;renderAlarms();});
    const s1=el('td','mt-code');s1.append(btn);
    const s3=el('td');s3.append(el('span','mt-badge mt-tone-'+alarmSeverityTone(a.severity),alarmSeverityLabel(a.severity)));
    const s4=el('td');s4.append(el('span','mt-badge mt-tone-'+(a.status==='RAISED'?'warn':a.status==='RESOLVED'?'ok':'neutral'),alarmStatusLabel(a.status)));
    const wo=a.work_order_id?orderCode(a.work_order_id):'—';
    tr.append(s1,el('td','mt-title',a.rule_code+(a.point_label?` · ${a.point_label}`:'')),el('td','mt-col-optional mt-sub',a.building_name||'—'),
      s3,s4,el('td','',wo),el('td','mt-right',formatDate(a.raised_at_utc)));
    body.append(tr);
  }
  $('mt-alarm-count').textContent=`${st.alarms.length} di ${st.alarmTotal} casi nel portafoglio`;
  const pages=Math.max(1,Math.ceil((st.alarmTotal||1)/st.pageSize));
  $('mt-alarm-page').textContent=`Pagina ${st.alarmPage} / ${pages}`;
  ($<HTMLButtonElement>('mt-alarm-prev')).disabled=st.alarmPage<=1;($<HTMLButtonElement>('mt-alarm-next')).disabled=!st.alarmMore;
  renderAlarmDetail();
  syncDetailOpen();
}
function renderAlarmDetail(){
  const box=$('mt-alarm-detail');box.replaceChildren();
  const a=st.alarms.find(x=>x.id===st.alarmSelected);
  if(!a){box.append(el('p','mt-muted','Seleziona un caso di allarme.'));return;}
  const head=el('div','mt-detail-head');const top=el('div','mt-detail-top');
  top.append(el('span','mt-detail-code','AL-'+String(a.id).padStart(4,'0')),el('span','mt-badge mt-tone-'+(a.status==='RAISED'?'warn':a.status==='RESOLVED'?'ok':'neutral'),alarmStatusLabel(a.status)));
  head.append(top,el('h2','',a.rule_code));box.append(head);
  announceOnce(`Dettaglio allarme AL-${String(a.id).padStart(4,'0')} aperto`);
  const dl=el('dl','mt-fields');
  field(dl,'Gravità',alarmSeverityLabel(a.severity));field(dl,'Punto',a.point_label||'—');
  field(dl,'Edificio',buildingLine(a));field(dl,'Sollevato',formatDate(a.raised_at_utc));
  field(dl,'Procedura',a.procedure_ref||'—');field(dl,'Chiuso',formatDate(a.closed_at_utc));
  box.append(dl);
  if(a.work_order_id){
    const p=el('p','');const b=el('button','mt-link','Apri '+orderCode(a.work_order_id));b.type='button';
    b.addEventListener('click',()=>{st.selected=a.work_order_id!;st.section='orders';showSection('orders');void loadOrders();});
    p.append(b);box.append(p);
  }else if(st.canCreateWo && a.status!=='RESOLVED' && a.status!=='FALSE_POSITIVE'){
    const f=el('form','mt-form mt-block');f.append(el('h3','','Proponi ordine di lavoro'));
    const note=input('note','Nota (obbligatoria)');const ev=input('evidence_ref','Riferimento prova');
    const btn=el('button','mt-btn mt-primary','Crea bozza da allarme');btn.type='submit';
    const msg=el('p','mt-form-msg');f.append(note,ev,btn,el('p','mt-muted mt-small-text','L’ordine nasce in bozza e resta nel portafoglio. Nessun comando verso l’impianto.'),msg);
    f.addEventListener('submit',async evnt=>{evnt.preventDefault();setBusy(f,true);
      try{const r=await post<{work_order_id:number;created:boolean}>('/api/fm/alarms/cases/work-order',
        {portfolio_id:st.portfolio,case_id:a.id,note:note.value.trim(),evidence_ref:ev.value.trim()});
        h.notice(r.created?`Bozza ${orderCode(r.work_order_id)} creata dall'allarme`:`Già collegato a ${orderCode(r.work_order_id)}`);
        mapLink.refresh();await loadAlarms();}
      catch(e){msg.textContent='Rifiutato: '+errText(e);msg.className='mt-form-msg mt-error';}
      finally{setBusy(f,false);}});
    box.append(f);
  }
}


function paintAccountAvatar(){
  const btn=document.getElementById('mt-account-open') as HTMLButtonElement|null;
  if(!btn)return;
  const s=h.session();
  btn.hidden=!s;
  const initials=s?personInitials(s.display_name||s.username):'';
  btn.textContent=initials;btn.setAttribute('aria-label',accountLabel(initials));
}
function openAccountSheet(){
  const s=h.session();if(!s)return;
  $('mt-account-name').textContent=personLabel(s);
  $('mt-account-role').textContent=roleLabel(s.role)+' · '+s.username;
  const src=$<HTMLSelectElement>('mt-year');const dest=$<HTMLSelectElement>('mt-account-year');
  dest.replaceChildren();
  for(const o of src.options)dest.add(new Option(o.text,o.value,false,o.value===src.value));
  syncTheme();
  $<HTMLDialogElement>('mt-account-dialog').showModal();
}
export function initMaintenance(hooks:Hooks){
  initListWindow({request:path=>hooks.request(path),portfolio:()=>st.portfolio,portfolioName:workspacePortfolioName,errorText:errText,
    invoiceActions,decisionActions:c=>decisionActions(c),openCosts:(year,budgets)=>openCostsFor(year,budgets),openState:openStateFor,
    openContract:building=>{if(st.portfolio!==null)hooks.openBuildingPanel(st.portfolio,building,'fm-contract-details');}});
  initCondition({request:(path,init)=>hooks.request(path,init),post:(url,body)=>post(url,body),portfolio:()=>st.portfolio,building:()=>st.building,
    chooseBuilding:(id)=>{st.building=id;$<HTMLSelectElement>('mt-building').value=id===null?'':String(id);void loadSection();},
    canAct,evidence:()=>autoEvidence(sessionName(),today()),userName:sessionName,notice:(m)=>hooks.notice(m),
    fail:(e)=>{if(isUnauthorized(e))handleError(e,'');},errorText:errText,
    openPanel:(building,anchor)=>{if(st.portfolio!==null)hooks.openBuildingPanel(st.portfolio,building,anchor);},
    showOnMap:(building)=>{const pid=st.portfolio;if(pid!==null)showOnMap(building,()=>hooks.showBuilding(pid,building));},
    newOrder:openOrderPreset,openCosts:()=>{st.section='costs';showSection('costs');void loadSection();}});
  initDiagnostics({request:(path,init)=>hooks.request(path,init),post:(url,body)=>post(url,body,true),portfolio:()=>st.portfolio,building:()=>st.building,
    chooseBuilding:(id)=>{st.building=id;$<HTMLSelectElement>('mt-building').value=id===null?'':String(id);void loadSection();},
    notice:(m,k)=>hooks.notice(m,k),fail:(e)=>{if(isUnauthorized(e))handleError(e,'');},errorText:errText,
    open:(section,building)=>{if(building!==null){st.building=building;$<HTMLSelectElement>('mt-building').value=String(building);}st.section=section;showSection(section);void loadSection();}});
  initCosts({request:(path,init)=>hooks.request(path,init),post:(url,body)=>post(url,body),portfolio:()=>st.portfolio,building:()=>st.building,year:()=>st.year,
    chooseBuilding:(id)=>{st.building=id;$<HTMLSelectElement>('mt-building').value=id===null?'':String(id);void loadSection();},
    canAct,evidence:()=>autoEvidence(sessionName(),today()),notice:(m)=>hooks.notice(m),fail:(e)=>{if(isUnauthorized(e))handleError(e,'');},errorText:errText,viewChanged:setHash,
    openPanel:(building,anchor)=>{if(st.portfolio!==null)hooks.openBuildingPanel(st.portfolio,building,anchor);},
    showOnMap:(building)=>{const pid=st.portfolio;if(pid!==null)showOnMap(building,()=>hooks.showBuilding(pid,building));},
    newInvoice:(building)=>hooks.newInvoice(building),
    openState:()=>{st.section='state';showSection('state');void loadSection();}});
  initEnergy({request:(path,init)=>hooks.request(path,init),post:(url,body)=>post(url,body),
    portfolio:()=>st.portfolio,building:()=>st.building,year:()=>st.year,buildings:()=>st.buildings,
    chooseBuilding:(id)=>{st.building=id;$<HTMLSelectElement>('mt-building').value=String(id);void loadSection();},
    canAct,evidence:()=>autoEvidence(sessionName(),today()),openOrder,notice:(m,k)=>hooks.notice(m,k),
    fail:(e)=>{if(isUnauthorized(e))handleError(e,'');},errorText:errText,
    openPanel:(building,anchor)=>{if(st.portfolio!==null)hooks.openBuildingPanel(st.portfolio,building,anchor);},
    showOnMap:(building)=>{const pid=st.portfolio;if(pid!==null)showOnMap(building,()=>hooks.showBuilding(pid,building));}});
  h=hooks;
  initPageMap({listening:()=>isMaintenanceOpen()&&!!hooks.session(),isOpen:isMaintenanceOpen,section:()=>st.section,year:()=>st.year,
    buildings:()=>workspaceBuildings().map(b=>({id:b.id,name:b.name,located:b.lat!=null&&b.lon!=null})),building:()=>st.building,
    pick:pickBuilding,clearBuilding:()=>applyBuilding(null),redraw:redrawForMap,notice:m=>hooks.notice(m)});
  onRedrawWindow(redrawListWindowForMap);
  const ysel=$<HTMLSelectElement>('mt-year');const y=new Date().getFullYear();
  for(let i=y+1;i>=y-5;i--)ysel.add(new Option(String(i),String(i)));ysel.value=String(st.year);
  renderChips();renderAlarmChips();
  $('mt-portfolio').addEventListener('change',()=>{const v=$<HTMLSelectElement>('mt-portfolio').value;st.portfolio=v?Number(v):null;h.portfolioChanged?.(st.portfolio);
    addressBuilding=null;st.building=null;st.page=1;st.planPage=1;st.controlPage=1;st.alarmPage=1;st.selected=null;void loadBuildings(++st.seq).catch(e=>handleError(e,'Edifici'));});
  $('mt-building').addEventListener('change',()=>{const v=$<HTMLSelectElement>('mt-building').value;applyBuilding(v?Number(v):null);});
  ysel.addEventListener('change',()=>{st.year=Number(ysel.value);syncMap();void loadBuildings(++st.seq).catch(e=>handleError(e,'Edifici'));});
  let searchTimer:number|null=null;
  $('mt-search').addEventListener('input',()=>{st.search=$<HTMLInputElement>('mt-search').value;st.page=1;renderChips();
    if(searchTimer)clearTimeout(searchTimer);searchTimer=window.setTimeout(()=>void loadOrders(),280);});
  $('mt-priority').addEventListener('change',()=>{st.priority=$<HTMLSelectElement>('mt-priority').value;st.page=1;void loadOrders();});
  $('mt-overdue').addEventListener('change',()=>{st.overdue=$<HTMLInputElement>('mt-overdue').checked;st.page=1;void loadOrders();});
  $('mt-prev').addEventListener('click',()=>{if(st.page>1){st.page--;st.selected=null;void loadOrders();}});
  $('mt-next').addEventListener('click',()=>{if(st.data?.has_more){st.page++;st.selected=null;void loadOrders();}});
  $('mt-plan-prev').addEventListener('click',()=>{if(st.planPage>1){st.planPage--;void loadPlans();}});
  $('mt-plan-next').addEventListener('click',()=>{if(st.planMore){st.planPage++;void loadPlans();}});
  $('mt-control-prev').addEventListener('click',()=>{if(st.controlPage>1){st.controlPage--;void loadControls();}});
  $('mt-control-next').addEventListener('click',()=>{if(st.controlMore){st.controlPage++;void loadControls();}});
  $('mt-alarm-prev').addEventListener('click',()=>{if(st.alarmPage>1){st.alarmPage--;void loadAlarms();}});
  $('mt-alarm-next').addEventListener('click',()=>{if(st.alarmMore){st.alarmPage++;void loadAlarms();}});
  $('mt-alarm-severity').addEventListener('change',()=>{st.alarmSeverity=$<HTMLSelectElement>('mt-alarm-severity').value;st.alarmPage=1;void loadAlarms();});
  $('mt-new').addEventListener('click',openNewDialog);
  $('mt-new-invoice').addEventListener('click',()=>hooks.newInvoice(contextBuilding()));
  $('mt-new-assignee').addEventListener('change',()=>{
    const external=$<HTMLSelectElement>('mt-new-assignee').value==='__external';
    $('mt-new-external-wrap').hidden=!external;if(external)$<HTMLInputElement>('mt-new-external').focus();});
  $('mt-new-due').addEventListener('input',()=>{dueTouched=true;});
  document.querySelectorAll<HTMLInputElement>('#mt-new-form input[name="priority"]').forEach(r=>r.addEventListener('change',syncNewDefaults));
  $('mt-undo-btn').addEventListener('click',undoDeferred);
  {const u=$('mt-undo');
   u.addEventListener('mouseenter',()=>{undoHover=true;undoSync();});u.addEventListener('mouseleave',()=>{undoHover=false;undoSync();});
   u.addEventListener('focusin',()=>{undoFocus=true;undoSync();});u.addEventListener('focusout',ev=>{if(!u.contains(ev.relatedTarget as Node|null)){undoFocus=false;undoSync();}});}
  {const on=$<HTMLInputElement>('mt-keys-on');on.checked=keysEnabled();on.addEventListener('change',()=>{setKeysEnabled(on.checked);});
   $('mt-help-dialog').addEventListener('close',()=>{on.checked=keysEnabled();window.setTimeout(()=>{if(!$('maint-view').hidden&&(!document.activeElement||document.activeElement===document.body))focusHeading();},0);});}
  $('mt-help').addEventListener('click',()=>$<HTMLDialogElement>('mt-help-dialog').showModal());
  document.addEventListener('keydown',onShortcut);
  window.addEventListener('pagehide',flushDeferred);
  $('mt-group').addEventListener('change',()=>{
    const v=$<HTMLSelectElement>('mt-group').value;st.group=v==='building'||v==='assignee'?v:'none';
    try{localStorage.setItem('swissfm.mt.group',st.group);}catch{/* not kept */}
    if(st.board)renderBoard();});
  $('mt-save-cancel').addEventListener('click',()=>$<HTMLDialogElement>('mt-save-dialog').close());
  $('mt-save-form').addEventListener('submit',saveCurrentFilter);
  window.addEventListener('afterprint',()=>{document.documentElement.classList.remove('mt-printing');});
  $('mt-view-list').addEventListener('click',()=>setView('list'));
  $('mt-view-board').addEventListener('click',()=>setView('board'));
  $('mt-move-cancel').addEventListener('click',()=>{pendingMove=null;$<HTMLDialogElement>('mt-move-dialog').close();});
  $('mt-move-form').addEventListener('submit',ev=>void confirmMove(ev));
  $('mt-new-cancel').addEventListener('click',()=>($<HTMLDialogElement>('mt-dialog')).close());
  $('mt-new-form').addEventListener('submit',ev=>void createOrder(ev));
  $('mt-logout').addEventListener('click',()=>void h.logout());
  $('mt-goto-login').addEventListener('click',()=>{returnTo=st.section;returnView=parseViewState(location.hash);closeMaintenance();h.showMap('strategy','username');});
  $('mt-theme').addEventListener('click',()=>{h.toggleTheme();syncTheme();});
  const accOpen=document.getElementById('mt-account-open');
  if(accOpen)accOpen.addEventListener('click',openAccountSheet);
  const accTheme=document.getElementById('mt-account-theme');
  if(accTheme)accTheme.addEventListener('click',()=>{h.toggleTheme();syncTheme();});
  const accHelp=document.getElementById('mt-account-help');
  if(accHelp)accHelp.addEventListener('click',()=>{$<HTMLDialogElement>('mt-account-dialog').close();$<HTMLDialogElement>('mt-help-dialog').showModal();});
  const accOut=document.getElementById('mt-account-logout');
  if(accOut)accOut.addEventListener('click',()=>{$<HTMLDialogElement>('mt-account-dialog').close();void h.logout();});
  const accName=document.getElementById('mt-account-name-edit');
  if(accName)accName.addEventListener('click',()=>{$<HTMLDialogElement>('mt-account-dialog').close();$('mt-user-chip').click();});
  const accYear=document.getElementById('mt-account-year') as HTMLSelectElement|null;
  if(accYear)accYear.addEventListener('change',()=>{
    const y=accYear.value;$<HTMLSelectElement>('mt-year').value=y;
    $<HTMLSelectElement>('mt-year').dispatchEvent(new Event('change'));
  });
  window.addEventListener('hashchange',()=>{if(ignoreHash)return;void onHashChange();});

  document.querySelectorAll<HTMLButtonElement>('[data-mt-tab]').forEach(b=>b.addEventListener('click',()=>{
    const tab=b.dataset.mtTab as Section;if(!tab)return;st.section=tab;showSection(tab);void loadSection();}));
  document.querySelectorAll<HTMLButtonElement>('[data-mt-nav]').forEach(b=>b.addEventListener('click',()=>{
    const target=b.dataset.mtNav;
    if(target==='today'){st.section='today';showSection('today');void loadSection();return;}
    if(target==='maintenance'){st.section='orders';showSection('orders');void loadSection();return;}
    if(target==='energy'||target==='costs'||target==='state'||target==='diagnostics'||target==='registry'){st.section=target;showSection(target);void loadSection();return;}
    // Workspace → map: the building the user was working on is the one the map opens on.
    const was=workspaceContext();
    closeMaintenance();
    if(target==='map'){if(was.portfolio!==null&&was.building!==null)h.showBuilding(was.portfolio,was.building);else h.showMap('strategy');}
}));
  if(location.hash.startsWith('#manutenzione')){
    // v0.4.11.1: a reload or a bookmark opens on the portfolio, building and year its address names (before: the first portfolio)
    const fromAddress=parseViewState(location.hash);if(fromAddress)applyViewToState(fromAddress);
    // v0.4.20 (M9): the session is read after the address and resets the workspace: the building of the address is kept for the first buildings read
    if(fromAddress&&fromAddress.building!==null&&fromAddress.portfolio!==null)addressBuilding={portfolio:fromAddress.portfolio,building:fromAddress.building,until:Date.now()+20000};
    st.section=sectionFromHash();openMaintenance(st.section);}
  const nameDlg=$<HTMLDialogElement>('mt-name-dialog');
  $('mt-user-chip').addEventListener('click',()=>{
    const s=h.session();if(!s)return;
    const input=$<HTMLInputElement>('mt-name-input');
    input.value=s.display_name??'';
    $('mt-name-msg').textContent='';
    nameDlg.showModal();
    input.focus();
  });
  $('mt-name-cancel').addEventListener('click',()=>nameDlg.close());
  $('mt-name-form').addEventListener('submit',ev=>void saveDisplayName(ev));
}
async function saveDisplayName(ev:Event){
  ev.preventDefault();
  const input=$<HTMLInputElement>('mt-name-input');
  const msg=$('mt-name-msg');msg.textContent='';msg.classList.remove('mt-error');
  const raw=input.value;
  try{
    const r=await post<{display_name:string|null;username:string}>('/api/auth/me/display-name',{display_name:raw});
    h.updateSession({display_name:r.display_name,username:r.username});
    const session=h.session();
    if(session){$('mt-whoami').textContent=`${personLabel(session)} · ${roleLabel(session.role)}`;paintAccountAvatar();}
    $<HTMLDialogElement>('mt-name-dialog').close();
    h.notice(r.display_name?'Nome visualizzato aggiornato.':'Nome visualizzato rimosso: si userà lo username.');
    void refreshMaintenance();
  }catch(e){msg.textContent=errText(e);msg.classList.add('mt-error');}
}

/* =====================================================================================
   v0.3.7 — inbox "Oggi", smart chips with counters, board view, 30-second form.
   Rules stay on the server: every drop or approval below is re-checked by the API.
   ===================================================================================== */
function loadView():'list'|'board'{
  try{return localStorage.getItem('swissfm.mt.view')==='board'?'board':'list';}catch{return 'list';}
}
function setView(view:'list'|'board'){
  st.view=view;
  try{localStorage.setItem('swissfm.mt.view',view);}catch{/* the preference simply is not kept */}
  syncView();st.page=1;void loadOrders();
}
function syncView(){
  const board=st.view==='board';
  $('mt-view-list').setAttribute('aria-pressed',String(!board));$('mt-view-board').setAttribute('aria-pressed',String(board));
  $('mt-table-wrap').hidden=board;$('mt-list-foot').hidden=board;$('mt-board').hidden=!board;
  $('mt-panel-orders').classList.toggle('mt-board-on',board);
  $('mt-group-wrap').hidden=!board;$<HTMLSelectElement>('mt-group').value=st.group;
}
const sessionName=()=>{const s=h.session();return s?personLabel(s):'utente';};
function assigneeLabel(value:string|null|undefined){
  const v=(value??'').trim();if(!v)return 'Da assegnare';
  const user=st.assignees.find(a=>a.username.toLowerCase()===v.toLowerCase());
  return user?personLabel(user):v;
}
async function loadAssignees(){
  if(st.portfolio===null){st.assignees=[];return;}
  try{st.assignees=(await h.request<{assignees:Assignee[]}>(`/api/fm/${st.portfolio}/assignees`)).assignees;}
  catch{st.assignees=[];}
}
async function loadCounts(){
  if(st.portfolio===null)return;
  const pid=st.portfolio;
  try{
    const counts=await h.request<OrderCounts>(`/api/fm/${pid}/orders/counts${st.building?`?building=${st.building}`:''}`);
    if(pid!==st.portfolio)return;
    st.counts=counts;renderChips();if(st.view==='board'&&st.board)renderBoard();
  }catch{st.counts=null;renderChips();}
}
function svgIcon(paths:string[]){
  const ns='http://www.w3.org/2000/svg';const svg=document.createElementNS(ns,'svg');
  svg.setAttribute('viewBox','0 0 24 24');svg.setAttribute('width','18');svg.setAttribute('height','18');svg.setAttribute('fill','none');
  svg.setAttribute('stroke','currentColor');svg.setAttribute('stroke-width','2');svg.setAttribute('stroke-linecap','round');
  svg.setAttribute('stroke-linejoin','round');svg.setAttribute('aria-hidden','true');
  for(const d of paths){const p=document.createElementNS(ns,'path');p.setAttribute('d',d);svg.append(p);}
  return svg;
}
/** Map <-> workspace link: every row and card can show its building on the map. */
/** From "Oggi" to the budget list of the right year, where the approval is one button away. */
function openCostsFor(year:number,draftBudgets=false){
  if(draftBudgets)showDraftBudgets();
  const sel=$<HTMLSelectElement>('mt-year');
  if([...sel.options].some(o=>o.value===String(year))){sel.value=String(year);st.year=year;}
  st.building=null;$<HTMLSelectElement>('mt-building').value='';st.section='costs';showSection('costs');
  void loadSection().then(()=>{const t=document.getElementById('co-budgets-title');if(!t)return;t.scrollIntoView({block:'start'});
    // v0.4.19 (independent verification): coming from a row of the window the focus was left on the page; it goes to the title of the list
    const a=document.activeElement;if(!a||a===document.body||!a.isConnected){if(!t.hasAttribute('tabindex'))t.tabIndex=-1;t.focus({preventScroll:true});}});
}
/** From "Oggi" (or from the map) to the plan of one building, where approval is one button away. */
function openStateFor(building:number|null){
  st.building=building;$<HTMLSelectElement>('mt-building').value=building===null?'':String(building);st.section='state';showSection('state');
  void loadSection().then(()=>{if(building!==null)document.getElementById('st-plan-title')?.scrollIntoView({block:'start'});});
}
/** New intervention already filled from a component of the Stato page. */
function openOrderPreset(building:number,title:string,description:string){
  st.building=building;$<HTMLSelectElement>('mt-building').value=String(building);st.section='orders';showSection('orders');
  void loadSection().then(()=>{
    if($<HTMLButtonElement>('mt-new').disabled)return;
    openNewDialog();const form=$<HTMLFormElement>('mt-new-form');
    const set=(name:string,value:string)=>{const f=form.elements.namedItem(name);if(f&&'value' in f)(f as unknown as {value:string}).value=value;};
    set('building_id',String(building));set('title',title.slice(0,200));set('description',description.slice(0,500));set('order_type','CORRECTIVE');
  });
}
/** v0.4.20 (M9): accessible name of the pin of a row: with its building. */
function mapPinName(buildingId:number|null|undefined):string{
  const name=buildingId?workspaceBuildings().find(x=>x.id===buildingId)?.name:null;
  return name?`Mostra sulla mappa: ${name}`:'Mostra sulla mappa';
}
function mapButton(buildingId:number|null|undefined){
  const b=el('button','mt-map-btn');b.type='button';b.title='Mostra sulla mappa';
  b.setAttribute('aria-label',mapPinName(buildingId));   // v0.4.20 (M9): the name says which building («Mostra sulla mappa: Via Municipio 13»)
  b.append(svgIcon(['M12 21s-7-6.2-7-11a7 7 0 0 1 14 0c0 4.8-7 11-7 11Z','M12 12.5a2.5 2.5 0 1 0 0-5 2.5 2.5 0 0 0 0 5Z']));
  b.disabled=!buildingId;
  b.addEventListener('click',ev=>{ev.stopPropagation();const pid=st.portfolio;
    if(pid!==null&&buildingId)showOnMap(buildingId,()=>h.showBuilding(pid,buildingId)); // v0.4.20: beside the map it flies there and the page stays
  });
  return b;
}

/** One colour rule everywhere: red = urgent or late, amber = high priority or due soon. */
function priorityBadge(priority:string){
  if(priority==='URGENT')return el('span','mt-badge mt-tone-crit',priorityLabel(priority));
  if(priority==='HIGH')return el('span','mt-badge mt-tone-warn',priorityLabel(priority));
  return null;
}
function avatar(value:string|null|undefined){
  const label=assigneeLabel(value);const free=!(value??'').trim();
  const words=label.replace(/\(.*?\)/g,' ').trim().split(/\s+/).filter(Boolean);
  const initials=free?'?':((words[0]?.[0]??'')+(words.length>1?words[words.length-1][0]:'')).toUpperCase();
  const a=el('span','mt-avatar'+(free?' mt-avatar-free':''),initials);a.title=label;
  const wrap=el('span','mt-who');wrap.append(a,el('span','mt-who-name',free?label:words[0]??label));
  return wrap;
}

/* ---------- board ---------- */
async function loadBoard(seq:number,cq:ChipQuery,base:{priority?:string;building:number|null;q:string;overdue?:boolean;mine?:string;dueFrom?:string;dueTo?:string}){
  const openStatuses=cq.status.split(',').filter(s=>s!=='CLOSED'&&s!=='CANCELLED').join(',');
  const fetchOrders=(status:string,size:number,sort:string,dir:string)=>
    h.request<ListData>(`/api/fm/${st.portfolio}/orders?${buildOrderQuery({...base,status,page:1,pageSize:size,sort,dir})}`);
  const none:ListData={orders:[],order_total:0,page:1,page_size:100,has_more:false};
  const [open,closed]=await Promise.all([
    openStatuses?fetchOrders(openStatuses,100,'due_on','asc'):Promise.resolve(none),
    fetchOrders('CLOSED',10,'id','desc')]);
  if(seq!==st.seq)return;
  st.board={open:open.orders,openTotal:open.order_total,closed:closed.orders,closedTotal:closed.order_total};
  st.data={orders:[...open.orders,...closed.orders],order_total:open.order_total+closed.order_total,page:1,page_size:100,has_more:false};
  if(st.selected!==null&&!st.data.orders.some(o=>o.id===st.selected))st.selected=null;
  if(st.selected===null&&open.orders.length)st.selected=open.orders[0].id;
  renderBoard();
  await loadDetail();
}
function renderBoard(){
  const box=$('mt-board');box.replaceChildren();const data=st.board;if(!data)return;
  const session=h.session();const canMove=!!session&&session.role!=='ANALYST';const t=today();
  const grouped=st.group!=='none';
  const colOf=(o:WorkOrder)=>boardColumn(o.status);
  const all=[...data.open,...data.closed];
  const wrap=el('div','mt-board-wrap'+(grouped?' mt-board-lanes':''));
  const heads=el('div','mt-board-grid mt-board-heads');
  for(const col of BOARD_COLUMNS){
    const n=col.key==='done'?data.closedTotal:data.open.filter(o=>colOf(o)===col.key).length;
    const head=el('div','mt-col-head');head.append(el('h3','',col.label),el('span','mt-chip-count',String(n)));heads.append(head);
  }
  wrap.append(heads);
  for(const lane of groupOrders(all,st.group as BoardGroup,assigneeLabel)){
    if(grouped){
      const open=lane.orders.filter(o=>o.status!=='CLOSED');const late=open.filter(o=>isOverdue(o,t)).length;
      const lh=el('div','mt-lane-head');
      if(st.group==='assignee')lh.append(avatarOnly(lane.key?lane.label:''));
      lh.append(el('strong','',lane.label),el('span','mt-lane-count',open.length===1?'1 aperto':`${open.length} aperti`));
      if(late)lh.append(el('span','mt-badge mt-tone-crit',late===1?'1 in ritardo':`${late} in ritardo`));
      wrap.append(lh);
    }
    const grid=el('div','mt-board-grid');
    for(const col of BOARD_COLUMNS){
      const items=lane.orders.filter(o=>colOf(o)===col.key);
      const column=el('section','mt-col');column.dataset.col=col.key;column.setAttribute('aria-label',grouped?`${lane.label} · ${col.label}`:col.label);
      const body=el('div','mt-col-body');
      for(const o of items)body.append(boardCard(o,canMove,t));
      if(!items.length&&!grouped)body.append(el('p','mt-col-empty',col.key==='done'?'Nessun intervento completato.':'Nessun intervento in questa fase.'));
      if(!grouped&&col.key==='done'&&data.closedTotal>items.length)body.append(el('p','mt-col-empty',`Mostrati gli ultimi ${items.length} di ${data.closedTotal}.`));
      column.append(body);
      if(canMove){
        column.addEventListener('dragover',ev=>{ev.preventDefault();column.classList.add('mt-col-over');});
        column.addEventListener('dragleave',ev=>{if(!column.contains(ev.relatedTarget as Node|null))column.classList.remove('mt-col-over');});
        column.addEventListener('drop',ev=>{
          ev.preventDefault();column.classList.remove('mt-col-over');
          const id=Number(ev.dataTransfer?.getData('text/plain'));
          const order=st.data?.orders.find(x=>x.id===id);if(order)requestMove(order,col.key);});
      }
      grid.append(column);
    }
    wrap.append(grid);
  }
  box.append(wrap);
  if(!all.length)box.append(el('p','mt-muted mt-board-note','Nessun intervento corrisponde al filtro scelto.'));
  if(data.openTotal>data.open.length)
    box.append(el('p','mt-muted mt-board-note',`Mostrati i primi ${data.open.length} interventi aperti su ${data.openTotal}, in ordine di scadenza.`));
  if(!canMove)box.append(el('p','mt-muted mt-board-note','Profilo di sola lettura: le schede non si possono spostare.'));
}
function boardCard(o:WorkOrder,canMove:boolean,t:string){
  const late=isOverdue(o,t);
  const card=el('article','mt-card-item'+(o.id===st.selected?' mt-card-selected':'')+(o.id===movedId?' mt-card-moved':'')+(late||o.priority==='URGENT'?' mt-card-crit':o.priority==='HIGH'?' mt-card-warn':''));markRow(card,o.building_id);
  if(canMove&&o.status!=='CLOSED'){
    card.draggable=true;
    card.addEventListener('dragstart',ev=>{if(!ev.dataTransfer)return;ev.dataTransfer.setData('text/plain',String(o.id));ev.dataTransfer.effectAllowed='move';});
  }
  const top=el('div','mt-card-top');const open=el('button','mt-link',orderCode(o.id));open.type='button';
  open.addEventListener('click',()=>{st.selected=o.id;renderBoard();void loadDetail();});
  const tags=el('div','mt-card-tags');
  top.append(open,tags,mapButton(o.building_id));
  const pb=priorityBadge(o.priority);if(pb)tags.append(pb);
  const foot=el('div','mt-card-foot');
  foot.append(avatar(o.assignee),
    dueSpan(o,t,late));
  card.append(top);
  card.append(withTitle(el('div','mt-title',o.title),o.title),el('div','mt-sub',(o.building_name||buildingLine(o))+(o.status==='DRAFT'?' · bozza':'')),foot);
  return card;
}
let pendingMove:{order:WorkOrder;steps:string[]}|null=null;
function requestMove(order:WorkOrder,to:BoardColumn){
  const move=boardMove(order,to);
  if('blocked' in move){h.notice(move.blocked,'error');return;}
  if(!move.steps.length)return;
  const label=BOARD_COLUMNS.find(c=>c.key===to)?.label??to;
  requestSteps(order,move.steps,`${orderCode(order.id)} → ${label}`,`Spostato in «${label}» dalla bacheca`);
}
function requestSteps(order:WorkOrder,steps:string[],title:string,note:string){
  pendingMove={order,steps};
  $('mt-move-title').textContent=title;
  $('mt-move-sub').textContent=order.title;
  $<HTMLInputElement>('mt-move-note').value=note;
  $<HTMLInputElement>('mt-move-evidence').value=autoEvidence(sessionName(),today());
  $<HTMLDialogElement>('mt-move-dialog').showModal();
}
async function confirmMove(ev:Event){
  ev.preventDefault();const move=pendingMove;if(!move||st.portfolio===null)return;
  const form=ev.currentTarget as HTMLFormElement;
  const note=$<HTMLInputElement>('mt-move-note').value.trim(),evidence=$<HTMLInputElement>('mt-move-evidence').value.trim();
  if(!note||!evidence)return;
  void form;pendingMove=null;$<HTMLDialogElement>('mt-move-dialog').close();
  const pid=st.portfolio,last=move.steps[move.steps.length-1];
  // Show the card in its new column at once; the server is told only when the undo window closes.
  // The server cannot move an intervention backwards, so "Annulla" works by never sending the change.
  const board=st.board;
  if(board){
    const i=board.open.findIndex(o=>o.id===move.order.id);
    if(i>=0){
      const moved={...board.open[i],status:last};
      if(last==='CLOSED'){board.open.splice(i,1);board.closed.unshift(moved);board.closedTotal++;}else board.open[i]=moved;
      st.selected=move.order.id;movedId=move.order.id;renderBoard();
      window.setTimeout(()=>{if(movedId===move.order.id)movedId=null;},400);
    }
  }
  if(st.view==='list'&&st.data){
    const row=st.data.orders.find(o=>o.id===move.order.id);
    if(row){row.status=last;renderList();}
  }
  deferAction(`${orderCode(move.order.id)}: ${statusLabel(last)}`,async()=>{
    try{
      for(const step of move.steps)
        await post('/api/fm/orders/transition',{portfolio_id:pid,order_id:move.order.id,new_status:step,note,evidence_ref:evidence,assignee:null});
    }catch(e){
      if(isUnauthorized(e))handleError(e,'');else h.notice('Spostamento rifiutato: '+errText(e),'error');
    }finally{mapLink.refresh();if(!$('maint-view').hidden)await loadOrders();}
  },()=>{h.notice('Annullato: nessuna modifica inviata');void loadOrders();});
}

/* ---------- 30-second form ---------- */
let dueTouched=false;
function syncNewDefaults(){
  if(dueTouched)return;
  const form=$<HTMLFormElement>('mt-new-form');
  const priority=String((form.elements.namedItem('priority') as RadioNodeList|null)?.value||'NORMAL');
  $<HTMLInputElement>('mt-new-due').value=defaultDueDate(priority,today());
}
function openNewDialog(from?:WorkOrder|Event){
  const source=from&&!(from instanceof Event)?from:null;
  const form=$<HTMLFormElement>('mt-new-form');form.reset();dueTouched=false;
  $('mt-new-title').textContent=source?`Copia di ${orderCode(source.id)}`:'Nuovo intervento';
  renderTemplates(!source);
  if(st.building)$<HTMLSelectElement>('mt-new-building').value=String(st.building);
  const who=$<HTMLSelectElement>('mt-new-assignee');who.replaceChildren(new Option('Da assegnare',''));
  for(const a of st.assignees)who.add(new Option(personLabel(a)+(a.you?' (tu)':''),a.username));
  who.add(new Option('Esterno (ditta o tecnico)…','__external'));
  $('mt-new-external-wrap').hidden=true;
  $<HTMLDetailsElement>('mt-new-more').open=false;
  if(source){
    const set=(name:string,value:string)=>{const f=form.elements.namedItem(name);if(f&&'value' in f)(f as unknown as {value:string}).value=value;};
    if(source.building_id)set('building_id',String(source.building_id));
    set('title',source.title);set('priority',source.priority);set('order_type',source.order_type);set('description',source.description??'');
    const whoValue=(source.assignee??'').trim();
    const known=st.assignees.find(a=>a.username.toLowerCase()===whoValue.toLowerCase());
    if(known)who.value=known.username;
    else if(whoValue){who.value='__external';$('mt-new-external-wrap').hidden=false;$<HTMLInputElement>('mt-new-external').value=whoValue;}
  }
  syncNewDefaults();
  $<HTMLInputElement>('mt-new-evidence').value=autoEvidence(sessionName(),today());
  $<HTMLDialogElement>('mt-dialog').showModal();
  (form.elements.namedItem('title') as HTMLInputElement).focus();
}

/* ---------- "Oggi": what needs attention now ---------- */
function openOrder(id:number){
  st.section='orders';st.chip='OPEN';st.page=1;st.selected=id;st.search=orderCode(id);
  $<HTMLInputElement>('mt-search').value=st.search;
  showSection('orders');renderChips();void loadOrders();
}
function openAlarm(id:number){
  st.alarmSelected=id;st.alarmStatus='';st.alarmPage=1;st.section='alarms';showSection('alarms');renderAlarmChips();void loadAlarms();
}
function withTitle<T extends HTMLElement>(n:T,text:string):T{n.title=text;return n;}
function todayRow(main:string,sub:string,tag:string|null,run:(()=>void)|null,buildingId?:number|null,tone?:'crit'|'warn',actions?:HTMLElement){
  const row=el('div','mt-today-row'+(tone?' mt-row-'+tone:''));markRow(row,buildingId);
  const body=run?el('button','mt-today-open'):el('div','mt-today-open mt-today-static');
  if(body instanceof HTMLButtonElement&&run){body.type='button';body.addEventListener('click',run);}
  body.title=[main,sub].filter(Boolean).join(' · ');body.append(el('strong','',main),el('span','mt-sub',sub));
  if(tag)body.append(el('span','mt-badge mt-tone-review',tag));
  row.append(body);if(buildingId)row.append(mapButton(buildingId));
  if(actions&&actions.childElementCount){row.classList.add('mt-today-row-actions');row.append(actions);}
  return row;
}
type More={label:string;run:()=>void;always?:boolean};
/** v0.4.20: `opts` when the block is limited to the buildings of the map: `of` = the count without the limit (the head reads «2 di 6»),
 *  `moreTotal` = the count the «more» buttons are decided on, `note` = what the limit does not cover. */
function todayBlock(id:string,title:string,total:number,tone:'crit'|'warn'|'info',rows:HTMLElement[],empty:string,more?:More|More[],opts?:{of?:number;moreTotal?:number;note?:string}){
  const box=$(id);box.replaceChildren();
  const head=el('div','mt-today-head');
  head.append(el('h2','',title),el('span','mt-today-count mt-today-'+(total>0?tone:'ok'),opts?.of!==undefined?countOf(total,opts.of):swissInt(total)));
  box.append(head);
  if(!rows.length)box.append(el('p','mt-today-empty',empty));
  else{const list=el('ul','mt-today-list');for(const r of rows){const li=el('li');li.append(r);list.append(li);}box.append(list);}
  if(opts?.note)box.append(el('p','mt-today-note',opts.note));
  // v0.4.15: more than one button, each to the full list of one kind
  const list=(Array.isArray(more)?more:more?[more]:[]).filter(m=>m.always||(opts?.moreTotal??total)>rows.length);
  if(list.length){const bar=el('div','mt-today-more');for(const m of list){const b=el('button','mt-btn mt-small',m.label);b.type='button';b.addEventListener('click',m.run);bar.append(b);}box.append(bar);}
}
function todayError(id:string,title:string,e:unknown){
  const box=$(id);box.replaceChildren();
  const head=el('div','mt-today-head');head.append(el('h2','',title));
  const retry=el('button','mt-btn mt-small','Riprova');retry.type='button';retry.addEventListener('click',()=>void loadToday());
  box.append(head,el('p','mt-today-empty','Dati non disponibili: '+errText(e)),retry);
}
/** v0.4.20: what "Oggi" read from the server, kept so that the page can be drawn again when the map moves (no new request). */
type TodayData={pid:number;building:number|null;alarms:PromiseSettledResult<{cases:AlarmCase[];case_total:number}>;/** v0.4.20 (M9): the alarms of the chosen building, read by the server (the portfolio's six first rows may hold none of them) */alarmsOfBuilding:PromiseSettledResult<{cases:AlarmCase[];case_total:number}>|null;inbox:PromiseSettledResult<Inbox>;contracts:PromiseSettledResult<ContractBoard>};
let todayData:TodayData|null=null;
/** v0.4.28: the data of «Oggi» does not depend on the list of buildings: it is asked while that list is on its way (same GET in flight = one request). */
type TodayReqs=[Promise<{cases:AlarmCase[];case_total:number}>,Promise<Inbox>,Promise<ContractBoard>,Promise<{cases:AlarmCase[];case_total:number}|null>];
let todayPrefetch:{pid:number;building:number|null;at:number;reqs:TodayReqs}|null=null;
function todayRequests(pid:number,building:number|null):TodayReqs{
  const reqs:TodayReqs=[
    h.request<{cases:AlarmCase[];case_total:number}>(`/api/fm/${pid}/alarms?status=RAISED,ACKNOWLEDGED&page_size=6`),
    h.request<Inbox>(`/api/fm/${pid}/inbox`),
    h.request<ContractBoard>(`/api/fm/${pid}/contracts`),
    building===null?Promise.resolve(null):h.request<{cases:AlarmCase[];case_total:number}>(`/api/fm/${pid}/alarms?status=RAISED,ACKNOWLEDGED&page_size=6&building=${building}`)];
  for(const r of reqs)r.catch(()=>undefined);   // seen here only so that a failure nobody waits for is not reported twice
  return reqs;
}
async function loadToday(){
  if(st.portfolio===null)return;
  const seq=++st.seq,pid=st.portfolio;
  const session=h.session();
  ($<HTMLButtonElement>('mt-new')).disabled=!(session&&session.role!=='ANALYST'&&st.buildings.length>0);
  for(const id of ['mt-today-alarms','mt-today-due','mt-today-contracts','mt-today-approvals']){$(id).hidden=false;$(id).replaceChildren(...skeletonLines(3));}
  $('mt-today-hello').replaceChildren();
  const building=st.building;
  const pre=todayPrefetch;todayPrefetch=null;
  const reqs=pre&&pre.pid===pid&&pre.building===building&&Date.now()-pre.at<10000?pre.reqs:todayRequests(pid,building);
  const [alarms,inbox,contracts,alarmsOfBuilding]=await Promise.allSettled(reqs);
  await assigneesReady;   // v0.4.28: the names of the people come from the same list the other pages use
  if(seq!==st.seq)return;
  const failed=[alarms,inbox,contracts].find(r=>r.status==='rejected') as PromiseRejectedResult|undefined;
  if(failed&&isUnauthorized(failed.reason)){handleError(failed.reason,'');return;}
  todayData={pid,building,alarms,alarmsOfBuilding:building===null?null:alarmsOfBuilding as PromiseSettledResult<{cases:AlarmCase[];case_total:number}>,inbox,contracts};
  renderToday();
}
function renderToday(){
  const d=todayData;if(!d||d.pid!==st.portfolio||st.section!=='today')return;
  const {pid,alarms,inbox,contracts}=d;
  // v0.4.20 (M9): the filter by building also limits «Oggi»: every row that has a building is the chosen one's (a row without a building stays),
  // the counters of the blocks are the building's, and one line says «Solo «nome»: 3 di 13».
  const bf=d.building===st.building?st.building:null;
  const bfName=bf===null?'':workspaceBuildings().find(b=>b.id===bf)?.name??'';
  const mine=<T,>(rows:T[],idOf:(r:T)=>number|null|undefined)=>bf===null?rows:rows.filter(r=>{const id=idOf(r);return id==null||id===bf;});
  let figShown=0,figAll=0;   // counters of the blocks: the building's, and the whole portfolio's
  const figures=(shown:number,all:number)=>{figShown+=shown;figAll+=all;};
  // v0.4.20: limited to the buildings inside the map when the switch is on (scope null = every row, as before)
  const scope=mapScope();let tally:Tally={shown:0,total:0,unlocated:0};
  const limit=<T,>(rows:T[],idOf:(r:T)=>number|null|undefined)=>{const k=keepRows(mine(rows,idOf),idOf,scope);tally=addTally(tally,k.tally);return k.rows;};
  const limited=scope!==null||bf!==null;
  const emptyFor=(original:number,normal:string)=>scope&&original>0?'Nessuna riga negli edifici visibili sulla mappa.':bf!==null&&original>0?'Nessuna riga per questo edificio.':normal;
  const cut=(loaded:number,total:number)=>limited&&total>loaded?`${scope?'Il limite alla mappa':'Il filtro per edificio'} vale per le prime ${swissInt(loaded)} righe caricate, su ${swissInt(total)}.`:undefined;
  const place=(o:{building_name?:string|null;building_municipality?:string|null})=>[o.building_name,o.building_municipality].filter(Boolean).join(' · ');
  if(alarms.status==='fulfilled'){
    const src=bf!==null&&d.alarmsOfBuilding?.status==='fulfilled'?d.alarmsOfBuilding.value:alarms.value;
    const all=src.cases,kept=limit(all,a=>a.building_id);const total=src.case_total;
    figures(scope?kept.length:total,alarms.value.case_total);
    todayBlock('mt-today-alarms','Allarmi da gestire ora',scope?kept.length:total,'crit',
      kept.map(a=>todayRow(`${a.rule_code} · ${alarmSeverityLabel(a.severity)}`,
        [place(a),a.point_label,alarmStatusLabel(a.status)].filter(Boolean).join(' · '),null,()=>openAlarm(a.id),a.building_id)),
      emptyFor(all.length,'Nessun allarme aperto. Gli impianti monitorati sono regolari.'),
      {label:'Tutti gli allarmi',run:()=>{st.alarmSelected=null;st.section='alarms';showSection('alarms');void loadAlarms();}},
      scope?{of:total,moreTotal:total,note:cut(all.length,total)}:undefined);
  }else todayError('mt-today-alarms','Allarmi da gestire ora',alarms.reason);
  if(inbox.status==='fulfilled'){
    const data=inbox.value;
    const dueKept=limit(data.due.orders,o=>o.building_id);
    const dueOwn=limited?dueKept.length:data.due.total;figures(dueOwn,data.due.total);
    todayBlock('mt-today-due','In scadenza oggi o in ritardo',dueOwn,'warn',
      dueKept.map(o=>todayRow(`${orderCode(o.id)} · ${o.title}`,
        [place(o),o.overdue?dueLabel(o.due_on,today(),true):'scade oggi',assigneeLabel(o.assignee)].filter(Boolean).join(' · '),
        null,()=>openOrder(o.id),o.building_id,o.overdue||o.priority==='URGENT'?'crit':'warn')),
      emptyFor(data.due.orders.length,'Nessun intervento in scadenza oggi.'),
      {label:'Tutti gli interventi in ritardo',run:()=>{st.section='orders';st.chip='OVERDUE';st.page=1;st.selected=null;showSection('orders');renderChips();void loadOrders();}},
      limited?{of:bf!==null&&!scope?undefined:data.due.total,moreTotal:data.due.total,note:cut(data.due.orders.length,data.due.total)}:undefined);
    const a=data.approvals;const second='creato da te: serve un altro utente';
    // a budget names its building (the server may not give its number: it is found by name among the buildings on screen)
    const budgetBuilding=(x:{building_id?:number|null;building_name:string|null})=>x.building_id??(x.building_name?workspaceBuildings().find(b=>b.name===x.building_name)?.id??null:null);
    const aOrders=limit(a.orders,o=>o.building_id),aInvoices=limit(a.invoices,d=>d.building_id),aBudgets=limit(a.budgets,budgetBuilding),aInvest=limit(a.investments??[],x=>x.building_id);
    const rows=[
      ...aOrders.map(o=>todayRow(`${orderCode(o.id)} · ${o.title}`,['Intervento da verificare',place(o)].filter(Boolean).join(' · '),
        o.created_by_you?second:null,()=>openOrder(o.id),o.building_id)),
      ...aInvoices.map(d=>todayRow(`${d.document_ref} · ${chf(Number(d.gross_chf),2)}`,
        [d.document_type==='CREDIT_NOTE'?'Nota di credito da verificare':'Fattura da verificare',d.supplier,formatDate(d.document_date)].join(' · '),
        null,()=>openCostsFor(Number(d.document_date.slice(0,4))),d.building_id??null,undefined,
        invoiceActions({id:d.id,label:`${d.document_type==='CREDIT_NOTE'?'Nota di credito':'Fattura'} ${d.document_ref} di ${d.supplier}`,created_by_you:d.created_by_you}))),
      ...aBudgets.map(x=>todayRow(`Budget ${x.fiscal_year} · ${chf(Number(x.amount_chf),2)}`,
        ['Budget da approvare',x.cost_type,x.building_name??'tutto il portafoglio'].join(' · '),x.created_by_you?second:null,()=>openCostsFor(x.fiscal_year),budgetBuilding(x))),
      ...aInvest.map(x=>todayRow(`${x.title} · ${chf(Number(x.amount_chf),2)}`,
        ['Investimento da approvare',String(x.planned_year),x.building_name??''].filter(Boolean).join(' · '),x.created_by_you?second:null,()=>openStateFor(x.building_id),x.building_id))];
    const approvalsTotal2=a.orders_total+a.invoices_total+a.budgets_total+(a.investments_total??0);
    const loaded=a.orders.length+a.invoices.length+a.budgets.length+(a.investments??[]).length;
    const apprOwn=limited?rows.length:approvalsTotal2;figures(apprOwn,approvalsTotal2);
    todayBlock('mt-today-approvals','Da approvare',apprOwn,'info',rows,
      emptyFor(loaded,'Nessuna approvazione in sospeso.'),
      approvalButtons(a).map(b=>({label:b.label,always:true,run:b.kind==='orders'
        ?()=>{st.section='orders';st.chip='REVIEW';st.page=1;st.selected=null;showSection('orders');renderChips();void loadOrders();}
        :()=>openApprovals(b.kind as 'invoices'|'budgets'|'investments')})),
      limited?{of:bf!==null&&!scope?undefined:approvalsTotal2,moreTotal:approvalsTotal2,note:cut(loaded,approvalsTotal2)}:undefined);
  }else{todayError('mt-today-due','In scadenza oggi o in ritardo',inbox.reason);todayError('mt-today-approvals','Da approvare',inbox.reason);}
  // v0.4.9: contracts whose notice, decision or end date is within 90, 30 or 7 days
  const contractsTitle='Contratti: disdette e scadenze entro 90 giorni';
  if(contracts.status==='fulfilled'){
    const data=contracts.value,full=mine(contractAlerts(data.dated),c=>c.building_id),list=limit(full,c=>c.building_id),shown=list.slice(0,12);
    const open=(building:number)=>()=>h.openBuildingPanel(pid,building,'fm-contract-details');
    const rows=shown.map(c=>todayRow(`${c.contract_ref} · ${c.provider}`,[c.building,contractAlertText(c,data.as_of)].filter(Boolean).join(' · '),
      c.decision?(decisionSummary(c)??'').toLowerCase():null,open(c.building_id),c.building_id,contractAlertTone(c.alert),decisionActions(c)));
    if(list.length>shown.length)rows.push(todayRow(`Altri ${list.length-shown.length} contratti entro 90 giorni`,'Sono tutti nello scadenzario.',null,()=>openSchedule('SOON')));
    // v0.4.29: a late notice waits for a second person (confirm or reject here), and a confirmed one flags the invoices dated after its term
    const lateAll=mine([...data.dated,...(data.ended??[])].filter(c=>c.late_pending||(c.late_invoices?.count??0)>0),c=>c.building_id);
    const lateRowsFor=limit(lateAll,c=>c.building_id);
    const lateRows=lateRowsFor.flatMap(c=>{
      const out=[] as ReturnType<typeof todayRow>[];
      if(c.late_pending)out.push(todayRow(`${c.contract_ref} · ${c.provider}`,[c.building,lateStatusText(c)].filter(Boolean).join(' · '),
        c.late_pending.proposed_by_you?'creato da te: serve un altro utente':null,open(c.building_id),c.building_id,'warn',decisionActions(c)));
      if(c.late&&c.late_invoices&&c.late_invoices.count>0)out.push(todayRow(`${c.contract_ref} · ${c.provider}`,[c.building,c.late_invoices.sentence].filter(Boolean).join(' · '),
        null,open(c.building_id),c.building_id,'crit'));
      return out;
    });
    rows.unshift(...lateRows);
    // without data: counted per building when the map limits the page
    const insufficient=limit(data.insufficient,c=>c.building_id);
    const missing=limited?insufficient.length:data.alerts.insufficient;
    if(missing>0){const first=limited?insufficient[0]:data.insufficient[0];
      rows.push(todayRow(missing===1?'1 contratto senza dati sufficienti':`${missing} contratti senza dati sufficienti`,
        'Per questi nessun avviso è possibile: completare tipo di rinnovo e preavviso nella scheda dell\'edificio.',null,first?open(first.building_id):null));}
    // the decided ones are a count without buildings: they cannot be limited to the map, so they are left out while it limits the page
    const decided=limited?0:data.alerts.decided??0;
    if(decided>0)rows.push(todayRow(decided===1?'1 termine entro 90 giorni già deciso':`${decided} termini entro 90 giorni già decisi`,
      'Non chiedono altro. La decisione si vede, e si può annullare, nella scheda dell\'edificio.',null,null));
    figures(limited?list.length:data.alerts.total,data.alerts.total);
    todayBlock('mt-today-contracts',contractsTitle,(limited?list.length:data.alerts.total)+lateRows.length,data.alerts.within_7>0?'crit':'warn',rows,
      scope&&full.length>0?'Nessuna riga negli edifici visibili sulla mappa.':bf!==null&&data.alerts.total>0?'Nessuna riga per questo edificio.':data.total===0?'Nessun contratto registrato in questo portafoglio.':'Nessun termine di contratto nei prossimi 90 giorni.',
      data.total>0?[{label:`Scadenzario dei contratti (${swissInt(data.total)})`,always:true,run:()=>openSchedule(data.alerts.total>0?'SOON':'RUNNING')}]:undefined,
      scope?{of:full.length,moreTotal:full.length}:undefined);
    if(data.alerts.total>0||missing>0||decided>0)$('mt-today-contracts').append(el('p','mt-today-note',data.notice));
  }else todayError('mt-today-contracts',contractsTitle,contracts.reason);
  if(alarms.status==='fulfilled'&&inbox.status==='fulfilled'){
    const ap=inbox.value.approvals;const k=contracts.status==='fulfilled'?contracts.value.alerts:null;
    renderHello({alarms:alarms.value.case_total,due:inbox.value.due.total,approvals:ap.orders_total+ap.invoices_total+ap.budgets_total+(ap.investments_total??0),contracts:k?.total??0},
      contracts.status!=='fulfilled'||(k?.insufficient??0)>0,scope!==null,bf===null?null:{name:bfName,shown:figShown,all:figAll});
  }
  reportTally(tally);
}
type ContractBoard={as_of:string;total:number;notice:string;dated:ContractAlert[];insufficient:ContractAlert[];ended?:ContractAlert[];
  alerts:{total:number;within_7:number;within_30:number;within_90:number;insufficient:number;decided?:number}};

/* =====================================================================================
   v0.3.9 — finishing touches: undo, shortcuts, skeletons, due dates in words, greeting.
   ===================================================================================== */
function loadUi():{chip:ChipKey;selected:number|null}{
  try{
    const raw=JSON.parse(localStorage.getItem('swissfm.mt.ui')||'{}') as {chip?:string;selected?:unknown};
    const chip=SMART_CHIPS.find(c=>c.key===raw.chip)?.key??'OPEN';
    return {chip,selected:typeof raw.selected==='number'?raw.selected:null};
  }catch{return {chip:'OPEN',selected:null};}
}
function saveUi(){
  try{localStorage.setItem('swissfm.mt.ui',JSON.stringify({chip:st.chip,selected:st.selected}));}catch{/* not kept */}
}
function dueText(o:WorkOrder,t:string,late:boolean){
  return ['DONE','CLOSED','CANCELLED'].includes(String(o.status))?formatDate(o.due_on):dueLabel(o.due_on,t,late);
}
function dueSpan(o:WorkOrder,t:string,late:boolean){
  const s=el('span',late?'mt-late':'',dueText(o,t,late));if(o.due_on)s.title=formatDate(o.due_on);return s;
}
function skeletonLines(n:number){
  return Array.from({length:n},(_,i)=>{const d=el('div','mt-skel');d.dataset.w=String(i%3);d.setAttribute('aria-hidden','true');return d;});
}
function skeletonRows(n:number){
  return Array.from({length:n},(_,i)=>{const tr=el('tr','mt-row-msg mt-skel-row');const td=el('td');td.colSpan=10;
    const d=el('div','mt-skel');d.dataset.w=String(i%3);td.append(d);tr.append(td);if(i===0)td.setAttribute('aria-label','Caricamento interventi');return tr;});
}
function renderHello(n:{alarms:number;due:number;approvals:number;contracts?:number},keepContracts=false,limited=false,building:{name:string;shown:number;all:number}|null=null){
  const box=$('mt-today-hello');box.replaceChildren();
  const s=h.session();const name=(s?.display_name?.trim()||s?.username||'').split(/\s+/)[0];
  const hello=greeting(new Date().getHours())+(name?`, ${name}`:'');
  const summary=todaySummary(n);
  const clear=summary===null;
  box.classList.toggle('mt-hello-clear',clear);
  for(const id of ['mt-today-alarms','mt-today-due','mt-today-approvals'])$(id).hidden=clear;
  $('mt-today-contracts').hidden=clear&&!keepContracts; // an error or incomplete contracts stay visible even on a clear day
  if(clear){
    const mark=el('span','mt-hello-mark');mark.append(svgIcon(['M20 6 9 17l-5-5']));
    const text=el('div');text.append(el('strong','',`${hello}. Tutto in ordine.`),
      el('span','','Nessun allarme, nessuna scadenza, nessuna approvazione in sospeso, nessun termine di contratto entro 90 giorni.'));
    box.append(mark,text);
  }else{box.append(el('strong','',`${hello}.`),el('span','',`Oggi: ${summary}.`));
    // v0.4.20: the figures above are the whole portfolio's, also while the lists below are limited to the map
    if(building)box.append(el('span','pm-scope-note','Numeri di tutto il portafoglio, non solo dell’edificio scelto.'));
    else if(limited)box.append(el('span','pm-scope-note','Numeri di tutto il portafoglio, non solo degli edifici nella mappa.'));}
  // v0.4.20 (M9): the filter by building says what it leaves in «Oggi»
  if(building&&!clear){const line=el('p','pm-scope-note mt-today-building-line',`Solo «${building.name}»: ${swissInt(building.shown)} di ${swissInt(building.all)}`);line.id='mt-today-building-line';box.append(line);}
}

/* ---------- undo: a change is sent only when its undo window closes ---------- */
let movedId:number|null=null;
let deferred:{timer:number;run:()=>Promise<void>;cancel:()=>void;clock:UndoClock;since:number}|null=null;
/** v0.4.28 · The undo window is 15 s (it was 5), it is announced, and it waits while the pointer or the keyboard is on the notice (WCAG 2.2.1). */
let undoHover=false,undoFocus=false;
let lastAnnounced='';
/** v0.4.28 · a short sentence instead of a live region around a whole panel; the same sentence twice in a row is not repeated. */
function announceOnce(msg:string){if(msg===lastAnnounced)return;lastAnnounced=msg;announce(msg,'mt-live');}
function announce(msg:string,id='mt-undo-live'){const n=$(id);n.textContent='';window.setTimeout(()=>{n.textContent=msg;},50);}
function undoArm(){const d=deferred;if(!d)return;window.clearTimeout(d.timer);const w=undoWait(d.clock);if(w===null)return;d.since=Date.now();d.timer=window.setTimeout(flushDeferred,w);}
function undoSync(){
  const d=deferred;if(!d)return;const held=undoHover||undoFocus;const was=undoWait(d.clock)===null;
  if(held&&!was){window.clearTimeout(d.timer);d.clock=undoHold(d.clock,Date.now()-d.since);$('mt-undo').dataset.hold='1';}
  else if(!held&&was){d.clock=undoRelease(d.clock);delete $('mt-undo').dataset.hold;undoArm();}
}
function hideUndo(){undoHover=false;undoFocus=false;const b=$('mt-undo');delete b.dataset.hold;
  const had=b.contains(document.activeElement);b.hidden=true;if(had)document.querySelector<HTMLElement>('#maint-view .mt-head h1')?.focus({preventScroll:true});}
function flushDeferred(){
  const d=deferred;if(!d)return;deferred=null;window.clearTimeout(d.timer);hideUndo();void d.run();
}
function undoDeferred(){
  const d=deferred;if(!d)return;deferred=null;window.clearTimeout(d.timer);hideUndo();d.cancel();
}
function deferAction(label:string,run:()=>Promise<void>,cancel:()=>void){
  flushDeferred();
  $('mt-undo-text').textContent=label;
  const bar=$('mt-undo');bar.hidden=true;void bar.offsetWidth;bar.hidden=false;   // restart the countdown animation
  deferred={run,cancel,timer:0,clock:undoStart(),since:Date.now()};undoArm();
  announce(`${label}. Annulla entro 15 secondi: pulsante Annulla, oppure tasto U.`);
}
function undoPending(){return deferred!==null&&!$('mt-undo').hidden;}

/* ---------- keyboard shortcuts ---------- */
let goPending=0;
/** v0.4.28 · WCAG 2.1.4: the one-key shortcuts can be switched off (help window «?»); the choice is kept on this device, on by default. */
function keysEnabled():boolean{try{return shortcutsOn(localStorage.getItem(SHORTCUTS_KEY));}catch{return true;}}
function setKeysEnabled(on:boolean){try{localStorage.setItem(SHORTCUTS_KEY,on?'1':'0');}catch{/* not kept: it holds until the page is closed */}keysOverride=on;}
let keysOverride:boolean|null=null;
function onShortcut(ev:KeyboardEvent){
  if($('maint-view').hidden||document.querySelector('dialog[open]'))return;
  if(!shortcutAllowed({enabled:keysOverride??keysEnabled(),target:ev.target as HTMLElement|null,ctrl:ev.ctrlKey,alt:ev.altKey,meta:ev.metaKey,key:ev.key}))return;
  const key=ev.key.toLowerCase();
  const go=(nav:string)=>document.querySelector<HTMLButtonElement>(`#maint-view [data-mt-nav="${nav}"]`)?.click();
  if(goPending&&Date.now()-goPending<1500){
    goPending=0;const target={o:'today',i:'maintenance',c:'costs',e:'energy',s:'state',m:'map'}[key];
    if(target){ev.preventDefault();go(target);}
    return;
  }
  if(key==='u'&&undoPending()){ev.preventDefault();undoDeferred();return;}
  if(key==='g'){goPending=Date.now();return;}
  if(key==='?'){ev.preventDefault();$<HTMLDialogElement>('mt-help-dialog').showModal();return;}
  if(key==='n'){const b=$<HTMLButtonElement>('mt-new');if(!b.disabled&&!b.hidden){ev.preventDefault();openNewDialog();}return;}
  if(key==='/'){ev.preventDefault();if(st.section!=='orders')go('maintenance');$<HTMLInputElement>('mt-search').focus();return;}
  if(st.section==='orders'&&(key==='l'||key==='b')){ev.preventDefault();setView(key==='b'?'board':'list');}
}

/* =====================================================================================
   v0.3.11 — everyday management: quick step on the row, duplicate, templates,
   board lanes, saved filters, printable work sheet. Interface only: no new endpoints.
   ===================================================================================== */
function loadGroup():BoardGroup{
  try{const v=localStorage.getItem('swissfm.mt.group');return v==='building'||v==='assignee'?v:'none';}catch{return 'none';}
}
function canAct(){const s=h.session();return !!s&&s.role!=='ANALYST';}
function labelled(cls:string,text:string,paths:string[],iconOnly=false){
  const b=el('button',cls);b.type='button';b.append(svgIcon(paths));
  if(iconOnly){b.title=text;b.setAttribute('aria-label',text);}else b.append(el('span','',text));
  return b;
}
function actionButton(o:WorkOrder){
  if(!canAct())return null;
  const a=quickAction(o);if(!a)return null;
  if('blocked' in a){const s=el('span','mt-act-wait',a.blocked);return s;}
  const b=el('button','mt-act',a.label);b.type='button';b.title=`${a.label}: ${orderCode(o.id)}`;
  b.addEventListener('click',ev=>{ev.stopPropagation();requestSteps(o,a.steps,`${orderCode(o.id)} · ${a.label}`,a.label);});
  return b;
}
function detailActions(o:WorkOrder){
  const row=el('div','mt-detail-actions');
  const a=canAct()?quickAction(o):null;
  if(a&&!('blocked' in a)){
    const go=el('button','mt-btn mt-primary mt-small',a.label);go.type='button';
    go.addEventListener('click',()=>requestSteps(o,a.steps,`${orderCode(o.id)} · ${a.label}`,a.label));row.append(go);
  }
  if(canAct()){
    const dup=labelled('mt-btn mt-small mt-icon-btn','Duplica',['M9 9h11v11H9z','M5 15H4V4h11v1'],true);
    dup.addEventListener('click',()=>openNewDialog(o));row.append(dup);
  }
  const pr=labelled('mt-btn mt-small mt-icon-btn','Stampa foglio di lavoro',['M6 9V3h12v6','M6 18H4v-7h16v7h-2','M6 14h12v7H6z'],true);
  pr.addEventListener('click',()=>printOrder(o));row.append(pr);
  const mp=labelled('mt-btn mt-small mt-icon-btn','Mostra sulla mappa',['M12 21s-7-6.2-7-11a7 7 0 0 1 14 0c0 4.8-7 11-7 11Z','M12 12.5a2.5 2.5 0 1 0 0-5 2.5 2.5 0 0 0 0 5Z'],true);
  mp.disabled=!o.building_id;mp.setAttribute('aria-label',mapPinName(o.building_id));
  mp.addEventListener('click',()=>{const pid=st.portfolio,bid=o.building_id;if(pid!==null&&bid)showOnMap(bid,()=>h.showBuilding(pid,bid));});row.append(mp);
  return row;
}
function avatarOnly(label:string){
  const words=label.replace(/\(.*?\)/g,' ').trim().split(/\s+/).filter(Boolean);
  const a=el('span','mt-avatar'+(label?'':' mt-avatar-free'),label?((words[0]?.[0]??'')+(words.length>1?words[words.length-1][0]:'')).toUpperCase():'?');
  return a;
}

/* ---------- templates ---------- */
let templateTitle='';
function renderTemplates(show:boolean){
  const box=$('mt-new-templates');box.replaceChildren();box.hidden=!show;templateTitle='';if(!show)return;
  const form=$<HTMLFormElement>('mt-new-form');
  for(const tpl of ORDER_TEMPLATES){
    const b=el('button','mt-tpl',tpl.label);b.type='button';b.setAttribute('aria-pressed','false');
    b.addEventListener('click',()=>{
      const title=form.elements.namedItem('title') as HTMLInputElement;
      if(!title.value.trim()||title.value===templateTitle){title.value=tpl.title;templateTitle=tpl.title;}
      (form.elements.namedItem('priority') as RadioNodeList).value=tpl.priority;
      (form.elements.namedItem('order_type') as HTMLSelectElement).value=tpl.order_type;
      syncNewDefaults();
      box.querySelectorAll('.mt-tpl').forEach(x=>x.setAttribute('aria-pressed',String(x===b)));
      title.focus();title.setSelectionRange(title.value.length,title.value.length);
    });
    box.append(b);
  }
}

/* ---------- saved filters (kept in this browser, per user) ---------- */
type SavedFilter={name:string;chip:ChipKey;search:string;building:number|null};
function savedKey(){return 'swissfm.mt.saved.'+(h.session()?.id??0);}
function loadSaved():SavedFilter[]{
  try{
    const raw=JSON.parse(localStorage.getItem(savedKey())||'[]') as unknown;
    if(!Array.isArray(raw))return [];
    return raw.filter((x):x is SavedFilter=>!!x&&typeof x.name==='string'&&SMART_CHIPS.some(c=>c.key===x.chip)).slice(0,6);
  }catch{return [];}
}
function storeSaved(list:SavedFilter[]){try{localStorage.setItem(savedKey(),JSON.stringify(list));}catch{/* not kept */}}
function isCurrent(f:SavedFilter){return f.chip===st.chip&&f.search===st.search.trim()&&f.building===st.building;}
function renderSavedFilters(box:HTMLElement){
  const saved=loadSaved();
  if(saved.length)box.append(el('span','mt-chip-sep'));
  for(const f of saved){
    const wrap=el('span','mt-saved'+(isCurrent(f)?' mt-saved-on':''));
    const apply=labelled('mt-saved-apply',f.name,['M12 3l2.7 5.6 6.1.9-4.4 4.3 1 6.1L12 17l-5.4 2.9 1-6.1L3.2 9.5l6.1-.9z']);
    apply.setAttribute('aria-pressed',String(isCurrent(f)));
    apply.addEventListener('click',()=>{
      st.chip=f.chip;st.search=f.search;$<HTMLInputElement>('mt-search').value=f.search;st.page=1;st.selected=null;saveUi();
      const b=f.building!==null&&st.buildings.some(x=>x.id===f.building)?f.building:null;
      st.building=b;$<HTMLSelectElement>('mt-building').value=b===null?'':String(b);
      renderChips();void loadOrders();});
    const del=el('button','mt-saved-del','×');del.type='button';del.setAttribute('aria-label',`Rimuovi il filtro ${f.name}`);del.title='Rimuovi';
    del.addEventListener('click',()=>{storeSaved(loadSaved().filter(x=>x.name!==f.name));renderChips();});
    wrap.append(apply,del);box.append(wrap);
  }
  const custom=st.chip!=='OPEN'||!!st.search.trim()||st.building!==null;
  if(custom&&saved.length<6&&!saved.some(isCurrent)){
    const add=el('button','mt-chip mt-chip-add','+ Salva filtro');add.type='button';
    add.addEventListener('click',()=>{
      const chip=SMART_CHIPS.find(c=>c.key===st.chip)?.label??'';
      const building=st.buildings.find(b=>b.id===st.building);
      $('mt-save-sub').textContent=[chip,st.search.trim()?`ricerca «${st.search.trim()}»`:'',building?building.name:''].filter(Boolean).join(' · ');
      $<HTMLInputElement>('mt-save-name').value='';
      $<HTMLDialogElement>('mt-save-dialog').showModal();});
    box.append(add);
  }
}
function saveCurrentFilter(ev:Event){
  ev.preventDefault();
  const name=$<HTMLInputElement>('mt-save-name').value.trim();if(!name)return;
  const list=loadSaved().filter(x=>x.name!==name);
  list.push({name,chip:st.chip,search:st.search.trim(),building:st.building});
  storeSaved(list.slice(-6));$<HTMLDialogElement>('mt-save-dialog').close();renderChips();h.notice(`Filtro «${name}» salvato`);
}

/* ---------- printable work sheet ---------- */
function printOrder(o:WorkOrder){
  const box=$('mt-print');box.replaceChildren();
  const head=el('div','mp-head');
  const brand=el('div','mp-brand');brand.append(el('strong','','SwissFM Geo'),el('span','','Foglio di lavoro'));
  const code=el('div','mp-code');code.append(el('strong','',orderCode(o.id)),el('span','',`Stampato il ${formatDate(today())}`));
  head.append(brand,code);
  const title=el('h1','mp-title',o.title);
  const grid=el('dl','mp-grid');
  const cell=(k:string,v:string)=>{const d=el('div');d.append(el('dt','',k),el('dd','',v||'—'));grid.append(d);};
  cell('Edificio',buildingLine(o));cell('Stato',statusLabel(o.status));
  cell('Priorità',priorityLabel(o.priority));cell('Tipo',typeLabel(o.order_type));
  cell('Scadenza',formatDate(o.due_on));cell('Assegnatario',assigneeLabel(o.assignee));
  box.append(head,title,grid);
  if(o.description){const d=el('div','mp-block');d.append(el('h2','','Descrizione'),el('p','',o.description));box.append(d);}
  const blank=(label:string,cls:string)=>{const d=el('div','mp-block');d.append(el('h2','',label),el('div','mp-box '+cls));box.append(d);};
  blank('Lavoro eseguito','mp-box-l');blank('Materiali utilizzati','mp-box-m');
  const row=el('div','mp-row');
  for(const k of ['Data','Ore impiegate','Firma del tecnico','Visto del responsabile']){const d=el('div');d.append(el('span','',k),el('div','mp-line'));row.append(d);}
  box.append(row,el('div','mp-foot',`${orderCode(o.id)} · ${o.title}`));
  document.documentElement.classList.add('mt-printing');
  window.print();
}
