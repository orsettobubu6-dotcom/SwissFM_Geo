/** v0.4.20 · Pages <-> map: the rules that need no DOM and no map library, so that they can be tested alone
 *  (tools/test_page_map_v0420.mjs). Which theme the map shows for a page, which rows stay when the page is limited to the
 *  buildings inside the map, the sentence that says so, and the pace at which a moving map is followed. */
import type {MapTheme} from './map-link';
import {swissInt} from './ui-format.ts';

/** The theme the map shows for a page of the workspace (Diagnosi and Registro have none of their own: they show "Oggi"). */
export function themeForSection(section:string):MapTheme{
  switch(section){
    case 'orders':case 'plans':case 'controls':return 'orders';
    case 'costs':return 'costs';
    case 'energy':return 'energy';
    case 'state':return 'condition';
    case 'alarms':return 'alarms';
    default:return 'today';
  }
}
/** Interventi, Piani periodici and Controlli are tabs of one page: moving between them is not a change of page. */
export const pageOf=(section:string)=>section==='plans'||section==='controls'?'orders':section;

export type ThemeInput={section:string;year:number;schedule:boolean};
export type ThemeState={page:string;schedule:boolean;year:number;/** theme chosen by the person from the legend of the map, until the next change of page */chosen:MapTheme|null;shown:MapTheme};
export type ThemeCall={theme:MapTheme;year:number|null};
/** What to tell the map after something changed: a new page (or the contract window opening or closing) = the theme of the page, and the
 *  person's choice from the legend is forgotten; a new year while the costs are on the map = the costs again, with the year; nothing else. */
export function themeStep(prev:ThemeState|null,input:ThemeInput):{state:ThemeState;call:ThemeCall|null}{
  const page=pageOf(input.section);
  const theme:MapTheme=input.schedule?'contracts':themeForSection(input.section);
  const callFor=(t:MapTheme):ThemeCall=>({theme:t,year:t==='costs'?input.year:null});
  if(!prev||prev.page!==page)
    return {state:{page,schedule:input.schedule,year:input.year,chosen:null,shown:theme},call:callFor(theme)};
  // v0.4.20 (M10): the contract window opens or closes on the same page: the theme chosen by hand is kept and comes back when it closes
  if(prev.schedule!==input.schedule){
    const back=!input.schedule&&prev.chosen!==null?prev.chosen:theme;
    return {state:{page,schedule:input.schedule,year:input.year,chosen:prev.chosen,shown:back},call:callFor(back)};
  }
  if(prev.year!==input.year&&prev.shown==='costs')return {state:{...prev,year:input.year},call:callFor('costs')};
  return {state:{...prev,year:input.year},call:null};
}
/** The person picked a theme in the legend of the map: it is respected, and not sent back, until the next change of page. */
export function themeChosenStep(prev:ThemeState|null,theme:MapTheme):ThemeState|null{return prev?{...prev,chosen:theme,shown:theme}:prev;}

/* ---------- limiting a page to the buildings inside the map ---------- */
export type Scope={visible:ReadonlySet<number>;unlocated:ReadonlySet<number>};
export type Tally={shown:number;total:number;unlocated:number};
export const noTally=():Tally=>({shown:0,total:0,unlocated:0});
export const addTally=(a:Tally,b:Tally):Tally=>({shown:a.shown+b.shown,total:a.total+b.total,unlocated:a.unlocated+b.unlocated});

/** The rows of a list that stay when the page is limited to the map (scope null = not limited: every row stays).
 *  A row without a building is not in the map, and a building without a position is never in it. `unlocated` counts the rows of buildings
 *  without a position, whether the page is limited or not. */
export function keepRows<T>(rows:ReadonlyArray<T>,idOf:(row:T)=>number|null|undefined,scope:Scope|null):{rows:T[];tally:Tally}{
  let unlocated=0;
  for(const r of rows){const id=idOf(r);if(scope&&id!=null&&scope.unlocated.has(id))unlocated++;}
  if(!scope)return {rows:[...rows],tally:{shown:rows.length,total:rows.length,unlocated:0}};
  const kept=rows.filter(r=>{const id=idOf(r);return id!=null&&scope.visible.has(id);});
  return {rows:kept,tally:{shown:kept.length,total:rows.length,unlocated}};
}
/** «Mostrati 12 di 40: solo gli edifici visibili sulla mappa · 3 senza posizione». */
export function summaryText(t:Tally):string{
  return `Mostrati ${swissInt(t.shown)} di ${swissInt(t.total)}: solo gli edifici visibili sulla mappa`+(t.unlocated>0?` · ${swissInt(t.unlocated)} senza posizione`:'');
}
/** A count in the head of a block of "Oggi": «2 di 6» when the limit hid something, else the plain number. */
export const countOf=(shown:number,total:number)=>shown===total?swissInt(shown):`${swissInt(shown)} di ${swissInt(total)}`;

/** Pages that read their list from the server a page at a time cannot be limited to the map: one building at a time. */
const PAGED:Record<string,string>={orders:'Interventi',plans:'Interventi',controls:'Interventi',alarms:'Allarmi',diagnostics:'Diagnostica',registry:'Registro REA'};
export type Availability={ok:boolean;kind:'page'|'map'|null;reason:string|null};
/** v0.4.20 (M9): said when the work covers the whole map («Solo elenco» on a wide window): the limit to the map stops, and comes back with «Metà». */
export const MAP_HIDDEN='La mappa non è visibile: scegliere «Metà» o «Mappa grande».';
/** Can the switch «Solo edifici nella mappa» be on for this page? `visible` is what the map answers (null = no usable map). */
export function availability(section:string,visible:ReadonlyArray<number>|null,ignoreSection=false,mapShown=true):Availability{
  if(!ignoreSection&&PAGED[section])return {ok:false,kind:'page',reason:`In ${PAGED[section]} si filtra un edificio alla volta: cliccarlo sulla mappa.`};
  if(!mapShown)return {ok:false,kind:'map',reason:MAP_HIDDEN};
  if(visible===null)return {ok:false,kind:'map',reason:'La mappa non è visibile: l’elenco mostra tutti gli edifici.'};
  return {ok:true,kind:null,reason:null};
}
/** A key for the visible part of the map: equal keys, same drawing (a map that moves without changing the buildings costs nothing). */
export const viewKey=(ids:ReadonlyArray<number>|null)=>ids===null?'null':[...ids].sort((a,b)=>a-b).join(',');
/** Pace of a map that keeps moving: 0 = go now, else wait that many milliseconds (at most one drawing every `wait`). */
export function throttleDelay(now:number,last:number,wait=300):number{return last<=0||now-last>=wait?0:wait-(now-last);}

/** v0.4.20 (M9): what to do when the map says «the view changed»: run now if the last run is old enough, and in every case run once more `trailing`
 *  milliseconds after THIS call (a later call moves it): the last movement of the map is never lost, whatever came before it. */
export function viewPlan(now:number,lastRun:number,wait=300):{runNow:boolean;trailing:number}{return {runNow:throttleDelay(now,lastRun,wait)===0,trailing:wait};}

/** Said when a row's building has no position on the map (also in map-theme.ts: same words). */
export const NO_POSITION='Questo edificio non ha ancora una posizione sulla mappa.';
