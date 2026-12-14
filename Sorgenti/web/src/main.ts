import * as maplibreNs from 'maplibre-gl';
const maplibregl:any=maplibreNs;
import 'maplibre-gl/dist/maplibre-gl.css';
import './style.css';
import './shell.css';
import './workspace.css';
import './energy-report.css';
import './split-layout.css';   // v0.4.20: after the sheets it adjusts
import {approxLv95, sphericalDistanceMeters, readableLength, type WgsPoint} from './cartography';
import {renderBuildingDossier, type Dossier} from './building-dossier';
import {installOverlayRecovery} from './map-style-lifecycle';
import {numberOrMissing, clusterLabelFont} from './map-style-guards';
import {coalesce,isCoalescible,type InflightMap} from './inflight';
import type {ReaDeckEffects,ManagedPoint} from './map-effects';
import {defaultFilters,filtersActive,mapFilterParams,paintPreviewFilter,type MapFilters} from './map-filter';
import {initOperations,refreshOperations,resetOperations} from './operations-ui';
import {initContractDecision} from './contract-ui';
import {initPosition,loadPositions,paintPositionPanel,positionBlock,csvColumns,CSV_POSITION_HEADERS} from './position-ui';
import {csvPositionRows} from './position-model';
import {initTelemetry,refreshTelemetry,resetTelemetry} from './telemetry-ui';
import {titleSelect,initMaintenance,openMaintenance,openMaintenanceFor,closeMaintenance,isMaintenanceOpen,resetMaintenance,refreshMaintenance,contextBuilding,reloadMaintenancePage,workspacePortfolio,workspaceBuildings,workspacePortfolioName,syncTheme,snapshotAndPushMap,restoreViewState,returnPageTitle,type WorkspaceContext} from './maintenance-ui';
import {pageTitle,parseStoredViewState,parseViewState} from './workspace-view-state';
import {sessionChipParts} from './shell-logic';
import {STATE_LABEL as COST_STATE,type CostBoard} from './costs-model';
import {initShell,shellSelectionChanged,shellContextChanged,shellReveal,shellStatusChanged,openShellPanel,shellCloseDrawer,showReturnBar,hideReturnBar} from './shell';
import {initPalette} from './palette';
import {initInvoice,openInvoice} from './invoice-ui';
import {categoryShort,reaText} from './rea-codes';
import type {BuildingStatus} from './map-status';
import {beginLoad,shouldApplyLoad,type LoadCtx} from './load-session';
import {initMapTheme,syncMapTheme,ensureMapThemeLayers,isPickingPoint,reframeMap,mapFreePadding,CAMERA_MS,THEME_LAYERS} from './map-theme';
import {mapLink} from './map-link';
import {chf,plural,swissInt,swissMax} from './ui-format';
import {initSplitLayout,splitMapLive} from './split-layout';
import {initRemoveBuilding,removeAction} from './remove-building';
import {canShowRemove} from './remove-building-model';
import {initAddBuildings,beginPage as beginAddPage,attachRow as attachAddRow,endPage as endAddPage,clearPage as clearAddPage,portfolioChanged as addPortfolioChanged,renderSingleAdd} from './add-buildings';

type PublicBuilding = {egid:number;lon:number;lat:number;municipality:string;construction_year:number|null};
type DataBuilding = {id:number;egid:number|null;name:string;municipality:string;lat:number|null;lon:number|null;
  status:string;actual_chf:number|null;area_gf_m2:number|null;issues:string[]};
type Filter = {portfolio_id:number;year:number;region:string};
type Overview = {filters:Filter;buildings:DataBuilding[];buildings_count:number;reconciled_count:number;
  portfolio_total_chf:number|null;data_state:string;quality_issues:unknown[];operations:Record<string,unknown>};
type Session = {id:number;username:string;role:string;csrf:string;display_name?:string|null};
type State = {session:Session|null;portfolio:number|null;year:number;region:string;selectedBuilding:number|null;
  snapshot:Readonly<Overview>|null;sequence:number;managerSequence:number;map:any|null;currentController:AbortController|null;
  lastWriteKey:string|null;mode:'strategy'|'management';activeLayer:string|null};
// v0.3.20: the map starts on the current fiscal year, like the workspace, so the two agree from the first screen.
const state:State={session:null,portfolio:null,year:new Date().getFullYear(),region:'TI',selectedBuilding:null,
  snapshot:null,sequence:0,managerSequence:0,map:null,currentController:null,lastWriteKey:null,mode:'strategy',activeLayer:null};
const $=<T extends HTMLElement=HTMLElement>(id:string):T=>{
  const el=document.getElementById(id);if(!el)throw new Error('Elemento mancante: '+id);return el as T;
};
const text=(el:HTMLElement,value:unknown)=>{el.textContent=String(value??'—');};
const show=(id:string,visible:boolean)=>{$(id).hidden=!visible;};
/** v0.4.14: today's date where the person is (toISOString alone gives the UTC day: yesterday, in the first hour after midnight). */
const localDay=()=>new Date(Date.now()-new Date().getTimezoneOffset()*60000).toISOString().slice(0,10);
let toastTimer:number|undefined,toastKind:'ok'|'error'='ok',toastHeld=0,toastBack:HTMLElement|null=null,toastPaint=0;
/** v0.4.19: the modal windows open, in the order they were opened. The message lives inside the last one: a modal window makes
 *  the rest of the page inert and covers it, so a message outside it was neither seen nor announced. */
const toastModals:HTMLDialogElement[]=[];let toastHome:HTMLElement|null=null;
function placeToast():boolean{
  const el=$('toast');toastHome??=el.parentElement;
  // v0.4.19 (independent verification): while the workspace is open the page behind it (#app) is inert, and a message left there could be
  // seen but neither closed nor announced: then it lives in the body, which is never inert.
  const host=toastModals.filter(d=>d.open).at(-1)??($('app').inert?document.body:toastHome);
  if(host&&el.parentElement!==host){host.append(el);return true;}
  return false;
}
function hideToast(){
  const el=$('toast');if(toastTimer!==undefined)window.clearTimeout(toastTimer);toastTimer=undefined;
  const back=el.contains(document.activeElement)?toastBack:null;
  if(toastPaint){window.cancelAnimationFrame(toastPaint);toastPaint=0;}
  el.classList.remove('show');text(el,'');toastHeld=0;
  if(back&&back.isConnected)back.focus();
}
function toastClock(){
  if(toastTimer!==undefined)window.clearTimeout(toastTimer);toastTimer=undefined;
  const el=$('toast');if(toastKind==='error'||toastHeld>0||!el.classList.contains('show'))return;
  toastTimer=window.setTimeout(hideToast,Math.min(15000,Math.max(6000,3500+70*(el.textContent??'').length)));
}
/** v0.4.14: a message leaves by itself: after 6 seconds a short one, up to 15 a long one. It used to stay until the next one,
 *  so after an action that did nothing the confirmation of the previous action was still on screen.
 *  v0.4.19: only a confirmation leaves by itself, and its time stops while the mouse or the keyboard is on it. An error ('error')
 *  stays until it is closed (button «Chiudi», or Esc on it) or a new message replaces it, and it is announced as an alert. */
function message(m:string,kind?:'error'){
  m=m.replace(/\b(?:Error|TypeError): /g,'');   // the browser's own prefix says nothing to the person
  const el=$('toast');const moved=placeToast();toastKind=kind==='error'?'error':'ok';
  const role=toastKind==='error'?'alert':'status';const changed=moved||el.getAttribute('role')!==role;
  el.setAttribute('role',role);el.setAttribute('aria-live',toastKind==='error'?'assertive':'polite');
  el.dataset.kind=toastKind;
  const paint=()=>{
    text(el,m);
    const close=document.createElement('button');close.type='button';close.className='toast-close';close.setAttribute('aria-label','Chiudi il messaggio');
    close.addEventListener('click',hideToast);el.append(close);   // its visible word comes from the style sheet: the text of the message stays the message
    el.classList.add('show');toastHeld=(el.matches(':hover')?1:0)+(el.contains(document.activeElement)?1:0);toastClock();
  };
  // v0.4.28: a live region that was moved or changed role in the same instant as its text is often not read: the text follows one frame later then.
  if(changed){if(toastPaint)window.cancelAnimationFrame(toastPaint);text(el,'');toastPaint=window.requestAnimationFrame(()=>{toastPaint=0;paint();});}else{if(toastPaint){window.cancelAnimationFrame(toastPaint);toastPaint=0;}paint();}
}
function initToast(){
  const el=$('toast');placeToast();
  el.addEventListener('mouseenter',()=>{toastHeld++;toastClock();});
  el.addEventListener('mouseleave',()=>{toastHeld=Math.max(0,toastHeld-1);toastClock();});
  el.addEventListener('focusin',ev=>{if(!el.contains(ev.relatedTarget as Node|null)){toastBack=ev.relatedTarget as HTMLElement|null;toastHeld++;toastClock();}});
  el.addEventListener('focusout',ev=>{if(!el.contains(ev.relatedTarget as Node|null)){toastHeld=Math.max(0,toastHeld-1);toastClock();}});
  el.addEventListener('keydown',ev=>{if(ev.key==='Escape'){ev.preventDefault();ev.stopPropagation();hideToast();}});
  new MutationObserver(records=>{
    for(const r of records){const d=r.target;if(!(d instanceof HTMLDialogElement))continue;
      const i=toastModals.indexOf(d);if(i>=0)toastModals.splice(i,1);if(d.open&&d.matches(':modal'))toastModals.push(d);}
    placeToast();
  }).observe(document.body,{subtree:true,attributes:true,attributeFilter:['open']});
}
function formatCHF(x:number|null){return x===null?'Dato non disponibile':chf(x,2);}
// v0.4.28: the same GET asked twice while the first is still on its way is one request (no cache: gone when the answer arrives).
const inflightGets:InflightMap<unknown>=new Map();
function request<T>(path:string,init:RequestInit={}):Promise<T>{
  if(!isCoalescible(init.method))return requestNow<T>(path,init);
  const {signal,...rest}=init;
  return coalesce<unknown>(inflightGets,path,s=>requestNow<unknown>(path,{...rest,signal:s}),signal,v=>structuredClone(v)) as Promise<T>;
}
async function requestNow<T>(path:string,init:RequestInit={}):Promise<T>{
  const headers=new Headers(init.headers);
  if(init.method && init.method!=='GET'){
    headers.set('Content-Type','application/json');
    if(state.session)headers.set('X-CSRF-Token',state.session.csrf);
  }
  let resp:Response;
  try{resp=await fetch(path,{...init,headers,credentials:'same-origin',cache:'no-store'});}
  catch(e){if((e as Error).name==='AbortError')throw e;
    // Said here, once for every page: some pages keep their own errors quiet and would otherwise stay blank.
    const unreachable='Programma non raggiungibile: controllare che SwissFM sia avviato su questo computer.';
    message(unreachable,'error');throw new AppError(unreachable,0);}
  // v0.4.19 (independent verification): the server answers again, so "not reachable" is no longer true and must not stay on screen
  if($('toast').classList.contains('show')&&($('toast').textContent??'').startsWith('Programma non raggiungibile'))hideToast();
  if(!resp.ok){
    let m=resp.status===401?'Accesso richiesto.':resp.status===429?'Troppe richieste: attendere qualche minuto e riprovare.':`Richiesta non riuscita (codice ${resp.status}).`;
    let code:string|undefined;
    try{const e=await resp.json();m=e.error??m;if(typeof e.code==='string')code=e.code;}catch{/* no JSON */}   // v0.4.21: the machine code travels with the error
    throw new AppError(m,resp.status,code);
  }
  return resp.json() as Promise<T>;
}
/** v0.4.3: an error whose text is the sentence for the person; String(e) no longer prints "Error: HTTP 401". */
class AppError extends Error{
  constructor(message:string,readonly status:number,readonly code?:string){super(message);this.name='AppError';}
  override toString(){return this.message;}
}
const registryOnline=()=>document.documentElement.dataset.registry==='online';
async function loadRegistryMode(){
  try{const mode=await request<{local:boolean}>('/api/registry/mode');document.documentElement.dataset.registry=mode.local?'local':'online';}
  catch{document.documentElement.dataset.registry='local';}
  if(registryOnline()){
    $<HTMLInputElement>('egid-search').placeholder='Indirizzo o EGID nel registro federale';
    $('search-status').textContent=state.session?'Ricerca nel registro federale (serve internet).':'Accedi per cercare nel registro federale.';
  }
}
function context():Filter|null{
  if(state.portfolio===null)return null;
  return {portfolio_id:state.portfolio,year:state.year,region:state.region};
}
function sameContext(a:Filter,b:Filter|null){return b!==null&&a.portfolio_id===b.portfolio_id&&a.year===b.year&&a.region===b.region;}
let keepWorkspace=false; // v0.4.11: true while the map follows the workspace, which must not be reset by its own change
function resetPrivate(){if(!keepWorkspace)resetMaintenance();state.lastWriteKey=null;state.snapshot=null;state.selectedBuilding=null;state.sequence++;state.managerSequence++;state.currentController?.abort();
  show('asset-form',false);resetOperations();resetTelemetry();text($('building-list'),'');text($('management-content'),'');text($('numbers'),'Nessun risultato');
  privateMapPoints=[];deckEffects?.clearPrivate();buildingStatus=new Map();++statusSequence;refreshStatusLayer();
  for(const id of ['fm-ledger-map','portfolio-arcs']){const checkbox=$<HTMLInputElement>(id);checkbox.checked=false;checkbox.disabled=true;}
  $('portfolio-map-status').textContent='Accedi e seleziona un portafoglio per gli indicatori gestionali.';
  ($<HTMLButtonElement>('export')).disabled=true;shellContextChanged();}
