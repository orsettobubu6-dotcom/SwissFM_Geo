/** v0.4.20 · The map stays beside the workspace. This module reads the window and the stored choice (split-model.ts), writes the state
 *  on <body> and tells the map how much of it the workspace covers. The look is in split-layout.css.
 *
 *  Attributes on <body> (read by the other parts of v0.4.20):
 *   data-split          'map' | 'half' | 'list'   what is on screen ('list' also on a narrow window, where the sheet covers the map)
 *   data-split-choice   'map' | 'half' | 'list'   what the person chose (or the default of this width)
 *   data-split-view     'map' | 'list'            narrow window only: the part shown full screen ('list' otherwise)
 *   data-split-narrow   '1' when the window is under 1100 px wide
 *   data-split-open     '1' while the workspace is open
 *   data-split-side     '1' while map and workspace are side by side (workspace open, 'map' or 'half', wide window)
 *   data-split-live     '1' while the map can be used with the workspace open (side by side, or narrow window on the map)
 *   data-map-pad        last padding sent to the map, 'top,right,bottom,left'
 *  CSS variables on <body> while side by side: --sp-w (width of the workspace), --sp-covered (pixels taken from the right edge).
 *
 *  v0.4.23 · Disposizione: this is the service module of the layout. Both sides (page-map.ts, map-theme.ts) ask it, they no longer read the attributes above:
 *  splitState() (the state, to be passed to the questions of split-model.ts), onSplitChange(fn) (told after the new margins reached the map),
 *  showMapThen(fn) (phone: show the map, then run fn), showListView(). The attributes stay for the style sheet and for the browser scripts. */
import {mapLink} from './map-link';
import {geometry,mapIsLive,coveredPadding,padText,stripText,isPhonePanel,parseChoice,STORAGE_KEY,type SplitChoice,type SplitGeometry,type SplitState} from './split-model';

type Hooks={
  /** Called after the layout changed: main.ts uses it to make the map inert or not. */
  changed:()=>void;
};
let hooks:Hooks|null=null,workspace:HTMLElement,body:HTMLElement,bar:HTMLElement,strip:HTMLElement,stripLabel:HTMLElement;
let started=false,stored:SplitChoice|null=null,narrowView:'map'|'list'='list',wasOpen=false,lastGeo:SplitGeometry|null=null,emitting=false,retry:number|undefined,frameWanted=false,lastSideKey='',segWidth=-1;
/** v0.4.23 · Who wants to know that the layout changed, and the one request waiting for the map view of the phone. */
const listeners=new Set<()=>void>();
let afterMap:(()=>void)|null=null;

const isOpen=()=>!workspace.hidden;
function readStored():SplitChoice|null{try{return parseChoice(localStorage.getItem(STORAGE_KEY));}catch{return null;}}
function writeStored(v:SplitChoice){try{localStorage.setItem(STORAGE_KEY,v);}catch{/* no storage: the choice lasts until the page is closed */}}
const currentGeo=()=>geometry(window.innerWidth,stored);
/** True while the map beside (or instead of) the workspace can be used: main.ts leaves the map part of the page not inert then. */
export function splitMapLive():boolean{return mapIsLive(lastGeo??currentGeo(),narrowView);}
export function splitChoice():SplitChoice{return (lastGeo??currentGeo()).choice;}
/** v0.4.23 · The layout as it is now. Before initSplitLayout it is the window's geometry with the workspace closed (no DOM is read). */
export function splitState():SplitState{
  const g=lastGeo??currentGeo(),open=started&&isOpen();
  return {open,narrow:g.narrow,split:g.split,sideBySide:g.sideBySide,view:g.narrow&&open?narrowView:'list'};
}
/** v0.4.23 · `fn` runs after every change of the layout, once the margins have reached the map (mapLink.setPadding) and not before. Returns the way to stop listening. */
export function onSplitChange(fn:()=>void):()=>void{listeners.add(fn);return()=>{listeners.delete(fn);};}
/** v0.4.23 · Narrow window with the work open on the list: show the map, and run `fn` when its new margins are in (the last request wins). Returns true if the view changed.
 *  In every other case (already on the map, wide window, work closed) `fn` runs now and the answer is false. */
