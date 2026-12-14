/** v0.4.20 · The theme map: one symbol per building (shape + colour + number), legend, offline background, and the map side of mapLink.
 *  Logic that needs no DOM lives in map-theme-model.ts. main.ts only calls initMapTheme / syncMapTheme / ensureMapThemeLayers. */
import './map-theme.css';
import {mapLink,registerMap,type MapSide,type MapPadding,type MapPoint} from './map-link';
import * as M from './map-theme-model';
import {swissInt} from './ui-format';
import {splitState,showMapThen,showListView} from './split-layout';
import {clickTellsPage} from './split-model';
import type {MapTheme,MapClass,MapData,MapBuildingData} from './map-theme-model';

export type MapThemeHost={
  request:<T>(path:string,init?:RequestInit)=>Promise<T>;
  /** What the map needs to know about the page: who is in, which portfolio, the year of the map panel, the building open in the drawer. */
  context:()=>{userId:number|null;portfolio:number|null;year:number|null;selectedBuilding:number|null};
  /** What a click on a building did before v0.4.20 (open its card). */
  openBuilding:(id:number)=>void;
  /** True while another map tool (measuring) owns the clicks. */
  busy:()=>boolean;
  /** Can this person write? (a building without a position can then be placed from the legend) */
  canWrite:()=>boolean;
  /** A short message to the person (the toast of the program). */
  notice:(message:string)=>void;
};
const SRC='fm-theme',MARKS='fm-theme-marks';
export const THEME_LAYERS=['fm-theme-symbols','fm-theme-clusters'];
export const NO_POSITION='Questo edificio non ha ancora una posizione sulla mappa.';
const OFFLINE_NOTE='Sfondo non disponibile (serve Internet): gli edifici del portafoglio si vedono lo stesso.';
const STYLE_WAIT_MS=6000;

let host:MapThemeHost|null=null;
let map:any=null;
let data:MapData|null=null;
let loadState:'idle'|'loading'|'ready'|'error'='idle';
let errorText='';
let theme:MapTheme='today';
let askedYear:number|null=null;
let active:MapClass[]=[...M.CLASS_ORDER];
let pageSelect:number|null=null;
let highlightId:number|null=null;
let padding:MapPadding={top:0,right:0,bottom:0,left:0};
let currentKey:string|null=null;
const latest=M.makeLatest();
let loadAbort:AbortController|null=null;
// style lifecycle
let styleJsonLoaded=false,usingLocal=false,internalSet=false,styleTimer:number|null=null;
// legend state kept across redraws; «Dettagli» open/closed is remembered for the session (v0.4.20)
const DETAILS_KEY='swissfm.legend-details';
function readDetails():boolean{try{return sessionStorage.getItem(DETAILS_KEY)==='1';}catch{return false;}}
function writeDetails(v:boolean){try{sessionStorage.setItem(DETAILS_KEY,v?'1':'0');}catch{/* no storage: lasts until the page is closed */}}
let detailsOpen=readDetails(),listOpen=false,unlocOnly=false;
// camera: the portfolio is framed in the free part of the map (v0.4.20)
let framedPortfolio:number|null=null,framePending=false,pendingFrame=false,pointerDown=false;
// pointing at the map
let picking=false,pickFinish:((p:MapPoint|null)=>void)|null=null;

const dark=()=>document.documentElement.dataset.theme==='dark';
const box=()=>document.getElementById('fm-legend');
const wrap=()=>document.getElementById('map-wrap');
const reduceMotion=()=>window.matchMedia?.('(prefers-reduced-motion: reduce)').matches===true;

/* ---------------------------------------------------------------- symbols drawn with a canvas (no map text layers, no downloaded fonts) */
function shapePath(g:CanvasRenderingContext2D,shape:M.ClassShape,c:number){
  g.beginPath();
  if(shape==='circle')g.arc(c,c,25,0,Math.PI*2);
  else if(shape==='triangle'){g.moveTo(c,5);g.lineTo(c*2-4,c*2-8);g.lineTo(4,c*2-8);g.closePath();}
  else if(shape==='square'){const a=9,s=c*2-2*a;g.roundRect?g.roundRect(a,a,s,s,6):g.rect(a,a,s,s);}
  else{g.moveTo(c,2);g.lineTo(c*2-2,c);g.lineTo(c,c*2-2);g.lineTo(2,c);g.closePath();}
}
function drawText(g:CanvasRenderingContext2D,label:string,x:number,y:number,color:string,halo:string|null,maxWidth=40,base?:number){
  // v0.4.20 (M10): the number never wider than the shape: the type shrinks until it fits, halo included
  let size=base??(label.length>=3?17:label.length===2?21:24);
  const font=(n:number)=>`700 ${n}px system-ui,-apple-system,"Segoe UI",Roboto,Arial,sans-serif`;
  g.font=font(size);
  while(size>9&&g.measureText(label).width+(halo?4:0)>maxWidth){size-=1;g.font=font(size);}
  g.textAlign='center';g.textBaseline='middle';
  if(halo){g.lineJoin='round';g.lineWidth=4;g.strokeStyle=halo;g.strokeText(label,x,y);}
  g.fillStyle=color;g.fillText(label,x,y);
}
/** v0.4.27 (R1): the number of a symbol sits in a white capsule with dark type (15.4:1) in the free corner above the shape, never on the class colour
 *  (white on amber was 3.99:1, on grey 4.45:1). The shape and its colour are drawn exactly as before, in the same 64 px box, centred in a larger canvas. */