/** Workspace -> map: select the same portfolio if needed, then open the building's drawer. */
async function showBuildingOnMap(portfolio:number,building:number){
  const list=$<HTMLSelectElement>('portfolio');
  if(state.portfolio!==portfolio||!state.snapshot){
    if(![...list.options].some(o=>o.value===String(portfolio))){message('Portafoglio non disponibile nella vista mappa.');return;}
    list.value=String(portfolio);
    // v0.4.11.1: the workspace asked for this change: it must not be reset by it (it then fell back to the first portfolio)
    keepWorkspace=true;try{filterChanged();}finally{keepWorkspace=false;}
    await loadOverview();
  }
  const target=state.snapshot?.buildings.find(b=>b.id===building);
  if(!target){message('Edificio non presente nel riepilogo dell’esercizio selezionato.');return;}
  if(isMaintenanceOpen()){
    snapshotAndPushMap();
    closeMaintenance({keepHash:true});
    showReturnBar(returnPageTitle());
  }else closeMaintenance();
  await selectPrivateBuilding(target);
}
/** v0.3.17: from the workspace straight to one form of the building drawer (invoice, verification, measuring points, rules).
 *  The building is selected, the management mode switched on, every enclosing <details> unfolded and the form filled where asked. */
async function openBuildingPanel(portfolio:number,building:number,anchor:string,fill?:Record<string,string>){
  await showBuildingOnMap(portfolio,building);
  if(state.selectedBuilding!==building)return;
  if(state.mode!=='management')switchMode('management');
  const reveal=()=>{
    const n=document.getElementById(anchor);if(!n)return;
    for(let p:HTMLElement|null=n;p;p=p.parentElement)if(p instanceof HTMLDetailsElement)p.open=true;
    if(fill&&n instanceof HTMLFormElement)for(const [name,value] of Object.entries(fill)){
      const field=n.elements.namedItem(name);if(field instanceof HTMLInputElement&&!field.value)field.value=value;}
    shellReveal(anchor);
    if(n instanceof HTMLFormElement){
      const inputs=[...n.querySelectorAll<HTMLInputElement>('input:not([type=hidden]):not([disabled])')];
      (inputs.find(i=>!i.value)??inputs[0]??n).focus({preventScroll:true}); // first field still to fill
    }
  };
  // The workbench is shown by an asynchronous refresh: reveal now and once more when it has had time to appear.
  reveal();window.setTimeout(reveal,700);
}
/** Changing year or territory reloads the portfolio. The building that was open stays open when it still belongs to the
 *  new context; otherwise its drawer is closed, so the map never shows a building that is no longer selected. */
async function changeFilterKeepingBuilding(){
  const pid=state.portfolio,keep=state.selectedBuilding;
  filterChanged();
  if(state.portfolio===null)return;
  await loadOverview();
  if(keep===null)return;
  const again=state.portfolio===pid?state.snapshot?.buildings.find(b=>b.id===keep):undefined;
  if(again)await selectPrivateBuilding(again);else shellCloseDrawer();
}
/** v0.3.20: what the map is on, handed to the workspace whenever it is opened from here. */

