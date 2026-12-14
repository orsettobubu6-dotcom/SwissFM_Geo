/** v0.4.7 · the arithmetic and the search behind the invoice window, without any DOM so that it can be tested alone.
 *  Amounts are whole rappen everywhere: a split must add up to the invoice to the last cent. */

import {chf,fromRappen} from './ui-format.ts';

export type InvoiceBuilding={id:number;name:string;municipality:string;egid:number|null;area_gf_m2?:number|null};

/** Amount as typed in Switzerland (1'234.50, 1 234,50, 1234.5) → "1234.50"; null when it is not an amount. */
export function normalizeAmount(text:string):string|null{
  let t=text.trim().replace(/^chf\s*/i,'').replace(/[’'`\s ]/g,'');
  if(/^\d+,\d{1,2}$/.test(t))t=t.replace(',','.');
  if(!/^\d{1,9}(\.\d{1,2})?$/.test(t))return null;
  const [a,b='']=t.split('.');return `${Number(a)}.${(b+'00').slice(0,2)}`;
}
export function toRappen(text:string):number|null{const n=normalizeAmount(text);if(n===null)return null;const [a,b]=n.split('.');return Number(a)*100+Number(b);}
/** Raw text of a rappen amount («1250.50»): input fields and payloads only, never screen text (screen text: chf(fromRappen(rp),2) from ui-format). */
export function rappenText(rappen:number):string{const s=Math.abs(rappen);return `${rappen<0?'-':''}${Math.floor(s/100)}.${String(s%100).padStart(2,'0')}`;}
/** Equal parts; the cents that do not divide go to the first buildings, one each. Always adds up to the total. */
export function splitEqual(total:number,count:number):number[]{
  if(count<=0)return [];const base=Math.floor(total/count);const rest=total-base*count;
  return Array.from({length:count},(_,i)=>base+(i<rest?1:0));
}
/** In proportion to the areas (largest-remainder method). Null when an area is missing or not positive: no guess is made. */
export function splitByArea(total:number,areas:ReadonlyArray<number|null|undefined>):number[]|null{
  if(!areas.length||areas.some(a=>a==null||!(a>0)||!Number.isFinite(a)))return null;
  const sum=(areas as number[]).reduce((x,y)=>x+y,0);
  const exact=(areas as number[]).map(a=>total*a/sum);const parts=exact.map(Math.floor);
  let rest=total-parts.reduce((x,y)=>x+y,0);
  const order=exact.map((v,i)=>({i,frac:v-Math.floor(v)})).sort((x,y)=>y.frac-x.frac||x.i-y.i);
  for(let k=0;rest>0;k=(k+1)%order.length,rest--)parts[order[k].i]++;
  return parts;
}
const fold=(v:string)=>v.normalize('NFD').replace(/[\u0300-\u036f]/g,'').toLowerCase().trim();
/** Buildings whose name (which holds the address), municipality or EGID contain every word typed; names starting with it first. */
export function searchBuildings<T extends InvoiceBuilding>(query:string,buildings:readonly T[],limit=8):T[]{
  const words=fold(query).split(/\s+/).filter(Boolean);if(!words.length)return [];
  const first=words[0];
  return buildings.map(b=>({b,text:fold(`${b.name} ${b.municipality} ${b.egid??''}`)}))
    .filter(x=>words.every(w=>x.text.includes(w)))
    .sort((x,y)=>Number(y.text.startsWith(first))-Number(x.text.startsWith(first))||x.b.name.localeCompare(y.b.name,'it'))
    .slice(0,limit).map(x=>x.b);
}
/** What the list under the search field shows: with a query, the matches (name, address, municipality, EGID);
 *  without one, the buildings used most recently first and then the rest in alphabetical order. */
export function listBuildings<T extends InvoiceBuilding>(query:string,buildings:readonly T[],recent:readonly number[],limit=8):Array<{building:T;recent:boolean}>{
  const isRecent=(b:T)=>recent.includes(b.id);
  if(query.trim()!=='')return searchBuildings(query,buildings,limit).map(b=>({building:b,recent:isRecent(b)}));
  const first=recent.map(id=>buildings.find(b=>b.id===id)).filter((b):b is T=>b!==undefined);
  const rest=buildings.filter(b=>!isRecent(b)).sort((a,b)=>a.name.localeCompare(b.name,'it'));
  return [...first,...rest].slice(0,limit).map(b=>({building:b,recent:isRecent(b)}));
}
export type SplitMode='equal'|'area'|'manual';
export type SplitState={ok:boolean;parts:number[];assigned:number;difference:number;message:string};
/** The shares for the chosen mode, with the sentence shown under them. `manual` are the amounts typed, in rappen (null = not valid). */
export function split(total:number|null,mode:SplitMode,areas:ReadonlyArray<number|null|undefined>,manual:ReadonlyArray<number|null>):SplitState{
  const n=areas.length;
  if(total===null||total<=0)return {ok:false,parts:Array(n).fill(0),assigned:0,difference:0,message:'Scrivere prima l’importo della fattura.'};
  if(n<=1)return {ok:true,parts:[total],assigned:total,difference:0,message:''};
  if(mode==='equal'){const parts=splitEqual(total,n);return {ok:true,parts,assigned:total,difference:0,message:`${n} parti uguali: ${chf(fromRappen(total),2)} in tutto.`};}
  if(mode==='area'){
    const parts=splitByArea(total,areas);
    if(parts===null)return {ok:false,parts:Array(n).fill(0),assigned:0,difference:total,message:'Riparto per superficie non possibile: manca la superficie di almeno un edificio.'};
    return {ok:true,parts,assigned:total,difference:0,message:`In proporzione alla superficie lorda registrata: ${chf(fromRappen(total),2)} in tutto.`};
  }
  if(manual.some(v=>v===null||v<=0))return {ok:false,parts:manual.map(v=>v??0),assigned:manual.reduce((x:number,y)=>x+(y??0),0),difference:0,message:'Ogni edificio deve avere un importo maggiore di zero.'};
  const parts=manual as number[];const assigned=parts.reduce((x,y)=>x+y,0);const difference=total-assigned;
  return {ok:difference===0,parts,assigned,difference,
    message:difference===0?`Attribuiti ${chf(fromRappen(assigned),2)}: il totale torna.`:difference>0?`Attribuiti ${chf(fromRappen(assigned),2)} su ${chf(fromRappen(total),2)}: mancano ${chf(fromRappen(difference),2)}.`:`Attribuiti ${chf(fromRappen(assigned),2)} su ${chf(fromRappen(total),2)}: ${chf(fromRappen(-difference),2)} di troppo.`};
}
