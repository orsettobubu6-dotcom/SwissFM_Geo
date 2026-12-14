/** v0.4.26 · Adding buildings from the search results (several at once) and from the register sheet (one). The rules and texts are in
 *  add-buildings-model.ts; here only the DOM and the calls. DOM API only (CSP). The server takes one EGID per call: the batch is sent in
 *  sequence from here, each with its own Idempotency-Key. */
import './add-buildings.css';
import {addedNote,afterBatch,allChosen,barText,canSelect,defaultEntryDate,fetchStatuses,mergeResults,pageSelectable,progressText,pruned,
  retryEgids,rowLabel,rowState,runBatch,summaryHeadline,summaryLines,toggled,validateEntryDate,
  type AddResponse,type AddResult,type EgidStatus} from './add-buildings-model';

export type AddHooks={
  request:<T>(path:string,init?:RequestInit)=>Promise<T>;
  portfolio:()=>number|null;portfolioName:()=>string;canAdd:()=>boolean;today:()=>string;
  notice:(message:string,kind?:'error')=>void;
  /** The portfolio panel and the numbers are read again. */
  reload:()=>Promise<void>|void;
  /** The map frames the buildings of the portfolio / reads the portfolio again (called once per batch). */
  reframe:()=>void;refreshMap:()=>void;
  select:(buildingId:number)=>void;
  /** Runs the search of the page shown again (the portfolio changed under the results). */
  rerunSearch:()=>void;
};
let hooks:AddHooks|null=null;
export function initAddBuildings(h:AddHooks){hooks=h;}

const el=<K extends keyof HTMLElementTagNameMap>(tag:K,cls?:string,text?:string)=>{
  const e=document.createElement(tag);if(cls)e.className=cls;if(text!==undefined)e.textContent=text;return e;};

/** The one place that sends an EGID to the server. */
function post(body:{portfolio_id:number;egid:number;valid_from:string},key:string):Promise<AddResponse>{
  return hooks!.request<AddResponse>('/api/buildings/add',{method:'POST',headers:{'Idempotency-Key':key},body:JSON.stringify(body)});
}
const newKey=()=>crypto.randomUUID()+'-bd';

/* ---------------------------------------------------------------- search results (several buildings) */
type Row={egid:number;root:HTMLElement;pick:HTMLInputElement;go:HTMLButtonElement;state:HTMLElement;name:string};
type Page={pid:number;rows:Row[];status:Map<number,EgidStatus>;ready:boolean;selection:Set<number>;running:boolean;stop:boolean;
  results:AddResult[];bar:HTMLFormElement|null;ui:{text:HTMLElement;date:HTMLInputElement;go:HTMLButtonElement;all:HTMLButtonElement;
  stop:HTMLButtonElement;progress:HTMLElement;problem:HTMLElement;summary:HTMLElement}|null};
let page:Page|null=null;
const barOf=()=>document.getElementById('add-bar');