async function returnToWorkspace(){
  hideReturnBar();
  const packed=parseStoredViewState((history.state as {swissfmView?:unknown}|null)?.swissfmView)
    ?? parseViewState(location.hash)
    ?? (()=>{try{return parseStoredViewState(JSON.parse(sessionStorage.getItem('swissfm-return-view')||'null'));}catch{return null;}})();
  if(packed){await restoreViewState(packed);return;}
  openMaintenance();
}
/** v0.4.11 · One portfolio for the windows (invoice, verify/reject, contract decision): the workspace's when it is open, the map's otherwise. */
function activePortfolio():number|null{if(state.session===null)return null;return isMaintenanceOpen()?workspacePortfolio():state.portfolio;}
function activePortfolioName():string{
  if(isMaintenanceOpen())return workspacePortfolioName();
  const o=$<HTMLSelectElement>('portfolio').selectedOptions[0];return o&&o.value?(o.textContent??''):'';
}
function activeBuildings(){
  if(isMaintenanceOpen())return workspaceBuildings();
  return state.snapshot&&state.snapshot.filters.portfolio_id===state.portfolio?state.snapshot.buildings:[];
}
/** v0.4.11 · Workspace → map: the map takes the portfolio chosen in the workspace. */
function followWorkspacePortfolio(portfolio:number|null){
  if(portfolio===null||state.session===null||state.portfolio===portfolio)return;
  const list=$<HTMLSelectElement>('portfolio');
  if(![...list.options].some(o=>o.value===String(portfolio)))return;
  list.value=String(portfolio);
  keepWorkspace=true;try{filterChanged();}finally{keepWorkspace=false;}
  void loadOverview();
}
function mapContext():WorkspaceContext{return {portfolio:state.portfolio,building:state.selectedBuilding,year:state.year};}
/** Workspace → map: the fiscal year chosen in the workspace becomes the map's year, so the two never show different years. */
function adoptWorkspaceYear(context:WorkspaceContext){
  if(!state.session||state.portfolio===null||context.portfolio!==state.portfolio||context.year===state.year)return;
  const input=$<HTMLInputElement>('year');
  if(!Number.isFinite(context.year)||context.year<Number(input.min)||context.year>Number(input.max))return;
  input.value=String(context.year);void changeFilterKeepingBuilding();
}
function sessionLabel(s:Session){return sessionChipParts(s).label;}
function paintWhoami(){
  const node=$('whoami');
  node.replaceChildren();
  if(!state.session){node.textContent='Accesso richiesto';shellContextChanged();return;}
  const parts=sessionChipParts(state.session);
  const name=document.createElement('span');name.className='sh-who-name';name.textContent=parts.name;
  const meta=document.createElement('span');meta.className='sh-who-meta';meta.textContent=parts.meta;
  node.append(name,meta);
  shellContextChanged();
}
async function loginRestore(){
  try{state.session=await request<Session>('/api/auth/me');await enterWorkspace();}
  catch{
    // A late 401 from a request started before the form login must not wipe a session already established.
    if(state.session)return;
    state.session=null;resetPrivate();show('login-box',true);show('workspace-box',false);show('logout',false);
  }
}
async function enterWorkspace(){
  show('login-box',false);show('workspace-box',true);show('logout',true);
  paintWhoami();
  show('asset-form',false);
  const portfolios=await request<Array<{id:number;name:string}>>('/api/portfolios');
  const list=$<HTMLSelectElement>('portfolio');list.replaceChildren(new Option(portfolios.length?'Seleziona':'Nessun portafoglio',''));
  portfolios.forEach(p=>list.add(new Option(p.name,String(p.id))));
  titleSelect(list);
  show('pf-new-form',state.session?.role==='ADMIN');
  if(registryOnline())$('search-status').textContent='Ricerca nel registro federale (serve internet).';
  // With a single authorised portfolio there is nothing to choose: open it directly.
  if(portfolios.length===1){list.value=String(portfolios[0].id);filterChanged();void loadOverview();}
  void refreshMaintenance();
}
async function loginSubmit(ev:Event){ev.preventDefault();const btn=$<HTMLButtonElement>('login-form').querySelector('button')!;
  btn.disabled=true;try{
    const payload={username:$<HTMLInputElement>('username').value,password:$<HTMLInputElement>('password').value};
    state.session=await request<Session>('/api/auth/login',{method:'POST',body:JSON.stringify(payload)});
    $<HTMLInputElement>('password').value='';await enterWorkspace();
  }catch(e){const status=e instanceof AppError?e.status:-1;
    message(status===401?'Nome utente o password non corretti.'
      :status===429?'Troppi tentativi sbagliati: l\'accesso è sospeso per un tempo che va da 30 secondi a 5 minuti. Riprovare più tardi.'
      :'Accesso non riuscito. '+String(e),'error');}finally{btn.disabled=false;}
}
async function logout(){
  try{await request('/api/auth/logout',{method:'POST',body:'{}'});
    state.session=null;resetPrivate();show('login-box',true);show('workspace-box',false);show('logout',false);
    text($('whoami'),'Accesso richiesto');
  }catch(e){message('Logout non completato: la sessione potrebbe essere ancora attiva. '+String(e),'error');}
}
function filterChanged(){
  titleSelect($<HTMLSelectElement>('portfolio'));
  state.portfolio=Number($<HTMLSelectElement>('portfolio').value)||null;
  state.year=Number($<HTMLInputElement>('year').value);
  state.region=$<HTMLSelectElement>('region').value;
  resetPrivate();
  addPortfolioChanged();   // v0.4.26: search results show the state for the earlier portfolio
}
function paintOverviewLoading(){text($('numbers'),'Caricamento...');}
function paintOverviewError(reason:string){
  const node=$('numbers');node.replaceChildren();
  const p=document.createElement('p');p.className='hint';
  const clean=reason.replace(/^Error:\s*/,'');
  p.textContent='Il riepilogo del portafoglio non è disponibile'+(clean?': '+clean:'.');
  const retry=document.createElement('button');retry.type='button';retry.className='pane-link';retry.textContent='Riprova';
  retry.addEventListener('click',()=>void loadOverview());
  node.append(p,retry);
  ($<HTMLButtonElement>('export')).disabled=true;
}
async function loadOverview(){
  const current=context();if(!current){message('Seleziona un portafoglio');return;}
  const seq=beginLoad(state.sequence);state.sequence=seq;
  state.currentController?.abort();const aborter=new AbortController();state.currentController=aborter;
  ($<HTMLButtonElement>('export')).disabled=true;
  paintOverviewLoading();
  const stillCurrent=()=>shouldApplyLoad(seq,state.sequence,current,context());
  const statusSeq=++statusSequence;
  // Start overview, costs and status together so a later MapLibre pause cannot serialize them.
  const overviewReq=request<Overview>(`/api/portfolio/${current.portfolio_id}/overview?year=${current.year}&region=${encodeURIComponent(current.region)}`,{signal:aborter.signal});
  const costsReq=request<CostBoard>(`/api/fm/${current.portfolio_id}/costs/board?year=${current.year}`,{signal:aborter.signal}).then(c=>c,e=>{
    if((e as Error).name==='AbortError')throw e;return null;
  });
  const statusReq=request<{buildings:BuildingStatus[]}>(`/api/fm/${current.portfolio_id}/buildings/status`,{signal:aborter.signal}).then(d=>d,e=>{
    if((e as Error).name==='AbortError')throw e;return null;
  });
  const positionsReq=loadPositions(current.portfolio_id,current.year);   // v0.4.20: coordinates of the buildings (never fails: without them the blocks are not drawn)
  try{
    const [data,costs,status]=await Promise.all([overviewReq,costsReq,statusReq]);
    if(!stillCurrent()||!shouldApplyLoad(seq,state.sequence,current,data.filters as LoadCtx))return;
    state.snapshot=Object.freeze(data);
    if(statusSeq===statusSequence){
      if(status){buildingStatus=new Map(status.buildings.map(b=>[b.building_id,b]));}
      else{buildingStatus=new Map();}
    }
    const costOf=new Map((costs?.buildings??[]).map(b=>[b.id,b]));
    privateMapPoints=data.buildings.flatMap(b=>b.lat!==null&&b.lon!==null&&Number.isFinite(b.lat)&&Number.isFinite(b.lon)
      ? [{id:b.id,position:[b.lon,b.lat] as [number,number],reconciled:b.status==='RECONCILED'}] : []);
    for(const id of ['fm-ledger-map','portfolio-arcs'])$<HTMLInputElement>(id).disabled=false;
    refreshPrivateMap();
    if(statusSeq===statusSequence){
      if(status){refreshStatusLayer();shellStatusChanged();}
    }
    const node=$('numbers');node.replaceChildren();
    const grid=document.createElement('div');grid.className='stats';
    for(const [title,value] of [['Edifici',String(data.buildings_count)],['Speso confermato',costs?chf(costs.totals.spent_chf):'Non disponibile'],
         ['Budget approvato',costs?(costs.totals.budget_chf===null?'Nessuno':chf(costs.totals.budget_chf)):'Non disponibile'],
         ['Riconciliati',`${data.reconciled_count} di ${data.buildings_count}`]]){
      const cell=document.createElement('div');cell.className='stat';
      const label=document.createElement('span');text(label,title);const content=document.createElement('strong');text(content,value);
      cell.append(label,content);grid.append(cell);
    }
    node.append(grid);
    const warn=$('context-warning');show('context-warning',data.data_state!=='COMPLETE'||!costs);
    if(!costs)text(warn,'Costi non leggibili in questo momento: nessun importo viene mostrato.');
    else if(data.data_state!=='COMPLETE')text(warn,`Importi come nella pagina Costi: fatture verificate, esercizio ${current.year}. La riconciliazione annuale non è completa (${data.reconciled_count} di ${data.buildings_count} edifici).`);
    const toCosts=document.createElement('button');toCosts.type='button';toCosts.className='pane-link';text(toCosts,'Apri la pagina Costi');
    toCosts.addEventListener('click',()=>openMaintenance('costs'));node.append(toCosts);
    await positionsReq;if(!stillCurrent())return;paintPositionPanel();   // v0.4.20: box «senza posizione» and GeoJSON link
    const list=$('building-list');list.replaceChildren();
    data.buildings.forEach(b=>{
      const item=document.createElement('button');item.type='button';item.className='item';
      const bold=document.createElement('strong');text(bold,`${b.name||'EGID '+b.egid} — ${b.municipality}`);
      const cb=costOf.get(b.id);
      const small=document.createElement('small');text(small,!cb?'Costi non disponibili'
        :cb.budget_chf===null?`Speso ${chf(cb.spent_chf)} · senza budget`:`Speso ${chf(cb.spent_chf)} di ${chf(cb.budget_chf)} · ${COST_STATE[cb.state].toLowerCase()}`);
      item.append(bold,small);item.addEventListener('click',()=>void selectPrivateBuilding(b));
      // v0.4.20: the coordinates of the building under its row
      const row=document.createElement('div');row.className='pos-item';row.append(item);
      const where=positionBlock(b.id,true);if(where)row.append(where);list.append(row);
    });
    ($<HTMLButtonElement>('export')).disabled=false;
  }catch(e){
    if((e as Error).name==='AbortError'){if(stillCurrent())paintOverviewError('Richiesta interrotta.');return;}
    if(stillCurrent()){message('Dashboard: '+String(e),'error');paintOverviewError(String(e));}
  }
}
function escapeCsv(value:unknown):string{
  const raw=String(value??'');const guarded=/^\s*[=+@\-\t\r]/.test(raw)?"'"+raw:raw;
  return '"'+guarded.replaceAll('"','""')+'"';
}
function exportCsv(){const data=state.snapshot,ctx=context();
  if(!data||!sameContext(data.filters,ctx)){message('Dati non aggiornati per i filtri scelti');return;}
  // v0.4.20: five columns with the position (empty when the building has none); v0.4.21: positions not loaded yet = empty columns and a notice, no refusal
  const pos=csvPositionRows(data.buildings.map(b=>csvColumns(data.filters.portfolio_id,data.filters.year,b.id)));
  const where=new Map(data.buildings.map((b,i)=>[b.id,pos.rows[i]]));
  const headers=['portfolio_id','year','region','building_id','egid','municipality','status','actual_chf','area_gf_m2',...CSV_POSITION_HEADERS];
  const content=[headers.join(';'),...data.buildings.map(b=>
    [data.filters.portfolio_id,data.filters.year,data.filters.region,b.id,b.egid,b.municipality,b.status,b.actual_chf,b.area_gf_m2,...(where.get(b.id)??[])]
    .map(escapeCsv).join(';'))].join('\r\n');
  const blob=new Blob(['\ufeff'+content],{type:'text/csv;charset=utf-8'});
  const url=URL.createObjectURL(blob);const a=document.createElement('a');a.href=url;
  a.download=`swissfm_p${data.filters.portfolio_id}_${data.filters.year}_${data.filters.region}.csv`;
  document.body.append(a);a.click();a.remove();URL.revokeObjectURL(url);
  if(pos.notice)message(pos.notice);   // v0.4.21: informative, not an error
}
let managementPage=1;
async function selectPrivateBuilding(b:DataBuilding){
  managementPage=1;state.selectedBuilding=b.id;state.managerSequence++;refreshStatusLayer();
  text($('detail-title'),b.name?.trim()||`EGID ${b.egid??'non presente'}`);
  text($('sh-subtitle'),[b.egid!==null?`EGID ${b.egid}`:'EGID non presente',b.municipality].filter(Boolean).join(' · '));
  shellSelectionChanged();
  text($('detail-body'),`${b.status} · Costo effettivo: ${formatCHF(b.actual_chf)} · Superficie GF: ${b.area_gf_m2??'non certificata'} m²`);
  show('asset-form',state.mode==='management'&&state.session?.role!=='ANALYST');
  if(b.lon!==null&&b.lat!==null&&state.map)state.map.flyTo({center:[b.lon,b.lat],zoom:15,padding:mapFreePadding(),duration:CAMERA_MS});
  if(b.egid!==null){
    if(b.lon!==null&&b.lat!==null){selectedRea={egid:b.egid,point:[b.lon,b.lat]};refreshReaSelection();}
    // Public REA dossier is distinct from the ACL-protected management details below.
    void displayBuildingDossier(b.egid,true);
  }else{dossierAbort?.abort();++dossierSequence;}
  // v0.4.19: the lists of the previous building go at once, and nothing can be sent until those of this one arrive
  if(state.portfolio!==null){resetOperations(state.mode==='management');resetTelemetry(state.mode==='management');await loadManagement(state.portfolio,b.id);if(state.mode==='management'){void refreshOperations();void refreshTelemetry();}}
}
async function loadManagement(pid:number,bid:number){
  const seq=++state.managerSequence;const year=state.year;
  try{
    const data=await request<{assets:Array<{name:string}>,contracts:Array<{provider:string}>,
      controls:Array<{title:string}>,documents:Array<{document_ref:string}>,pagination:Record<string,{total:number;returned:number;has_more:boolean}>}>(
      `/api/portfolio/${pid}/building/${bid}/management?year=${year}&page=${managementPage}`);
    if(seq!==state.managerSequence||state.portfolio!==pid||state.selectedBuilding!==bid||state.year!==year)return;
    const root=$('management-content');root.replaceChildren();
    for(const [title,kind,items] of [
       ['Componenti','asset',data.assets],['Contratti','contract',data.contracts],
       ['Controlli','control',data.controls],['Righe documenti','documents',data.documents]] as const){
      const group=document.createElement('details');group.className='fm-panel';
      const info=data.pagination[kind];
      const summary=document.createElement('summary');summary.textContent=`${title}: ${plural(info.total,'voce','voci')} · pagina ${managementPage}`;
      group.append(summary);
      for(const item of items){
        const r=document.createElement('div');r.className='row';text(r,(item as {name?:string;provider?:string;title?:string;document_ref?:string}).name??
          (item as {provider?:string}).provider??(item as {title?:string}).title??(item as {document_ref?:string}).document_ref);group.append(r);
      }
      root.append(group);
    }
    const pager=document.createElement('div');pager.className='fm-page';
    const previous=document.createElement('button');previous.type='button';previous.textContent='Pagina precedente';previous.disabled=managementPage<=1;
    const next=document.createElement('button');next.type='button';next.textContent='Pagina successiva';
    next.disabled=!Object.values(data.pagination).some(x=>x.has_more);
    previous.onclick=()=>{--managementPage;void loadManagement(pid,bid);};
    next.onclick=()=>{++managementPage;void loadManagement(pid,bid);};
    pager.append(previous,next);root.append(pager);
  }catch(e){if(seq===state.managerSequence)message('Scheda gestionale: '+String(e),'error');}
}
async function saveAsset(ev:Event){ev.preventDefault();if(!state.session||state.portfolio===null||state.selectedBuilding===null)return;
  const button=$<HTMLButtonElement>('asset-submit');button.disabled=true;
  const payload={portfolio_id:state.portfolio,building_id:state.selectedBuilding,
    name:$<HTMLInputElement>('asset-name').value,evidence_ref:$<HTMLInputElement>('asset-evidence').value,
    condition_grade:$<HTMLSelectElement>('asset-grade').value?Number($<HTMLSelectElement>('asset-grade').value):null,inspected_on:null};
  if(state.lastWriteKey===null)state.lastWriteKey=crypto.randomUUID()+'-fm';
  try{
    await request('/api/assets',{method:'POST',headers:{'Idempotency-Key':state.lastWriteKey},body:JSON.stringify(payload)});
    state.lastWriteKey=null;message('Componente creato.');await loadManagement(state.portfolio,state.selectedBuilding);
    if(state.mode==='management')void refreshOperations(); // v0.4.16: the new component appears in the lists of the forms
  }catch(e){message('Salvataggio: '+String(e),'error');}
  finally{button.disabled=false;}
}
type SearchAddress = PublicBuilding & {type:'address';edid:number|null;street:string|null;house_number:string|null;
  postcode:number|null;locality:string|null;municipality_code:string|null;category:number|null};
