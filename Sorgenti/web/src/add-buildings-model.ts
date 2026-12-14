/** v0.4.26 · Adding buildings from the search results: entry date, state of a row, selection, texts, the sequential batch and its summary.
 *  No DOM, no fetch: the server is a function passed in. Tested from tools/test_add_buildings_v0426.mjs. */
import {swissInt} from './ui-format.ts';

/** What `GET /api/portfolio/{pid}/egid-status` says about one EGID. */
export type EgidStatus={egid?:number;known:boolean;in_portfolio:boolean;in_other:boolean};
export type RowState='in_portfolio'|'shared'|'new';

/** 1 January of the year of `today` (YYYY-MM-DD). */
export const defaultEntryDate=(today:string):string=>`${today.slice(0,4)}-01-01`;

/** Null when the date can be sent; otherwise the sentence for the person. The server checks the same two limits. */
export function validateEntryDate(value:string,today:string):string|null{
  const m=/^(\d{4})-(\d{2})-(\d{2})$/.exec(value);
  if(!m)return 'Indica la data d’ingresso nel portafoglio.';
  const d=new Date(Date.UTC(+m[1],+m[2]-1,+m[3]));
  if(d.getUTCFullYear()!==+m[1]||d.getUTCMonth()!==+m[2]-1||d.getUTCDate()!==+m[3])return 'La data indicata non esiste.';
  if(value>today)return 'La data d’ingresso non può essere nel futuro: indica oggi o un giorno passato.';
  if(+m[1]<2000)return 'La data d’ingresso non può essere prima del 2000.';
  return null;
}

export function rowState(s:EgidStatus|undefined):RowState{
  if(s?.in_portfolio)return 'in_portfolio';
  if(s?.in_other)return 'shared';
  return 'new';
}
export const canSelect=(s:RowState):boolean=>s!=='in_portfolio';
export function rowLabel(s:RowState):string|null{
  return s==='in_portfolio'?'Nel portafoglio':s==='shared'?'In un altro portafoglio: sarà condiviso':null;
}

/** Several rows can have the same EGID (different entrances): one state, one submission. */
export const uniqueEgids=(egids:readonly number[]):number[]=>[...new Set(egids)];
export const pageSelectable=(egids:readonly number[],status:ReadonlyMap<number,EgidStatus>):number[]=>
  uniqueEgids(egids).filter(e=>canSelect(rowState(status.get(e))));

export function toggled(sel:ReadonlySet<number>,egid:number):Set<number>{
  const next=new Set(sel);if(next.has(egid))next.delete(egid);else next.add(egid);return next;
}
export const pruned=(sel:ReadonlySet<number>,allowed:readonly number[]):Set<number>=>{
  const ok=new Set(allowed);return new Set([...sel].filter(e=>ok.has(e)));
};
export const allChosen=(sel:ReadonlySet<number>,egids:readonly number[]):boolean=>egids.length>0&&egids.every(e=>sel.has(e));

export function barText(count:number,portfolioName:string):string{
  if(count<=0)return `Scegli uno o più edifici da aggiungere a «${portfolioName}».`;
  return `Aggiungi ${swissInt(count)} ${count===1?'edificio':'edifici'} a «${portfolioName}»`;
}
export const progressText=(done:number,total:number):string=>`${swissInt(done)} di ${swissInt(total)}`;

/** Answer of `POST /api/buildings/add`. */
export type AddResponse={building_id:number;membership_id:number;created:boolean;name:string;located:boolean;
  coordinate_source?:string|null;shared:boolean};
export type AddBody={portfolio_id:number;egid:number;valid_from:string};
export type Outcome='added'|'shared'|'already'|'not_found'|'no_municipality'|'failed'|'retry';
export type AddResult={egid:number;outcome:Outcome;response?:AddResponse;message?:string};
/** The caller's request function: resolves with the answer, rejects with an error that has `.status` (0 = network) and `.message`. */
export type Poster=(body:AddBody,idempotencyKey:string)=>Promise<AddResponse>;

const statusOf=(e:unknown):number=>{const s=(e as {status?:unknown}|null)?.status;return typeof s==='number'?s:0;};
const messageOf=(e:unknown):string=>String((e as {message?:unknown}|null)?.message??'').trim();

/** One refused building: which outcome, and whether the whole batch must stop. */
function classify(status:number,message:string):{outcome:Outcome;stop:boolean}{
  if(status===429||status===0)return {outcome:'retry',stop:true};          // too many requests, or no network: the building was not added
  if(status===401||status===403)return {outcome:'failed',stop:true};       // no session or no rights: the rest would fail too
  if(status===409)return {outcome:'already',stop:false};
  if(status===404||status===502)return {outcome:/\bcomune\b/i.test(message)?'no_municipality':'not_found',stop:false};
  return {outcome:'failed',stop:false};
}

/** One POST per EGID, in order, each with its own key. Stops on «too many requests», network trouble, missing rights or when `shouldStop()`;
 *  what was not done is `retry` (except a refusal for rights, which is a failure of that building). `onProgress(done,total)` runs before the first and after each. */
