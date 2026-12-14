/** Pure model of the "Stato e investimenti" page (v0.3.18): labels, bar geometry, sentences. No DOM, testable with node.
 *  Grades, service lives and costs are statements made by people; here they are only sorted, added and put into words. */
import {chf,plural,swissMax} from './ui-format.ts';

export type Grade=1|2|3|4|5;
export type CondState='CRIT'|'WARN'|'OK'|'NODATA';
export type CondBuilding={id:number;name:string;municipality:string;components:number;unassessed:number;assessed_elements:number;grades:number[];
  /** Grades of the building elements, counted apart from the components (v0.3.19). */
  element_grades?:number[];past_unchecked?:number;stale_assessments?:number;plan_overdue_chf?:number;
  worst_grade:number|null;past_end_of_life:number;state:CondState;plan_approved_chf:number;plan_draft_chf:number;fund_chf:number|null;fund_as_of:string|null;fund_document:string|null};
export type CondComponent={asset_id:number;building_id:number;name:string;criticality:string;grade:number|null;grade_source:'ASSESSMENT'|'INITIAL'|null;
  assessed_on:string|null;assessor:string|null;note:string|null;installed_year:number|null;installed_year_from_sheet:number|null;expected_life_years:number|null;
  end_of_life_year:number|null;age_years:number|null;life_used_percent:number|null;past_end_of_life:boolean;replacement_cost_chf:number|null;lifecycle_basis:string|null;
  life_status?:'UNKNOWN'|'WITHIN'|'PAST_ASSESSED'|'PAST_UNCHECKED';severity?:0|1|2;stale?:boolean};
export type CondElement={code:string;label:string;grade:number|null;assessed_on:string|null;assessor:string|null;note:string|null;stale?:boolean};
export type PlanYear={year:number;approved_chf:number;draft_chf:number;end_of_life_components:number;end_of_life_cost_chf:number;end_of_life_without_cost:number};
export type PlanItem={id:number;building_id:number;building:string;asset_id:number|null;asset:string|null;title:string;planned_year:number;amount_chf:number;
  priority:'NECESSARY'|'RECOMMENDED'|'OPTIONAL';reason:string;status:'DRAFT'|'APPROVED'|'WITHDRAWN'|'COMPLETED';withdrawn_note:string|null;evidence_ref:string;
  created_by_name:string|null;created_at:string;can_approve:boolean;can_withdraw:boolean;
  completed_on?:string|null;actual_chf?:number|null;work_order_id?:number|null;completion_ref?:string|null;overdue?:boolean;can_complete?:boolean};
export type FundRow={id?:number;as_of:string;balance_chf:number;document_ref:string;withdrawn?:boolean;withdrawn_reason?:string|null;can_withdraw?:boolean};
export type CondBoard={portfolio_id:number;as_of:string;ready:boolean;reason?:string;scale:Array<{grade:number;label:string}>;elements:Array<{code:string;label:string}>;
  horizon?:{from:number;to:number};review_after_years?:number;capex_invoiced?:{year:number;rows:number;amount_chf:number};buildings?:CondBuilding[];
  selected?:{building_id:number;name:string;components:CondComponent[];elements:CondElement[];fund_history:FundRow[]}|null;
  plan?:{years:PlanYear[];items:PlanItem[];overdue_chf?:number;completed_chf?:number;already_past?:{components:number;cost_chf:number}};note?:string};

