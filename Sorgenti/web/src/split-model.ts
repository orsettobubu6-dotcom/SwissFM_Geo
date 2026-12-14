/** v0.4.20 · Map beside the workspace: the pure part (no DOM). How wide the workspace is, what the map is told it does not see,
 *  and when the map can be used. split-layout.ts reads the window and the stored choice, calls these functions and paints the result. */
import type {MapPadding} from './map-link';
/** «Mappa grande» (map), «Metà» (half), «Solo elenco» (list: the sheet covers the map, as before v0.4.20). */
export type SplitChoice='map'|'half'|'list';
export const SPLIT_CHOICES:readonly SplitChoice[]=['map','half','list'];
/** Under this window width the two parts do not fit side by side: the workspace takes the whole screen and a switch «Mappa | Elenco» appears. */
export const NARROW_BELOW=1100;
/** From this window width «Metà» is the default; under it the default is «Solo elenco» (the person can still choose). */
export const HALF_DEFAULT_FROM=1280;
export const SPLIT_GAP=12;
/** «Mappa grande»: the work is about one third of the window, never less than this. */
export const MIN_WORK=420;
export const STORAGE_KEY='swissfm.split';

export function parseChoice(raw:unknown):SplitChoice|null{return raw==='map'||raw==='half'||raw==='list'?raw:null;}
export function defaultChoice(vw:number):SplitChoice{return vw>=HALF_DEFAULT_FROM?'half':'list';}

export type SplitGeometry={
  /** Window narrower than NARROW_BELOW: one part at a time. */
  narrow:boolean;
  /** What the person chose (or the default for this width). */
  choice:SplitChoice;
  /** What is really on screen: 'list' also when the window is narrow (the sheet covers the map there). */
  split:SplitChoice;
  /** Map and workspace side by side (only when the workspace is open). */
  sideBySide:boolean;
  /** Width of the workspace in pixels when side by side, else null (the style sheets of the sheet decide). */
  panelWidth:number|null;
  /** Pixels of the window, from the right edge, taken by the workspace and its margin (0 when not side by side). */
  covered:number;
};
export function geometry(vw:number,stored:SplitChoice|null):SplitGeometry{
  const choice=stored??defaultChoice(vw),narrow=vw<NARROW_BELOW;
  if(narrow||choice==='list')return {narrow,choice,split:'list',sideBySide:false,panelWidth:null,covered:0};
  const width=choice==='half'?Math.floor(vw/2)-SPLIT_GAP:Math.max(MIN_WORK,Math.round((vw-SPLIT_GAP)/3));
  return {narrow,choice,split:choice,sideBySide:true,panelWidth:width,covered:width+SPLIT_GAP};
}
/** v0.4.23 · The state of the layout, as split-layout.ts knows it: every question about the layout is answered from this by the functions below
 *  (tools/test_split_v0423.mjs holds the table of the nine reachable combinations). */
export type SplitState={
  /** The workspace is open. */
  open:boolean;
  /** Window narrower than NARROW_BELOW. */
  narrow:boolean;
  /** What is on screen: 'map' | 'half' | 'list' ('list' always on a narrow window). */
  split:SplitChoice;
  /** Map and workspace side by side by width (from the geometry: does not look at `open`). */
  sideBySide:boolean;
  /** View of the phone; 'list' when the window is wide or the workspace is closed. */
  view:'map'|'list';
};
/** Can the map be moved and clicked while the workspace is open? Side by side: yes. Narrow window: only while the map is the part on screen. */
export const liveOf=(s:SplitState):boolean=>s.sideBySide||(s.narrow&&s.view==='map');
/** v0.4.23 · Is the map beside the open work? Then the pin of a row flies there and the page stays (replaces mapBeside). */
export const mapBesideWork=(s:SplitState):boolean=>s.open&&s.sideBySide;
/** v0.4.23 · Does a click on a building of the map tell the page (filter) instead of opening the card? Work open and the map usable (replaces workspaceBeside). */
export const clickTellsPage=(s:SplitState):boolean=>s.open&&liveOf(s);
/** v0.4.23 · Is the map in view while the workspace is open? Only «Solo elenco» on a wide window hides it (replaces mapShownFor). */
export const mapInView=(s:SplitState):boolean=>!(s.open&&!s.narrow&&s.split==='list');
/** Can the map be moved and clicked while the workspace is open? (the same rule as liveOf, for a geometry and a view). */
export function mapIsLive(g:SplitGeometry,narrowView:'map'|'list'):boolean{return liveOf({open:true,narrow:g.narrow,split:g.split,sideBySide:g.sideBySide,view:narrowView});}
/** What the workspace covers of the map. Side by side: its width on the right. Narrow window on the map: the switch above and the strip below.
 *  List (the sheet covers all the map) and closed workspace: nothing, so «only buildings in the map» keeps working on the whole map. */
export function coveredPadding(g:SplitGeometry,open:boolean,narrowView:'map'|'list',bars:{top:number;bottom:number}):MapPadding{
  if(!open)return {top:0,right:0,bottom:0,left:0};
  if(g.sideBySide)return {top:0,right:g.covered,bottom:0,left:0};
  if(g.narrow&&narrowView==='map')return {top:bars.top,right:0,bottom:bars.bottom,left:0};
  return {top:0,right:0,bottom:0,left:0};
}
export const padText=(p:MapPadding)=>`${p.top},${p.right},${p.bottom},${p.left}`;
/** The words of the strip under the map on a narrow window. */
export function stripText(pageName:string|null):string{return pageName&&pageName.trim()?`Pagina aperta: ${pageName.trim()}`:'Pagina aperta';}
/** The workspace is narrow enough for the phone arrangement (bottom bar, stacked rows). */
export const PHONE_PANEL_MAX=760;
export const isPhonePanel=(width:number)=>width<=PHONE_PANEL_MAX;
