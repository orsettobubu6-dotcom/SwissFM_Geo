/** Pure helpers for the operational state of portfolio buildings on the map (v0.3.12).
 *  The state itself is computed by the server; nothing here decides what is critical. */
export type BuildingState='CRIT'|'WARN'|'OK';
export type BuildingStatus={building_id:number;state:BuildingState;orders_open:number;orders_overdue:number;
  orders_due_soon:number;alarms_open:number;
  /** Worst condition grade in force (1 best … 5 worst), when the building has dated assessments. A separate fact: it does not change the map colour. */
  condition_worst_grade?:number|null};
export type MapBuilding={id:number;name:string;egid:number|null;municipality:string;lat:number|null;lon:number|null};

export const STATE_ORDER:BuildingState[]=['CRIT','WARN','OK'];
export const STATE_LABEL:Record<BuildingState,string>={CRIT:'Allarme o ritardo',WARN:'In scadenza',OK:'Regolare'};
/** Colour is never the only signal: every state also has its own shape. */
export const STATE_STYLE:Record<BuildingState,{color:string;shape:'diamond'|'triangle'|'circle'}>={
  CRIT:{color:'#c5372c',shape:'diamond'},WARN:{color:'#b86e00',shape:'triangle'},OK:{color:'#1f7a48',shape:'circle'}};
const RANK:Record<BuildingState,number>={CRIT:2,WARN:1,OK:0};

export function statusFeatureCollection(buildings:readonly MapBuilding[],status:ReadonlyMap<number,BuildingStatus>){
  const features=buildings.flatMap(b=>{
    const s=status.get(b.id);
    if(!s||b.lat===null||b.lon===null||!Number.isFinite(b.lat)||!Number.isFinite(b.lon))return [];
    return [{type:'Feature' as const,geometry:{type:'Point' as const,coordinates:[b.lon,b.lat]},
      properties:{id:b.id,state:s.state,rank:RANK[s.state],name:b.name}}];
  });
  return {type:'FeatureCollection' as const,features};
}
export function countStates(buildings:readonly MapBuilding[],status:ReadonlyMap<number,BuildingStatus>):Record<BuildingState,number>{
  const out:Record<BuildingState,number>={CRIT:0,WARN:0,OK:0};
  for(const b of buildings){const s=status.get(b.id);if(s)out[s.state]++;}
  return out;
}
/** Legend toggle: showing nothing is never useful, so the last active state switches everything back on. */
export function toggleState(active:readonly BuildingState[],state:BuildingState):BuildingState[]{
  const next=active.includes(state)?active.filter(s=>s!==state):[...active,state];
  return next.length?STATE_ORDER.filter(s=>next.includes(s)):[...STATE_ORDER];
}
const plural=(n:number,one:string,many:string)=>n===1?`1 ${one}`:`${n} ${many}`;
export function stateSentence(s:BuildingStatus):string{
  const parts:string[]=[];
  if(s.alarms_open>0)parts.push(plural(s.alarms_open,'allarme aperto','allarmi aperti'));
  if(s.orders_overdue>0)parts.push(plural(s.orders_overdue,'intervento in ritardo','interventi in ritardo'));
  if(s.orders_due_soon>0)parts.push(plural(s.orders_due_soon,'intervento in scadenza entro 7 giorni','interventi in scadenza entro 7 giorni'));
  return parts.length?parts.join(' · '):'Nessuna urgenza';
}
const fold=(v:string)=>v.normalize('NFD').replace(/[̀-ͯ]/g,'').toLowerCase().trim();
/** Buildings whose name, municipality or EGID contains every word of the query; names starting with it first. */
export function searchBuildings<T extends MapBuilding>(query:string,buildings:readonly T[],limit=5):T[]{
  const words=fold(query).split(/\s+/).filter(Boolean);if(!words.length)return [];
  const first=words[0];
  return buildings.map(b=>({b,text:fold(`${b.name} ${b.municipality} ${b.egid??''}`)}))
    .filter(x=>words.every(w=>x.text.includes(w)))
    .sort((x,y)=>Number(y.text.startsWith(first))-Number(x.text.startsWith(first))||x.b.name.localeCompare(y.b.name,'it'))
    .slice(0,limit).map(x=>x.b);
}
export type PaletteCommand={id:string;label:string;keywords:string};
export function matchCommands<T extends PaletteCommand>(query:string,commands:readonly T[]):T[]{
  const words=fold(query).split(/\s+/).filter(Boolean);
  if(!words.length)return [...commands];
  return commands.filter(c=>{const text=fold(`${c.label} ${c.keywords}`);return words.every(w=>text.includes(w));});
}

/** The same small glyph in the legend and in the search results (DOM only, no markup strings). */
export function stateGlyph(state:BuildingState,size=18):SVGSVGElement{
  const ns='http://www.w3.org/2000/svg';const svg=document.createElementNS(ns,'svg');
  svg.setAttribute('viewBox','0 0 20 20');svg.setAttribute('width',String(size));svg.setAttribute('height',String(size));svg.setAttribute('aria-hidden','true');
  const {color,shape}=STATE_STYLE[state];
  const node=document.createElementNS(ns,shape==='circle'?'circle':'path');
  if(shape==='circle'){node.setAttribute('cx','10');node.setAttribute('cy','10');node.setAttribute('r','7');}
  else node.setAttribute('d',shape==='triangle'?'M10 2.5 18 17H2Z':'M10 1.5 18.5 10 10 18.5 1.5 10Z');
  node.setAttribute('fill',color);node.setAttribute('stroke','#ffffff');node.setAttribute('stroke-width','1.5');node.setAttribute('stroke-linejoin','round');
  svg.append(node);return svg;
}