const BADGE_MARGIN=24;
function drawBadge(g:CanvasRenderingContext2D,label:string,canvasSize:number){
  g.font='700 20px system-ui,-apple-system,"Segoe UI",Roboto,Arial,sans-serif';
  const h=26,w=Math.max(h,Math.ceil(g.measureText(label).width)+14),x=canvasSize-2-w,y=0;
  g.save();g.beginPath();
  if(g.roundRect)g.roundRect(x,y,w,h,h/2);else g.rect(x,y,w,h);
  g.shadowColor='rgba(12,32,36,.45)';g.shadowBlur=4;g.shadowOffsetY=1;g.fillStyle='#ffffff';g.fill();
  g.shadowColor='transparent';g.lineWidth=2;g.strokeStyle='#10282c';g.stroke();g.restore();
  drawText(g,label,x+w/2,y+h/2+1,'#10282c',null,w-8,20);
}
export function drawIcon(cls:MapClass,label:string,cluster=false):ImageData|null{
  const withBadge=!cluster&&label!=='';
  const size=withBadge?64+2*BADGE_MARGIN:64,canvas=document.createElement('canvas');canvas.width=size;canvas.height=size;
  const g=canvas.getContext('2d',{willReadFrequently:true});if(!g)return null;
  const {color,shape}=M.CLASS_STYLE[cls],c=32;
  g.lineJoin='round';
  if(cluster){
    // several buildings close together: white disc, thick ring in the colour of the most urgent class, the number of buildings inside
    g.beginPath();g.arc(c,c,27,0,Math.PI*2);g.shadowColor='rgba(12,32,36,.5)';g.shadowBlur=5;g.shadowOffsetY=1;
    g.fillStyle='#ffffff';g.fill();g.shadowColor='transparent';g.lineWidth=7;g.strokeStyle=color;g.stroke();
    drawText(g,label,c,c+1,'#10282c',null,38);
    return g.getImageData(0,0,size,size);
  }
  if(withBadge)g.translate(BADGE_MARGIN,BADGE_MARGIN);
  shapePath(g,shape,c);
  g.shadowColor='rgba(12,32,36,.5)';g.shadowBlur=5;g.shadowOffsetY=1;
  g.fillStyle=color;g.fill();g.shadowColor='transparent';g.lineWidth=4;g.strokeStyle='#ffffff';g.stroke();
  if(withBadge){g.setTransform(1,0,0,1,0,0);drawBadge(g,label,size);}
  return g.getImageData(0,0,size,size);
}
/** Images are made when MapLibre asks for them, so any class/number pair works and a new style never loses them. */
function onImageMissing(e:{id:string}){
  const m=/^(fmt|fmc)-(CRIT|WARN|OK|NONE)-(.+)$/.exec(e.id);if(!m||!map||map.hasImage(e.id))return;
  const image=drawIcon(m[2] as MapClass,m[3]==='x'?'':m[3],m[1]==='fmc');
  if(image)map.addImage(e.id,image,{pixelRatio:2});
}

/* ---------------------------------------------------------------- layers */
const emptyFc=()=>({type:'FeatureCollection' as const,features:[] as unknown[]});
const ringColors=()=>dark()?{select:'#ffffff',selectFill:'rgba(0,0,0,.35)',hi:'#4dd0e1'}:{select:'#10383c',selectFill:'rgba(255,255,255,.55)',hi:'#00838f'};
export function ensureMapThemeLayers(m:any){
  if(!m)return;
  if(!m.getSource(SRC))m.addSource(SRC,{type:'geojson',data:emptyFc(),cluster:true,clusterRadius:34,clusterMaxZoom:13,
    clusterProperties:{maxrank:['max',['get','rank']]}});
  if(!m.getSource(MARKS))m.addSource(MARKS,{type:'geojson',data:emptyFc()});
  const c=ringColors();
  if(!m.getLayer('fm-theme-select'))m.addLayer({id:'fm-theme-select',type:'circle',source:MARKS,filter:['==',['get','kind'],'select'],
    paint:{'circle-radius':24,'circle-color':c.selectFill,'circle-stroke-color':c.select,'circle-stroke-width':5}});
  if(!m.getLayer('fm-theme-highlight'))m.addLayer({id:'fm-theme-highlight',type:'circle',source:MARKS,filter:['==',['get','kind'],'highlight'],
    paint:{'circle-radius':29,'circle-color':'rgba(255,255,255,0)','circle-stroke-color':c.hi,'circle-stroke-width':2.5}});
  if(!m.getLayer('fm-theme-clusters'))m.addLayer({id:'fm-theme-clusters',type:'symbol',source:SRC,filter:['has','point_count'],
    layout:{'icon-image':['concat','fmc-',['match',['get','maxrank'],3,'CRIT',2,'WARN',1,'OK','NONE'],'-',
      ['case',['>',['get','point_count'],99],'99+',['to-string',['get','point_count']]]],
      'icon-allow-overlap':true,'icon-ignore-placement':true,'icon-size':1.05,'symbol-sort-key':['get','maxrank']}});
  if(!m.getLayer('fm-theme-symbols'))m.addLayer({id:'fm-theme-symbols',type:'symbol',source:SRC,filter:['!',['has','point_count']],
    layout:{'icon-image':['get','icon'],'icon-allow-overlap':true,'icon-ignore-placement':true,
      'icon-size':['interpolate',['linear'],['zoom'],8,0.8,12,1,17,1.2],'symbol-sort-key':['get','rank']}});
  applyData();
}
function markFeatures(){
  const point=(id:number|null,kind:string)=>{
    const b=id===null?undefined:data?.buildings.find(x=>x.id===id);
    return b&&b.located&&b.lon!==null&&b.lat!==null?[{type:'Feature',properties:{kind,id:b.id},geometry:{type:'Point',coordinates:[b.lon,b.lat]}}]:[];
  };
  return {type:'FeatureCollection',features:[...point(shownSelection(),'select'),...point(highlightId,'highlight')]};
}
const shownSelection=()=>pageSelect??host?.context().selectedBuilding??null;
/** The images of the symbols about to be drawn exist before the source gets its data (the missing-image event stays as a fallback, e.g. for groups). */
function preloadIcons(fc:ReturnType<typeof M.themeFeatures>){
  for(const f of fc.features){
    const id=f.properties.icon;if(map.hasImage(id))continue;
    const image=drawIcon(f.properties.cls,f.properties.label);if(image)map.addImage(id,image,{pixelRatio:2});
  }
  // groups of close buildings: every class and every number a group can show (2 .. number of buildings, then "99+")
  const most=Math.min(fc.features.length,99);
  for(const cls of M.CLASS_ORDER)for(let n=2;n<=Math.max(most,2)+(fc.features.length>99?1:0);n++){
    const id=M.clusterIconName(cls,n>99?100:n);if(map.hasImage(id))continue;
    const image=drawIcon(cls,n>99?'99+':String(n),true);if(image)map.addImage(id,image,{pixelRatio:2});
  }
}
function applyData(){
  if(!map)return;
  const src=map.getSource?.(SRC);
  if(src){const fc=M.themeFeatures(data,theme,active);try{preloadIcons(fc);}catch{/* style being replaced: the fallback event draws them */}src.setData(fc);}
  map.getSource?.(MARKS)?.setData(markFeatures());
  renderLegend();
  viewChangedSoon();   // v0.4.20 (M9): the classes shown or the theme changed: the set of buildings in view may have changed with them
}
function applyMarks(){
  map?.getSource?.(MARKS)?.setData(markFeatures());
}
function recolorRings(){
  if(!map)return;const c=ringColors();
  try{
    if(map.getLayer('fm-theme-select')){map.setPaintProperty('fm-theme-select','circle-stroke-color',c.select);map.setPaintProperty('fm-theme-select','circle-color',c.selectFill);}
    if(map.getLayer('fm-theme-highlight'))map.setPaintProperty('fm-theme-highlight','circle-stroke-color',c.hi);
    if(usingLocal&&map.getLayer('sfondo'))map.setPaintProperty('sfondo','background-color',localBackground());
  }catch{/* style being replaced */}
}