export const GRADE_LABEL:Record<number,string>={1:'Ottimo',2:'Buono',3:'Discreto',4:'Scadente',5:'Critico'};
export const GRADE_HINT:Record<number,string>={1:'nuovo o come nuovo',2:'nessun intervento previsto',3:'usura normale, da sorvegliare',4:'intervento da pianificare a breve',5:'a fine vita o fuori servizio'};
export const STATE_LABEL:Record<CondState,string>={CRIT:'Intervento necessario',WARN:'Da pianificare o rivalutare',OK:'In ordine',NODATA:'Non valutato'};
export const STATE_TONE:Record<CondState,'crit'|'warn'|'ok'|'neutral'>={CRIT:'crit',WARN:'warn',OK:'ok',NODATA:'neutral'};
export const PRIORITY_LABEL:Record<PlanItem['priority'],string>={NECESSARY:'Necessario',RECOMMENDED:'Consigliato',OPTIONAL:'Facoltativo'};
export const PRIORITY_TONE:Record<PlanItem['priority'],'crit'|'warn'|'neutral'>={NECESSARY:'crit',RECOMMENDED:'warn',OPTIONAL:'neutral'};
export const ITEM_STATUS:Record<PlanItem['status'],{label:string;tone:'ok'|'warn'|'neutral'}>={APPROVED:{label:'Approvato',tone:'ok'},DRAFT:{label:'In bozza',tone:'warn'},WITHDRAWN:{label:'Ritirato',tone:'neutral'},COMPLETED:{label:'Realizzato',tone:'neutral'}};
export const CRITICALITY_LABEL:Record<string,string>={UNASSESSED:'',LOW:'criticità bassa',MEDIUM:'criticità media',HIGH:'criticità alta',CRITICAL:'impianto critico'};
export function gradeText(grade:number|null):string{return grade===null?'Non valutato':`${grade} · ${GRADE_LABEL[grade]??''}`;}
export function gradeTone(grade:number|null):'ok'|'neutral'|'warn'|'crit'|'none'{return grade===null?'none':grade>=5?'crit':grade===4?'warn':grade===3?'neutral':'ok';}

