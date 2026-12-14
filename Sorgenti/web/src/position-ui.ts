/** v0.4.20 · The position of the buildings in the interface: coordinates shown and copyable (building sheet and portfolio panel),
 *  the box of buildings without a position, the window «Posizione dell'edificio» (click on the map or write the coordinates),
 *  the CSV columns and the GeoJSON link. The numbers and the reading of what is typed are in position-model.ts. DOM API only (CSP). */
import './position.css';
import {mapLink} from './map-link';
import {setPositionSlot} from './building-dossier';
import {utcToSwiss} from './time-model';
import {READ_ONLY_WHY,dmsText,isDms,pickHint,CSV_POSITION_HEADERS,FAR_CHECK_LABEL,confirmText,historyLine,historyTitle,isFarConflict,parseHistory,returnNote,sharedText,copyText,csvPositionColumns,lv95Text,lv95ToWgs,missingText,moveBetween,moveText,needsConfirm,
  noteProblem,registryGap,resolveLv95,resolveWgs,sourceWords,splitPair,wgsText,wgsToLv95,type HistoryEntry,type PositionHistory,type Resolved} from './position-model';
export {CSV_POSITION_HEADERS};
const NO_POSITION='Questo edificio non ha ancora una posizione sulla mappa.';

/** One building as the server describes it in GET /api/fm/{pid}/map (only what is used here). */
export type PositionBuilding={id:number;name:string;municipality:string;egid:number|null;located:boolean;
  lat:number|null;lon:number|null;e:number|null;n:number|null;position_source:string|null;shared_portfolios?:number};
export type PositionHooks={
  request:<T>(path:string,init?:RequestInit)=>Promise<T>;
  portfolio:()=>number|null;canWrite:()=>boolean;notice:(message:string)=>void;
  /** The portfolio panel is read again (its list, its numbers). */
  reload:()=>Promise<void>|void;
};
let h:PositionHooks|null=null;
let cache:{pid:number;year:number;byId:Map<number,PositionBuilding>;order:number[];unlocated:number[]}|null=null;
let loadSeq=0;
/** v0.4.20 · History of the positions of one building, read once per building until something changes. */
const histCache=new Map<number,Promise<PositionHistory>>();
function readHistory(id:number):Promise<PositionHistory>{
  const pid=h?.portfolio();if(!h||pid==null)return Promise.reject(new Error('Scegliere prima un portafoglio.'));
  let p=histCache.get(id);
  if(!p){
    p=h.request<unknown>(`/api/fm/${pid}/buildings/${id}/positions`).then(raw=>{
      const d=parseHistory(raw);if(!d)throw new Error('la risposta del programma non è utilizzabile');return d;});
    histCache.set(id,p);p.catch(()=>{if(histCache.get(id)===p)histCache.delete(id);});
  }
  return p;
}
const histWhen=(utc:string)=>utcToSwiss(utc);
/** Fills a «Posizioni precedenti» section: one row per change, most recent first; `onReturn` adds the button «Torna a questa posizione» on rows with a «before». */
function fillHistory(sum:HTMLElement,body:HTMLElement,id:number,onReturn:((e:HistoryEntry)=>void)|null,seq:()=>boolean){
  sum.textContent='Posizioni precedenti';body.replaceChildren(el('p','pos-small','Carico la storia della posizione…'));
  readHistory(id).then(d=>{
    if(!seq())return;
    sum.textContent=historyTitle(d.history.length);body.replaceChildren();
    if(!d.history.length){body.append(el('p','pos-small','La posizione non è mai stata cambiata.'));return;}
    const ul=el('ul','pos-hist-list');
    for(const e of d.history){
      const li=el('li','pos-hist-item');li.append(el('span','pos-hist-text',historyLine(e,histWhen)));
      if(onReturn&&e.before){
        const b=el('button','pos-btn','Torna a questa posizione');b.type='button';b.dataset.posReturn='1';
        b.setAttribute('aria-label',`Torna alla posizione precedente al ${histWhen(e.at)}: ${lv95Text(e.before.e,e.before.n)}`);
        b.addEventListener('click',()=>onReturn(e));li.append(b);
      }
      ul.append(li);
    }
    body.append(ul);
  }).catch(err=>{
    if(!seq())return;
    sum.textContent='Posizioni precedenti';
    body.replaceChildren(el('p','pos-small pos-hist-err',`Non è stato possibile leggere le posizioni precedenti: ${errorText(err).replace(/\.$/,'')}.`));
  });
}
const $=<T extends HTMLElement>(id:string)=>document.getElementById(id) as T;
const errorText=(e:unknown)=>e instanceof Error?e.message:String(e);
function el<K extends keyof HTMLElementTagNameMap>(tag:K,cls='',text=''):HTMLElementTagNameMap[K]{
  const n=document.createElement(tag);if(cls)n.className=cls;if(text)n.textContent=text;return n;
}
const panelYear=()=>{const v=Number(($('year') as HTMLInputElement|null)?.value);return Number.isInteger(v)&&v>=2000&&v<=2200?v:new Date().getFullYear();};
const isLocated=(b:PositionBuilding|undefined):b is PositionBuilding&{e:number;n:number;lat:number;lon:number}=>
  !!b&&b.located&&b.e!==null&&b.n!==null&&b.lat!==null&&b.lon!==null;

