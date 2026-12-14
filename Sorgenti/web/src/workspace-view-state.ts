/** Serialisable gestionale view-state (v0.4.0). Pure: no DOM. Used in the URL hash and history.state
 *  so a map visit can return to the exact page, filters, pills, search, sort, pagination,
 *  list/board mode, selected row and scroll position. */
export const VIEW_SECTIONS=['today','orders','plans','controls','alarms','costs','energy','state','diagnostics','registry'] as const;
export type ViewSection=typeof VIEW_SECTIONS[number];
export type WorkspaceViewState={
  v:1;
  section:ViewSection;
  portfolio:number|null;
  building:number|null;
  year:number;
  filter:string;
  chip:string;
  search:string;
  priority:string;
  overdue:boolean;
  page:number;
  view:'list'|'board';
  selected:number|null;
  planPage:number;
  planSelected:number|null;
  controlPage:number;
  controlSelected:number|null;
  alarmPage:number;
  alarmStatus:string;
  alarmSeverity:string;
  alarmSelected:number|null;
  invoiceFilter:string;
  invoicePage:number;
  invoiceSelected:number|null;
  /** v0.4.19: the state filter of the budgets in Costi ('all', 'draft', 'approved', 'withdrawn'). */
  budgetFilter?:string;
  energySelected:number|null;
  scroll:number;
};

const KEYS:Array<keyof WorkspaceViewState>=['v','section','portfolio','building','year','filter','chip','search',
  'priority','overdue','page','view','selected','planPage','planSelected','controlPage','controlSelected',
  'alarmPage','alarmStatus','alarmSeverity','alarmSelected','invoiceFilter','invoicePage','invoiceSelected','budgetFilter',
  'energySelected','scroll'];

const DEFAULTS:WorkspaceViewState={
  v:1,section:'today',portfolio:null,building:null,year:new Date().getFullYear(),
  filter:'ALL',chip:'OPEN',search:'',priority:'',overdue:false,page:1,view:'list',selected:null,
  planPage:1,planSelected:null,controlPage:1,controlSelected:null,
  alarmPage:1,alarmStatus:'',alarmSeverity:'',alarmSelected:null,
  invoiceFilter:'all',invoicePage:1,invoiceSelected:null,energySelected:null,scroll:0};

export function defaultViewState(partial?:Partial<WorkspaceViewState>):WorkspaceViewState{
  return {...DEFAULTS,...partial,v:1};
}

export function pageTitle(section:ViewSection):string{
  return section==='today'?'Oggi':section==='orders'?'Interventi':section==='plans'?'Piani periodici'
    :section==='controls'?'Controlli':section==='alarms'?'Allarmi':section==='costs'?'Costi'
    :section==='energy'?'Energia':section==='state'?'Stato e investimenti':section==='diagnostics'?'Diagnostica':section==='registry'?'Registro REA':'Gestionale';
}

function isSection(s:string):s is ViewSection{return (VIEW_SECTIONS as readonly string[]).includes(s);}

function num(v:string|null,fallback:number|null):number|null{
  if(v==null||v==='')return fallback;
  const n=Number(v);
  return Number.isFinite(n)?n:fallback;
}

const HASH_MAP:Record<ViewSection,string>={
  today:'oggi',orders:'interventi',plans:'piani',controls:'controlli',
  alarms:'allarmi',costs:'costi',energy:'energia',state:'stato',diagnostics:'diagnostica',registry:'registro'};
const PATH_MAP:Record<string,ViewSection>={
  oggi:'today',interventi:'orders','':'orders',piani:'plans',controlli:'controls',
  allarmi:'alarms',costi:'costs',energia:'energy',stato:'state',diagnostica:'diagnostics',registro:'registry'};

/** Hash path without query, e.g. #manutenzione/costi */
export function hashPath(section:ViewSection):string{
  const slug=HASH_MAP[section];
  return slug==='interventi'||slug===''?'#manutenzione':`#manutenzione/${slug}`;
}