type SearchMunicipality = {type:'municipality';name:string;code:string};
type AddressSearchResult={query:string;effective_query:string;did_you_mean:string|null;
  items:SearchAddress[];municipalities:SearchMunicipality[];total_addresses:number;total_buildings:number;
  page:number;page_size:number;has_more:boolean};
let addressSequence=0;
let addressAbort:AbortController|null=null;
let addressTimer:ReturnType<typeof setTimeout>|null=null;
let addressPage=1;
let addressQuery='';
let lastSearchPage:{data:AddressSearchResult;query:string;municipality:string;category:string}|null=null;
function highlight(el:HTMLElement,value:string,needle:string){
  // Token-level highlighting is safe: build DOM nodes, never injected innerHTML.
  el.replaceChildren();
  const fold=(s:string)=>s.normalize('NFKD').replace(/\p{M}/gu,'').toLocaleLowerCase('it-CH');
  const keywords=new Set((needle.match(/[\p{L}\p{N}]+/gu)||[]).map(fold).filter(x=>x.length>=2));
  const fragments=value.match(/[\p{L}\p{N}]+|[^\p{L}\p{N}]+/gu)||[value];
  for(const fragment of fragments){
    if(keywords.has(fold(fragment))){const mark=document.createElement('mark');mark.textContent=fragment;el.append(mark);}
    else el.append(document.createTextNode(fragment));
  }
}
function addressLabel(p:SearchAddress){
  const street=[p.street||'Indirizzo non disponibile',p.house_number||''].filter(Boolean).join(' ');
  const locality=p.locality||p.municipality||'';
  return `${street} · ${p.postcode??''} ${locality}`.trim();
}
function addResultHeading(parent:HTMLElement,label:string){
  const title=document.createElement('h3');title.className='search-heading';title.textContent=label;parent.append(title);
}
function renderAddressSearch(data:AddressSearchResult,term:string){
  const list=$('search-results');list.replaceChildren();clearHover();
  const adding=beginAddPage();   // v0.4.26: the administrator with a portfolio chosen can add from the rows; the selection starts again
  if(data.did_you_mean){
    const correction=document.createElement('button');correction.type='button';correction.className='search-correction';
    correction.textContent=`Intendevi «${data.did_you_mean}»?`;
    correction.addEventListener('click',()=>{const input=$<HTMLInputElement>('egid-search');input.value=data.did_you_mean!;void runAddressSearch(1);});
    list.append(correction);
  }
  if(data.municipalities.length){
    addResultHeading(list,'Comuni');
    data.municipalities.forEach(m=>{
      const item=document.createElement('button');item.type='button';item.className='item';
      const label=document.createElement('strong');highlight(label,m.name,term);
      const meta=document.createElement('small');meta.textContent=`Comune · codice ${m.code}`;
      item.append(label,meta);
      item.addEventListener('click',()=>{const input=$<HTMLInputElement>('egid-search');input.value=m.name;void runAddressSearch(1);});
      list.append(item);
    });
  }
  if(data.items.length)addResultHeading(list,'Indirizzi e numeri civici');
  data.items.forEach(p=>{
    const row=document.createElement('div');row.className='search-row';
    const item=document.createElement('button');item.type='button';item.className='item';
    const title=document.createElement('strong');highlight(title,addressLabel(p),term);
    // v0.4.4.2: the online search knows the postal locality, not the municipality name: nothing is shown in its place.
    const meta=document.createElement('small');meta.textContent=[`EGID ${p.egid}`,p.municipality?p.municipality+(p.locality&&p.locality!==p.municipality?' / '+p.locality:''):(p.locality?`località ${p.locality}`:'')].filter(Boolean).join(' · ');
    item.append(title,meta);item.dataset.egid=String(p.egid);
    item.addEventListener('click',()=>void publicBuilding(p));
    item.addEventListener('mouseenter',()=>showHover(p.egid,[p.lon,p.lat]));
    item.addEventListener('mouseleave',clearHover);
    item.addEventListener('focus',()=>showHover(p.egid,[p.lon,p.lat]));
    item.addEventListener('blur',clearHover);
    row.append(item);if(adding)attachAddRow(row,p.egid,addressLabel(p));
    list.append(row);
  });
  if(adding)void endAddPage(list);
  if(data.items.length===0 && data.municipalities.length===0)list.textContent='Nessun indirizzo trovato. Prova con la via, il Comune o l’EGID.';
  $('search-status').textContent=`${swissInt(data.total_addresses)} ingressi · ${swissInt(data.total_buildings)} edifici distinti`;
  const exportButton=$<HTMLButtonElement>('search-export');exportButton.hidden=data.items.length===0;exportButton.disabled=data.items.length===0;
  addressPage=data.page;
  const pagination=$('search-pagination');pagination.hidden=data.total_addresses<=data.page_size;
  ($<HTMLButtonElement>('search-prev')).disabled=data.page===1;
  ($<HTMLButtonElement>('search-next')).disabled=!data.has_more;
  $('search-pages').textContent=`Pagina ${data.page} / ${Math.ceil(data.total_addresses/data.page_size)||1}`;
}
async function runAddressSearch(page=1){
  const q=$<HTMLInputElement>('egid-search').value.trim();
  if(registryOnline()&&!state.session){clearAddPage();$('search-results').replaceChildren();show('search-pagination',false);
    $('search-status').textContent='Accedi per cercare nel registro federale.';return;}
  if(q.length<2){lastSearchPage=null;clearAddPage();addressAbort?.abort();++addressSequence;$('search-results').replaceChildren();
    show('search-export',false);
    $('search-status').textContent='Scrivi almeno 2 caratteri.';show('search-pagination',false);return;}
  const seq=++addressSequence;lastSearchPage=null;show('search-export',false);
  addressAbort?.abort();const controller=new AbortController();addressAbort=controller;
  addressQuery=q;
  $('search-status').textContent='Ricerca in corso…';
  try{
    const municipality=$<HTMLSelectElement>('address-municipality').value;
    const category=$<HTMLSelectElement>('address-category').value;
    const response=await request<AddressSearchResult>(`/api/geo/search-v2?q=${encodeURIComponent(q)}&page=${page}&page_size=20`+
      `&municipality_code=${encodeURIComponent(municipality)}&category=${encodeURIComponent(category)}`,
      {signal:controller.signal});
    if(seq!==addressSequence||addressQuery!==$<HTMLInputElement>('egid-search').value.trim())return;
    lastSearchPage={data:response,query:q,municipality,category};
    renderAddressSearch(response,q);
  }catch(e){if((e as Error).name!=='AbortError'&&seq===addressSequence){
    $('search-status').textContent='Ricerca non disponibile';message('Ricerca indirizzi: '+String(e),'error');}}
}
function exportAddressPage(){
  const snapshot=lastSearchPage;
  if(!snapshot || snapshot.query!==$<HTMLInputElement>('egid-search').value.trim() ||
     snapshot.municipality!==$<HTMLSelectElement>('address-municipality').value ||
     snapshot.category!==$<HTMLSelectElement>('address-category').value){
    message('Ricerca modificata: esegui nuovamente la ricerca prima di esportare.');return;
  }
  const columns=['egid','edid','via','numero_civico','npa','localita','comune','categoria_rea','categoria_rea_descrizione','lon_wgs84','lat_wgs84'];
  const rows=snapshot.data.items.map(p=>[p.egid,p.edid,p.street,p.house_number,p.postcode,p.locality,
    p.municipality,p.category,reaText(p.category)??'',p.lon,p.lat].map(escapeCsv).join(';'));
  // Explicitly page-scoped, since search API paginates results and cannot silently export only a subset.
  const csv=['# SwissFM Geo · Archivio REA (dati registrati, non costi effettivi)',
    `# Ricerca: ${snapshot.query.replace(/[\r\n]/g,' ')}, pagina ${snapshot.data.page}, righe ${snapshot.data.items.length} di ${snapshot.data.total_addresses}`,
    columns.join(';'),...rows].join('\r\n');
  const url=URL.createObjectURL(new Blob(['\ufeff'+csv],{type:'text/csv;charset=utf-8'}));
  const a=document.createElement('a');a.href=url;a.download=`swissfm_ricerca_pagina_${snapshot.data.page}.csv`;
  document.body.append(a);a.click();a.remove();URL.revokeObjectURL(url);
}
function toggleTheme(){
  const dark=document.documentElement.dataset.theme!=='dark';
  document.documentElement.dataset.theme=dark?'dark':'light';
  const btn=$<HTMLButtonElement>('theme-toggle');btn.setAttribute('aria-pressed',String(dark));
  btn.textContent=dark?'Tema chiaro':'Tema scuro';
  try{localStorage.setItem('swissfm-theme',dark?'dark':'light');}catch{/* private browsing */}
  syncTheme();
}
function restoreTheme(){
  let preferred='light';
  try{if(window.matchMedia('(prefers-color-scheme: dark)').matches)preferred='dark';}catch{/* keep light */}
  try{preferred=localStorage.getItem('swissfm-theme')||preferred;}catch{/* ignore */}
  document.documentElement.dataset.theme=preferred==='dark'?'dark':'light';
  const btn=$<HTMLButtonElement>('theme-toggle');btn.setAttribute('aria-pressed',String(preferred==='dark'));
  btn.textContent=preferred==='dark'?'Tema chiaro':'Tema scuro';
  syncTheme();
}
function searchPublic(ev:Event){ev.preventDefault();if(addressTimer!==null)clearTimeout(addressTimer);void runAddressSearch(1);}
async function loadSearchFilters(){
  try{
    const data=await request<{municipalities:Array<{code:string;name:string}>,
        categories:Array<{category:number;buildings:number}>}>('/api/geo/search-filters');
    const municipality=$<HTMLSelectElement>('address-municipality');
    data.municipalities.forEach(m=>municipality.add(new Option(m.name,m.code)));
    const category=$<HTMLSelectElement>('address-category');
    data.categories.forEach(c=>category.add(new Option(`${categoryShort(c.category)} (${c.category}) · ${swissInt(c.buildings)} edifici`,String(c.category))));
  }catch(e){message('Filtri REA: '+String(e),'error');}
}
function addressInput(){++addressSequence;addressAbort?.abort();if(addressTimer!==null)clearTimeout(addressTimer);
  addressTimer=setTimeout(()=>void runAddressSearch(1),220);}

// Cartographic state is separate from the private financial/portfolio state.
let selectedRea: {egid:number;point:WgsPoint}|null=null;
let deckEffects: ReaDeckEffects | null = null;
let deckActivation: Promise<void> | null = null;
let privateMapPoints:ManagedPoint[]=[];
let mapFilters:MapFilters=defaultFilters();
let mapFilterTimer:ReturnType<typeof setTimeout>|null=null;
let proximityEnabled = false;
let proximityRadius = 250;
let hoverRea:{egid:number;point:WgsPoint}|null=null;
let viewportSequence=0;
let viewportAbort:AbortController|null=null;
let lastViewportPayload: {type:string;features:unknown[]}|null=null;
let areaSequence=0;
let areaAbort:AbortController|null=null;
let measuring=false;
let measurePoints:WgsPoint[]=[];
const emptyGeoJson=()=>({type:'FeatureCollection',features:[]});
const pointFeature=(point:WgsPoint,properties:Record<string,unknown>={})=>({
  type:'Feature',properties,geometry:{type:'Point',coordinates:point}});