export function showMapThen(fn:()=>void):boolean{
  if(started&&isOpen()&&(lastGeo??currentGeo()).narrow&&narrowView==='list'){afterMap=fn;setSplitView('map');return true;}
  // v0.4.23 (review): a switch asked in this same frame is not settled yet: wait for it instead of running with the old margins
  if(afterMap){afterMap=fn;return false;}
  fn();return false;
}
/** v0.4.23 · Narrow window: back to the list. */
export function showListView(){setSplitView('list');}
/** Called at the end of the frame of apply(): the waiting request (unless the work was closed meanwhile), then the listeners (copied: one may remove itself). */
function settled(){
  const f=afterMap;afterMap=null;
  // v0.4.23 (review): one failing callback does not stop the others
  if(f&&isOpen()){try{f();}catch(e){console.error(e);}}
  for(const l of [...listeners]){try{l();}catch(e){console.error(e);}}
}
/** Narrow window: show the map full screen (the workspace stays open underneath) or the list again. */
export function setSplitView(view:'map'|'list'){
  if(narrowView===view)return;narrowView=view;
  // v0.4.20 (M8): going to «Mappa» on a narrow window frames the buildings (or the one asked for) in the free part of the map
  if(view==='map'&&isOpen())frameWanted=true;
  apply(true);
  // the pressed button keeps the focus; after a switch the next Tab starts from the new part
}
/** Ask for a layout from outside (not used by this module's own buttons): 'map' | 'half' | 'list'. The choice is remembered. */
export function setSplitChoice(choice:SplitChoice){stored=choice;writeStored(choice);apply(true);}

function pageName():string|null{
  const cur=workspace.querySelector<HTMLElement>('[data-mt-nav][aria-current="page"]');
  const label=cur?.querySelector('span')?.textContent??cur?.textContent??null;
  return label&&label.trim()!=='Mappa'?label:null;
}
function barHeights(){
  const top=getComputedStyle(bar).display!=='none'?Math.round(bar.getBoundingClientRect().height):0;
  const bottom=getComputedStyle(strip).display!=='none'?Math.round(strip.getBoundingClientRect().height):0;
  return {top,bottom};
}
/** What the workspace covers of the map, in CSS pixels, measured from the real panel when it is side by side. */
function currentPadding(g:SplitGeometry){
  const open=isOpen(),live=open&&mapIsLive(g,narrowView);
  const p=coveredPadding(g,open,narrowView,live&&g.narrow?barHeights():{top:0,bottom:0});
  if(open&&g.sideBySide){const r=workspace.getBoundingClientRect();if(r.width>0)p.right=Math.max(0,Math.round(window.innerWidth-r.left));}
  return p;
}
/** v0.4.20 · The workspace just opened beside the map or its width changed: the map frames the buildings of the portfolio in the part that is free
 *  (map-theme.ts listens to this event; it does the same for a new portfolio and for the first opening of the program). Waits until the map answers. */