export function serializeViewState(state:WorkspaceViewState):string{
  const s=defaultViewState(state);
  const q=new URLSearchParams();
  if(s.portfolio!=null)q.set('pf',String(s.portfolio));
  if(s.building!=null)q.set('b',String(s.building));
  if(s.year)q.set('yr',String(s.year));
  if(s.filter && s.filter!=='ALL')q.set('flt',s.filter);
  if(s.chip && s.chip!=='OPEN')q.set('chip',s.chip);
  if(s.search)q.set('q',s.search);
  if(s.priority)q.set('pri',s.priority);
  if(s.overdue)q.set('od','1');
  if(s.page>1)q.set('p',String(s.page));
  if(s.view==='board')q.set('view','board');
  if(s.selected!=null)q.set('sel',String(s.selected));
  if(s.planPage>1)q.set('pp',String(s.planPage));
  if(s.planSelected!=null)q.set('psel',String(s.planSelected));
  if(s.controlPage>1)q.set('cp',String(s.controlPage));
  if(s.controlSelected!=null)q.set('csel',String(s.controlSelected));
  if(s.alarmPage>1)q.set('ap',String(s.alarmPage));
  if(s.alarmStatus)q.set('ast',s.alarmStatus);
  if(s.alarmSeverity)q.set('asev',s.alarmSeverity);
  if(s.alarmSelected!=null)q.set('asel',String(s.alarmSelected));
  if(s.invoiceFilter && s.invoiceFilter!=='all')q.set('iflt',s.invoiceFilter);
  if(s.invoicePage>1)q.set('ip',String(s.invoicePage));
  if(s.invoiceSelected!=null)q.set('isel',String(s.invoiceSelected));
  if(s.budgetFilter && s.budgetFilter!=='all')q.set('bflt',s.budgetFilter);
  if(s.energySelected!=null)q.set('esel',String(s.energySelected));
  if(s.scroll>0)q.set('sc',String(Math.round(s.scroll)));
  const query=q.toString();
  return hashPath(s.section)+(query?'?'+query:'');
}

export function parseViewState(hash:string):WorkspaceViewState|null{
  if(!hash)return null;
  const raw=hash.startsWith('#')?hash.slice(1):hash;
  if(raw==='mappa'||raw.startsWith('mappa?'))return null;
  if(!raw.startsWith('manutenzione'))return null;
  const [path,queryString]=raw.split('?');
  const slug=path==='manutenzione'?'':path.slice('manutenzione/'.length);
  const section=PATH_MAP[slug];
  if(!section)return null;
  const q=new URLSearchParams(queryString||'');
  const year=num(q.get('yr'),DEFAULTS.year)??DEFAULTS.year;
  const view=q.get('view')==='board'?'board':'list';
  return defaultViewState({
    section,
    portfolio:num(q.get('pf'),null),
    building:num(q.get('b'),null),
    year,
    filter:q.get('flt')||'ALL',
    chip:q.get('chip')||'OPEN',
    search:q.get('q')||'',
    priority:q.get('pri')||'',
    overdue:q.get('od')==='1',
    page:Math.max(1,num(q.get('p'),1)??1),
    view,
    selected:num(q.get('sel'),null),
    planPage:Math.max(1,num(q.get('pp'),1)??1),
    planSelected:num(q.get('psel'),null),
    controlPage:Math.max(1,num(q.get('cp'),1)??1),
    controlSelected:num(q.get('csel'),null),
    alarmPage:Math.max(1,num(q.get('ap'),1)??1),
    alarmStatus:q.get('ast')||'',
    alarmSeverity:q.get('asev')||'',
    alarmSelected:num(q.get('asel'),null),
    invoiceFilter:q.get('iflt')||'all',
    invoicePage:Math.max(1,num(q.get('ip'),1)??1),
    invoiceSelected:num(q.get('isel'),null),
    budgetFilter:q.get('bflt')||'all',
    energySelected:num(q.get('esel'),null),
    scroll:Math.max(0,num(q.get('sc'),0)??0)
  });
}

/** Stable JSON clone used in history.state / sessionStorage. */
export function cloneViewState(state:WorkspaceViewState):WorkspaceViewState{
  const out=defaultViewState();
  for(const k of KEYS){
    const v=state[k];
    if(v!==undefined)(out as unknown as Record<string,unknown>)[k as string]=v;
  }
  out.v=1;
  if(!isSection(out.section))out.section='today';
  if(out.view!=='board')out.view='list';
  return out;
}

export function parseStoredViewState(raw:unknown):WorkspaceViewState|null{
  if(!raw||typeof raw!=='object')return null;
  const o=raw as Record<string,unknown>;
  if(o.v!==1||typeof o.section!=='string'||!isSection(o.section))return null;
  return cloneViewState(o as unknown as WorkspaceViewState);
}