/** Load the optional GPU renderer only when requested. MapLibre must remain usable without it. */
async function activateDeckEffects():Promise<void> {
  if (deckEffects || !state.map) return;
  if (deckActivation) return deckActivation;
  const map=state.map;
  deckActivation=(async()=>{
    const {ReaDeckEffects}=await import('./map-effects');
    if(state.map!==map || !($<HTMLInputElement>('gpu-effects').checked || filtersActive(mapFilters) ||
      $<HTMLInputElement>('fm-ledger-map').checked || $<HTMLInputElement>('portfolio-arcs').checked)) return;
    const effects=new ReaDeckEffects(map,()=>{
      const checkbox=$<HTMLInputElement>('gpu-effects');checkbox.checked=false;checkbox.disabled=true;
      $('effects-status').textContent='Effetti GPU non disponibili. Cartografia MapLibre attiva.';
    });
    effects.attach();
    effects.setEnabled($<HTMLInputElement>('gpu-effects').checked);
    if(state.map!==map){effects.destroy();return;}
    deckEffects=effects;
    deckEffects.setViewport(lastViewportPayload?.features??[]);
    deckEffects.setFilters(mapFilters);
    refreshPrivateMap();
    refreshDeckFocus();
  })().catch(error=>{
    $<HTMLInputElement>('gpu-effects').checked=false;
    $('effects-status').textContent='Effetti GPU non disponibili. Cartografia MapLibre attiva.';
    // Optional enhancement: never interrupt map loading or GIS features.
    console.warn('deck.gl opzionale:',error);
  }).finally(()=>{deckActivation=null;});
  await deckActivation;
}
function refreshDeckFocus(){
  deckEffects?.setFocus(selectedRea?.point??null,hoverRea?.point??null);
}
/* ---------- operational state of portfolio buildings on the map (v0.3.12) ---------- */
let buildingStatus=new Map<number,BuildingStatus>();
let statusSequence=0;
async function loadBuildingStatus(){
  const pid=state.portfolio;const seq=++statusSequence;
  if(state.session===null||pid===null){buildingStatus=new Map();refreshStatusLayer();return;}
  try{
    const data=await request<{buildings:BuildingStatus[]}>(`/api/fm/${pid}/buildings/status`);
    if(seq!==statusSequence||pid!==state.portfolio)return;
    buildingStatus=new Map(data.buildings.map(b=>[b.building_id,b]));
  }catch{
    if(seq!==statusSequence)return;
    buildingStatus=new Map();
    return;
  }
  refreshStatusLayer();shellStatusChanged();mapLink.refresh();
}
/* v0.4.20: the portfolio layer of the map is the theme map (map-theme.ts); these two functions keep their names for the callers below. */
function ensureStatusLayer(map:any){ensureMapThemeLayers(map);}
function refreshStatusLayer(){syncMapTheme();}
function selectBuildingById(id:number){
  const b=state.snapshot?.buildings.find(x=>x.id===id);
  if(b)void selectPrivateBuilding(b);
}
function refreshPrivateMap(){
  const selected=state.session!==null&&state.snapshot!==null&&state.portfolio!==null&&
    state.snapshot.filters.portfolio_id===state.portfolio;
  const points=selected?privateMapPoints:[];
  deckEffects?.setManagedBuildings(points);
  deckEffects?.setPortfolioLayers(selected&&$<HTMLInputElement>('fm-ledger-map').checked,
    selected&&$<HTMLInputElement>('portfolio-arcs').checked);
  $('portfolio-map-status').textContent=!selected?'Seleziona un portafoglio autorizzato.':
    `Contesto ${state.portfolio} · esercizio ${state.year}. ${points.length} edifici con coordinate. Verde = OPEX annuale riconciliato, ambra = non riconciliato. `+
    'NON indica il pagamento delle fatture. Archi = centroide virtuale, non tragitti o collegamenti a fornitori.'+
    (points.length>250?' Archi disabilitati oltre 250 edifici.':'');
}
function readMapFilters():MapFilters{
  const minYear=Number($<HTMLInputElement>('map-year-min').value);
  const maxYear=Number($<HTMLInputElement>('map-year-max').value);
  const minSup=Number($<HTMLInputElement>('map-sup-min').value);
  const maxSup=Number($<HTMLInputElement>('map-sup-max').value);
  const categoryText=$<HTMLSelectElement>('map-category-filter').value;
  return {yearMin:Math.min(minYear,maxYear),yearMax:Math.max(minYear,maxYear),
    supMin:Math.min(minSup,maxSup),supMax:Math.max(minSup,maxSup),
    category:categoryText?Number(categoryText):null};
}
function updateLiveFilter(){
  mapFilters=readMapFilters();
  $('map-year-min-value').textContent=String(mapFilters.yearMin);
  $('map-year-max-value').textContent=String(mapFilters.yearMax);
  $('map-sup-min-value').textContent=swissInt(mapFilters.supMin)+' m²';
  $('map-sup-max-value').textContent=swissInt(mapFilters.supMax)+' m²';
  deckEffects?.setFilters(mapFilters);
  if(state.map?.getLayer('rea-points'))state.map.setFilter('rea-points',paintPreviewFilter(mapFilters));
  const active=filtersActive(mapFilters);
  $('map-filter-status').textContent=active?
    'Anteprima mappa in aggiornamento. Il conteggio definitivo arriva dal GeoPackage; null esclusi per le dimensioni filtrate.':
    'Nessun filtro REA applicato.';
  viewportAbort?.abort();++viewportSequence;
  areaAbort?.abort();++areaSequence;show('area-results',false);
  if(mapFilterTimer!==null)clearTimeout(mapFilterTimer);
  mapFilterTimer=setTimeout(()=>void loadViewport(),190);
  if(active)void activateDeckEffects();
}
function resetMapFilters(){
  const defaults=defaultFilters();
  $<HTMLInputElement>('map-year-min').value=String(defaults.yearMin);
  $<HTMLInputElement>('map-year-max').value=String(defaults.yearMax);
  $<HTMLInputElement>('map-sup-min').value=String(defaults.supMin);
  $<HTMLInputElement>('map-sup-max').value=String(defaults.supMax);
  $<HTMLSelectElement>('map-category-filter').value='';
  updateLiveFilter();
}
let proximityDrawn=0;
function refreshProximity(){
  const src=state.map?.getSource('rea-proximity');
  // v0.4.28: turf (buffer, jsts) is loaded only when a radius is really asked for; with the radius off the layer is simply emptied.
  const mine=++proximityDrawn;
  if(proximityEnabled&&selectedRea){
    const point=selectedRea.point,radius=proximityRadius;
    void import('./proximity').then(({proximityPolygon})=>{
      if(mine!==proximityDrawn)return;
      state.map?.getSource('rea-proximity')?.setData(proximityPolygon(point,radius));
    });
  }else src?.setData(emptyGeoJson());
  const status=$('proximity-status');
  status.textContent=proximityEnabled&&selectedRea
    ? `Area indicativa di ${proximityRadius} m attorno al punto REA EGID ${selectedRea.egid}. Non è una delimitazione catastale.`
    : 'Seleziona un edificio e attiva un raggio di analisi indicativo.';
  const badge=$('map-selection');badge.hidden=!selectedRea;
  if(selectedRea) badge.textContent=`● EGID ${selectedRea.egid} · Punto REA selezionato`;
}
function refreshReaSelection(){
  const src=state.map?.getSource('rea-highlight');
  src?.setData({type:'FeatureCollection',features:selectedRea?
    [pointFeature(selectedRea.point,{egid:selectedRea.egid})]:[]});
  refreshDeckFocus();refreshProximity();
}
function refreshHover(){
  state.map?.getSource('rea-hover')?.setData({type:'FeatureCollection',features:hoverRea?
    [pointFeature(hoverRea.point,{egid:hoverRea.egid})]:[]});
  refreshDeckFocus();
}
function highlightResultList(egid:number|null){
  document.querySelectorAll<HTMLElement>('#search-results [data-egid]').forEach(row=>{
    row.classList.toggle('hovered',egid!==null && Number(row.dataset.egid)===egid);
  });
}
function showHover(egid:number,point:WgsPoint){
  if(hoverRea?.egid===egid)return;
  hoverRea={egid,point};refreshHover();highlightResultList(egid);
}
function clearHover(){
  if(hoverRea===null)return;
  hoverRea=null;refreshHover();highlightResultList(null);
}
function updateMapReadout(){
  if(!state.map)return;
  const c=state.map.getCenter();
  const [east,north]=approxLv95(c.lng,c.lat);
  $('map-readout').textContent=`Centro ~ E ${swissInt(Math.round(east))} / N ${swissInt(Math.round(north))} · EPSG:2056 (appross.)`;
}
function areaBar(parent:HTMLElement,label:string,area:number,max:number,origin:string){
  const box=document.createElement('div');box.className='area-bar-row';
  const heading=document.createElement('div');heading.className='area-bar-heading';
  heading.textContent=`${label}: ${swissMax(area,2)} m² · ${origin}`;
  const track=document.createElement('div');track.className='area-bar-track';
  const fill=document.createElement('div');fill.className='area-bar-fill';
  if(origin.toLowerCase().includes('stim'))fill.classList.add('estimated');
  fill.style.width=`${Math.min(100,Math.max(0,(area/max)*100))}%`;
  track.append(fill);box.append(heading,track);parent.append(box);
}
let dossierSequence=0;
let dossierAbort:AbortController|null=null;
// v0.4.20: framing the buildings of the portfolio (new portfolio, a building added) is done by map-theme.ts, inside the part of the map that is free.
/** v0.4.4: the administrator sees since when a building is in the portfolio and can correct the date. */
async function renderMembership(target:HTMLElement,buildingId:number){
  const role=state.session?.role;
  if(state.portfolio===null||(role!=='ADMIN'&&role!=='MANAGER'))return;
  const pid=state.portfolio;
  try{
    const m=await request<{valid_from:string;valid_to:string|null;can_remove?:boolean}>(`/api/portfolio/${pid}/building/${buildingId}/membership`);
    // v0.4.29: «Togli dal portafoglio» for whoever the server says may (administrator; manager only for a building he added with nothing tied to it)
    const removeBox=canShowRemove(role??null,pid,m.can_remove)?removeAction(buildingId,state.snapshot?.buildings.find(x=>x.id===buildingId)?.name?.trim()||($('detail-title').textContent??'')):null;
    if(role!=='ADMIN'){
      if(removeBox){const only=document.createElement('div');only.className='add-building membership';only.append(removeBox);target.prepend(only);}
      return;
    }
    const box=document.createElement('form');box.className='add-building membership';
    const label=document.createElement('label');label.textContent='Nel portafoglio dal';
    const input=document.createElement('input');input.type='date';input.required=true;input.value=m.valid_from;input.max=localDay();label.append(input);
    const btn=document.createElement('button');btn.type='submit';btn.textContent='Salva la data';
    const note=document.createElement('p');note.className='hint';
    note.textContent='Budget e fatture si possono registrare solo per gli esercizi a partire da questa data.';
    box.append(label,btn,note);if(removeBox)box.append(removeBox);
    box.addEventListener('submit',async ev=>{ev.preventDefault();if(input.value===m.valid_from)return;btn.disabled=true;
      try{const r=await request<{valid_from:string}>('/api/buildings/membership-start',{method:'POST',headers:{'Idempotency-Key':crypto.randomUUID()+'-ms'},
          body:JSON.stringify({portfolio_id:pid,building_id:buildingId,valid_from:input.value})});
        m.valid_from=r.valid_from;message('Data d\'ingresso aggiornata.');void loadOverview();}
      catch(e){message('Data non cambiata. '+String(e),'error');input.value=m.valid_from;}finally{btn.disabled=false;}});
    target.prepend(box);
  }catch{/* the sheet stays usable without this box */}
}
/** v0.4.29: the building left the portfolio: its sheet closes and the numbers, the lists and the map are read again. */
async function afterBuildingRemoved(){
  dossierAbort?.abort();++dossierSequence;
  state.selectedBuilding=null;state.managerSequence++;selectedRea=null;refreshReaSelection();
  $('management-content').replaceChildren();$('detail-body').replaceChildren();show('asset-form',false);
  text($('detail-title'),'Seleziona un edificio');text($('sh-subtitle'),'');
  shellSelectionChanged();
  try{await loadOverview();}catch{/* the panel has its own error line */}
  shellContextChanged();reframeMap();mapLink.refresh();void loadBuildingStatus();
}
/** v0.4.3: the administrator creates a portfolio from the Portfolio pane. */
async function createPortfolio(ev:Event){
  ev.preventDefault();const input=$<HTMLInputElement>('pf-new-name');const name=input.value.trim();if(!name)return;
  const btn=$('pf-new-form').querySelector('button')!;btn.disabled=true;
  try{
    const made=await request<{id:number}>('/api/portfolios',{method:'POST',headers:{'Idempotency-Key':crypto.randomUUID()+'-pf'},body:JSON.stringify({name})});
    input.value='';await enterWorkspace();
    const list=$<HTMLSelectElement>('portfolio');list.value=String(made.id);filterChanged();void loadOverview();
    message(`Portafoglio «${name}» creato. Ora cerca un edificio e aggiungilo.`);
  }catch(e){message('Portafoglio non creato. '+String(e),'error');}finally{btn.disabled=false;}
}
/** v0.4.3: on a building found in the federal register, the administrator can put it in the selected portfolio.
 *  v0.4.26: same sending as the search results (add-buildings.ts). */