function maybeFrame(){
  if(!frameWanted||mapLink.visibleIds()===null)return;
  frameWanted=false;window.dispatchEvent(new Event('swissfm:frame-map'));
}
/** Tell the map (map-link.ts) how much is covered, then that the visible part changed. Called at every opening, closing, change of width and resize. */
function pushPadding(){
  const g=lastGeo??currentGeo(),p=currentPadding(g);
  body.dataset.mapPad=padText(p);
  mapLink.setPadding(p);mapLink.viewChanged();maybeFrame();
  // The map side may register after the first call (a page opened on the workspace address): ask again until it answers.
  if(retry!==undefined){window.clearTimeout(retry);retry=undefined;}
  const covered=p.top+p.right+p.bottom+p.left>0;
  if((covered||frameWanted)&&mapLink.visibleIds()===null){let tries=0;const again=()=>{retry=undefined;if(++tries>24)return;
    if(mapLink.visibleIds()!==null){const q=currentPadding(lastGeo??currentGeo());mapLink.setPadding(q);mapLink.viewChanged();maybeFrame();return;}
    retry=window.setTimeout(again,500);};retry=window.setTimeout(again,500);}
}
/** The three widths show their words only when the top row of the workspace keeps one line with them; otherwise icons only (names stay in aria-label). */
function fitSegments(force=false){
  const grp=document.getElementById('sp-group'),bar=workspace.querySelector<HTMLElement>('.mt-topbar'),first=bar?.querySelector<HTMLElement>('.mt-ctx');
  if(!grp||!bar||!first||getComputedStyle(grp).display==='none')return;
  const w=Math.round(bar.getBoundingClientRect().width);
  if(!force&&w===segWidth)return;segWidth=w;
  grp.dataset.text='1';
  const toggle=document.getElementById('pm-toggle');
  // the words go when the three widths would sit on a line of their own below «Solo edifici nella mappa»
  const user=bar.querySelector<HTMLElement>('.mt-user');
  const wrapped=()=>{const limit=(toggle??first).getBoundingClientRect().bottom-1;
    return grp.getBoundingClientRect().top>=limit||(!!user&&user.getBoundingClientRect().top>=limit);};
  if(wrapped())grp.dataset.text='0';
}
/** MapLibre listens to the window: one resize makes it measure its container again. */
function nudgeMap(){emitting=true;try{window.dispatchEvent(new Event('resize'));}finally{emitting=false;}}

function paint(g:SplitGeometry,open:boolean){
  const d=body.dataset;
  d.split=g.split;d.splitChoice=g.choice;d.splitView=g.narrow&&open?narrowView:'list';
  if(g.narrow)d.splitNarrow='1';else delete d.splitNarrow;
  if(open)d.splitOpen='1';else delete d.splitOpen;
  const side=open&&g.sideBySide,live=open&&mapIsLive(g,narrowView);
  if(side)d.splitSide='1';else delete d.splitSide;
  if(live)d.splitLive='1';else delete d.splitLive;
  if(side&&g.panelWidth!==null){body.style.setProperty('--sp-w',g.panelWidth+'px');body.style.setProperty('--sp-covered',g.covered+'px');}
  else{body.style.removeProperty('--sp-w');body.style.removeProperty('--sp-covered');}
  workspace.querySelectorAll<HTMLButtonElement>('[data-sp-set]').forEach(b=>b.setAttribute('aria-pressed',String(b.dataset.spSet===g.choice)));
  bar.querySelectorAll<HTMLButtonElement>('[data-sp-view]').forEach(b=>b.setAttribute('aria-pressed',String(b.dataset.spView===narrowView)));
  stripLabel.textContent=stripText(pageName());
}
function apply(force=false){
  const open=isOpen();
  if(wasOpen&&!open){narrowView='list';afterMap=null;}   // opened again later: the list first, as the person opens the workspace to work
  const g=currentGeo(),prev=lastGeo;lastGeo=g;
  const kindChanged=!prev||prev.split!==g.split||prev.narrow!==g.narrow||wasOpen!==open;
  wasOpen=open;
  const sideKey=open&&g.sideBySide?g.split:'';
  if(sideKey&&sideKey!==lastSideKey)frameWanted=true;   // opened beside the map, or the width changed
  lastSideKey=sideKey;
  paint(g,open);
  hooks?.changed();
  syncPanelWidth();
  // The panel has its final size after the style sheet is applied: measure on the next frame.
  window.requestAnimationFrame(()=>{pushPadding();if(force||kindChanged)nudgeMap();fitSegments(true);settled();});   // v0.4.23: the only place that tells the others
}
/** Marks the workspace as phone-wide (bottom bar, stacked rows) by its own width, not the window's. */
function syncPanelWidth(){
  const w=workspace.clientWidth;   // inside the border: the width the container queries of split-layout.css see
  if(w>0&&isPhonePanel(w))workspace.dataset.spS='1';else delete workspace.dataset.spS;
}

function focusMap(){
  const t=document.querySelector<HTMLElement>('#map canvas')??document.getElementById('map');
  if(t){if(!t.hasAttribute('tabindex'))t.tabIndex=-1;t.focus();}
}
function focusList(){const t=workspace.querySelector<HTMLElement>('.mt-shell');if(t){if(!t.hasAttribute('tabindex'))t.tabIndex=-1;t.focus();}}