// ---------------------------------------------------------------- data

/** Reads the positions of the portfolio. Never throws: when it fails the position blocks are simply not drawn. */
export async function loadPositions(pid:number,year:number):Promise<boolean>{
  if(!h)return false;const seq=++loadSeq;
  histCache.clear();
  try{
    const d=await h.request<{buildings:PositionBuilding[];unlocated:number[]}>(`/api/fm/${pid}/map?year=${year}`);
    if(seq!==loadSeq)return false;
    cache={pid,year,byId:new Map(d.buildings.map(b=>[b.id,b])),order:d.buildings.map(b=>b.id),unlocated:d.unlocated??d.buildings.filter(b=>!b.located).map(b=>b.id)};
    return true;
  }catch{if(seq===loadSeq)cache=null;return false;}
}
export const positionOf=(id:number)=>cache?.byId.get(id);
/** The five CSV columns of a building; null when the positions are not those of this portfolio and year. */
export function csvColumns(pid:number,year:number,id:number):string[]|null{
  if(!cache||cache.pid!==pid||cache.year!==year)return null;
  return csvPositionColumns(cache.byId.get(id));
}

// ---------------------------------------------------------------- the block with the coordinates

/** A block with the coordinates of one building. It keeps its building in data attributes and is redrawn after every save. */
export function positionBlock(id:number,compact:boolean,registry?:{e:number|null;n:number|null}):HTMLElement|null{
  if(!cache?.byId.has(id))return null;
  const box=el('div','pos-block'+(compact?' pos-compact':''));
  box.dataset.posBuilding=String(id);box.dataset.posCompact=compact?'1':'0';
  if(registry&&registry.e!==null&&registry.n!==null){box.dataset.regE=String(registry.e);box.dataset.regN=String(registry.n);}
  fillBlock(box);return box;
}
function openerButton(b:PositionBuilding,kind:'place'|'fix'):HTMLButtonElement{
  const btn=el('button',kind==='place'?'pos-btn pos-primary':'pos-btn',kind==='place'?'Posiziona':'Correggi la posizione');btn.type='button';
  btn.dataset.posOpen=`${b.id}:${kind}`;
  btn.setAttribute('aria-label',`${kind==='place'?'Posiziona':'Correggi la posizione di'} «${b.name}»`);
  btn.addEventListener('click',()=>openPosition(b.id,btn));return btn;
}
function fillBlock(box:HTMLElement){
  const id=Number(box.dataset.posBuilding),b=cache?.byId.get(id);box.replaceChildren();if(!b)return;
  const write=!!h?.canWrite();
  if(!isLocated(b)){
    box.append(el('p','pos-none','Senza posizione: non compare sulla mappa.'));
    if(write){const row=el('div','pos-actions');row.append(openerButton(b,'place'));box.append(row);}
    return;
  }
  const line=el('div','pos-line');
  const coord=el('span','pos-coord',lv95Text(b.e,b.n));
  const label=el('span','pos-label','Coordinate LV95: ');
  const text=el('p','pos-main');text.append(label,coord);
  const actions=el('div','pos-actions');
  const copy=el('button','pos-btn','Copia');copy.type='button';copy.setAttribute('aria-label',`Copia le coordinate di «${b.name}»`);
  copy.addEventListener('click',()=>void copyCoordinates(b,coord));actions.append(copy);
  if(write)actions.append(openerButton(b,'fix'));
  line.append(text,actions);box.append(line);
  box.append(el('p','pos-small',`WGS84: ${wgsText(b.lat,b.lon)}`),el('p','pos-small pos-source',sourceWords(b.position_source)));
  // v0.4.20: whoever cannot write sees the history here, without buttons (whoever can write has it in the window)
  if(!write){
    const d=el('details','pos-hist');d.dataset.posHistory=String(b.id);
    const sum=el('summary','','Posizioni precedenti'),body=el('div','pos-hist-body');d.append(sum,body);box.append(d);
    const stamp=box;fillHistory(sum,body,b.id,null,()=>stamp.isConnected);
  }
  // register position next to the one of the management: said only when they differ
  const re=box.dataset.regE!==undefined?{e:Number(box.dataset.regE),n:Number(box.dataset.regN)}:null;
  const gap=registryGap({e:b.e,n:b.n},re);
  if(gap?.sentence){
    box.append(el('p','pos-gap',gap.sentence));
    if(re)box.append(el('p','pos-small',`Registro federale: ${lv95Text(re.e,re.n)}`));
  }
}
async function copyCoordinates(b:PositionBuilding&{e:number;n:number},coord:HTMLElement){
  try{
    await navigator.clipboard.writeText(copyText(b.e,b.n));
    h?.notice('Coordinate copiate.');
  }catch{
    // no clipboard (insecure page, refused): the text is selected so that Ctrl+C does it
    const range=document.createRange();range.selectNodeContents(coord);const sel=window.getSelection();sel?.removeAllRanges();sel?.addRange(range);
    h?.notice('Gli appunti non sono disponibili: le coordinate sono selezionate, premere Ctrl+C per copiarle.');
  }
}
function repaintBlocks(){document.querySelectorAll<HTMLElement>('[data-pos-building]').forEach(fillBlock);}

