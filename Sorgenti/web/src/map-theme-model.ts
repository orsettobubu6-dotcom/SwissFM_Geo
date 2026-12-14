/** v0.4.20 · Pure logic of the theme map: which symbol each building gets, counts per class, filters, rectangles.
 *  No DOM and no map library here, so node can test it (tools/test_map_theme_v0420.mjs). The server decides every class. */
import type {MapTheme,MapClass} from './map-link';
import {swissInt} from './ui-format.ts';
export type {MapTheme,MapClass};

export const THEME_KEYS:readonly MapTheme[]=['today','orders','contracts','costs','condition','alarms','energy'];
export const CLASS_ORDER:readonly MapClass[]=['CRIT','WARN','OK','NONE'];
export type ClassShape='diamond'|'triangle'|'circle'|'square';
/** Shape + colour, never colour alone. `rank` = drawing order (highest on top). */
export const CLASS_STYLE:Record<MapClass,{color:string;shape:ClassShape;rank:number;word:string}>={
  CRIT:{color:'#c5372c',shape:'diamond',rank:3,word:'rombo rosso'},
  WARN:{color:'#b86e00',shape:'triangle',rank:2,word:'triangolo ambra'},
  OK:{color:'#1f7a48',shape:'circle',rank:1,word:'cerchio verde'},
  NONE:{color:'#6b7a80',shape:'square',rank:0,word:'quadrato grigio'}};
export const FALLBACK_LABEL:Record<MapTheme,string>={today:'Oggi',orders:'Interventi',contracts:'Contratti',costs:'Costi',condition:'Stato',alarms:'Allarmi',energy:'Energia'};
export const FALLBACK_LEGEND:Record<MapClass,string>={CRIT:'Allarme o ritardo',WARN:'In scadenza',OK:'Regolare',NONE:'Senza dati'};

export type ThemeFigure={cls:MapClass;count:number|null;text:string};
/** `legend` always has four texts (fallbacks fill the classes the theme does not have, for sentences about odd buildings);
 *  `classes` = the classes the server says this theme produces (v0.4.20: legend of the server holds only those), in the fixed order. */
export type ThemeInfo={key:MapTheme;label:string;legend:Record<MapClass,string>;classes:MapClass[]};
export type MapBuildingData={id:number;name:string;municipality:string;egid:number|null;located:boolean;lat:number|null;lon:number|null;
  e:number|null;n:number|null;position_source:string|null;shared_portfolios:number;themes:Partial<Record<MapTheme,ThemeFigure>>};
export type MapData={as_of:string;year:number;themes:ThemeInfo[];buildings:MapBuildingData[];unlocated:number[]};
export type Rect={west:number;south:number;east:number;north:number};

const isClass=(v:unknown):v is MapClass=>v==='CRIT'||v==='WARN'||v==='OK'||v==='NONE';
const num=(v:unknown):number|null=>typeof v==='number'&&Number.isFinite(v)?v:null;
const str=(v:unknown,d=''):string=>typeof v==='string'?v:d;

/** Reads the answer of the server defensively; anything unusable gives null (the legend then says the themes are not available). */
export function parseMapData(raw:unknown):MapData|null{
  if(!raw||typeof raw!=='object')return null;
  const r=raw as Record<string,unknown>;
  if(!Array.isArray(r.buildings))return null;
  const themeList=Array.isArray(r.themes)?r.themes:[];
  const themes:ThemeInfo[]=THEME_KEYS.map(key=>{
    const t=themeList.find(x=>x&&typeof x==='object'&&(x as Record<string,unknown>).key===key) as Record<string,unknown>|undefined;
    const lg=(t?.legend&&typeof t.legend==='object'?t.legend:{}) as Record<string,unknown>;
    const legend={} as Record<MapClass,string>;
    for(const c of CLASS_ORDER)legend[c]=swissText(str(lg[c],FALLBACK_LEGEND[c]));
    const own=CLASS_ORDER.filter(c=>typeof lg[c]==='string');
    return {key,label:str(t?.label,FALLBACK_LABEL[key]),legend,classes:own.length?own:[...CLASS_ORDER]};
  });
  const buildings:MapBuildingData[]=[];
  for(const x of r.buildings){
    if(!x||typeof x!=='object')continue;
    const b=x as Record<string,unknown>;const id=num(b.id);if(id===null)continue;
    const lat=num(b.lat),lon=num(b.lon);
    const located=b.located!==false&&lat!==null&&lon!==null;
    const figures:Partial<Record<MapTheme,ThemeFigure>>={};
    const th=(b.themes&&typeof b.themes==='object'?b.themes:{}) as Record<string,unknown>;
    for(const key of THEME_KEYS){
      const f=th[key];if(!f||typeof f!=='object')continue;
      const o=f as Record<string,unknown>;
      figures[key]={cls:isClass(o.cls)?o.cls:'NONE',count:num(o.count),text:swissText(str(o.text))};
    }
    buildings.push({id,name:str(b.name,`Edificio ${id}`),municipality:str(b.municipality),egid:num(b.egid),located,
      lat:located?lat:null,lon:located?lon:null,e:num(b.e),n:num(b.n),position_source:typeof b.position_source==='string'?b.position_source:null,
      shared_portfolios:Math.max(0,Math.floor(num(b.shared_portfolios)??0)),themes:figures});
  }
  const unlocated=Array.isArray(r.unlocated)?r.unlocated.map(num).filter((v):v is number=>v!==null):[];
  // A building without position is always listed as such, even if the server forgot to list it.
  for(const b of buildings)if(!b.located&&!unlocated.includes(b.id))unlocated.push(b.id);
  return {as_of:str(r.as_of),year:num(r.year)??new Date().getFullYear(),themes,buildings,unlocated};
}