/** A new page of results (or a new search): the selection and the bar of the earlier page are gone. */
export function clearPage(){page=null;barOf()?.remove();}
export function beginPage():boolean{
  clearPage();
  const pid=hooks?.portfolio()??null;
  if(!hooks||!hooks.canAdd()||pid===null)return false;
  page={pid,rows:[],status:new Map(),ready:false,selection:new Set(),running:false,stop:false,results:[],bar:null,ui:null};
  return true;
}
/** The portfolio was changed: the results show the state for the old one, so the same search runs again. */
export function portfolioChanged(){
  if(page&&hooks&&page.pid!==(hooks.portfolio()??null))hooks.rerunSearch();
}
/** Adds the box, the state and the «+» to one row of the results. `root` holds the row's own button; `name` is the address, for the screen reader. */
export function attachRow(root:HTMLElement,egid:number,name:string){
  const p=page;if(!p)return;
  root.classList.add('add-row');
  const pickLabel=el('label','add-pick');
  const pick=el('input');pick.type='checkbox';pick.disabled=true;pick.setAttribute('aria-label',`Scegli ${name}`);
  pickLabel.append(pick);
  const side=el('div','add-side');
  const state=el('span','add-state','Controllo del portafoglio…');
  const go=el('button','add-plus','+ Aggiungi');go.type='button';go.disabled=true;
  go.setAttribute('aria-label',`Aggiungi ${name} al portafoglio`);
  side.append(state,go);
  root.prepend(pickLabel);root.append(side);
  const row:Row={egid,root,pick,go,state,name};p.rows.push(row);
  pick.addEventListener('change',()=>{if(page!==p)return;p.selection=toggled(p.selection,egid);syncPage(p);});
  go.addEventListener('click',()=>void submit(p,[egid]));
}
/** All rows are on the page: read the state of their EGIDs (one call per 50) and put the bar below the list. */
export async function endPage(list:HTMLElement){
  const p=page;if(!p||!p.rows.length)return;
  buildBar(p);list.after(p.bar!);
  const read=await fetchStatuses(p.pid,p.rows.map(r=>r.egid),path=>hooks!.request(path));
  if(page!==p)return;
  p.status=read.status;p.ready=true;syncPage(p);
  if(read.failed)p.ui!.problem.textContent='Non è stato possibile controllare quali edifici sono già nel portafoglio: se uno c’è già, lo dirà il riepilogo.';
}
function syncPage(p:Page){
  const egids=p.rows.map(r=>r.egid),open=pageSelectable(egids,p.status);
  p.selection=pruned(p.selection,open);
  for(const r of p.rows){
    const st=rowState(p.status.get(r.egid)),can=p.ready&&canSelect(st)&&!p.running;
    r.pick.parentElement!.hidden=p.ready&&!canSelect(st);r.go.hidden=p.ready&&!canSelect(st);
    r.pick.disabled=!can;r.go.disabled=!can;r.pick.checked=p.selection.has(r.egid);
    r.root.dataset.addState=p.ready?st:'';
    const label=p.ready?rowLabel(st):'Controllo del portafoglio…';
    r.state.textContent=label??'';r.state.hidden=!label;r.state.dataset.kind=p.ready?st:'';
  }
  const u=p.ui;if(!u)return;
  u.text.textContent=barText(p.selection.size,hooks!.portfolioName());
  u.go.disabled=p.running||p.selection.size===0;
  u.all.hidden=open.length===0;u.all.disabled=p.running;
  u.all.textContent=allChosen(p.selection,open)?'Togli la scelta':'Scegli tutti nella pagina';
  u.stop.hidden=!p.running;u.date.disabled=p.running;
}
function buildBar(p:Page){
  const bar=el('form','add-building add-bar');bar.id='add-bar';bar.setAttribute('aria-label','Aggiungere edifici al portafoglio');
  const text=el('p','add-bar-text');
  const dateLabel=el('label','','Nel portafoglio dal');
  const date=el('input');date.type='date';date.required=true;date.max=hooks!.today();date.value=defaultEntryDate(hooks!.today());
  dateLabel.append(date);
  const buttons=el('div','add-bar-buttons');
  const go=el('button','add-go','Aggiungi');go.type='submit';go.disabled=true;
  const all=el('button','add-link','Scegli tutti nella pagina');all.type='button';
  const stop=el('button','add-link','Interrompi');stop.type='button';stop.hidden=true;
  buttons.append(go,all,stop);
  const problem=el('p','add-problem');problem.setAttribute('role','alert');
  const progress=el('p','add-progress');progress.setAttribute('role','status');progress.setAttribute('aria-live','polite');progress.tabIndex=-1;progress.hidden=true;
  const summary=el('div','add-summary');summary.tabIndex=-1;summary.hidden=true;
  bar.append(text,dateLabel,buttons,problem,progress,summary);
  bar.addEventListener('submit',ev=>{ev.preventDefault();void submit(p,[...p.selection]);});
  all.addEventListener('click',()=>{const open=pageSelectable(p.rows.map(r=>r.egid),p.status);
    p.selection=allChosen(p.selection,open)?new Set():new Set(open);syncPage(p);});
  stop.addEventListener('click',()=>{p.stop=true;stop.disabled=true;});
  date.addEventListener('input',()=>{problem.textContent='';});
  p.bar=bar;p.ui={text,date,go,all,stop,progress,problem,summary};
  syncPage(p);
}
/** Sends `egids` (already in this page's selection or one «+»), shows the progress and then the summary. */
async function submit(p:Page,egids:number[],again?:AddResult[]){
  const u=p.ui;if(!u||!hooks||p.running||!egids.length)return;
  const bad=validateEntryDate(u.date.value,hooks.today());
  if(bad){u.problem.textContent=bad;u.date.focus();return;}
  if((hooks.portfolio()??null)!==p.pid){hooks.notice('Il portafoglio è cambiato: ripeti la ricerca.','error');return;}
  u.problem.textContent='';u.summary.hidden=true;
  p.running=true;p.stop=false;u.stop.disabled=false;u.progress.hidden=false;u.progress.textContent=progressText(0,egids.length)+'…';syncPage(p);u.progress.focus();
  let results:AddResult[];
  try{
    results=await runBatch({egids,portfolioId:p.pid,validFrom:u.date.value,post,newKey,shouldStop:()=>p.stop,
      onProgress:(d,t)=>{u.progress.textContent=`Aggiunta in corso: ${progressText(d,t)}…`;}});
  }finally{p.running=false;}
  p.results=again?mergeResults(again,results):results;
  p.status=afterBatch(p.status,results);
  p.selection=pruned(p.selection,pageSelectable(p.rows.map(r=>r.egid),p.status));
  u.progress.hidden=true;syncPage(p);renderSummary(p);
  hooks.notice(summaryHeadline(p.results));
  if(results.some(r=>r.outcome==='added'||r.outcome==='shared')){
    hooks.reframe();
    try{await hooks.reload();}catch{/* the panel has its own error line */}
    hooks.refreshMap();
  }
}
function renderSummary(p:Page){
  const u=p.ui!,box=u.summary;box.replaceChildren();box.hidden=false;
  box.append(el('h4','add-summary-title',summaryHeadline(p.results)));
  const ul=el('ul');
  for(const l of summaryLines(p.results)){
    const li=el('li','',l.text);li.dataset.outcome=l.outcome;
    if(l.outcome!=='added'&&l.outcome!=='shared'&&l.outcome!=='already'){
      const detail=[l.egids.length<=10?'EGID '+l.egids.join(', '):'',...l.messages].filter(Boolean).join(' · ');
      if(detail)li.append(el('small','',' '+detail));
    }
    ul.append(li);
  }
  box.append(ul);
  const rest=retryEgids(p.results);
  if(rest.length){
    const retry=el('button','add-go','Riprova');retry.type='button';
    retry.setAttribute('aria-label',`Riprova con i ${rest.length} edifici rimasti`);
    retry.addEventListener('click',()=>void submit(p,rest,p.results));
    box.append(retry);
  }
  box.focus();
}