/* ---------------------------------------------------------------- data */
const year=()=>M.effectiveYear(askedYear,host?.context().year??null);
function wantedKey():string|null{
  const c=host?.context();if(!c||c.userId===null||c.portfolio===null)return null;
  return `${c.userId}|${c.portfolio}|${year()}`;
}
/** Called by main.ts every time the page state may have changed: reads the figures again only if user, portfolio or year changed. */
export function syncMapTheme(){
  if(!host)return;
  const key=wantedKey();
  if(key!==currentKey){
    currentKey=key;latest.invalidate();loadAbort?.abort();
    data=null;errorText='';
    if(key===null){loadState='idle';pageSelect=null;highlightId=null;framedPortfolio=null;}
    else void load(false);
  }
  applyData();
}
async function load(keepOld:boolean){
  const c=host?.context();if(!host||!c||c.userId===null||c.portfolio===null)return;
  const key=wantedKey(),pid=c.portfolio,y=year(),token=latest.begin();
  loadAbort?.abort();const ctl=new AbortController();loadAbort=ctl;
  if(!keepOld)data=null;
  loadState='loading';renderLegend();
  try{
    const raw=await host.request<unknown>(M.dataPath(pid,y),{signal:ctl.signal});
    if(!latest.isCurrent(token)||key!==currentKey)return;           // a slower answer of an earlier portfolio/year never draws
    const parsed=M.parseMapData(raw);
    if(!parsed)throw new Error('la risposta del programma non è utilizzabile');
    data=parsed;loadState='ready';errorText='';
    if(framePending||framedPortfolio!==pid){framePending=false;framedPortfolio=pid;pendingFrame=true;}
  }catch(e){
    if((e as Error).name==='AbortError'||!latest.isCurrent(token)||key!==currentKey)return;
    if(!keepOld)data=null;
    loadState='error';errorText=String((e as Error).message||e).replace(/^Error:\s*/,'').replace(/\.$/,'');
  }
  applyData();
  if(pendingFrame){pendingFrame=false;window.requestAnimationFrame(()=>frameNow());}
  mapLink.viewChanged();   // the set of buildings in view may have changed with the new figures
}
function reload(){ if(host&&currentKey!==null)void load(true); }

