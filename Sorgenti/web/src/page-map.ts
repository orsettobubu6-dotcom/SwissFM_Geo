/** v0.4.20 · Pages <-> map. The workspace pages talk to the map in both directions, only through map-link.ts:
 *  the map follows the page (theme), a click on a building of the map filters the page, «Solo edifici nella mappa» limits the lists to what the map
 *  shows, a row under the mouse or with the focus rings its building on the map, and the pin of a row flies there without leaving the page.
 *  Pure rules are in page-map-model.ts; here is the DOM and the link. Without a map side registered every call does nothing and the pages work as before. */
import './page-map.css';
import {mapLink,registerPage,type MapTheme,type PageSide} from './map-link';
import {splitState,onSplitChange,showMapThen} from './split-layout';
import {mapBesideWork,mapInView} from './split-model';
import {MAP_HIDDEN,NO_POSITION,availability,keepRows,summaryText,themeChosenStep,themeStep,viewKey,viewPlan,type Scope,type Tally,type ThemeState} from './page-map-model';
export {keepRows,countOf,addTally,type Tally,type Scope} from './page-map-model';

export type PageMapHooks={
  /** The workspace is open and a person is signed in: the page can listen to the map. */
  listening:()=>boolean;
  isOpen:()=>boolean;
  section:()=>string;
  year:()=>number;
  /** The buildings of the portfolio on screen (empty until they are read) and whether each has a position. */
  buildings:()=>ReadonlyArray<{id:number;name:string;located:boolean}>;
  building:()=>number|null;
  /** A building of the map was picked: filter the page on it (the same building again, or one not of this portfolio: see maintenance-ui). */
  pick:(id:number)=>void;
  /** Take the filter by building off, exactly as the building menu does. */
  clearBuilding:()=>void;
  /** Draw the page that is open again from what it already has (no request to the server). */
  redraw:()=>void;
  notice:(message:string)=>void;
};
let hooks:PageMapHooks|null=null;
let themeState:ThemeState|null=null,scheduleOpen=false;
let wanted=false,attempted=false,tally:Tally|null=null,lastKey:string|null=null,listeningNow=false;   // lastKey null = nothing drawn yet (an empty map view is a key of its own)
let redrawWindow:(()=>void)|null=null;
const $=(id:string)=>document.getElementById(id);
/** v0.4.20 (M9), v0.4.23: is the map in view beside (or instead of) the work? «Solo elenco» on a wide window covers it: the limit to the map is then off.
 *  Asked to split-layout.ts, not read from the attributes of <body>. */
const mapShown=()=>mapInView(splitState());

/* ---------- the map follows the page ---------- */
/** Tell the map which theme the page needs, when something changed (a page, the year of Costi, the contract window). */
export function syncMap(){
  if(!hooks||!hooks.isOpen())return;
  const r=themeStep(themeState,{section:hooks.section(),year:hooks.year(),schedule:scheduleOpen});
  const pageChanged=!themeState||themeState.page!==r.state.page;
  themeState=r.state;
  if(pageChanged){tally=null;attempted=false;}
  if(r.call)mapLink.setTheme(r.call.theme,r.call.year);
  syncBar();
}
/** The window of the contract schedule is open: the map shows the contracts; closed: back to the theme of the page. */
export function scheduleWindow(open:boolean){scheduleOpen=open;syncMap();}
export function onRedrawWindow(fn:()=>void){redrawWindow=fn;}

/* ---------- the building chosen as filter of the page ---------- */
let selSent:number|null|undefined;
/** The filter by building changed (by any road): the map is told. An id that is not of the active portfolio waits, or is dropped once the buildings are read. */
export function noteBuilding(){
  if(!hooks||!hooks.isOpen())return;
  const b=hooks.building();
  if(b!==null&&!hooks.buildings().some(x=>x.id===b))return;
  if(b===selSent)return;
  selSent=b;mapLink.select(b);
}