/** v0.4.20 (M10) · Swiss thousands separator for the lone numbers of a sentence (1019 → 1’019). It leaves alone amounts («CHF 1200.00»), decimals,
 *  coordinates and registry numbers (7 digits or more, «EGID …»), years (1900–2100 after «anno», «nel», «entro il», a date…), numbers already written with ’ . or ,. */
export function swissText(s:string):string{
  return s.replace(/(^|[^\d.,’'])(\d{4,6})(?![\d])/g,(all,pre:string,num:string,off:number)=>{
    const after=s.slice(off+all.length,off+all.length+3),before=s.slice(0,off+pre.length);
    if(/^[.,]\d/.test(after)||/^[’']\d/.test(after))return all;
    if(/(CHF|EGID|LV95|[EN]|Fr\.)\s*$/.test(before))return all;
    if(/(\d{1,2}\.){1,2}$/.test(before))return all;
    const n=Number(num);
    if(n>=1900&&n<=2100&&/(anno|esercizio|nel|del|dal|al|fino al|entro il|entro|fine|inizio|dell’|dell')\s*$/i.test(before))return all;
    return pre+swissInt(Number(num));
  });
}
/** The text written inside a symbol: nothing for null or 0, "99+" above 99. */
export function countLabel(count:number|null|undefined):string{
  if(count===null||count===undefined||!Number.isFinite(count)||count<=0)return '';
  const n=Math.floor(count);return n>99?'99+':String(n);
}
export const FIGURE_NONE:ThemeFigure={cls:'NONE',count:null,text:''};
export function figureOf(b:MapBuildingData,theme:MapTheme):ThemeFigure{return b.themes[theme]??FIGURE_NONE;}
/** The symbol of one building under one theme. */
export function symbolFor(b:MapBuildingData,theme:MapTheme):{cls:MapClass;label:string;text:string;rank:number}{
  const f=figureOf(b,theme);return {cls:f.cls,label:countLabel(f.count),text:f.text,rank:CLASS_STYLE[f.cls].rank};
}
export function themeInfo(data:MapData|null,theme:MapTheme):ThemeInfo{
  const found=data?.themes.find(t=>t.key===theme);
  if(found)return found;
  return {key:theme,label:FALLBACK_LABEL[theme],legend:{...FALLBACK_LEGEND},classes:[...CLASS_ORDER]};
}
/** Buildings per class among the buildings that have a position (those are the ones the map shows). */
export function classCounts(data:MapData|null,theme:MapTheme):Record<MapClass,number>{
  const out:Record<MapClass,number>={CRIT:0,WARN:0,OK:0,NONE:0};
  if(!data)return out;
  for(const b of data.buildings)if(b.located)out[figureOf(b,theme).cls]++;
  return out;
}
/** v0.4.20 · The classes shown in the legend of a theme: those of the server's legend, plus any class a building actually has
 *  under that theme (a symbol is never drawn without an entry). Always in the order CRIT, WARN, OK, NONE. */
export function legendClasses(data:MapData|null,theme:MapTheme):MapClass[]{
  const info=themeInfo(data,theme);
  const used=new Set<MapClass>(info.classes);
  if(data)for(const b of data.buildings)used.add(figureOf(b,theme).cls);
  return CLASS_ORDER.filter(c=>used.has(c));
}
/** Legend toggle: hiding everything is never useful, so the last visible class switches all of them back on. */
/** Accessible name of a class button of the compact legend: «Termine entro 7 giorni: 1 edificio». */
export function chipName(word:string,count:number):string{
  const n=Number.isFinite(count)&&count>0?Math.floor(count):0;
  return `${word}: ${n===1?'1 edificio':`${swissInt(n)} edifici`}`;
}
/** The buildings without a position, in the order of the list (all of them, whatever the classes shown). */
export function unlocatedRows(data:MapData|null,theme:MapTheme):MapBuildingData[]{
  if(!data)return [];
  return data.buildings.filter(b=>!b.located).sort((a,b)=>CLASS_STYLE[figureOf(b,theme).cls].rank-CLASS_STYLE[figureOf(a,theme).cls].rank||a.name.localeCompare(b.name,'it'));
}
export function toggleClass(active:readonly MapClass[],cls:MapClass):MapClass[]{
  const next=active.includes(cls)?active.filter(c=>c!==cls):[...active,cls];
  return next.length?CLASS_ORDER.filter(c=>next.includes(c)):[...CLASS_ORDER];
}
/** Buildings in drawing order: CRIT first, then WARN, OK, NONE; by name inside a class. Used for the keyboard list. */
export function listOrder(data:MapData|null,theme:MapTheme,active:readonly MapClass[]):MapBuildingData[]{
  if(!data)return [];
  return data.buildings.filter(b=>active.includes(figureOf(b,theme).cls))
    .sort((a,b)=>CLASS_STYLE[figureOf(b,theme).cls].rank-CLASS_STYLE[figureOf(a,theme).cls].rank||a.name.localeCompare(b.name,'it'));
}
export type ThemeFeature={type:'Feature';geometry:{type:'Point';coordinates:[number,number]};
  properties:{id:number;cls:MapClass;rank:number;label:string;name:string;text:string;icon:string}};
/** One point per located building with a visible class. The icon name carries class and number, drawn on demand. */
export function themeFeatures(data:MapData|null,theme:MapTheme,active:readonly MapClass[]):{type:'FeatureCollection';features:ThemeFeature[]}{
  const features:ThemeFeature[]=[];
  if(data)for(const b of data.buildings){
    if(!b.located||b.lat===null||b.lon===null)continue;
    const s=symbolFor(b,theme);if(!active.includes(s.cls))continue;
    features.push({type:'Feature',geometry:{type:'Point',coordinates:[b.lon,b.lat]},
      properties:{id:b.id,cls:s.cls,rank:s.rank,label:s.label,name:b.name,text:s.text,icon:iconName(s.cls,s.label)}});
  }
  return {type:'FeatureCollection',features};
}
export const iconName=(cls:MapClass,label:string)=>`fmt-${cls}-${label||'x'}`;
export const clusterIconName=(cls:MapClass,count:number)=>`fmc-${cls}-${count>99?'99+':count}`;
export function classFromRank(rank:number):MapClass{return CLASS_ORDER.find(c=>CLASS_STYLE[c].rank===rank)??'NONE';}
/** Ids of the located buildings inside a rectangle (west/east longitudes, south/north latitudes, borders included). */
export function idsInRect(data:MapData|null,rect:Rect):number[]{
  if(!data)return [];
  return data.buildings.filter(b=>b.located&&b.lat!==null&&b.lon!==null&&
    b.lon>=rect.west&&b.lon<=rect.east&&b.lat>=rect.south&&b.lat<=rect.north).map(b=>b.id);
}
/** v0.4.20 (M9) · Ids of the buildings really DRAWN inside a rectangle: with a position, inside it, and with a class that is not hidden in the legend.
 *  This is what «visible on the map» means for the pages. */
export function drawnIdsInRect(data:MapData|null,rect:Rect,theme:MapTheme,active:readonly MapClass[]):number[]{
  if(!data)return [];
  const inside=new Set(idsInRect(data,rect));
  return data.buildings.filter(b=>inside.has(b.id)&&active.includes(figureOf(b,theme).cls)).map(b=>b.id);
}
/** v0.4.20 (M9) · Where the label of a building goes: top-left corner of a label of `size`, for a symbol at `at`, always inside `free`
 *  (the part of the map no panel, toolbar or legend covers). Above the symbol when it fits, else below, else beside it (right, then left);
 *  when nothing fits it is pushed inside the free part. All numbers are pixels of the map. */
export function placeTip(at:{x:number;y:number},size:{w:number;h:number},free:{left:number;top:number;right:number;bottom:number},gap=24,margin=4):{left:number;top:number;side:'above'|'below'|'right'|'left'|'inside'}{
  const minL=free.left+margin,maxL=Math.max(minL,free.right-size.w-margin),minT=free.top+margin,maxT=Math.max(minT,free.bottom-size.h-margin);
  const clamp=(v:number,lo:number,hi:number)=>Math.min(Math.max(v,lo),hi);
  const cx=clamp(at.x-size.w/2,minL,maxL),cy=clamp(at.y-size.h/2,minT,maxT);
  if(at.y-gap-size.h>=minT)return {left:cx,top:at.y-gap-size.h,side:'above'};
  if(at.y+gap+size.h<=free.bottom-margin)return {left:cx,top:at.y+gap,side:'below'};
  if(at.x+gap+size.w<=free.right-margin)return {left:at.x+gap,top:cy,side:'right'};
  if(at.x-gap-size.w>=minL)return {left:at.x-gap-size.w,top:cy,side:'left'};
  return {left:cx,top:cy,side:'inside'};
}
/** The smallest rectangle holding every located building (a single one gets a small box around it); null if none has a position. */
export function boundsOf(data:MapData|null,ids?:readonly number[]):Rect|null{
  if(!data)return null;
  const list=data.buildings.filter(b=>b.located&&b.lat!==null&&b.lon!==null&&(!ids||ids.includes(b.id)));
  if(!list.length)return null;
  let west=Infinity,east=-Infinity,south=Infinity,north=-Infinity;
  for(const b of list){west=Math.min(west,b.lon as number);east=Math.max(east,b.lon as number);south=Math.min(south,b.lat as number);north=Math.max(north,b.lat as number);}
  if(east-west<0.002){west-=0.003;east+=0.003;}
  if(north-south<0.002){south-=0.002;north+=0.002;}
  return {west,south,east,north};
}
/** The part of the map not covered by panels, as a geographic rectangle, from the pixel corners already unprojected by the map. */
export function freeRect(northWest:{lng:number;lat:number},southEast:{lng:number;lat:number}):Rect{
  return {west:Math.min(northWest.lng,southEast.lng),east:Math.max(northWest.lng,southEast.lng),
    north:Math.max(northWest.lat,southEast.lat),south:Math.min(northWest.lat,southEast.lat)};
}
/** Pixel corners of the free part of a map of width x height with the given margins; null if nothing is left. */
export function freePixels(width:number,height:number,pad:{top:number;right:number;bottom:number;left:number}):{x0:number;y0:number;x1:number;y1:number}|null{
  const x0=Math.max(0,pad.left),y0=Math.max(0,pad.top),x1=Math.min(width,width-pad.right),y1=Math.min(height,height-pad.bottom);
  return x1>x0&&y1>y0?{x0,y0,x1,y1}:null;
}
export const cleanPadding=(p:{top:number;right:number;bottom:number;left:number}):{top:number;right:number;bottom:number;left:number}=>{
  const f=(v:number)=>Number.isFinite(v)&&v>0?Math.round(v):0;return {top:f(p.top),right:f(p.right),bottom:f(p.bottom),left:f(p.left)};
};
/** The address of the GeoJSON file for QGIS. */
export const geojsonPath=(pid:number,year:number)=>`/api/fm/${pid}/map.geojson?year=${year}`;
export const dataPath=(pid:number,year:number)=>`/api/fm/${pid}/map?year=${year}`;
/** The year of the figures: asked by the page, else the one of the map panel, else this year. */
export function effectiveYear(asked:number|null,panel:number|null,now=new Date().getFullYear()):number{
  for(const y of [asked,panel])if(y!==null&&Number.isInteger(y)&&y>=2000&&y<=2200)return y;
  return now;
}
/** Latest-wins loader: a slow answer of an earlier request (older portfolio, year or user) is never applied. */
export function makeLatest(){
  let current=0;
  return {begin:()=>++current,isCurrent:(token:number)=>token===current,invalidate:()=>{++current;}};
}
/** At most one call every `ms` milliseconds: the first goes at once, the rest collapse into one at the end. Timers injected for tests. */
export function makeThrottle(fn:()=>void,ms:number,now:()=>number,setTimer:(f:()=>void,ms:number)=>unknown){
  let last=-Infinity,pending=false;
  const fire=()=>{pending=false;last=now();fn();};
  return ()=>{
    if(pending)return;
    const wait=last+ms-now();
    if(wait<=0)fire();else{pending=true;setTimer(fire,wait);}
  };
}
/** "Edifici (n)" row text and the sentence read by screen readers for one building. */
export function rowText(b:MapBuildingData,theme:MapTheme,legend:Record<MapClass,string>):string{
  const f=figureOf(b,theme);const t=f.text||legend[f.cls];
  return b.located?t:`${t} · senza posizione sulla mappa`;
}