/** Five segments (grade 1→5) in % of the bar; an empty distribution gives no segment at all. */
export function gradeSegments(grades:ReadonlyArray<number>):Array<{grade:number;count:number;percent:number}>{
  const total=grades.reduce((a,b)=>a+b,0);if(total<=0)return [];
  return grades.map((count,i)=>({grade:i+1,count,percent:Math.round(count/total*1000)/10})).filter(s=>s.count>0);
}
export function buildingSentence(b:CondBuilding):string{
  if(b.worst_grade===null)return b.components?`${plural(b.components,'componente','componenti')}, nessuno ancora valutato.`:'Nessun componente registrato e nessun elemento valutato.';
  const e=b.element_grades??[];
  const bad=(b.grades[3]??0)+(b.grades[4]??0)+(e[3]??0)+(e[4]??0);
  const parts=[bad?`${plural(bad,'voce','voci')} in stato scadente o critico`:`Stato peggiore: ${GRADE_LABEL[b.worst_grade].toLowerCase()}`];
  // Beyond the stated life is said with what it means: looked at again and found in order, or still to be looked at.
  if(b.past_end_of_life){const unchecked=b.past_unchecked??b.past_end_of_life;
    parts.push(`${b.past_end_of_life} oltre la vita utile dichiarata`+(unchecked?` (${unchecked} da rivalutare)`:' (già rivalutati)'));}
  if(b.unassessed)parts.push(`${b.unassessed} da valutare`);
  if(b.stale_assessments)parts.push(`${plural(b.stale_assessments,'valutazione','valutazioni')} da aggiornare`);
  return parts.join(' · ')+'.';
}
/** What "beyond the stated life" means for one component, in words. Empty inside the stated life. */
export function lifeNote(c:Pick<CondComponent,'life_status'|'grade'>):string{
  return c.life_status==='PAST_UNCHECKED'?'da rivalutare: nessuna valutazione dopo la fine vita':c.life_status==='PAST_ASSESSED'&&(c.grade??9)<=3?'rivalutato dopo la fine vita: resta in servizio':'';
}
/** Life bar of one component: how much of the stated life is gone. Without both statements there is no bar. */
export function lifeBar(c:Pick<CondComponent,'life_used_percent'|'past_end_of_life'>):{percent:number;tone:'ok'|'warn'|'crit'}|null{
  if(c.life_used_percent===null)return null;
  return {percent:Math.max(2,Math.min(100,c.life_used_percent)),tone:c.past_end_of_life?'crit':c.life_used_percent>=85?'warn':'ok'};
}
export function lifeText(c:Pick<CondComponent,'installed_year'|'installed_year_from_sheet'|'expected_life_years'|'end_of_life_year'|'age_years'|'past_end_of_life'>,thisYear:number):string{
  if(c.installed_year===null||c.expected_life_years===null||c.end_of_life_year===null)
    return c.installed_year_from_sheet?`Installato nel ${c.installed_year_from_sheet} · vita utile non dichiarata`:'Vita utile non dichiarata';
  const left=c.end_of_life_year-thisYear;
  const tail=left<0?`fine vita nel ${c.end_of_life_year}, superata da ${plural(-left,'anno','anni')}`:left===0?'fine vita quest’anno':`fine vita nel ${c.end_of_life_year}, tra ${plural(left,'anno','anni')}`;
  return `${plural(c.age_years??0,'anno','anni')} su ${c.expected_life_years} · ${tail}`;
}
/** Worst first: beyond stated life, then by grade (ungraded last), then by name. */
export function sortComponents(list:ReadonlyArray<CondComponent>):CondComponent[]{
  return [...list].sort((a,b)=>Number(b.past_end_of_life)-Number(a.past_end_of_life)||(b.grade??0)-(a.grade??0)||a.name.localeCompare(b.name,'it'));
}
export function planTotals(years:ReadonlyArray<PlanYear>){
  const t={approved:0,draft:0,endOfLifeCost:0,endOfLifeComponents:0,endOfLifeWithoutCost:0};
  for(const y of years){t.approved+=Math.round(y.approved_chf*100);t.draft+=Math.round(y.draft_chf*100);t.endOfLifeCost+=Math.round(y.end_of_life_cost_chf*100);
    t.endOfLifeComponents+=y.end_of_life_components;t.endOfLifeWithoutCost+=y.end_of_life_without_cost;}
  return {approved:t.approved/100,draft:t.draft/100,endOfLifeCost:t.endOfLifeCost/100,endOfLifeComponents:t.endOfLifeComponents,endOfLifeWithoutCost:t.endOfLifeWithoutCost};
}
function niceMax(v:number):number{
  if(v<=0)return 1000;const p=Math.pow(10,Math.floor(Math.log10(v)));
  for(const m of [1,2,2.5,5,10])if(m*p>=v)return m*p;return 10*p;
}
export const PLAN_BOX={x0:56,x1:740,y0:190,y1:20};
/** Stacked bar per year (approved below, drafts above) and, apart, the replacement cost stated for components reaching their end of life. */
export function planChart(years:ReadonlyArray<PlanYear>){
  const B=PLAN_BOX;const max=niceMax(Math.max(0,...years.map(y=>Math.max(y.approved_chf+y.draft_chf,y.end_of_life_cost_chf))));
  const slot=(B.x1-B.x0)/Math.max(1,years.length);const width=Math.round(slot*0.5*10)/10;const h=(v:number)=>Math.round(v/max*(B.y0-B.y1)*10)/10;
  const bars=years.map((y,i)=>{
    const x=Math.round((B.x0+slot*i+(slot-width)/2)*10)/10;const a=h(y.approved_chf),d=h(y.draft_chf);
    return {year:y.year,x,width,center:Math.round((x+width/2)*10)/10,approved:{y:Math.round((B.y0-a)*10)/10,height:a},draft:{y:Math.round((B.y0-a-d)*10)/10,height:d},
      total:y.approved_chf+y.draft_chf,marker:y.end_of_life_cost_chf>0?Math.round((B.y0-h(y.end_of_life_cost_chf))*10)/10:null,endOfLife:y.end_of_life_components};
  });
  return {max,ticks:[0,max/2,max],bars};
}
export function axisLabel(v:number):string{return v>=1_000_000?`${swissMax(Math.round(v/100_000)/10,1)} mio`:v>=1000?`${Math.round(v/1000)}k`:String(v);}
/** Fund next to the approved plan: two stated figures and their ratio, nothing more. */
export function fundSentence(fund:number|null,asOf:string|null,approved:number,horizon:{from:number;to:number}):string{
  if(fund===null)return 'Nessun saldo del fondo di rinnovamento registrato.';
  const date=asOf&&asOf.length>=10?`${asOf.slice(8,10)}.${asOf.slice(5,7)}.${asOf.slice(0,4)}`:'—';
  if(approved<=0)return `Fondo di rinnovamento ${chf(fund)} al ${date}. Nessun investimento approvato tra ${horizon.from} e ${horizon.to}.`;
  return `Fondo di rinnovamento ${chf(fund)} al ${date}: pari al ${Math.round(fund/approved*100)}% del piano approvato ${horizon.from}–${horizon.to} (${chf(approved)}).`;
}
/** Items of the plan grouped by year; inside a year what is still to do comes first, then done, then withdrawn. The total counts only what is still to do. */
export function groupItems(items:ReadonlyArray<PlanItem>):Array<{year:number;items:PlanItem[];total:number;overdue:boolean}>{
  const by=new Map<number,PlanItem[]>();for(const i of items){const l=by.get(i.planned_year)??[];l.push(i);by.set(i.planned_year,l);}
  const rank=(i:PlanItem)=>i.status==='WITHDRAWN'?2:i.status==='COMPLETED'?1:0;
  return [...by.entries()].sort((a,b)=>a[0]-b[0]).map(([year,list])=>({year,
    items:list.sort((a,b)=>rank(a)-rank(b)||b.amount_chf-a.amount_chf),
    total:list.filter(i=>rank(i)===0).reduce((a,i)=>a+Math.round(i.amount_chf*100),0)/100,overdue:list.some(i=>i.overdue===true)}));
}
/** One line saying how a carried-out investment ended against its estimate. */
export function completionText(i:Pick<PlanItem,'completed_on'|'actual_chf'|'amount_chf'|'completion_ref'>):string{
  const d=i.completed_on&&i.completed_on.length>=10?`${i.completed_on.slice(8,10)}.${i.completed_on.slice(5,7)}.${i.completed_on.slice(0,4)}`:'—';
  if(i.actual_chf===null||i.actual_chf===undefined)return `Realizzato il ${d} · consuntivo non dichiarato (preventivo ${chf(i.amount_chf)})`;
  const diff=Math.round((i.actual_chf-i.amount_chf)*100)/100;
  const tail=diff===0?'pari al preventivo':diff>0?`${chf(diff)} sopra il preventivo`:`${chf(-diff)} sotto il preventivo`;
  return `Realizzato il ${d} · consuntivo ${chf(i.actual_chf,i.actual_chf%1?2:0)}, ${tail}`;
}
const csvCell=(v:string|number|null|undefined)=>{const raw=v===null||v===undefined?'':String(v);const t=/^[=+\-@\t\r]/.test(raw)?`'${raw}`:raw;return /[";\n\r]/.test(t)?`"${t.replace(/"/g,'""')}"`:t;};
/** Semicolon CSV of the plan for the municipality's files; amounts with a dot and two decimals; formula characters neutralised. */
export function planCsv(items:ReadonlyArray<PlanItem>):string{
  const head=['anno_previsto','edificio','componente','intervento','priorita','importo_chf','stato','data_realizzazione','consuntivo_chf','motivazione','riferimento','proposto_da'];
  const rows=items.map(i=>[i.planned_year,csvCell(i.building),csvCell(i.asset),csvCell(i.title),PRIORITY_LABEL[i.priority],i.amount_chf.toFixed(2),
    i.overdue?'Approvato, in ritardo':ITEM_STATUS[i.status].label,i.completed_on??'',i.actual_chf===null||i.actual_chf===undefined?'':i.actual_chf.toFixed(2),
    csvCell(i.reason),csvCell(i.evidence_ref),csvCell(i.created_by_name)].join(';'));
  return [head.join(';'),...rows].join('\r\n')+'\r\n';
}
export function boardKpis(buildings:ReadonlyArray<CondBuilding>,years:ReadonlyArray<PlanYear>){
  const g=[0,0,0,0,0],e=[0,0,0,0,0];let components=0,unassessed=0,past=0,pastUnchecked=0,stale=0;
  for(const b of buildings){b.grades.forEach((n,i)=>{g[i]+=n;});(b.element_grades??[]).forEach((n,i)=>{e[i]+=n;});
    components+=b.components;unassessed+=b.unassessed;past+=b.past_end_of_life;pastUnchecked+=b.past_unchecked??b.past_end_of_life;stale+=b.stale_assessments??0;}
  const t=planTotals(years);
  return {grades:g,elementGrades:e,components,unassessed,past,pastUnchecked,stale,bad:g[3]+g[4]+e[3]+e[4],assessed:g.concat(e).reduce((a,b)=>a+b,0),approved:t.approved,draft:t.draft};
}