/* ---------------------------------------------------------------- register sheet (one building) */
/** On a building found in the federal register: the administrator, or the manager of that portfolio, puts it in the selected portfolio (same sending as the search). */
export function renderSingleAdd(target:HTMLElement,egid:number){
  if(!hooks||!hooks.canAdd())return;
  const pid=hooks.portfolio();
  const box=el('div','add-building');
  const btn=el('button','add-go');btn.type='button';
  const note=el('p','hint');
  const since=el('label','','Nel portafoglio dal');
  const input=el('input');input.type='date';input.required=true;input.max=hooks.today();input.value=defaultEntryDate(hooks.today());since.append(input);
  const problem=el('p','add-problem');problem.setAttribute('role','alert');
  if(pid===null){btn.textContent='Aggiungi al portafoglio';btn.disabled=true;
    note.textContent='Prima seleziona o crea un portafoglio nella scheda «Portafoglio».';}
  else{btn.textContent=`Aggiungi a «${hooks.portfolioName()}»`;
    note.textContent='L’edificio viene letto dal registro federale (se non è già nella banca dati) e salvato. Budget e fatture si potranno registrare per gli esercizi a partire dalla data indicata; l’amministratore può correggerla in seguito.';}
  btn.addEventListener('click',async()=>{
    const h=hooks!;if(pid===null)return;
    const bad=validateEntryDate(input.value,h.today());
    if(bad){problem.textContent=bad;input.focus();return;}
    problem.textContent='';btn.disabled=true;
    const [r]=await runBatch({egids:[egid],portfolioId:pid,validFrom:input.value,post,newKey});
    if((r.outcome==='added'||r.outcome==='shared')&&r.response){
      h.reframe();h.notice(addedNote(r.response));
      box.replaceChildren(el('p','hint','Edificio nel portafoglio.'));
      try{await h.reload();}catch{/* the panel has its own error line */}
      h.refreshMap();h.select(r.response.building_id);
    }else if(r.outcome==='already'){
      box.replaceChildren(el('p','hint','Edificio già nel portafoglio.'));
      void h.reload();
    }else{
      const line=summaryLines([r])[0];
      h.notice('Edificio non aggiunto. '+(r.message??line.text),'error');btn.disabled=false;
    }
  });
  if(pid!==null)box.append(since);
  box.append(problem,btn,note);target.prepend(box);
}