/* ---------------------------------------------------------------- legend */
const SVG='http://www.w3.org/2000/svg';
export function classGlyph(cls:MapClass,size=18):SVGSVGElement{
  const svg=document.createElementNS(SVG,'svg');svg.setAttribute('viewBox','0 0 20 20');svg.setAttribute('width',String(size));svg.setAttribute('height',String(size));
  svg.setAttribute('aria-hidden','true');svg.setAttribute('focusable','false');
  const {color,shape}=M.CLASS_STYLE[cls];
  const node=document.createElementNS(SVG,shape==='circle'?'circle':shape==='square'?'rect':'path');
  if(shape==='circle'){node.setAttribute('cx','10');node.setAttribute('cy','10');node.setAttribute('r','7.5');}
  else if(shape==='square'){node.setAttribute('x','3');node.setAttribute('y','3');node.setAttribute('width','14');node.setAttribute('height','14');node.setAttribute('rx','2');}
  else node.setAttribute('d',shape==='triangle'?'M10 2.5 18 17H2Z':'M10 1.5 18.5 10 10 18.5 1.5 10Z');
  node.setAttribute('fill',color);node.setAttribute('stroke','#ffffff');node.setAttribute('stroke-width','1.5');node.setAttribute('stroke-linejoin','round');
  svg.append(node);return svg;
}
const el=<K extends keyof HTMLElementTagNameMap>(tag:K,cls?:string,text?:string)=>{
  const n=document.createElement(tag);if(cls)n.className=cls;if(text!==undefined)n.textContent=text;return n;
};
function renderLegend(){
  const root=box();if(!root)return;
  const show=host!==null&&currentKey!==null;
  root.hidden=!show;
  if(!show){root.replaceChildren();return;}
  const keep=(document.activeElement as HTMLElement|null);
  const focusKey=keep&&root.contains(keep)?keep.dataset.fmlKey??null:null;
  const scroll=root.querySelector<HTMLElement>('.fml-scroll')?.scrollTop??0;
  root.classList.add('fml');root.dataset.state=loadState;root.setAttribute('aria-label','Legenda della mappa');
  root.toggleAttribute('data-open',detailsOpen&&data!==null);
  const info=M.themeInfo(data,theme);
  // The compact row: theme, the four classes as shape + number, «Dettagli». It stays at the bottom; the details open above it.
  const head=el('div','fml-head');
  const body=el('div','fml-body');body.id='fml-body';body.hidden=!(detailsOpen&&data!==null);
  if(loadState==='loading'&&!data)head.append(Object.assign(el('p','fml-msg','Carico i temi della mappa…'),{role:'status'}));
  else if(loadState==='error'&&!data){
    const p=el('p','fml-msg fml-err',`Temi non disponibili: ${errorText||'il programma non risponde'}.`);p.setAttribute('role','status');
    const retry=el('button','fml-btn','Riprova');retry.type='button';retry.dataset.fmlKey='retry';retry.addEventListener('click',()=>{void load(false);});
    head.append(p,retry);
  }else if(data){
    head.append(themePicker(),chips(info),moreButton());
    const scrollBox=el('div','fml-scroll');
    scrollBox.append(classList(info),...infoLines(),actions(),buildingList(info));
    body.append(scrollBox);
    if(usingLocal)body.append(Object.assign(el('p','fml-offline',OFFLINE_NOTE),{role:'note'}));
  }
  // v0.4.20 (M10): without Internet the compact legend says it too (a short line above the row; the details have the full sentence)
  if(usingLocal&&data&&!(detailsOpen)){
    const line=Object.assign(el('p','fml-offline-line','Sfondo non disponibile'),{role:'note'});line.title=OFFLINE_NOTE;
    root.replaceChildren(head,body,line);
  }else root.replaceChildren(head,body);
  const sc=root.querySelector<HTMLElement>('.fml-scroll');if(sc)sc.scrollTop=scroll;
  head.scrollLeft=0;   // v0.4.20 (M10): the one-row legend of a narrow phone starts at its left end
  if(focusKey){const again=root.querySelector<HTMLElement>(`[data-fml-key="${focusKey}"]`);again?.focus({preventScroll:true});}
  placeLegend();
}
function themePicker(){
  const select=el('select','fml-select');select.dataset.fmlKey='theme';select.setAttribute('aria-label','Tema della mappa');select.title='Tema della mappa';
  for(const t of data?.themes??[]){const o=new Option(t.label,t.key);o.selected=t.key===theme;select.add(o);}
  select.addEventListener('change',()=>{const t=select.value as MapTheme;if(!M.THEME_KEYS.includes(t))return;chooseTheme(t,true);});
  return select;
}
/** Shape + number of each class; each one still shows or hides its class. The accessible name is the whole sentence. */
function chips(info:M.ThemeInfo){
  const counts=M.classCounts(data,theme);
  const row=el('div','fml-chips');row.setAttribute('role','group');row.setAttribute('aria-label',`Classi del tema ${info.label}`);
  for(const cls of M.legendClasses(data,theme)){
    const on=active.includes(cls);
    const b=el('button','fml-chip');b.type='button';b.dataset.fmlKey=`chip-${cls}`;b.dataset.cls=cls;b.setAttribute('aria-pressed',String(on));
    b.setAttribute('aria-label',M.chipName(info.legend[cls],counts[cls]));
    b.title=`${on?'Nascondi':'Mostra'} «${info.legend[cls]}»`;
    b.append(classGlyph(cls,16),el('strong','fml-count',swissInt(counts[cls])));
    b.addEventListener('click',()=>{active=M.toggleClass(active,cls);applyData();});
    row.append(b);
  }
  return row;
}
function moreButton(){
  const b=el('button','fml-more');b.type='button';b.dataset.fmlKey='more';b.id='fml-more';
  b.setAttribute('aria-expanded',String(detailsOpen));b.setAttribute('aria-controls','fml-body');
  b.title=detailsOpen?'Chiudi i dettagli della legenda':'Apri i dettagli della legenda';
  const chev=el('span','fml-chev');chev.setAttribute('aria-hidden','true');
  b.append(el('span','','Dettagli'),chev);
  b.addEventListener('click',()=>{detailsOpen=!detailsOpen;writeDetails(detailsOpen);renderLegend();if(detailsOpen)window.requestAnimationFrame(clearOfLegend);});
  return b;
}
function classList(info:M.ThemeInfo){
  const counts=M.classCounts(data,theme);
  const ul=el('div','fml-classes');ul.setAttribute('role','group');ul.setAttribute('aria-label',`Che cosa significano le classi del tema ${info.label}`);
  for(const cls of M.legendClasses(data,theme)){
    const on=active.includes(cls);
    const b=el('button','fml-class');b.type='button';b.dataset.fmlKey=`class-${cls}`;b.dataset.cls=cls;b.setAttribute('aria-pressed',String(on));
    b.title=on?`Nascondi «${info.legend[cls]}»`:`Mostra «${info.legend[cls]}»`;
    const label=el('span','fml-class-label',info.legend[cls]),n=el('strong','fml-count',swissInt(counts[cls]));
    b.append(classGlyph(cls),label,n);
    b.addEventListener('click',()=>{active=M.toggleClass(active,cls);applyData();});
    ul.append(b);
  }
  return ul;
}
function infoLines():HTMLElement[]{
  const out:HTMLElement[]=[];
  const missing=data?.unlocated.length??0;
  if(missing){
    // «Senza posizione: n» opens the list on those rows (and again shows all of them)
    const b=el('button','fml-unloc',`Senza posizione: ${swissInt(missing)}`);b.type='button';b.dataset.fmlKey='unloc';b.id='fml-unloc';
    b.setAttribute('aria-pressed',String(unlocOnly));
    b.title=unlocOnly?'Mostra di nuovo tutti gli edifici nell’elenco':'Mostra nell’elenco gli edifici senza posizione';
    b.addEventListener('click',()=>{unlocOnly=!unlocOnly;if(unlocOnly)listOpen=true;renderLegend();
      if(unlocOnly)box()?.querySelector<HTMLElement>('.fml-row')?.focus({preventScroll:false});});
    out.push(b);
  }
  const located=data?.buildings.filter(b=>b.located).length??0;
  if(located>1)out.push(el('p','fml-note','Un cerchio bianco con un anello e un numero raggruppa edifici vicini: ingrandisci la mappa per separarli.'));
  return out;
}
function actions(){
  const row=el('div','fml-actions');
  const all=el('button','fml-btn','Tutti gli edifici');all.type='button';all.dataset.fmlKey='all';
  all.disabled=M.boundsOf(data)===null;all.addEventListener('click',()=>showAll());
  const a=el('a','fml-btn fml-link','Scarica per QGIS (GeoJSON)');
  const c=host?.context();
  if(c?.portfolio!=null){a.href=M.geojsonPath(c.portfolio,data?.year??year());a.setAttribute('download','');}
  a.dataset.fmlKey='geojson';
  row.append(all,a);return row;
}
function buildingList(info:M.ThemeInfo){
  const rows=unlocOnly?M.unlocatedRows(data,theme):M.listOrder(data,theme,active);
  const d=el('details','fml-list');d.open=listOpen;
  const total=data?.buildings.length??0;
  const sum=el('summary','',unlocOnly?`Edifici senza posizione (${swissInt(rows.length)})`:`Edifici (${swissInt(total)})`);sum.dataset.fmlKey='list';d.append(sum);
  d.addEventListener('toggle',()=>{listOpen=d.open;});
  if(unlocOnly){
    const all=el('button','fml-btn fml-small','Mostra tutti gli edifici nell’elenco');all.type='button';all.dataset.fmlKey='unloc-off';
    all.addEventListener('click',()=>{unlocOnly=false;renderLegend();});d.append(all);
  }
  const ul=el('ul','fml-rows');
  const write=host?.canWrite()??false;
  for(const b of rows){
    const f=M.figureOf(b,theme);
    const li=el('li'),btn=el('button','fml-row');btn.type='button';btn.dataset.fmlKey=`row-${b.id}`;btn.dataset.building=String(b.id);btn.dataset.cls=f.cls;
    const text=el('span','fml-row-text');text.append(el('strong','',b.name),el('span','',M.rowText(b,theme,info.legend)));
    if(!b.located)text.append(el('span','fml-row-act',write?'Indica la posizione':'Questo edificio non ha ancora una posizione sulla mappa.'));
    btn.append(classGlyph(f.cls),text);
    btn.setAttribute('aria-label',`${b.name}: ${M.rowText(b,theme,info.legend)}${b.located?'':write?'. Indica la posizione':''}`);
    if(!b.located)btn.dataset.unlocated='1';
    btn.addEventListener('click',()=>b.located?pickBuilding(b.id):pickUnlocated(b.id));
    li.append(btn);ul.append(li);
  }
  if(!rows.length)ul.append(el('li','fml-msg',unlocOnly?'Tutti gli edifici hanno una posizione.':'Nessun edificio con le classi scelte.'));
  d.append(ul);return d;
}
/** A building without a position cannot be shown: whoever can write gets the window «Posizione dell'edificio» (position-ui.ts listens to this event,
 *  the two modules do not import each other); whoever can only read is told why nothing moves. */