// ---------------------------------------------------------------- the panel: GeoJSON link and the box «senza posizione»

/** Draws the contents of #pos-panel (export link, buildings without a position) and redraws every coordinate block. */
export function paintPositionPanel(){
  const root=document.getElementById('pos-panel');repaintBlocks();if(!root)return;
  root.replaceChildren();
  const pid=h?.portfolio()??null;if(pid===null)return;
  const link=el('a','pos-link','Scarica per QGIS (GeoJSON)');link.id='pos-geojson';link.setAttribute('download','');
  const setHref=()=>{link.setAttribute('href',`/api/fm/${pid}/map.geojson?year=${panelYear()}`);};
  setHref();link.addEventListener('click',setHref);
  const exp=el('p','pos-export');exp.append(link,el('span','pos-hint','Un file con i punti degli edifici e lo stato per tema, da aprire in QGIS o in un altro programma GIS.'));
  root.append(exp);
  if(!cache||cache.pid!==pid||cache.unlocated.length===0)return;
  const missing=cache.unlocated.map(id=>cache!.byId.get(id)).filter((b):b is PositionBuilding=>!!b);
  if(missing.length===0)return;
  const box=el('div','pos-missing');box.setAttribute('role','group');box.id='pos-missing';
  const title=el('p','pos-missing-title',missingText(missing.length));title.id='pos-missing-title';box.setAttribute('aria-labelledby','pos-missing-title');
  const list=el('ul','pos-missing-list');
  for(const b of missing){
    const li=el('li','pos-missing-item');li.append(el('span','pos-missing-name',b.name||`EGID ${b.egid??''}`));
    if(h?.canWrite())li.append(openerButton(b,'place'));
    list.append(li);
  }
  box.append(title);
  if(!h?.canWrite())box.append(el('p','pos-why',READ_ONLY_WHY));   // v0.4.20 (M9): a reader is told why there is no button
  box.append(list);root.append(box);
}

// ---------------------------------------------------------------- the window

/** `far` = the sentence of the server when it refused a far position (409): the one box then also asks «Confermo: le coordinate sono giuste». */
type Session={b:PositionBuilding;opener:HTMLElement|null;picking:boolean;done:boolean;busy:boolean;far:string|null};
let cur:Session|null=null;
const val=(id:string)=>$<HTMLInputElement>(id).value;
const setVal=(id:string,v:string)=>{$<HTMLInputElement>(id).value=v;};
const wgsMode=()=>$<HTMLInputElement>('pos-wgs').checked;
function resolveForm():Resolved{return wgsMode()?resolveWgs(val('pos-lat'),val('pos-lon')):resolveLv95(val('pos-e'),val('pos-n'));}
const fieldOf=(f:string|null)=>f?`pos-${f}`:null;

