/** v0.4.20 · The one place where the workspace pages and the map talk to each other. No DOM, no map library here:
 *  the map registers what it can do, the pages register what they want to hear, and each side calls only this file.
 *  Before a side has registered, its calls do nothing (and the questions answer null). */
export type MapTheme='today'|'orders'|'contracts'|'costs'|'condition'|'alarms'|'energy';
export type MapClass='CRIT'|'WARN'|'OK'|'NONE';
export type MapPadding={top:number;right:number;bottom:number;left:number};
export type MapPoint={lon:number;lat:number};
/** What the map offers to the pages. */
export type MapSide={
  /** Show this theme (and the figures of this year, when the theme has a year). Null year = the year of the map panel. */
  setTheme(theme:MapTheme,year:number|null):void;
  /** Ring around one building of the portfolio (row under the mouse or with the focus); null removes it. */
  highlight(buildingId:number|null):void;
  /** The building chosen as filter of the page (stronger mark than the highlight); null = no filter. */
  select(buildingId:number|null):void;
  /** Move the map to the building, inside the part of the map that is not covered. False when it has no position. */
  flyTo(buildingId:number):boolean;
  /** Ids of the buildings of the portfolio inside the visible part of the map; null when the map is not usable. */
  visibleIds():number[]|null;
  /** v0.4.28: is the map usable (visibleIds would not be null)? Answers without counting the buildings. */
  usable?():boolean;
  /** The figures changed on the server (an order closed, an invoice verified…): read them again. */
  refresh():void;
  /** Part of the map covered by a panel, in CSS pixels: movements and "visible" are computed inside what is left. */
  setPadding(padding:MapPadding):void;
  /** Ask the person to click a point on the map (Esc cancels). The promise gives the point, or null if cancelled. */
  pickPoint(hint:string):Promise<MapPoint|null>;
};
/** What the pages want to hear from the map. */
export type PageSide={
  /** A building of the portfolio was clicked on the map while the workspace is open. */
  buildingPicked(buildingId:number):void;
  /** The visible part of the map changed (moved, zoomed, resized). */
  viewChanged():void;
  /** The theme was changed from the legend of the map. */
  themeChosen(theme:MapTheme):void;
};
let mapSide:MapSide|null=null,pageSide:PageSide|null=null;
export function registerMap(side:MapSide){mapSide=side;}
export function registerPage(side:PageSide){pageSide=side;}
export const mapLink={
  setTheme:(theme:MapTheme,year:number|null=null)=>{mapSide?.setTheme(theme,year);},
  highlight:(buildingId:number|null)=>{mapSide?.highlight(buildingId);},
  select:(buildingId:number|null)=>{mapSide?.select(buildingId);},
  flyTo:(buildingId:number)=>mapSide?.flyTo(buildingId)??false,
  visibleIds:()=>mapSide?.visibleIds()??null,
  usable:()=>mapSide?(mapSide.usable?mapSide.usable():mapSide.visibleIds()!==null):false,
  refresh:()=>{mapSide?.refresh();},
  setPadding:(padding:MapPadding)=>{mapSide?.setPadding(padding);},
  pickPoint:(hint:string)=>mapSide?mapSide.pickPoint(hint):Promise.resolve(null),
  buildingPicked:(buildingId:number)=>{pageSide?.buildingPicked(buildingId);},
  viewChanged:()=>{pageSide?.viewChanged();},
  themeChosen:(theme:MapTheme)=>{pageSide?.themeChosen(theme);},
  /** Is the workspace listening? The map asks before deciding what a click on a building does. */
  pageListening:()=>pageSide!==null,
};