export async function runBatch(o:{egids:readonly number[];portfolioId:number;validFrom:string;post:Poster;newKey:()=>string;
  onProgress?:(done:number,total:number)=>void;shouldStop?:()=>boolean}):Promise<AddResult[]>{
  const egids=uniqueEgids(o.egids),out:AddResult[]=[];
  o.onProgress?.(0,egids.length);
  let stopped=false;
  for(const egid of egids){
    if(stopped||o.shouldStop?.()){stopped=true;out.push({egid,outcome:'retry'});continue;}
    try{
      const response=await o.post({portfolio_id:o.portfolioId,egid,valid_from:o.validFrom},o.newKey());
      out.push({egid,outcome:response.shared&&!response.created?'shared':'added',response});
    }catch(e){
      const message=messageOf(e),c=classify(statusOf(e),message);
      out.push({egid,outcome:c.outcome,...(message?{message}:{})});
      if(c.stop)stopped=true;
    }
    if(out[out.length-1].outcome!=='retry')o.onProgress?.(out.filter(r=>r.outcome!=='retry').length,egids.length);
  }
  return out;
}

export const retryEgids=(results:readonly AddResult[]):number[]=>results.filter(r=>r.outcome==='retry').map(r=>r.egid);
/** After «Riprova»: the new results replace the earlier `retry` ones, the rest stays. */
export function mergeResults(earlier:readonly AddResult[],again:readonly AddResult[]):AddResult[]{
  const by=new Map(again.map(r=>[r.egid,r]));
  return earlier.map(r=>r.outcome==='retry'?by.get(r.egid)??r:r);
}

const ORDER:Outcome[]=['added','shared','already','not_found','no_municipality','failed','retry'];
const noun=(n:number,one:string,many:string)=>`${swissInt(n)} ${n===1?one:many}`;
const LINE:Record<Outcome,(n:number)=>string>={
  added:n=>`${noun(n,'edificio aggiunto','edifici aggiunti')}.`,
  shared:n=>n===1?'1 edificio aggiunto e condiviso: era già in un altro portafoglio.':`${swissInt(n)} edifici aggiunti e condivisi: erano già in un altro portafoglio.`,
  already:n=>n===1?'1 edificio era già nel portafoglio.':`${swissInt(n)} edifici erano già nel portafoglio.`,
  not_found:n=>`${noun(n,'edificio non trovato','edifici non trovati')} nel registro.`,
  no_municipality:n=>`${noun(n,'edificio senza Comune','edifici senza Comune')} nel registro: non si può aggiungere.`,
  failed:n=>`${noun(n,'edificio non aggiunto','edifici non aggiunti')}.`,
  retry:n=>`${noun(n,'edificio da riprovare','edifici da riprovare')}: troppe richieste o rete assente.`,
};
export type SummaryLine={outcome:Outcome;count:number;text:string;egids:number[];messages:string[]};
export function summaryLines(results:readonly AddResult[]):SummaryLine[]{
  const lines:SummaryLine[]=[];
  for(const outcome of ORDER){
    const rows=results.filter(r=>r.outcome===outcome);if(!rows.length)continue;
    lines.push({outcome,count:rows.length,text:LINE[outcome](rows.length),egids:rows.map(r=>r.egid),
      messages:[...new Set(rows.map(r=>r.message??'').filter(Boolean))]});
  }
  return lines;
}
export function summaryHeadline(results:readonly AddResult[]):string{
  const total=results.length,done=results.filter(r=>r.outcome!=='retry').length;
  if(done<total)return `Lotto interrotto: ${swissInt(done)} ${done===1?'edificio':'edifici'} su ${swissInt(total)} elaborati.`;
  return `Fatto: ${swissInt(total)} ${total===1?'edificio elaborato':'edifici elaborati'}.`;
}

/** The status of the rows that are in this portfolio now (added, shared or already there); the given map is not changed. */
export function afterBatch(status:ReadonlyMap<number,EgidStatus>,results:readonly AddResult[]):Map<number,EgidStatus>{
  const next=new Map(status);
  for(const r of results)if(r.outcome==='added'||r.outcome==='shared'||r.outcome==='already')next.set(r.egid,{known:true,in_portfolio:true,in_other:false});
  return next;
}

export const STATUS_CHUNK=50;
/** The status of the EGIDs of a page, in chunks of 50. A failed chunk is skipped (those rows stay selectable: the server answers 409 if they are in). */
export async function fetchStatuses(portfolioId:number,egids:readonly number[],
    get:(path:string)=>Promise<{items:EgidStatus[]}>):Promise<{status:Map<number,EgidStatus>;failed:boolean}>{
  const all=uniqueEgids(egids),status=new Map<number,EgidStatus>();let failed=false;
  for(let i=0;i<all.length;i+=STATUS_CHUNK){
    try{
      const r=await get(`/api/portfolio/${portfolioId}/egid-status?egids=${all.slice(i,i+STATUS_CHUNK).join(',')}`);
      for(const it of r.items)if(typeof it.egid==='number')status.set(it.egid,it);
    }catch{failed=true;}
  }
  return {status,failed};
}

/** The sentence after adding one building (building sheet). */
export function addedNote(r:AddResponse):string{
  let t=`«${r.name}» aggiunto al portafoglio`;
  if(r.shared&&!r.created)t+=' e condiviso con un altro portafoglio';
  t+='.';
  if(!r.located)t+=' Il registro non indica coordinate utilizzabili: non comparirà sulla mappa.';
  else if(r.coordinate_source==='ENTRANCE')t+=' Sulla mappa è al punto dell’ingresso: il registro non indica il punto dell’edificio.';
  return t;
}