function applyMode(){
  const w=wgsMode();$('pos-row-lv95').hidden=w;$('pos-row-wgs').hidden=!w;
}
/** Fills both pairs from a WGS84 point (a click on the map). */
function fillFromWgs(lat:number,lon:number){
  const p=wgsToLv95(lat,lon);
  setVal('pos-lat',lat.toFixed(7));setVal('pos-lon',lon.toFixed(7));setVal('pos-e',p.e.toFixed(2));setVal('pos-n',p.n.toFixed(2));
}
/** A pair pasted in one field goes into both. */
function splitInto(first:string,second:string,from:string){
  const pair=splitPair(val(from));if(!pair)return;
  setVal(first,pair[0]);setVal(second,pair[1]);
}
/** When the mode is switched the other pair follows, if what was written can be read. */
function carryOver(){
  const r=resolveForm();if(!r.ok)return;
  if(wgsMode()){setVal('pos-lat',r.lat.toFixed(7));setVal('pos-lon',r.lon.toFixed(7));}
  else{setVal('pos-e',r.e.toFixed(2));setVal('pos-n',r.n.toFixed(2));}
}
function previewNow(){
  const box=$('pos-preview'),confirmRow=$('pos-confirm-row');box.replaceChildren();box.classList.remove('pos-bad');
  const anyTyped=['pos-e','pos-n','pos-lat','pos-lon'].some(id=>val(id).trim()!=='');
  if(!cur||!anyTyped){confirmRow.hidden=true;return;}
  // v0.4.20 (M9): a value in degrees, minutes and seconds is refused with its own sentence, even when the other field is still empty
  {const bad=(['pos-lat','pos-lon'] as const).find(id=>isDms(val(id)));
   if(bad){confirmRow.hidden=!cur.far;box.classList.add('pos-bad');box.append(el('p','',dmsText(bad==='pos-lat'?'lat':'lon')));return;}}
  const r=resolveForm();
  if(!r.ok){
    const bothTyped=wgsMode()?val('pos-lat').trim()!==''&&val('pos-lon').trim()!=='':val('pos-e').trim()!==''&&val('pos-n').trim()!=='';
    if(!cur.far)confirmRow.hidden=true;if(bothTyped){box.classList.add('pos-bad');box.append(el('p','',r.error));}
    return;
  }
  // the preview always shows the two systems; the number of the other system is the approximate conversion
  const w=wgsMode()?{lat:r.lat,lon:r.lon}:lv95ToWgs(r.e,r.n);
  box.append(el('p','pos-prev-title','Verrà salvata questa posizione'),
    el('p','pos-prev-main',lv95Text(r.e,r.n)),el('p','pos-small',`WGS84: ${wgsText(w.lat,w.lon)}`));
  const old=cur.b;
  if(isLocated(old)){
    const mv=moveBetween({e:old.e,n:old.n},{e:r.e,n:r.n});
    box.append(el('p','pos-move',moveText(mv)));
    showConfirm(needsConfirm(mv.meters)?confirmText(mv.meters):null);
  }else showConfirm(null);
}
/** The one confirmation box: the sentence of the move over 500 m and/or the one of a far position; nothing to confirm hides it and clears it. */
function showConfirm(move:string|null){
  const row=$('pos-confirm-row'),text=$('pos-confirm-text'),far=cur?.far??null;
  if(!move&&!far){row.hidden=true;$<HTMLInputElement>('pos-confirm').checked=false;return;}
  row.hidden=false;
  const parts:Node[]=[document.createTextNode([move,far].filter(Boolean).join(' '))];
  if(far)parts.push(document.createTextNode(' '),el('strong','pos-far-label',FAR_CHECK_LABEL));
  text.replaceChildren(...parts);
}
/** The coordinates changed: a confirmation given for the old ones no longer counts. */
function clearFar(){
  if(!cur||cur.far===null)return;
  cur.far=null;$<HTMLInputElement>('pos-confirm').checked=false;
}
/** A building that is in other portfolios too: said above the save button. */
function paintShared(b:PositionBuilding){
  const p=$('pos-shared'),t=sharedText(b.shared_portfolios);
  p.hidden=t===null;p.textContent=t??'';
}
/** The history of the positions inside the window, with the button to go back (only for a building that already has a position). */
function paintHistory(b:PositionBuilding){
  const d=$<HTMLDetailsElement>('pos-hist');
  d.hidden=!isLocated(b);d.open=false;
  if(!isLocated(b))return;
  const s=cur;
  fillHistory($('pos-hist-sum'),$('pos-hist-body'),b.id,entry=>goBack(entry),()=>cur===s&&s!==null);
}
/** «Torna a questa posizione»: the fields get the coordinates of the «before»; the saving is the normal one, with all its confirmations. */
function goBack(e:HistoryEntry){
  if(!cur||!e.before)return;
  clearFar();
  setVal('pos-lat','');setVal('pos-lon','');
  $<HTMLInputElement>('pos-wgs').checked=false;applyMode();
  setVal('pos-e',e.before.e.toFixed(2));setVal('pos-n',e.before.n.toFixed(2));
  setVal('pos-note',returnNote(e,histWhen));
  $('pos-msg').textContent='';previewNow();
  $<HTMLInputElement>('pos-note').focus();
}
function showMsg(m:string,focusId:string|null=null){
  $('pos-msg').textContent=m;if(focusId)$<HTMLInputElement>(focusId).focus();
}
function currentLine(b:PositionBuilding):string{
  return isLocated(b)?`Posizione attuale: ${lv95Text(b.e,b.n)} · ${sourceWords(b.position_source)}.`:'Questo edificio non ha ancora una posizione: non compare sulla mappa.';
}
/** Opens the window for one building; the focus goes back to `opener` when it closes. */
export function openPosition(buildingId:number,opener:HTMLElement|null=null){
  const b=cache?.byId.get(buildingId);if(!b||!h||!h.canWrite())return;
  cur={b,opener,picking:false,done:false,busy:false,far:null};
  $('pos-sub').textContent=`${b.name} · ${b.municipality}`;$('pos-now').textContent=currentLine(b);
  for(const id of ['pos-e','pos-n','pos-lat','pos-lon','pos-note'])setVal(id,'');
  $<HTMLInputElement>('pos-wgs').checked=false;$<HTMLInputElement>('pos-confirm').checked=false;applyMode();
  $('pos-msg').textContent='';$<HTMLButtonElement>('pos-ok').disabled=false;previewNow();
  paintShared(b);paintHistory(b);
  $<HTMLDialogElement>('pos-dialog').showModal();$<HTMLButtonElement>('pos-pick').focus();
}
async function pickOnMap(){
  const s=cur;if(!s)return;const dialog=$<HTMLDialogElement>('pos-dialog');
  s.picking=true;dialog.close();
  let point:{lon:number;lat:number}|null=null;
  try{point=await mapLink.pickPoint(pickHint(s.b.name,window.matchMedia?.('(pointer: coarse)').matches===true));}catch{point=null;}
  s.picking=false;
  if(cur!==s)return;
  dialog.showModal();
  if(point&&Number.isFinite(point.lat)&&Number.isFinite(point.lon)){
    clearFar();fillFromWgs(point.lat,point.lon);$<HTMLInputElement>('pos-wgs').checked=true;applyMode();$('pos-msg').textContent='';previewNow();
    $<HTMLInputElement>('pos-note').focus();
  }else{previewNow();showMsg('Nessun punto scelto.');$<HTMLButtonElement>('pos-pick').focus();}
}
function focusBack(s:Session){
  const sel=(k:string)=>document.querySelector<HTMLElement>(`[data-pos-open="${s.b.id}:${k}"]`);
  const target=(s.opener&&s.opener.isConnected?s.opener:null)??sel('fix')??sel('place')??document.getElementById('pos-panel')?.querySelector<HTMLElement>('button, a');
  target?.focus();
}
async function save(){
  const s=cur;if(!s||s.busy||!h)return;const pid=h.portfolio();
  if(pid===null){showMsg('Scegliere prima un portafoglio.');return;}
  const r=resolveForm();
  if(!r.ok){showMsg(r.error,fieldOf(r.field));return;}
  const problem=noteProblem(val('pos-note'));
  if(problem){showMsg(problem,'pos-note');return;}
  if(isLocated(s.b)){
    const mv=moveBetween({e:s.b.e,n:s.b.n},{e:r.e,n:r.n});
    if(needsConfirm(mv.meters)&&!$<HTMLInputElement>('pos-confirm').checked){
      showMsg(`${confirmText(mv.meters)} Spuntare la conferma per salvare.`,'pos-confirm');return;}
  }
  // a far position was refused before: without the box ticked nothing is sent again
  if(s.far&&!$<HTMLInputElement>('pos-confirm').checked){showMsg(`${s.far} Spuntare «${FAR_CHECK_LABEL}» per salvare.`,'pos-confirm');return;}
  s.busy=true;const ok=$<HTMLButtonElement>('pos-ok');ok.disabled=true;showMsg('');
  try{
    const body:Record<string,unknown>={portfolio_id:pid,building_id:s.b.id,...r.send,note:val('pos-note').trim()};
    if(s.far)body.confirm_far=true;
    await h.request('/api/fm/buildings/position',{method:'POST',body:JSON.stringify(body)});
  }catch(e){
    ok.disabled=false;s.busy=false;
    // v0.4.20: 409 with code POSITION_FAR (v0.4.21; before: the sentence ending «…controllare le coordinate e confermare.»): the window stays open and asks for the confirmation; every other error is shown as before
    if(isFarConflict((e as {status?:number}).status,errorText(e),(e as {code?:string}).code)){
      s.far=errorText(e);$<HTMLInputElement>('pos-confirm').checked=false;previewNow();
      showMsg(`${s.far} Spuntare «${FAR_CHECK_LABEL}» per salvare.`,'pos-confirm');return;
    }
    showMsg(errorText(e));return;}
  s.done=true;s.busy=false;histCache.delete(s.b.id);
  $<HTMLDialogElement>('pos-dialog').close();cur=null;
  h.notice(`Posizione di «${s.b.name}» salvata.`);
  mapLink.refresh();
  await loadPositions(pid,panelYear());repaintBlocks();
  try{await h.reload();}catch{/* the panel keeps what it has */}
  repaintBlocks();focusBack(s);
  // the map reads the new position asynchronously: try again a little later if it does not know the building yet
  if(!mapLink.flyTo(s.b.id)){
    // Retry in a chain (700 ms, then 1800 ms in total) and stop at the first flight that works.
    const again=(left:number[])=>{const ms=left[0];if(ms===undefined)return;setTimeout(()=>{if(!mapLink.flyTo(s.b.id))again(left.slice(1));},ms);};
    again([700,1100]);
  }
}

