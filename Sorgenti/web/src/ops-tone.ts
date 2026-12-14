/**
 * Single operational-color rule for the gestionale (v0.3.8).
 * red (alert) = overdue or urgent; amber (soon) = due within DUE_SOON_DAYS;
 * green (ok) = on time, past the soon window. Neutral when there is no due date
 * or the item is already closed. No DOM: tested from tools/test_ops_tone_v038.mjs.
 */
export type OpsTone='alert'|'soon'|'ok'|'neutral';

export const DUE_SOON_DAYS=7;

const TERMINAL=new Set(['DONE','CLOSED','CANCELLED','RESOLVED','FALSE_POSITIVE']);

/** Local calendar day as YYYY-MM-DD (not UTC). */
export function localTodayIso(now=new Date()):string{
  return `${now.getFullYear()}-${String(now.getMonth()+1).padStart(2,'0')}-${String(now.getDate()).padStart(2,'0')}`;
}

/** Add calendar days to a YYYY-MM-DD string, UTC-stable. */
export function addIsoDays(iso:string,days:number):string{
  const m=/^(\d{4})-(\d{2})-(\d{2})/.exec(iso);
  if(!m)return iso;
  const d=new Date(Date.UTC(Number(m[1]),Number(m[2])-1,Number(m[3])+days));
  return `${d.getUTCFullYear()}-${String(d.getUTCMonth()+1).padStart(2,'0')}-${String(d.getUTCDate()).padStart(2,'0')}`;
}

export function scheduleTone(input:{
  today:string;
  dueOn?:string|null;
  priority?:string|null;
  status?:string|null;
  overdue?:boolean|number|null;
  soonDays?:number;
}):OpsTone{
  if(input.overdue===true||input.overdue===1||(typeof input.overdue==='number'&&input.overdue>0))return 'alert';
  const status=String(input.status??'').toUpperCase();
  if(status&&TERMINAL.has(status))return 'neutral';
  const due=input.dueOn&&/^\d{4}-\d{2}-\d{2}/.test(input.dueOn)?input.dueOn.slice(0,10):null;
  if(due&&due<input.today)return 'alert';
  if(String(input.priority??'').toUpperCase()==='URGENT')return 'alert';
  if(due){
    const horizon=addIsoDays(input.today,input.soonDays??DUE_SOON_DAYS);
    return due<=horizon?'soon':'ok';
  }
  return 'neutral';
}

export function opsToneClass(tone:OpsTone):string{return 'mt-ops-'+tone;}

/** Map the operational tone onto the building-drawer fact token. */
export function factTone(tone:OpsTone):'alert'|'soon'|'ok'|'neutral'{return tone;}