function pickUnlocated(id:number){
  if(host?.busy()||picking)return;
  if(host?.canWrite())window.dispatchEvent(new CustomEvent('swissfm:position-open',{detail:{buildingId:id}}));
  else host?.notice(NO_POSITION);
}

/* ---------------------------------------------------------------- what a click on a building does */
/** Same for a click on a symbol and for a row of the list: with the workspace beside the map the page is told, otherwise today's card opens. */
function pickBuilding(id:number){
  if(host?.busy()||picking)return;
  // v0.4.23: the layout answers (split-layout.ts), the workspace element is not read from here
  if(clickTellsPage(splitState()))mapLink.buildingPicked(id);else host?.openBuilding(id);
}
function chooseTheme(t:MapTheme,fromLegend:boolean){
  theme=t;
  if(!fromLegend)active=[...M.CLASS_ORDER];
  const key=wantedKey();if(key!==currentKey)syncMapTheme();else applyData();
  if(fromLegend)mapLink.themeChosen(t);
}

/* ---------------------------------------------------------------- camera */
/** v0.4.27: the one duration of every camera move made on a user gesture (0 with prefers-reduced-motion). */
export const CAMERA_MS=350;
const ease=()=>reduceMotion()?0:CAMERA_MS;
/** Margins from the panels (setPadding) plus what floats over the map: the toolbar on top, the left panel when it is really visible, and the compact
 *  legend at the bottom (its row never moves: the details open above it). A building never lands under any of them. */