function build(){
  // Narrow window: the switch «Mappa | Elenco» (above) and the strip with the page name (under the map).
  bar=document.createElement('div');bar.id='sp-bar';bar.className='sp-bar';bar.setAttribute('role','navigation');bar.setAttribute('aria-label','Mappa o elenco');
  for(const [v,label] of [['map','Mappa'],['list','Elenco']] as const){
    const b=document.createElement('button');b.type='button';b.className='sp-bar-btn';b.dataset.spView=v;b.id='sp-view-'+v;b.textContent=label;b.setAttribute('aria-pressed',String(v===narrowView));
    b.addEventListener('click',()=>setSplitView(v));bar.append(b);}
  strip=document.createElement('div');strip.id='sp-strip';strip.className='sp-strip';strip.setAttribute('role','region');strip.setAttribute('aria-label','Pagina aperta');
  stripLabel=document.createElement('span');stripLabel.id='sp-strip-text';stripLabel.className='sp-strip-text';
  const back=document.createElement('button');back.type='button';back.id='sp-strip-back';back.className='sp-strip-back';back.textContent='Torna all’elenco';
  back.addEventListener('click',()=>{setSplitView('list');document.getElementById('sp-view-list')?.focus();});
  strip.append(stripLabel,back);
  // Skip links, visible at the focus: from the top bar to the list, and from the list back to the map.
  const toList=document.createElement('a');toList.href='#maint-view';toList.id='sp-skip-list';toList.className='sp-skip';toList.textContent='Salta all’elenco';
  toList.addEventListener('click',ev=>{ev.preventDefault();focusList();});
  const toMap=document.createElement('a');toMap.href='#map';toMap.id='sp-skip-map';toMap.className='sp-skip';toMap.textContent='Salta alla mappa';
  toMap.addEventListener('click',ev=>{ev.preventDefault();focusMap();});
  body.prepend(toList);(workspace.querySelector('.mt-nav')??workspace).prepend(toMap);   // v0.4.28: inside the «Aree» navigation, not outside every landmark
  body.append(bar,strip);
}

/** v0.4.20: starts the layout. `hooks.changed` runs after every change (main.ts re-evaluates which parts of the page are inert). */
export function initSplitLayout(h:Hooks){
  hooks=h;workspace=document.getElementById('maint-view') as HTMLElement;body=document.body;stored=readStored();started=true;
  build();
  for(const b of workspace.querySelectorAll<HTMLButtonElement>('[data-sp-set]'))
    b.addEventListener('click',()=>{const c=parseChoice(b.dataset.spSet);if(c)setSplitChoice(c);});
  new MutationObserver(()=>apply()).observe(workspace,{attributes:true,attributeFilter:['hidden']});
  // the page name on the strip follows the open page
  new MutationObserver(()=>{stripLabel.textContent=stripText(pageName());}).observe(workspace.querySelector('.mt-nav')??workspace,{attributes:true,attributeFilter:['aria-current'],subtree:true});
  let frame=0;
  window.addEventListener('resize',()=>{if(emitting)return;if(frame)return;frame=window.requestAnimationFrame(()=>{frame=0;apply();});});
  new ResizeObserver(()=>{syncPanelWidth();if(isOpen())window.requestAnimationFrame(()=>{pushPadding();fitSegments();});}).observe(workspace);
  const segWatch=new ResizeObserver(()=>fitSegments(true));
  workspace.querySelectorAll('.mt-topbar,.mt-ctx').forEach(n=>segWatch.observe(n));
  // Esc closes the workspace only when the person is in it: with the map beside it, Esc on the map (cancel a point, close a label)
  // must not close the work. shell.ts closes the workspace on Esc unless the key was already taken.
  window.addEventListener('keydown',ev=>{
    if(ev.key!=='Escape'||!body.dataset.splitLive||document.querySelector('dialog[open]'))return;
    const t=ev.target as Element|null;
    if(t&&document.getElementById('app')?.contains(t))ev.preventDefault();
  },true);
  apply(true);
}