/* ---------- limiting the lists to the buildings inside the map ---------- */
/** What a page should keep, or null when it is not limited. `forWindow`: the schedule window does not depend on the page behind it. */
export function mapScope(forWindow=false):Scope|null{
  if(!hooks||!wanted)return null;
  const vis=mapLink.visibleIds();
  if(vis===null||!availability(hooks.section(),vis,forWindow,mapShown()).ok)return null;
  lastKey=viewKey(vis);
  return {visible:new Set(vis),unlocated:new Set(hooks.buildings().filter(b=>!b.located).map(b=>b.id))};
}
/** A page says how many rows it showed (null: no list of buildings on it). */
export function reportTally(t:Tally|null){tally=t;syncBar();}
function setWanted(on:boolean){
  wanted=on;attempted=false;lastKey=null;syncBar();
  hooks?.redraw();redrawWindow?.();
}
export function syncBar(){
  if(!hooks)return;
  const toggle=$('pm-toggle'),note=$('pm-note'),all=$('pm-all'),chip=$('pm-building'),bar=$('pm-bar');
  if(!toggle||!note||!all||!chip||!bar)return;
  const b=hooks.building();const name=b===null?null:hooks.buildings().find(x=>x.id===b)?.name??null;
  chip.hidden=name===null;
  if(name!==null){
    const text=chip.querySelector('.pm-chip-name');if(text)text.textContent=`Edificio: ${name}`;
    chip.setAttribute('aria-label',`Edificio: ${name} — togli il filtro`);   // v0.4.20 (M9): the name holds the visible words
  }
  // v0.4.28: availability only asks whether the map is usable: the buildings are not counted at every change of page
  const av=availability(hooks.section(),mapLink.usable()?[]:null,false,mapShown());
  const on=wanted&&av.ok;
  toggle.setAttribute('aria-pressed',String(on));
  toggle.setAttribute('aria-disabled',String(!av.ok));
  toggle.title=av.reason??'Mostra solo le righe degli edifici visibili sulla mappa';
  let text='';
  if(on)text=tally?summaryText(tally):'Qui non c’è un elenco di edifici da limitare alla mappa.';
  else if(!av.ok&&(av.kind==='page'||wanted||attempted))text=av.reason??'';
  note.textContent=text;all.hidden=!on;
  if(!hooks.isOpen())return;
  if(!chip.hidden||text)bar.setAttribute('data-active','');else bar.removeAttribute('data-active');
}
/** One line for the schedule window: what is shown there, with its own «Mostra tutti». Returns the element and how to refresh it. */
export function createScopeLine():{root:HTMLElement;update:(t:Tally|null)=>void}{
  const root=document.createElement('div');root.className='pm-line';
  const note=document.createElement('p');note.className='pm-note';note.setAttribute('role','status');
  const all=document.createElement('button');all.type='button';all.className='pm-all';all.textContent='Mostra tutti';all.hidden=true;
  all.addEventListener('click',()=>{setWanted(false);
    // the button goes away: the focus stays in the window (its first field), never on the page behind
    root.closest('dialog')?.querySelector<HTMLElement>('input:not([type=hidden]),select,button:not([hidden])')?.focus();});
  root.append(note,all);
  return {root,update:t=>{
    const scope=mapScope(true);
    const text=!t?'':scope?summaryText(t):wanted&&!mapShown()?MAP_HIDDEN:wanted&&mapLink.visibleIds()===null?'La mappa non è visibile: l’elenco mostra tutti i contratti.':'';
    note.textContent=text;all.hidden=!(scope&&t);
    if(text)root.setAttribute('data-active','');else root.removeAttribute('data-active');}};
}

/* ---------- rows <-> map ---------- */
let hover:number|null=null,focus:number|null=null,sent:number|null=null;
const rowBuilding=(t:EventTarget|null)=>{
  const e=t instanceof Element?t.closest('[data-map-building]'):null;
  const v=e?Number(e.getAttribute('data-map-building')):NaN;return Number.isFinite(v)?v:null;
};
function pushHighlight(){const id=hover??focus;if(id===sent)return;sent=id;mapLink.highlight(id);}
/** A page was drawn again: a row under the mouse may be gone (no mouseout comes), so the mark is asked again from what is there now. */
export function resetHover(){hover=null;focus=rowBuilding(document.activeElement);pushHighlight();}
function watchRows(root:HTMLElement){
  root.addEventListener('mouseover',ev=>{hover=rowBuilding(ev.target);pushHighlight();});
  root.addEventListener('mouseout',ev=>{hover=rowBuilding(ev.relatedTarget);pushHighlight();});
  root.addEventListener('focusin',ev=>{focus=rowBuilding(ev.target);pushHighlight();});
  root.addEventListener('focusout',ev=>{focus=rowBuilding(ev.relatedTarget);pushHighlight();});
}
/** Give a row or a card its building: the mark on the map follows the mouse and the focus. */
export function markRow(node:HTMLElement,buildingId:number|null|undefined){if(buildingId!=null)node.dataset.mapBuilding=String(buildingId);}
/** The pin of a row. Map beside the work: the map flies there and the page stays. Window under 1100 px with the work open: the map part is shown
 *  (the strip «Torna all'elenco» appears), then it flies there. Otherwise `legacy` does what it did before. */