function freePadding():MapPadding{
  const p={...padding},l=box(),c=map?.getContainer?.();
  if(!c)return p;
  const cr=c.getBoundingClientRect();
  let barBottom=0;document.querySelectorAll('#toolbar .sh-group').forEach(g=>{const b=g.getBoundingClientRect();if(b.height>0)barBottom=Math.max(barBottom,b.bottom);});
  if(barBottom>cr.top)p.top=Math.max(p.top,Math.round(barBottom-cr.top+8));
  const side=document.getElementById('sidebar');
  if(side&&getComputedStyle(side).display!=='none'&&cr.width>760){const r=side.getBoundingClientRect();if(r.width>0)p.left=Math.max(p.left,Math.round(r.right-cr.left+12));}
  if(l&&!l.hidden){
    const open=l.hasAttribute('data-open'),r=(open?l:l.querySelector<HTMLElement>('.fml-head')??l).getBoundingClientRect();
    if(r.height>0){
      // the details open: they are a real block over the corner, so the buildings keep to the side of it (wide map) or above it (narrow map);
      // the compact row alone only asks for the strip under it
      if(open&&cr.width>760)p.left=Math.max(p.left,Math.round(r.right-cr.left+12));
      else p.bottom=Math.max(p.bottom,Math.min(Math.round(cr.bottom-r.top+8),Math.round(cr.height*(open?0.6:0.3))+p.bottom));
    }
  }
  return p;
}
/** v0.4.20 (M10): the free part of the map, for the camera moves that are not made here (search, REA rows, coordinates): they must land in it from the first time. */
export const mapFreePadding=():MapPadding=>freePadding();
function showAll(ms:number=ease()){
  const r=M.boundsOf(data);if(!map||!r)return;
  const p=freePadding();
  map.fitBounds([[r.west,r.south],[r.east,r.north]],{padding:{top:p.top+36,right:p.right+60,bottom:Math.max(p.bottom,70)+36,left:p.left+60},maxZoom:16,duration:ms,essential:true});
}
/** v0.4.20 · The portfolio is framed in the free part of the map: all its buildings, or the one the page is filtered on.
 *  Called when the workspace opens beside the map, when its width changes, when the portfolio changes and when the program starts.
 *  Never while a finger or the mouse is moving the map. */
/** v0.4.27: framing caused by the layout (panel opens, width changes, legend, portfolio) snaps without a flight; only a gesture animates. */
function frameNow(animate=false){
  if(!map||!data||pointerDown)return false;
  const ms=animate&&!reduceMotion()?CAMERA_MS:0;
  const sel=shownSelection();
  if(sel!==null&&data.buildings.some(b=>b.id===sel&&b.located)){flyToBuilding(sel,ms);return true;}
  if(M.boundsOf(data)===null)return false;
  const ids=data.buildings.filter(b=>b.located);
  if(ids.length===1&&ids[0]!.lon!==null&&ids[0]!.lat!==null){const p=freePadding();map.flyTo({center:[ids[0]!.lon,ids[0]!.lat],zoom:16,padding:p,duration:ms,essential:true});return true;}
  showAll(ms);return true;
}
/** v0.4.20 (M9) · The details of the legend opened over the map: if a symbol that is drawn ends up under it (and can no longer be clicked),
 *  the map frames the buildings again in the part that is left free (the same framing as when the workspace opens). */
function clearOfLegend(){
  const l=box(),c=map?.getContainer?.();
  if(!l||l.hidden||!c||!data||!l.hasAttribute('data-open'))return;
  const lr=l.getBoundingClientRect(),cr=c.getBoundingClientRect();
  const under=data.buildings.some(b=>{
    if(!b.located||b.lon===null||b.lat===null||!active.includes(M.figureOf(b,theme).cls))return false;
    const pt=map.project([b.lon,b.lat]),x=cr.left+pt.x,y=cr.top+pt.y;
    return x>=lr.left-14&&x<=lr.right+14&&y>=lr.top-14&&y<=lr.bottom+14;
  });
  if(under)frameNow();
}
/** A new portfolio, or one that gained a building: the next figures that arrive frame the buildings. */
export function reframeMap(){framePending=true;if(data&&host&&currentKey!==null)reload();}
function flyToBuilding(id:number,ms:number=ease()):boolean{
  const b=data?.buildings.find(x=>x.id===id);
  if(!map||!b||!b.located||b.lon===null||b.lat===null)return false;
  map.flyTo({center:[b.lon,b.lat],zoom:Math.max(map.getZoom(),15),padding:freePadding(),duration:ms,essential:true});
  return true;
}
function visibleBuildingIds():number[]|null{
  if(!map||!styleJsonLoaded||!data||currentKey===null)return null;
  const c=map.getContainer?.();if(!c)return null;
  const px=M.freePixels(c.clientWidth,c.clientHeight,padding);if(!px)return [];
  const nw=map.unproject([px.x0,px.y0]),se=map.unproject([px.x1,px.y1]);
  return M.drawnIdsInRect(data,M.freeRect(nw,se),theme,active);   // v0.4.20 (M9): only what is drawn (a class hidden in the legend is not on the map)
}
function setPad(p:MapPadding){
  padding=M.cleanPadding(p);
  const w=wrap();if(w){
    w.style.setProperty('--fml-pad-top',`${padding.top}px`);w.style.setProperty('--fml-pad-right',`${padding.right}px`);
    w.style.setProperty('--fml-pad-bottom',`${padding.bottom}px`);w.style.setProperty('--fml-pad-left',`${padding.left}px`);
    if(padding.top||padding.right||padding.bottom||padding.left)w.setAttribute('data-fml-pad','');else w.removeAttribute('data-fml-pad');
  }
  viewChangedSoon();placeSoon();
}
const viewChangedSoon=M.makeThrottle(()=>mapLink.viewChanged(),150,()=>performance.now(),(f,ms)=>window.setTimeout(f,ms));

/* ---------------------------------------------------------------- pointing at a point of the map */
/** v0.4.20 · While the person points at the map it is all there and can be touched: the left panel and the building sheet step aside (body.fml-picking),
 *  and on a narrow window with the workspace open the map part is shown (showMapThen of split-layout.ts). Everything comes back at the end. */