function renderAddToPortfolio(target:HTMLElement,egid:number){renderSingleAdd(target,egid);}
async function displayBuildingDossier(egid:number,managed=false){
  const seq=++dossierSequence;
  dossierAbort?.abort();const controller=new AbortController();dossierAbort=controller;
  const target=$('detail-body');target.replaceChildren();
  if(!managed){text($('detail-title'),`EGID ${egid}`);text($('sh-subtitle'),'Scheda pubblica REA');}
  const loading=document.createElement('p');loading.className='hint';loading.textContent='Caricamento scheda REA…';target.append(loading);
  try{
    const payload=await request<Dossier>(`/api/geo/building-dossier?egid=${egid}`,{signal:controller.signal});
    if(seq!==dossierSequence||selectedRea?.egid!==egid&&(!managed||state.selectedBuilding===null))return;
    const b=payload.building;
    // Lead with what people recognise (the address); the registry number moves to the subtitle.
    const entrance=payload.addresses.find(a=>a.official&&a.street)??payload.addresses.find(a=>a.street);
    const address=entrance?.street?`${entrance.street}${entrance.house_number?' '+entrance.house_number:''}`:null;
    if(!managed||state.selectedBuilding===null||address)text($('detail-title'),address??b.designation?.trim()??`EGID ${egid}`);
    text($('sh-subtitle'),[`EGID ${egid}`,[entrance?.postcode,entrance?.locality??b.municipality].filter(Boolean).join(' ')].filter(Boolean).join(' · '));
    if(b.longitude!==null&&b.latitude!==null){
      selectedRea={egid,point:[b.longitude,b.latitude]};refreshReaSelection();
      state.map?.easeTo({center:[b.longitude,b.latitude],duration:350,padding:mapFreePadding()});
    }
    renderBuildingDossier(target,payload);
    if(!managed)renderAddToPortfolio(target,egid);
    else if(state.selectedBuilding!==null)void renderMembership(target,state.selectedBuilding);
  }catch(e){
    if((e as Error).name==='AbortError'||seq!==dossierSequence)return;
    target.replaceChildren();
    const note=document.createElement('p');note.className='warning';
    note.textContent=`Scheda pubblica non disponibile: ${String(e).replace(/^Error:\s*/,'').replace(/\.$/,'')}. Il gestionale autorizzato rimane separato.`;
    target.append(note);
    // v0.4.20: without the register the coordinates of the management and «Correggi la posizione» are still there
    if(managed&&state.selectedBuilding!==null){const where=positionBlock(state.selectedBuilding,false);if(where)target.append(where);
      void renderMembership(target,state.selectedBuilding);}   // v0.4.29: «Togli dal portafoglio» and the entry date do not depend on the register being reachable
  }
}
async function publicBuilding(row:PublicBuilding){
  // Clear unrelated private management content before opening a public REA building.
  state.selectedBuilding=null;state.managerSequence++;
  $('management-content').replaceChildren();show('asset-form',false);
  selectedRea={egid:row.egid,point:[row.lon,row.lat]};refreshReaSelection();
  shellSelectionChanged();
  state.map?.flyTo({center:[row.lon,row.lat],zoom:Math.max(16,state.map.getZoom()),padding:mapFreePadding(),duration:CAMERA_MS});
  await displayBuildingDossier(row.egid);
}
function currentMapBbox():string{
  if(!state.map)throw new Error('Mappa non disponibile');
  const b=state.map.getBounds();
  return [b.getWest(),b.getSouth(),b.getEast(),b.getNorth()].join(',');
}
async function loadViewport(){
  if(!state.map||!state.map.getSource('rea'))return;
  const map=state.map,seq=++viewportSequence;
  viewportAbort?.abort();const controller=new AbortController();viewportAbort=controller;
  try{
    const bbox=currentMapBbox();
    const payload=await request<{type:string;features:unknown[];metadata:{total_in_bbox:number;
      represented_buildings:number;truncated:boolean;aggregation:string}}>(
      `/api/geo/viewport?bbox=${encodeURIComponent(bbox)}&zoom=${map.getZoom()}&limit=750&${mapFilterParams(mapFilters)}`,
      {signal:controller.signal});
    // Yield so a pending portfolio change can start its fetches before we apply a large GeoJSON payload.
    await new Promise<void>(resolve=>setTimeout(resolve,0));
    if(seq!==viewportSequence||!map.getSource('rea'))return;
    if(payload.metadata.represented_buildings!==payload.metadata.total_in_bbox || payload.metadata.truncated){
      throw new Error('Viewport incompleto: conteggi non riconciliati');
    }
    lastViewportPayload=payload;
    map.getSource('rea').setData(payload);
    deckEffects?.setViewport(payload.features);
    const meta=payload.metadata;
    $('map-filter-status').textContent=filtersActive(mapFilters)
      ? `Filtro confermato: ${swissInt(meta.total_in_bbox)} edifici REA nella vista; anno costruzione e SUP assenti esclusi soltanto se filtrati.`
      : 'Nessun filtro REA applicato.';
    if(meta.total_in_bbox===0)$('map-population').textContent=`Registro federale${filtersActive(mapFilters)?' (filtrato)':''}: nessun edificio in questa vista`;   // v0.4.20 (M10): never «REA: 0 edifici · punti: 0»
    else $('map-population').textContent=`REA${filtersActive(mapFilters)?' (filtrati)':''}: ${swissInt(meta.total_in_bbox)} edifici · ${meta.aggregation==='GRID'?'raggruppamenti':'punti'}: ${payload.features.length}`+
      (meta.truncated||meta.represented_buildings<meta.total_in_bbox?' · Vista incompleta':'');
  }catch(e){if((e as Error).name!=='AbortError'&&seq===viewportSequence){
    $('map-population').textContent='Edifici: caricamento non disponibile';
    message('Edifici REA: '+String(e),'error');}}
  updateMapReadout();
}
function themePaint():unknown{
  const mode=$<HTMLSelectElement>('map-theme').value;
  const cluster=['==',['get','kind'],'cluster'];
  // Use a typed numeric expression. In GeoJSON some SUP and category fields are
  // deliberately null; null must NOT be silently treated as zero square metres.
  const sup=numberOrMissing('area_sup_m2');
  const category=numberOrMissing('category_code');
  if(mode==='uniform')return ['case',cluster,'#0d6973','#d47925'];
  if(mode==='sup')return ['case',cluster,'#0d6973',
    ['step',sup,'#94a3b8',0,'#f9db91',100,'#eab567',250,'#ce7d2f',500,'#955012']];
  return ['case',cluster,'#0d6973',
    ['match',category,1020,'#e58b24',1060,'#8061ae',1030,'#3b8b55',1040,'#b85b63','#94a3b8']];
}
let legendCollapsed=(()=>{try{return localStorage.getItem('swissfm.map.legend')==='closed';}catch{return false;}})();
function updateLegend(){
  const el=$('map-legend');el.replaceChildren();
  const heading=document.createElement('button');heading.type='button';heading.className='legend-toggle';heading.textContent='Legenda edifici REA';
  heading.setAttribute('aria-expanded',String(!legendCollapsed));
  heading.addEventListener('click',()=>{legendCollapsed=!legendCollapsed;
    try{localStorage.setItem('swissfm.map.legend',legendCollapsed?'closed':'open');}catch{/* not kept */}
    updateLegend();});
  el.append(heading);el.classList.toggle('legend-collapsed',legendCollapsed);
  if(legendCollapsed)return;
  const theme=$<HTMLSelectElement>('map-theme').value;
  const entries: Array<[string,string]>=theme==='sup'?[
    ['#f9db91','SUP stimata < 100 m²'],['#eab567','100–249 m²'],['#ce7d2f','250–499 m²'],
    ['#955012','≥ 500 m²'],['#94a3b8','SUP non disponibile']]
    :theme==='category'?[
      ['#e58b24',`${categoryShort(1020)} · 1020`],['#8061ae',`${categoryShort(1060)} · 1060`],['#3b8b55',`${categoryShort(1030)} · 1030`],
      ['#b85b63',`${categoryShort(1040)} · 1040`],['#94a3b8','Altre categorie']]
    :[['#d47925','Edificio REA']];
  entries.unshift(['#0d6973','Raggruppamento (numero edifici)']);
  for(const [color,label] of entries){
    const row=document.createElement('div');row.className='legend-row';
    const swatch=document.createElement('i');swatch.className='legend-swatch';swatch.style.backgroundColor=color;
    const span=document.createElement('span');span.textContent=label;row.append(swatch,span);el.append(row);
  }
  const note=document.createElement('small');note.textContent='Punti REA, non sagome catastali; il punto è quello del registro federale.';el.append(note);
}
function updateMapTheme(){
  const map=state.map;
  if(map?.getLayer('rea-points'))map.setPaintProperty('rea-points','circle-color',themePaint());
  updateLegend();
}
function refreshMeasure(){
  const map=state.map;if(!map)return;
  const src=map.getSource('rea-measure');if(!src)return;
  const features:any[]=measurePoints.map((p,i)=>pointFeature(p,{index:i+1}));
  if(measurePoints.length===2)features.push({type:'Feature',properties:{},geometry:{type:'LineString',coordinates:measurePoints}});
  src.setData({type:'FeatureCollection',features});
}
function measureClick(lon:number,lat:number){
  if(!measuring)return;
  if(measurePoints.length===2)measurePoints=[];
  measurePoints.push([lon,lat]);refreshMeasure();
  $('measure-results').textContent=measurePoints.length===1?'Scegli il secondo punto sulla mappa.':
    `Distanza indicativa: ${readableLength(sphericalDistanceMeters(measurePoints[0],measurePoints[1]))}. Non è una misura topografica.`;
}
function setMeasuring(){
  measuring=!measuring;measurePoints=[];refreshMeasure();
  const button=$<HTMLButtonElement>('measure-toggle');button.setAttribute('aria-pressed',String(measuring));
  button.classList.toggle('selected',measuring);
  $('measure-results').textContent=measuring?'Clicca il primo punto sulla mappa, quindi il secondo.':'Misura disattivata.';
  if(state.map)state.map.getCanvas().style.cursor=measuring?'crosshair':'';
}
async function gotoCoordinate(ev:Event){
  ev.preventDefault();
  try{
    const input=$<HTMLInputElement>('coordinate-input').value.trim();
    const pos=await request<{input_crs:string;interpreted_order:string;east_lv95:number;north_lv95:number;
      longitude_wgs84:number;latitude_wgs84:number;quality_notice:string}>(
      `/api/geo/coordinates?q=${encodeURIComponent(input)}`);
    state.map?.flyTo({center:[pos.longitude_wgs84,pos.latitude_wgs84],zoom:16,padding:mapFreePadding(),duration:CAMERA_MS});
    selectedRea=null;refreshReaSelection();
    $('measure-results').textContent=`${pos.input_crs} → ~ E ${swissInt(pos.east_lv95)} / N ${swissInt(pos.north_lv95)} · conversione cartografica, non catastale.`;
  }catch(e){message('Coordinate: '+String(e),'error');}
}
async function analyzeArea(){
  const seq=++areaSequence;areaAbort?.abort();const controller=new AbortController();areaAbort=controller;
  const el=$('area-results');el.hidden=false;el.textContent='Calcolo degli edifici nell’area visibile…';
  try{
    const bbox=currentMapBbox();const filters=mapFilterParams(mapFilters);
    const data=await request<{total_buildings:number;without_category:number;
      categories:Array<{category_code:number;count:number}>;warning:string}>(
      `/api/geo/area-summary?bbox=${encodeURIComponent(bbox)}&${filters}`,{signal:controller.signal});
    if(seq!==areaSequence||bbox!==currentMapBbox()||filters!==mapFilterParams(mapFilters))return;
    el.replaceChildren();const strong=document.createElement('strong');
    strong.textContent=`${swissInt(data.total_buildings)} edifici REA ${filtersActive(mapFilters)?'filtrati ':''}nella vista`;el.append(strong);
    for(const cat of data.categories.slice(0,6)){
      const line=document.createElement('div');line.textContent=`${categoryShort(cat.category_code)} (${cat.category_code}): ${swissInt(cat.count)}`;el.append(line);
    }
    if(data.without_category){const line=document.createElement('div');line.textContent=`Senza categoria: ${data.without_category}`;el.append(line);}
    const note=document.createElement('small');note.textContent='Selezione basata sui punti REA, non sull’intersezione delle impronte.';el.append(note);
  }catch(e){if((e as Error).name!=='AbortError'&&seq===areaSequence){el.textContent='Analisi area non disponibile';message(String(e),'error');}}
}
function ensureMapLayers(){
  const map=state.map;if(!map)return;
  if(!map.getSource('rea'))map.addSource('rea',{type:'geojson',data:lastViewportPayload??emptyGeoJson()});
  if(!map.getSource('rea-highlight'))map.addSource('rea-highlight',{type:'geojson',data:emptyGeoJson()});
  if(!map.getSource('rea-hover'))map.addSource('rea-hover',{type:'geojson',data:emptyGeoJson()});
  if(!map.getSource('rea-measure'))map.addSource('rea-measure',{type:'geojson',data:emptyGeoJson()});
  if(!map.getSource('rea-proximity'))map.addSource('rea-proximity',{type:'geojson',data:emptyGeoJson()});
  if(!map.getLayer('rea-proximity-fill'))map.addLayer({id:'rea-proximity-fill',type:'fill',source:'rea-proximity',
    paint:{'fill-color':'#20a9ab','fill-opacity':0.11}});
  if(!map.getLayer('rea-proximity-line'))map.addLayer({id:'rea-proximity-line',type:'line',source:'rea-proximity',
    paint:{'line-color':'#047c86','line-width':2,'line-dasharray':[2,1.5]}});
  if(!map.getLayer('rea-points'))map.addLayer({id:'rea-points',type:'circle',source:'rea',
    paint:{'circle-radius':['case',['==',['get','kind'],'cluster'],
      ['interpolate',['linear'],numberOrMissing('count',1),1,12,10,16,100,22,1000,29],5],
      'circle-color':themePaint(), 'circle-stroke-color':'#fff','circle-stroke-width':1.5}});
  if(!map.getLayer('rea-cluster-count'))map.addLayer({id:'rea-cluster-count',type:'symbol',source:'rea',
    filter:['==',['get','kind'],'cluster'],layout:{'text-field':['to-string',['get','count']],
      'text-size':12,'text-font':clusterLabelFont(map.getStyle()),'text-allow-overlap':true},paint:{'text-color':'#fff','text-halo-color':'#134448','text-halo-width':0.8}});
  if(!map.getLayer('rea-highlight'))map.addLayer({id:'rea-highlight',type:'circle',source:'rea-highlight',
    paint:{'circle-radius':10,'circle-color':'#fffff2','circle-stroke-color':'#e11d48','circle-stroke-width':3}});
  if(!map.getLayer('rea-hover'))map.addLayer({id:'rea-hover',type:'circle',source:'rea-hover',
    paint:{'circle-radius':12,'circle-color':'#ffffff','circle-opacity':0.2,
      'circle-stroke-color':'#00c1d5','circle-stroke-width':4}});
  if(!map.getLayer('rea-measure-line'))map.addLayer({id:'rea-measure-line',type:'line',source:'rea-measure',
    filter:['==',['geometry-type'],'LineString'],paint:{'line-color':'#d81b60','line-width':3,'line-dasharray':[2,1]}});
  if(!map.getLayer('rea-measure-points'))map.addLayer({id:'rea-measure-points',type:'circle',source:'rea-measure',
    filter:['==',['geometry-type'],'Point'],paint:{'circle-radius':5,'circle-color':'#d81b60','circle-stroke-width':2,'circle-stroke-color':'white'}});
  ensureStatusLayer(map);refreshStatusLayer();
  refreshReaSelection();refreshHover();refreshMeasure();updateMapTheme();
  if(map.getLayer('rea-points'))map.setFilter('rea-points',paintPreviewFilter(mapFilters));
  // An unavailable optional WMS must never prevent REA rendering or viewport queries.
  if($<HTMLSelectElement>('federal-layer').value){
    try{changeLayer();}catch(error){message('Layer federale non disponibile: '+String(error),'error');}
  }
  void loadViewport();
}
function initMap(){
  try{
    const map=new maplibregl.Map({container:'map',
      style:'https://vectortiles.geo.admin.ch/styles/ch.swisstopo.lightbasemap.vt/style.json',
      center:[8.98,46.0],zoom:10,
      // v0.4.20 (M10): the controls of the map speak Italian (tooltips, accessible names, canvas name)
      locale:{'NavigationControl.ZoomIn':'Ingrandisci','NavigationControl.ZoomOut':'Rimpicciolisci',
        'NavigationControl.ResetBearing':'Trascina per ruotare la mappa, clic per tornare a nord',
        'AttributionControl.ToggleAttribution':'Mostra o nascondi le fonti','AttributionControl.MapFeedback':'Segnala un problema della mappa',
        'Map.Title':'Mappa','LogoControl.Title':'Logo di MapLibre','ScaleControl.Meters':'m','ScaleControl.Kilometers':'km'}});
    state.map=map;
    map.addControl(new maplibregl.NavigationControl(),'bottom-right');
    map.addControl(new maplibregl.ScaleControl({maxWidth:120,unit:'metric'}),'bottom-left');
    installOverlayRecovery(map,ensureMapLayers,(error)=>{
      $('map-population').textContent='Layer REA: ripristino non riuscito';
      message('MapLibre: impossibile ripristinare i dati REA. '+String(error));
    });
    // deck.gl is optional and lazy: MapLibre, REA and the building dossier load first.
    map.on('load',()=>{if($<HTMLInputElement>('gpu-effects').checked)void activateDeckEffects();});
    map.on('moveend',()=>{areaAbort?.abort();++areaSequence;show('area-results',false);void loadViewport();});
    // Register map event handlers exactly once. style.load can fire repeatedly.
    // v0.4.20: symbols, hover label, clicks on buildings, offline background and mapLink live in map-theme.ts.
    initMapTheme({request,context:()=>({userId:state.session?.id??null,portfolio:state.portfolio,year:state.year,selectedBuilding:state.selectedBuilding}),
      openBuilding:selectBuildingById,busy:()=>measuring,
      canWrite:()=>state.session!==null&&state.session.role!=='ANALYST',notice:message},map);
    map.on('click','rea-points',(event:any)=>{
      if(measuring||isPickingPoint())return;
      // A portfolio building drawn on top wins: its own handler opens the private drawer (or tells the workspace).
      if(THEME_LAYERS.some(id=>map.getLayer(id))&&map.queryRenderedFeatures(event.point,{layers:THEME_LAYERS.filter(id=>map.getLayer(id))}).length)return;
      const p=event.features?.[0]?.properties;
      if(p?.egid){const coordinates=event.features?.[0]?.geometry?.coordinates as WgsPoint|undefined;
        void publicBuilding({egid:Number(p.egid),municipality:p.municipality??'',
          lon:coordinates?.[0]??event.lngLat.lng,lat:coordinates?.[1]??event.lngLat.lat,construction_year:null});}
      else if(p?.count){const center=event.features?.[0]?.geometry?.coordinates as WgsPoint|undefined;
        map.easeTo({center:center??event.lngLat,zoom:Math.min(18,map.getZoom()+2),duration:CAMERA_MS});}
    });
    map.on('click',(e:any)=>{if(measuring&&!isPickingPoint())measureClick(e.lngLat.lng,e.lngLat.lat);});
    map.on('mouseenter','rea-points',()=>{if(!measuring)map.getCanvas().style.cursor='pointer';});
    map.on('mousemove','rea-points',(event:any)=>{
      if(measuring)return;
      const f=event.features?.[0],egid=Number(f?.properties?.egid);
      const point=f?.geometry?.coordinates as WgsPoint|undefined;
      if(Number.isSafeInteger(egid)&&egid>0&&point)showHover(egid,point);else clearHover();
    });
    map.on('mouseleave','rea-points',()=>{if(!measuring)map.getCanvas().style.cursor='';clearHover();});
    // v0.4.20: a missing swisstopo style is handled by map-theme.ts (plain background + legend line), not by a message.
    updateLegend();updateMapReadout();
  }catch(e){show('map-fallback',true);text($('map'),'La mappa richiede WebGL; le funzioni tabellari rimangono disponibili.');}
}
async function loadLayers(){
  try{const data=await request<{layers:Array<{id:string;title:string;wms_url:string}>}>('/api/geo/layers');
    const select=$<HTMLSelectElement>('federal-layer');
    for(const item of data.layers){const opt=new Option(item.title,item.id);opt.dataset.url=item.wms_url;select.add(opt);}
  }catch(e){message('Catalogo livelli: '+String(e),'error');}
}
function changeLayer(){
  const map=state.map,sel=$<HTMLSelectElement>('federal-layer');if(!map||!map.getStyle())return;
  if(map.getLayer('federal-overlay'))map.removeLayer('federal-overlay');
  if(map.getSource('federal-overlay'))map.removeSource('federal-overlay');
  state.activeLayer=sel.value||null;
  const url=sel.selectedOptions[0]?.dataset.url;
  if(url&&state.activeLayer){map.addSource('federal-overlay',{type:'raster',tiles:[url],tileSize:256});
    map.addLayer({id:'federal-overlay',type:'raster',source:'federal-overlay',paint:{'raster-opacity':0.65}},
      map.getLayer('rea-points')?'rea-points':undefined);}
}
function switchMode(mode:'strategy'|'management'){
  state.mode=mode;$('mode-strategy').classList.toggle('selected',mode==='strategy');
  $('mode-management').classList.toggle('selected',mode==='management');
  show('asset-form',mode==='management'&&state.selectedBuilding!==null&&state.session?.role!=='ANALYST');
  if(mode==='management'){void refreshOperations();void refreshTelemetry();}else{resetOperations();resetTelemetry();}
}
function setup(){
  initTelemetry(request,()=>({portfolio:state.portfolio,building:state.selectedBuilding,year:state.year,role:state.session?.role??null,management:state.mode==='management'}),message);
  initOperations(request,()=>({portfolio:state.portfolio,building:state.selectedBuilding,year:state.year,role:state.session?.role??null,management:state.mode==='management'}),message);
  $('login-form').addEventListener('submit',ev=>void loginSubmit(ev));
  $('pf-new-form').addEventListener('submit',ev=>void createPortfolio(ev));
  void loadRegistryMode();
  // v0.4.3: while the workspace covers the map, the map's controls must not take keyboard focus.
  // v0.4.20: the map is inert only where the workspace really covers it: not side by side with it, nor on a narrow window while the map is shown.
  const workspace=$('maint-view');const syncInert=()=>{$('app').inert=!workspace.hidden&&!splitMapLive();placeToast();};
  new MutationObserver(syncInert).observe(workspace,{attributes:true,attributeFilter:['hidden']});syncInert();
  initSplitLayout({changed:syncInert});
  $('logout').addEventListener('click',()=>void logout());
  // Sync the year field before listening for change, so setting the current fiscal year does not fire a load.
  $<HTMLInputElement>('year').value=String(state.year);
  // Choosing a portfolio, year or territory loads the result at once: no separate "Aggiorna" step.
  for(const id of ['portfolio','year','region'])$(id).addEventListener('change',()=>void changeFilterKeepingBuilding());
  $('refresh').addEventListener('click',()=>void loadOverview());
  $('export').addEventListener('click',exportCsv);
  restoreTheme();
  $('theme-toggle').addEventListener('click',toggleTheme);
  $('search-export').addEventListener('click',exportAddressPage);
  $('search-form').addEventListener('submit',searchPublic);
  $('egid-search').addEventListener('input',addressInput);
  $('address-municipality').addEventListener('change',()=>void runAddressSearch(1));
  $('address-category').addEventListener('change',()=>void runAddressSearch(1));
  $('search-prev').addEventListener('click',()=>void runAddressSearch(Math.max(1,addressPage-1)));
  $('search-next').addEventListener('click',()=>void runAddressSearch(addressPage+1));
  $('asset-form').addEventListener('submit',ev=>void saveAsset(ev));
  $('mode-strategy').addEventListener('click',()=>switchMode('strategy'));
  $('mode-management').addEventListener('click',()=>switchMode('management'));
  $('basemap').addEventListener('change',()=>{const style=$<HTMLSelectElement>('basemap').value;
    if(!state.map)return;
    clearHover();++viewportSequence;viewportAbort?.abort();
    $('map-population').textContent='Cambio cartografia: ripristino degli edifici REA…';
    // Recovery was installed before setStyle(). The next style.load rebuilds all overlays.
    state.map.setStyle(`https://vectortiles.geo.admin.ch/styles/${style}/style.json`,{diff:false});});
  $('federal-layer').addEventListener('change',changeLayer);
  $('coordinate-form').addEventListener('submit',ev=>void gotoCoordinate(ev));
  $('area-analyze').addEventListener('click',()=>void analyzeArea());
  $('measure-toggle').addEventListener('click',setMeasuring);
  $('gpu-effects').addEventListener('change',()=>{
    const enabled=$<HTMLInputElement>('gpu-effects').checked;
    if(enabled) void activateDeckEffects();
    deckEffects?.setEnabled(enabled);
    $('effects-status').textContent=enabled?'Bagliori GPU decorativi: attivi.':'Bagliori GPU decorativi: disattivati.';
  });
  $('proximity-toggle').addEventListener('click',()=>{
    if(!selectedRea){message('Seleziona prima un edificio REA.');return;}
    proximityEnabled=!proximityEnabled;
    const button=$<HTMLButtonElement>('proximity-toggle');button.setAttribute('aria-pressed',String(proximityEnabled));
    button.textContent=proximityEnabled?'Disattiva raggio':'Mostra raggio';
    refreshProximity();
  });
  $('proximity-distance').addEventListener('change',()=>{
    proximityRadius=Number($<HTMLSelectElement>('proximity-distance').value);
    refreshProximity();
  });
  $('map-theme').addEventListener('change',updateMapTheme);
  for(const id of ['map-year-min','map-year-max','map-sup-min','map-sup-max'])$(id).addEventListener('input',updateLiveFilter);
  $('map-category-filter').addEventListener('change',updateLiveFilter);
  $('map-filter-reset').addEventListener('click',resetMapFilters);
  for(const id of ['fm-ledger-map','portfolio-arcs'])$(id).addEventListener('change',()=>{
    refreshPrivateMap();
    if($<HTMLInputElement>(id).checked)void activateDeckEffects();
  });
  $('mode-maintenance').addEventListener('click',()=>openMaintenance('today'));
  initShell({request,
    context:()=>({loggedIn:state.session!==null,role:state.session?.role??null,portfolio:state.portfolio,
      building:state.selectedBuilding,hasSelection:state.selectedBuilding!==null||selectedRea!==null,
      located:(()=>{const b=state.selectedBuilding===null?null:state.snapshot?.buildings.find(x=>x.id===state.selectedBuilding);return b?b.lon!==null&&b.lat!==null:true;})()}),
    ensureManagement:()=>{if(state.mode!=='management')switchMode('management');},
    centerOnSelection:()=>{if(selectedRea&&state.map)state.map.flyTo({center:selectedRea.point,zoom:Math.max(17,state.map.getZoom()),padding:mapFreePadding(),duration:CAMERA_MS});},
    openMaintenanceFor,isMaintenanceOpen,closeMaintenance,
    buildingStatus:(id)=>buildingStatus.get(id)??null});
  initPalette({request,portfolio:()=>state.session!==null?state.portfolio:null,
    canWrite:()=>state.session!==null&&state.session.role!=='ANALYST',
    buildings:()=>state.snapshot&&state.snapshot.filters.portfolio_id===state.portfolio?state.snapshot.buildings:[],
    stateOf:(id)=>buildingStatus.get(id)?.state??null,
    selectBuilding:selectBuildingById,
    openOrder:(order,building)=>{if(state.portfolio!==null)openMaintenanceFor({portfolio:state.portfolio,building,order});},
    openWorkspace:(section)=>openMaintenance(section),
    newOrder:()=>{if(state.portfolio!==null)openMaintenanceFor({portfolio:state.portfolio,building:state.selectedBuilding,newOrder:true});},
    // v0.4.6: above whatever is on screen — the workspace page or the map — with the building the user is on.
    newInvoice:()=>void openInvoice({building:isMaintenanceOpen()?contextBuilding():state.selectedBuilding}),
    searchRegistry:(q)=>{openShellPanel('search','egid-search');$<HTMLInputElement>('egid-search').value=q;void runAddressSearch(1);},
    toggleTheme});
  // v0.4.17: a date field without a limit of its own takes the server's: 30 years ahead, 100 for the end of a contract.
  // The browser then stops a year typed wrong (9999) before the request leaves; the server refuses it anyway.
  const ahead=(years:number)=>{const d=new Date();d.setFullYear(d.getFullYear()+years);return new Date(d.getTime()-d.getTimezoneOffset()*60000).toISOString().slice(0,10);};
  document.querySelectorAll<HTMLInputElement>('input[type=date]:not([max])').forEach(i=>{i.max=ahead(i.name==='valid_to'&&i.form?.id==='fm-contract-form'?100:30);});
  initInvoice({request,portfolio:activePortfolio,portfolioName:activePortfolioName,
    buildings:activeBuildings,
    canWrite:()=>state.session!==null&&state.session.role!=='ANALYST',
    userName:()=>state.session?.display_name||state.session?.username||'utente',notice:message,
    changed:()=>{if(isMaintenanceOpen())reloadMaintenancePage();else void loadBuildingStatus();
      if(state.mode==='management'&&state.selectedBuilding!==null)void refreshOperations();}});   // v0.4.19: a verified invoice leaves the lists of the sheet
  initContractDecision({request,portfolio:activePortfolio,portfolioName:activePortfolioName,canWrite:()=>state.session!==null&&state.session.role!=='ANALYST',notice:message,
    changed:()=>{if(isMaintenanceOpen())reloadMaintenancePage();if(state.mode==='management'&&state.selectedBuilding!==null)void refreshOperations();}});
  initAddBuildings({request,portfolio:()=>state.session===null?null:state.portfolio,portfolioName:activePortfolioName,canAdd:()=>state.session?.role==='ADMIN'||state.session?.role==='MANAGER',   // v0.4.29: the server checks that the portfolio is the manager's
    today:localDay,notice:message,reload:async()=>{await loadOverview();shellContextChanged();},reframe:reframeMap,refreshMap:()=>mapLink.refresh(),
    select:selectBuildingById,rerunSearch:()=>{if($<HTMLInputElement>('egid-search').value.trim().length>=2)void runAddressSearch(addressPage);}});   // v0.4.26
  initRemoveBuilding({request,portfolio:()=>state.session===null?null:state.portfolio,portfolioName:activePortfolioName,notice:message,removed:afterBuildingRemoved});   // v0.4.29
  initPosition({request,portfolio:()=>state.session===null?null:state.portfolio,canWrite:()=>state.session!==null&&state.session.role!=='ANALYST',notice:message,reload:async()=>{await loadOverview();shellContextChanged();}});   // v0.4.20 (M9): the card of the building learns its new position
  initMaintenance({request,session:()=>state.session,notice:message,logout,toggleTheme,newInvoice:(building)=>void openInvoice({building}),
    updateSession:(patch)=>{if(state.session)state.session={...state.session,...patch};paintWhoami();},
    // The map is always on screen: leaving the sheet only needs the right surface opened.
    showMap:(mode,focus)=>{if(mode==='management')switchMode('management');if(focus)shellReveal(focus);},
    showBuilding:(portfolio,building)=>void showBuildingOnMap(portfolio,building),
    openBuildingPanel:(portfolio,building,anchor,fill)=>void openBuildingPanel(portfolio,building,anchor,fill),
    showReturn:showReturnBar,hideReturn:hideReturnBar,
    closed:(context)=>{adoptWorkspaceYear(context);void loadBuildingStatus();},mapContext,portfolioChanged:followWorkspacePortfolio});
  document.getElementById('sh-return-workspace')?.addEventListener('click',()=>void returnToWorkspace());
  document.getElementById('sh-return-workspace-map')?.addEventListener('click',()=>void returnToWorkspace());
  initToast();initMap();void loadLayers();void loadSearchFilters();void loginRestore();
}
setup();