export function showOnMap(buildingId:number,legacy:()=>void){
  if(!hooks){legacy();return;}
  const usable=mapLink.visibleIds()!==null,st=splitState();
  if(usable&&mapBesideWork(st)){
    if(!mapLink.flyTo(buildingId))hooks.notice(NO_POSITION);
    return;
  }
  if(usable&&st.open&&st.narrow){
    if(!mapLink.flyTo(buildingId)){hooks.notice(NO_POSITION);return;}   // nothing to show: the list stays
    // v0.4.23: the map view gets its margins first; split-layout.ts runs this after they reached the map (no fixed waits)
    showMapThen(()=>{mapLink.flyTo(buildingId);});
    return;
  }
  legacy();
}

/* ---------- what the map tells the page ---------- */
let lastRun=0,timer=0;
function followView(){
  lastRun=Date.now();
  const key=viewKey(mapLink.visibleIds());
  if(key===lastKey)return;
  lastKey=key;syncBar();hooks?.redraw();redrawWindow?.();
}
const side:PageSide={
  buildingPicked:id=>{hooks?.pick(id);},
  viewChanged:()=>{
    if(!wanted)return;
    const plan=viewPlan(Date.now(),lastRun);
    if(plan.runNow)followView();
    // v0.4.20 (M9): one more run after the LAST call (the page used to keep the figures of the last-but-one position of the map)
    if(timer)window.clearTimeout(timer);
    timer=window.setTimeout(()=>{timer=0;followView();},plan.trailing);
  },
  themeChosen:(theme:MapTheme)=>{themeState=themeChosenStep(themeState,theme);},
};
/** The map asks whether the workspace is listening before it decides what a click on a building does: only while it is open and someone is signed in. */
export function syncListening(){
  if(!hooks)return;
  const on=hooks.listening();
  if(on!==listeningNow){
    listeningNow=on;
    registerPage(on?side:(null as unknown as PageSide));
    if(!on){hover=focus=null;pushHighlight();}
  }
}
let wasOpen=false;
function openChanged(){
  if(!hooks)return;const open=hooks.isOpen();
  if(open!==wasOpen){
    wasOpen=open;themeState=null;selSent=undefined;tally=null;attempted=false;
    if(open){syncMap();noteBuilding();}
    else{
      if(timer){window.clearTimeout(timer);timer=0;}
      // v0.4.20: the work is closed: the ring of the chosen building and the mark of a row go away; the theme stays (it is useful and can be changed in the legend)
      hover=focus=null;sent=null;mapLink.highlight(null);mapLink.select(null);selSent=null;
    }
  }
  syncListening();syncBar();
}
export function initPageMap(h:PageMapHooks){
  hooks=h;
  const toggle=$('pm-toggle'),all=$('pm-all'),chip=$('pm-building'),maint=$('maint-view');
  toggle?.addEventListener('click',()=>{
    const av=availability(h.section(),mapLink.visibleIds(),false,mapShown());
    if(!av.ok){attempted=true;syncBar();return;}
    setWanted(!wanted);
  });
  // v0.4.20 (M9): a button that goes away must not take the focus with it: it goes to a near, sensible place (the building list, the switch)
  all?.addEventListener('click',()=>{setWanted(false);$('pm-toggle')?.focus();});
  chip?.addEventListener('click',()=>{h.clearBuilding();($('mt-building')??$('pm-toggle'))?.focus();});
  if(maint){
    watchRows(maint);
    new MutationObserver(openChanged).observe(maint,{attributes:true,attributeFilter:['hidden']});
  }
  const lw=$('lw-dialog');if(lw)watchRows(lw);
  // v0.4.20 (M9): the layout changed («Metà», «Mappa grande», «Solo elenco»): the limit to the map stops or resumes as it was, and the page is drawn again
  // v0.4.23: told by split-layout.ts after the margins reached the map; it fires at every change, the page is drawn again only when the answer changed
  let layoutKey=mapShown();
  onSplitChange(()=>{const now=mapShown();if(now===layoutKey)return;layoutKey=now;
    if(!hooks||!hooks.isOpen())return;
    lastKey=null;syncBar();hooks.redraw();redrawWindow?.();});
  openChanged();
}