function pickPoint(hint:string):Promise<MapPoint|null>{
  if(!map)return Promise.resolve(null);
  pickFinish?.(null);
  return new Promise(resolve=>{
    let switchedView=false;
    document.body.classList.add('fml-picking');
    const strip=el('div','fml-pick');strip.setAttribute('role','status');
    const text=el('span','fml-pick-text',hint),cancel=el('button','fml-btn','Annulla');cancel.type='button';cancel.id='fml-pick-cancel';
    strip.append(text,cancel);wrap()?.append(strip);
    const canvas=map.getCanvas();canvas.style.cursor='crosshair';picking=true;
    const onClick=(e:any)=>finish({lon:e.lngLat.lng,lat:e.lngLat.lat});
    const onKey=(ev:KeyboardEvent)=>{if(ev.key==='Escape'){ev.preventDefault();ev.stopPropagation();finish(null);}};
    function finish(p:MapPoint|null){
      map.off('click',onClick);document.removeEventListener('keydown',onKey,true);
      strip.remove();canvas.style.cursor='';pickFinish=null;
      document.body.classList.remove('fml-picking');
      if(switchedView)showListView();
      // the same click still reaches the other map handlers: they must keep seeing "picking" until it is over
      window.setTimeout(()=>{picking=false;},0);
      resolve(p);
    }
    cancel.addEventListener('click',()=>finish(null));
    map.on('click',onClick);document.addEventListener('keydown',onKey,true);pickFinish=finish;
    // v0.4.23: after picking/pickFinish are set (a second pickPoint, Esc or a click must see them); true = the phone went to the map view and goes back at the end
    switchedView=showMapThen(()=>{});
    window.requestAnimationFrame(()=>cancel.focus({preventScroll:true}));
  });
}
export const isPickingPoint=()=>picking;

/* ---------------------------------------------------------------- where the legend sits */
/** The legend is in the bottom left corner of the free part, above whatever else is there (scale, centre, number of buildings of the register):
 *  it is lifted just over the highest of those that its width would cover. The left panel, when really visible, is beside it (never under it). */
function placeLegend(){
  const l=box(),w=wrap();if(!l||!w||l.hidden)return;
  const wr=w.getBoundingClientRect();if(wr.width===0)return;
  const side=document.getElementById('sidebar');
  const sideOn=!!side&&getComputedStyle(side).display!=='none'&&wr.width>760;
  // v0.4.20 (M8): when the compact row does not fit on one line (narrow map, details open) it takes two ordered rows:
  // theme + «Dettagli» above, the class signs below. Measured with the single row first, so a wider map goes back to one row.
  l.removeAttribute('data-stacked');
  {
    const sel=l.querySelector<HTMLElement>('.fml-select'),more=l.querySelector<HTMLElement>('.fml-more'),chips=l.querySelector<HTMLElement>('.fml-chips');
    if(sel&&more&&chips&&(more.offsetTop>sel.offsetTop+4||chips.offsetTop>sel.offsetTop+4))l.setAttribute('data-stacked','');
  }
  l.style.setProperty('--fml-side',sideOn?`${Math.max(0,Math.round(side!.getBoundingClientRect().right-wr.left))}px`:'0px');
  l.style.removeProperty('--fml-lift');
  const lr=l.getBoundingClientRect();
  let top=wr.bottom;
  for(const sel of ['#map-population','#map-selection','#map-readout','.maplibregl-ctrl-bottom-left','#map-fallback']){
    document.querySelectorAll<HTMLElement>(sel).forEach(n=>{
      const r=n.getBoundingClientRect();
      if(r.width===0||r.height===0||getComputedStyle(n).visibility==='hidden')return;
      if(r.right<=lr.left||r.left>=lr.right)return;   // not under the legend
      if(r.top<top&&r.bottom>wr.bottom-260)top=r.top;
    });
  }
  const padBottom=Number.parseFloat(w.style.getPropertyValue('--fml-pad-bottom'))||0;
  const lift=Math.max(12+padBottom,Math.round(wr.bottom-top+8));
  l.style.setProperty('--fml-lift',`${lift}px`);
}
const placeSoon=M.makeThrottle(placeLegend,120,()=>performance.now(),(f,ms)=>window.setTimeout(f,ms));

/* ---------------------------------------------------------------- hover label */
let tip:HTMLElement|null=null;
function showTip(html:{title:string;line:string;cls?:MapClass},x:number,y:number){
  const w=wrap();if(!w)return;
  if(!tip){tip=el('div','fml-tip');tip.setAttribute('role','status');w.append(tip);}
  tip.replaceChildren(el('strong','',html.title),el('span','',html.line));
  tip.dataset.cls=html.cls??'';tip.hidden=false;
  // v0.4.20 (M9): always inside the free part of the map (not under the search bar, the panel or the legend), above the symbol or else beside/below it
  const c=map?.getContainer?.() as HTMLElement|undefined,cr=c?.getBoundingClientRect(),wr=w.getBoundingClientRect(),p=freePadding();
  const dx=cr?cr.left-wr.left:0,dy=cr?cr.top-wr.top:0,cw=c?.clientWidth??w.clientWidth,ch=c?.clientHeight??w.clientHeight;
  tip.style.left='0px';tip.style.top='0px';
  const tr=tip.getBoundingClientRect();
  const spot=M.placeTip({x:x+dx,y:y+dy},{w:tr.width,h:tr.height},{left:dx+p.left,top:dy+p.top,right:dx+cw-p.right,bottom:dy+ch-p.bottom});
  tip.style.left=`${Math.round(spot.left)}px`;tip.style.top=`${Math.round(spot.top)}px`;tip.dataset.side=spot.side;
}
const hideTip=()=>{if(tip)tip.hidden=true;};
function installMapEvents(){
  map.on('styleimagemissing',onImageMissing);
  map.on('mousemove','fm-theme-symbols',(e:any)=>{
    if(host?.busy()||picking)return;
    const p=e.features?.[0]?.properties;if(!p)return;
    map.getCanvas().style.cursor='pointer';
    const info=M.themeInfo(data,theme);
    showTip({title:String(p.name),line:String(p.text||info.legend[p.cls as MapClass]),cls:p.cls},e.point.x,e.point.y);
  });
  map.on('mousemove','fm-theme-clusters',(e:any)=>{
    if(host?.busy()||picking)return;
    const p=e.features?.[0]?.properties;if(!p)return;
    map.getCanvas().style.cursor='pointer';
    const worst=M.classFromRank(Number(p.maxrank));
    showTip({title:`${swissInt(Number(p.point_count))} edifici vicini`,line:`Il più urgente: ${M.themeInfo(data,theme).legend[worst]}. Clic per ingrandire.`,cls:worst},e.point.x,e.point.y);
  });
  for(const id of THEME_LAYERS)map.on('mouseleave',id,()=>{if(!picking)map.getCanvas().style.cursor='';hideTip();});
  map.on('movestart',hideTip);
  map.on('click','fm-theme-symbols',(e:any)=>{
    const id=Number(e.features?.[0]?.properties?.id);if(Number.isFinite(id))pickBuilding(id);
  });
  map.on('click','fm-theme-clusters',(e:any)=>{
    if(host?.busy()||picking)return;
    const f=e.features?.[0];if(!f)return;
    const src=map.getSource(SRC);
    Promise.resolve(src.getClusterExpansionZoom(f.properties.cluster_id)).then((z:number)=>{
      map.easeTo({center:f.geometry.coordinates,zoom:Math.min(z+0.2,18),duration:ease(),essential:true});
    }).catch(()=>{map.easeTo({center:f.geometry.coordinates,zoom:Math.min(map.getZoom()+2,18),duration:ease()});});
  });
  map.on('moveend',viewChangedSoon);
  map.on('resize',viewChangedSoon);
  map.on('idle',viewChangedSoon);   // v0.4.20 (M9): the map settled (after a fly, a zoom, new figures): the pages hear it once more
}