function wire(){
  const dialog=$<HTMLDialogElement>('pos-dialog');
  $('pos-cancel').addEventListener('click',()=>dialog.close());
  $('pos-pick').addEventListener('click',()=>void pickOnMap());
  $<HTMLFormElement>('pos-form').addEventListener('submit',ev=>{ev.preventDefault();void save();});
  dialog.addEventListener('close',()=>{
    const s=cur;if(!s||s.picking||dialog.open)return;
    cur=null;if(!s.done)focusBack(s);
  });
  $('pos-wgs').addEventListener('change',()=>{carryOver();applyMode();$('pos-msg').textContent='';previewNow();});
  for(const [id,first,second] of [['pos-e','pos-e','pos-n'],['pos-n','pos-e','pos-n'],['pos-lat','pos-lat','pos-lon'],['pos-lon','pos-lat','pos-lon']] as const){
    $(id).addEventListener('input',ev=>{
      clearFar();
      if((ev as InputEvent).inputType?.startsWith('insertFromPaste'))splitInto(first,second,id);
      $('pos-msg').textContent='';previewNow();});
    $(id).addEventListener('change',()=>{clearFar();splitInto(first,second,id);previewNow();});
  }
  $('pos-note').addEventListener('input',()=>{$('pos-msg').textContent='';});
  $('pos-confirm').addEventListener('change',()=>{$('pos-msg').textContent='';});
}

