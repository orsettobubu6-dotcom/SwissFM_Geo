/** v0.4.28 · Pure rules of accessibility: text rows for the charts, one-key shortcuts, page titles, undo window, Esc and contrast.
 *  No DOM: covered by tools/test_a11y_v0428.mjs. */
import {chfFit,swissMax} from './ui-format.ts';

export type A11yRow=[string,string];

const MONTH_NAMES=['gennaio','febbraio','marzo','aprile','maggio','giugno','luglio','agosto','settembre','ottobre','novembre','dicembre'];
/** The twelve months of the Costi chart as text rows; a month still to come says so instead of «CHF 0». */
export function monthRows(values:ReadonlyArray<number>,year:number,asOf:string):A11yRow[]{
  const nowYear=Number(asOf.slice(0,4)),nowMonth=Number(asOf.slice(5,7));
  return values.slice(0,12).map((v,i)=>{
    const future=year>nowYear||(year===nowYear&&i+1>nowMonth);
    return [MONTH_NAMES[i],future?'non ancora':chfFit(v)+(year===nowYear&&i+1===nowMonth?' (mese in corso)':'')];
  });
}
/** One row per year of the investment plan: approved, draft, and the replacement cost stated. */
export function planRows(years:ReadonlyArray<{year:number;approved_chf:number;draft_chf:number;end_of_life_cost_chf:number}>):Array<[string,string,string,string]>{
  return years.map(y=>[String(y.year),chfFit(y.approved_chf),chfFit(y.draft_chf),chfFit(y.end_of_life_cost_chf)]);
}
const num=(v:number|null|undefined,unit:string)=>v===null||v===undefined||!Number.isFinite(v)?'nessun dato':`${swissMax(v,Math.abs(v)>=100?0:Math.abs(v)>=10?1:2)} ${unit}`.trim();
/** Hourly profile of the day: measured value and the usual band, hour by hour. */
export function hourRows(hours:ReadonlyArray<{hour:number;measured:number|null;reference_low:number|null;reference_high:number|null}>,unit:string):Array<[string,string,string]>{
  return hours.map(h=>[`${String(h.hour).padStart(2,'0')}:00`,num(h.measured,unit),
    h.reference_low!==null&&h.reference_high!==null?`${num(h.reference_low,'')} – ${num(h.reference_high,unit)}`:'—']);
}
export function dayRows(days:ReadonlyArray<{label:string;value:number|null;partial:boolean}>,unit:string):A11yRow[]{
  return days.map(d=>[d.label,d.value===null?'nessun dato':num(d.value,unit)+(d.partial?' (parziale)':'')]);
}

/** The part of an event target that decides whether a letter is typing. */
export type KeyTarget={tagName?:string;isContentEditable?:boolean;getAttribute?:(n:string)=>string|null}|null|undefined;
export function isTypingTarget(t:KeyTarget):boolean{
  if(!t)return false;
  const tag=(t.tagName??'').toUpperCase();
  if(tag==='INPUT'||tag==='SELECT'||tag==='TEXTAREA')return true;
  if(t.isContentEditable)return true;
  const ce=t.getAttribute?.('contenteditable');
  if(ce!==null&&ce!==undefined&&ce!=='false')return true;
  const role=t.getAttribute?.('role');
  return role==='textbox'||role==='combobox'||role==='searchbox'||role==='listbox';
}
export const SHORTCUTS_KEY='swissfm.mt.keys';
/** Stored «0» switches the one-key shortcuts off; anything else (also nothing, or an unreadable store) leaves them on. */
export function shortcutsOn(stored:string|null|undefined):boolean{return stored!=='0';}
/** Whether a keydown may trigger a one-key shortcut. */
export function shortcutAllowed(o:{enabled:boolean;target:KeyTarget;ctrl:boolean;alt:boolean;meta:boolean;key:string}):boolean{
  if(!o.enabled||o.ctrl||o.alt||o.meta)return false;
  if(o.key==='?'&&false)return false;
  return !isTypingTarget(o.target);
}

/** Page title of a view: «Oggi · SwissFM Geo». */
export const BASE_TITLE='SwissFM Geo · Geographic Asset Intelligence';
export function viewTitle(label:string|null|undefined):string{
  const t=(label??'').replace(/\s+/g,' ').trim();
  return t?`${t} · SwissFM Geo`:BASE_TITLE;
}

/** Undo window of a deferred action: 15 s, stopped while pointer or focus are on the notice. */
export const UNDO_MS=15000;
export type UndoClock={left:number;holds:number};
export function undoStart():UndoClock{return {left:UNDO_MS,holds:0};}
export function undoHold(c:UndoClock,elapsed:number):UndoClock{return {left:Math.max(0,c.left-Math.max(0,elapsed)),holds:c.holds+1};}
export function undoRelease(c:UndoClock):UndoClock{return {left:c.left,holds:Math.max(0,c.holds-1)};}
/** Time to wait before the action is sent: the remaining time, or never (null) while held. */
export function undoWait(c:UndoClock):number|null{return c.holds>0?null:c.left;}

/** What Esc does on the workspace: inside a field the field is dealt with first, the page is left alone. */
export function escAction(o:{target:KeyTarget;dialogOpen:boolean;defaultPrevented:boolean;expanded?:boolean}):'none'|'blur'|'close'{
  if(o.dialogOpen||o.defaultPrevented)return 'none';
  if(isTypingTarget(o.target)){
    const tag=((o.target as {tagName?:string}).tagName??'').toUpperCase();
    return tag==='SELECT'&&o.expanded?'none':'blur';
  }
  return 'close';
}

/** WCAG relative luminance and contrast ratio of two #rrggbb colours. */
export function luminance(hex:string):number{
  const m=/^#?([0-9a-f]{6})$/i.exec(hex);if(!m)return NaN;
  const c=[0,2,4].map(i=>parseInt(m[1].slice(i,i+2),16)/255).map(v=>v<=0.03928?v/12.92:Math.pow((v+0.055)/1.055,2.4));
  return 0.2126*c[0]+0.7152*c[1]+0.0722*c[2];
}
export function contrastRatio(a:string,b:string):number{
  const la=luminance(a),lb=luminance(b);const hi=Math.max(la,lb),lo=Math.min(la,lb);
  return (hi+0.05)/(lo+0.05);
}
/** Account label that keeps the visible initials inside the name (WCAG 2.5.3). */
export function accountLabel(initials:string):string{return initials?`Account ${initials}`:'Account';}