/* ---------------------------------------------------------------- background that needs no Internet */
const localBackground=()=>dark()?'#1b2c30':'#e7edee';
const localStyle=()=>({version:8 as const,sources:{},layers:[{id:'sfondo',type:'background',paint:{'background-color':localBackground()}}]});
function clearStyleTimer(){if(styleTimer!==null){clearTimeout(styleTimer);styleTimer=null;}}
function armStyleTimer(){clearStyleTimer();styleTimer=window.setTimeout(()=>{if(!styleJsonLoaded)goLocal();},STYLE_WAIT_MS);}
/** The swisstopo style did not arrive (6 seconds or an error before the first load): a plain background; the portfolio layers are added on top as usual. */
function goLocal(){
  if(!map||usingLocal&&styleJsonLoaded)return;
  clearStyleTimer();usingLocal=true;styleJsonLoaded=false;
  internalSet=true;
  try{rawSetStyle(localStyle(),{diff:false});}catch{/* map being removed */}
  finally{internalSet=false;}
  renderLegend();
}
let rawSetStyle:(s:unknown,o?:unknown)=>unknown=()=>undefined;
function installStyleWatch(){
  rawSetStyle=map.setStyle.bind(map);
  map.setStyle=(s:unknown,o?:unknown)=>{ // a basemap chosen by the person: try the Internet again
    if(!internalSet){usingLocal=false;styleJsonLoaded=false;armStyleTimer();renderLegend();}
    return rawSetStyle(s,o);
  };
  map.on('style.load',()=>{styleJsonLoaded=true;clearStyleTimer();renderLegend();});
  map.on('error',()=>{if(!styleJsonLoaded&&!usingLocal)goLocal();});
  armStyleTimer();
}

/* ---------------------------------------------------------------- map side of mapLink */
const side:MapSide={
  setTheme(t,y){
    if(!M.THEME_KEYS.includes(t))return;
    const asked=y!==null&&Number.isInteger(y)?y:null;
    // v0.4.28: a change of page that asks for what is already shown (same theme, same year, nothing hidden in the legend) draws nothing again
    const unchanged=t===theme&&asked===askedYear&&active.length===M.CLASS_ORDER.length&&currentKey!==null&&wantedKey()===currentKey;
    askedYear=asked;
    if(unchanged)return;
    chooseTheme(t,false);
  },
  highlight(id){highlightId=id;applyMarks();},
  select(id){pageSelect=id;applyMarks();},
  flyTo:flyToBuilding,
  visibleIds:visibleBuildingIds,
  usable:()=>!!(map&&styleJsonLoaded&&data&&currentKey!==null&&map.getContainer?.()),
  refresh:reload,
  setPadding:setPad,
  pickPoint,
};
export function initMapTheme(h:MapThemeHost,m:any){
  host=h;map=m;
  installStyleWatch();installMapEvents();
  registerMap(side);
  // the portfolio is framed again when the layout asks (workspace opened beside the map, width changed): split-layout.ts sends this event
  window.addEventListener('swissfm:frame-map',()=>{frameNow();});
  // not while the person is moving the map
  const canvas=map.getCanvas?.();
  if(canvas){
    const down=()=>{pointerDown=true;},up=()=>{pointerDown=false;};
    // v0.4.20 (M9): MapLibre ends a drag only on a mouse-up over the map itself; released over the workspace the map stayed «moving» (no end of movement,
    // so the pages kept the old figures until the next movement of the mouse). The mouse is captured by the map while the button is down.
    canvas.addEventListener('pointerdown',(ev:PointerEvent)=>{if(ev.pointerType==='mouse'&&ev.button===0){try{canvas.setPointerCapture(ev.pointerId);}catch{/* not capturable */}}});
    canvas.addEventListener('pointerdown',down);window.addEventListener('pointerup',up,true);window.addEventListener('pointercancel',up,true);
    map.on('dragend',up);
  }
  window.addEventListener('resize',placeSoon);
  map.on('resize',placeSoon);map.on('moveend',placeSoon);
  const ro=new ResizeObserver(placeSoon);
  for(const sel of ['#map-population','#map-selection','#map-readout','#sidebar'])document.querySelectorAll(sel).forEach(n=>ro.observe(n));
  new MutationObserver(placeSoon).observe(document.getElementById('sidebar')??document.body,{attributes:true,attributeFilter:['class']});
  new MutationObserver(()=>{recolorRings();}).observe(document.documentElement,{attributes:true,attributeFilter:['data-theme']});
  // Read-only handle for scripts of the other parts and for the verifiers.
  (window as unknown as {swissfmMap:unknown}).swissfmMap=Object.freeze({link:mapLink,map,theme:()=>theme,data:()=>data});
  syncMapTheme();
}
export type {MapBuildingData};