export function initPosition(hooks:PositionHooks){
  h=hooks;wire();
  // the building sheet draws its coordinates here (one line, no second copy of the register's)
  setPositionSlot((host,registry)=>{
    if(!cache)return false;
    const id=[...cache.byId.values()].find(b=>b.egid!==null&&b.egid===registry.egid)?.id;
    if(id===undefined)return false;
    const block=positionBlock(id,false,registry);if(!block)return false;
    host.append(block);return true;
  });
  const year=document.getElementById('year');
  year?.addEventListener('change',()=>paintPositionPanel());year?.addEventListener('input',()=>{const a=document.getElementById('pos-geojson');const pid=h?.portfolio();if(a&&pid!=null)a.setAttribute('href',`/api/fm/${pid}/map.geojson?year=${panelYear()}`);});
  // v0.4.20: the legend of the map asks for the window of a building without a position with an event (the two modules do not import each other)
  window.addEventListener('swissfm:position-open',ev=>{
    const id=Number((ev as CustomEvent).detail?.buildingId);
    if(!Number.isFinite(id))return;
    const b=cache?.byId.get(id);
    if(!b){h?.notice(NO_POSITION);return;}
    if(!h?.canWrite()){h?.notice(NO_POSITION);return;}
    openPosition(id,document.activeElement instanceof HTMLElement?document.activeElement:null);
  });
}
