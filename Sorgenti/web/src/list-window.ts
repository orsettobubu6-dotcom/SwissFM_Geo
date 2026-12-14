/** v0.4.15 · One window for long lists: every page of "Da approvare" (read from the server, 25 lines at a time)
 *  and the schedule of the contracts of the portfolio. Rows open the same places the short lists of "Oggi" open. */
import {APPROVAL_TITLE,SCHEDULE_FILTERS,approvalCountLabel,keyPagesBack,keyPagesForward,keyPagesLabel,keyPagesStart,monthLabel,pageLabel,pageSlice,scheduleCounts,scheduleDate,scheduleList,scheduleText,
  type ApprovalKind,type KeyPages,type ScheduleBoard,type ScheduleFilter} from './list-model';
import {contractAlertText,contractAlertTone,type ContractAlert} from './maintenance-model';
import {decisionSummary} from './contract-model';
import {chf,swissInt} from './ui-format';
import {createScopeLine,keepRows,mapScope,markRow,scheduleWindow} from './page-map';

type Invoice={id:number;building_id?:number|null;supplier:string;document_ref:string;document_type:string;document_date:string;gross_chf:string;created_by_you:boolean};
type Budget={id:number;fiscal_year:number;cost_type:string;amount_chf:string;building_name:string|null;created_by_you:boolean};
type Investment={id:number;building_id:number;building_name:string|null;title:string;planned_year:number;amount_chf:string;created_by_you:boolean};
/** v0.4.19: `next` is where the following page starts (after the last line of this one); `before` counts the lines ahead of this page now. */
type Page<T>={kind:string;page:number;page_size:number;total:number;has_more:boolean;items:T[];next?:string|null;before?:number};
export type ListHooks={
  request:<T>(path:string)=>Promise<T>;portfolio:()=>number|null;portfolioName:()=>string;errorText:(e:unknown)=>string;
  invoiceActions:(d:{id:number;label:string;created_by_you:boolean})=>HTMLElement;decisionActions:(c:ContractAlert)=>HTMLElement;
  openCosts:(year:number,budgets:boolean)=>void;openState:(building:number|null)=>void;openContract:(building:number)=>void;
};
const SIZE=25;
let h:ListHooks|null=null;
let mode:'approvals'|'schedule'|null=null,kind:Exclude<ApprovalKind,'orders'>='invoices',page=1,filter:ScheduleFilter='SOON',query='',seq=0,pid:number|null=null;
let board:ScheduleBoard|null=null,timer:number|undefined;
let scopeLine:ReturnType<typeof createScopeLine>|null=null; // v0.4.20: the line that says what the map leaves out
// v0.4.19: "Da approvare" is read page after page from the last line seen, not by page number: when someone else approves lines
// in the meantime, no line is skipped going forward (see KeyPages in list-model).
let keys:KeyPages=keyPagesStart();
// v0.4.19: keyboard focus. Lists, chips and rows are drawn again after every change: the focus goes back where the person was.
let want:'chip'|'list'|'row'|null=null,rowIndex=-1,opener:HTMLElement|null=null,openerHome='',openerWords='',leaving=false;

const $=<T extends HTMLElement>(id:string)=>document.getElementById(id) as T;
function el<K extends keyof HTMLElementTagNameMap>(tag:K,cls='',text?:string):HTMLElementTagNameMap[K]{const e=document.createElement(tag);if(cls)e.className=cls;if(text!==undefined)e.textContent=text;return e;}
/** v0.4.24: amounts and counts come from ui-format (one rule for the whole web). */
const day=(iso:string)=>`${iso.slice(8,10)}.${iso.slice(5,7)}.${iso.slice(0,4)}`;
const dialog=()=>$<HTMLDialogElement>('lw-dialog');
// a button just disabled («Successive» on the last page) still holds the focus until the browser drops it: lost as well
const lost=()=>{const a=document.activeElement;return !a||a===document.body||!a.isConnected||(a instanceof HTMLButtonElement&&a.disabled);};

function row(main:string,sub:string,tag:string|null,run:(()=>void)|null,tone?:'crit'|'warn',actions?:HTMLElement,buildingId?:number|null){
  const li=el('li','lw-row'+(tone?' lw-'+tone:''));markRow(li,buildingId);
  const body=run?el('button','lw-open'):el('div','lw-open');
  if(body instanceof HTMLButtonElement&&run){body.type='button';body.addEventListener('click',()=>{leaving=true;dialog().close();run();});}
  body.append(el('strong','',main),el('span','lw-sub',sub));if(tag)body.append(el('span','lw-tag',tag));
  li.append(body);if(actions&&actions.childElementCount){actions.classList.add('lw-actions');li.append(actions);}
  return li;
}
/** After a new drawing, the focus that was lost goes where the last gesture asked: the chip chosen, the top of the list, the next row. */
function refocus(){
  const w=want;want=null;if(!w||!dialog().open||!lost())return;
  const list=$('lw-list');
  if(w==='chip'){const b=document.querySelector<HTMLElement>(`#lw-chips [data-lw="${filter}"]`);if(b){b.focus();return;}}
  if(w==='row'){const rows=[...list.querySelectorAll<HTMLElement>('.lw-row')];const r=rows[Math.max(0,rowIndex)];
    const target=r?.querySelector<HTMLElement>('button:not(:disabled)');if(target){target.focus();return;}}
  list.focus();
}
function pager(p:number,pages:number,more:boolean,label=pageLabel(p,pages)){
  $('lw-page').textContent=label;
  $<HTMLButtonElement>('lw-prev').disabled=p<=1;$<HTMLButtonElement>('lw-next').disabled=!more;
  $('lw-prev').hidden=$('lw-next').hidden=p<=1&&!more;
}
function busy(text:string){$('lw-list').replaceChildren(el('li','lw-empty',text));$('lw-msg').textContent='';}
/** v0.4.19: an error empties the count and the pages (they no longer hold) and is announced (#lw-msg is an alert).
 *  A session that ended is said in words, without «Riprova», which would only repeat the same refusal. */
function failed(e:unknown){
  const expired=(e as {status?:number}|null)?.status===401;
  $('lw-count').textContent='';pager(1,1,false);keys={...keys,next:null};
  $('lw-msg').textContent=expired?'La sessione è scaduta: accedere di nuovo.':'Elenco non disponibile: '+h!.errorText(e);
  const li=el('li','lw-empty');
  if(expired)li.textContent='Chiudere questa finestra e accedere di nuovo con il proprio nome utente.';
  else{const retry=el('button','iv-btn','Riprova');retry.type='button';retry.addEventListener('click',()=>{want='list';busy('Caricamento…');void load();});li.append(retry);}
  $('lw-list').replaceChildren(li);refocus();
}

async function loadApprovals(){
  const my=++seq,p=pid!;
  const url=(from:string|null)=>`/api/fm/${p}/approvals?kind=${kind}&page_size=${SIZE}`+(from?`&after=${encodeURIComponent(from)}`:'');
  try{
    let data=await h!.request<Page<Invoice|Budget|Investment>>(url(keys.after));
    // the last lines of the last page were just approved: step back to the page before, which still has lines
    for(let back=keyPagesBack(keys);my===seq&&!data.items.length&&data.total>0&&back;back=keyPagesBack(keys)){keys=back;data=await h!.request<Page<Invoice|Budget|Investment>>(url(keys.after));}
    if(my!==seq||mode!=='approvals')return;
    $('lw-msg').textContent='';
    const second='creato da te: serve un altro utente';
    const rows=data.items.map(x=>{
      if(kind==='invoices'){const d=x as Invoice;const what=d.document_type==='CREDIT_NOTE'?'Nota di credito':'Fattura';
        return row(`${d.document_ref} · ${chf(Number(d.gross_chf),2)}`,[d.supplier,day(d.document_date)].join(' · '),null,
          ()=>h!.openCosts(Number(d.document_date.slice(0,4)),false),undefined,h!.invoiceActions({id:d.id,label:`${what} ${d.document_ref} di ${d.supplier}`,created_by_you:d.created_by_you}));}
      if(kind==='budgets'){const g=x as Budget;
        return row(`Budget ${g.fiscal_year} · ${chf(Number(g.amount_chf),2)}`,[g.cost_type==='CAPEX'?'Investimento':'Esercizio',g.building_name??'tutto il portafoglio'].join(' · '),
          g.created_by_you?second:null,()=>h!.openCosts(g.fiscal_year,true));}
      const i=x as Investment;
      return row(`${i.title} · ${chf(Number(i.amount_chf),2)}`,[String(i.planned_year),i.building_name??''].filter(Boolean).join(' · '),i.created_by_you?second:null,()=>h!.openState(i.building_id));
    });
    keys={...keys,next:data.has_more?data.next??null:null};
    const before=typeof data.before==='number'?data.before:keys.trail.length*SIZE;
    $('lw-count').textContent=approvalCountLabel(data.total,before,data.items.length);
    $('lw-list').replaceChildren(...(rows.length?rows:[el('li','lw-empty','Niente in attesa: tutto è stato approvato o ritirato.')]));
    // the number of a page is the number of pages turned, not a place in a list that others may shorten meanwhile
    pager(keys.trail.length+1,keys.trail.length+1,keys.next!==null,keyPagesLabel(keys));
    refocus();
  }catch(e){if(my===seq)failed(e);}
}
function renderSchedule(){
  if(!board)return;
  // v0.4.20: limited to the buildings inside the map when the switch is on: the chips count, the list and the line above say the same thing
  const scope=mapScope(true);
  const inMap=(list:ContractAlert[])=>keepRows(list,c=>c.building_id,scope).rows;
  const seen:ScheduleBoard=scope?{...board,dated:inMap(board.dated),insufficient:inMap(board.insufficient),ended:inMap(board.ended??[])}:board;
  const counts=scheduleCounts(seen);const chips=$('lw-chips');chips.replaceChildren();
  for(const [key,label] of SCHEDULE_FILTERS){
    const b=el('button','lw-chip');b.type='button';b.setAttribute('aria-pressed',String(filter===key));b.dataset.lw=key;
    b.append(el('span','',label),el('span','lw-chip-count',swissInt(counts[key])));
    b.addEventListener('click',()=>{filter=key;page=1;want='chip';renderSchedule();});chips.append(b);
  }
  const whole=keepRows(scheduleList(board,filter,query),c=>c.building_id,scope); // the same list, with how many the map leaves out
  scopeLine?.update(whole.tally);
  const all=whole.rows;const view=pageSlice(all,page,SIZE);page=view.page;
  const list=$('lw-list');list.replaceChildren();
  // v0.4.19: a month is a group with its own heading, so that a screen reader presents it as such (it used to be one more line of the list)
  let group:HTMLElement=list,month='',n=0;
  for(const c of view.rows){
    if(filter==='RUNNING'||filter==='ENDED'){const m=monthLabel(scheduleDate(c));if(m!==month){month=m;
      const li=el('li','lw-group');li.setAttribute('role','group');const head=el('h3','lw-month',m);head.id=`lw-month-${++n}`;li.setAttribute('aria-labelledby',head.id);
      group=el('ul','lw-sublist');li.append(head,group);list.append(li);}}
    const tag=c.decision?(decisionSummary(c as never)??'').toLowerCase():null;
    group.append(row(`${c.provider} · ${c.contract_ref}`,[c.building,scheduleText(c,board.as_of,contractAlertText)].filter(Boolean).join(' · '),tag,
      ()=>h!.openContract(c.building_id),c.alert?contractAlertTone(c.alert):undefined,filter==='ENDED'||filter==='MISSING'?undefined:h!.decisionActions(c),c.building_id));
  }
  if(!view.rows.length)list.append(el('li','lw-empty',scope&&whole.tally.total>0?'Nessun contratto negli edifici visibili sulla mappa.':query.trim()?'Nessun contratto con queste parole.'
    :filter==='SOON'?'Nessun termine di contratto nei prossimi 90 giorni.':filter==='MISSING'?'Tutti i contratti hanno i dati per calcolare i termini.'
    :filter==='ENDED'?'Nessun contratto terminato.':filter==='FUTURE'?'Nessun contratto deve ancora iniziare.':'Nessun contratto in corso.'));
  $('lw-count').textContent=view.total===0?'':view.total===1?'1 contratto':`${swissInt(view.total)} contratti`+(view.pages>1?` · righe ${swissInt((view.page-1)*SIZE+1)}–${swissInt((view.page-1)*SIZE+view.rows.length)}`:'');
  $('lw-msg').textContent='';
  pager(view.page,view.pages,view.page<view.pages);
  refocus();
}
async function loadSchedule(){
  const my=++seq,p=pid!;
  try{
    const data=await h!.request<ScheduleBoard>(`/api/fm/${p}/contracts`);
    if(my!==seq||mode!=='schedule')return;board=data;renderSchedule();
  }catch(e){if(my===seq)failed(e);}
}
function load(){return mode==='approvals'?loadApprovals():loadSchedule();}
function open(title:string,tools:boolean){
  if(!h)return;pid=h.portfolio();if(pid===null)return;
  // v0.4.19: who opened the window gets the focus back when it closes; "Oggi" may have drawn that button again meanwhile
  const a=document.activeElement;
  if(!dialog().open&&a instanceof HTMLElement&&a!==document.body){opener=a;openerHome=a.closest<HTMLElement>('[id]')?.id??'';openerWords=(a.textContent??'').replace(/\s*\(.*$/,'').trim();}
  leaving=false;want=null;rowIndex=-1;
  $('lw-pf').textContent=`Portafoglio: ${h.portfolioName()}`;$('lw-title').textContent=title;$('lw-count').textContent='';
  $('lw-tools').hidden=!tools;$<HTMLInputElement>('lw-search').value=query;busy('Caricamento…');pager(1,1,false);scopeLine?.update(null);
  const d=dialog();if(!d.open)d.showModal();
  // v0.4.19 (independent verification): the browser puts the focus on the first control of the window; from the second opening that is
  // a filter left from the time before, which the first drawing replaces: the focus fell on the page. It is asked back for.
  if($('lw-chips').contains(document.activeElement))want='chip';
  void load();
}
function giveFocusBack(){
  if(leaving||!lost())return;
  if(opener?.isConnected){opener.focus();return;}
  const home=openerHome?document.getElementById(openerHome):null;if(!home)return;
  const same=[...home.querySelectorAll<HTMLElement>('button')].find(b=>openerWords&&(b.textContent??'').trim().startsWith(openerWords));
  if(same){same.focus();return;}
  if(home.tabIndex<0&&!home.hasAttribute('tabindex'))home.tabIndex=-1;home.focus();
}
export function openApprovals(k:Exclude<ApprovalKind,'orders'>){mode='approvals';kind=k;page=1;keys=keyPagesStart();open('Da approvare · '+APPROVAL_TITLE[k],false);}
export function openSchedule(first:ScheduleFilter='SOON'){mode='schedule';filter=first;page=1;query='';board=null;open('Scadenzario dei contratti',true);
  if(dialog().open)scheduleWindow(true);} // v0.4.20: while the schedule is open the map shows the contracts
/** After an action taken from a row (a verification, a decision) the open list is read again, on the same page;
 *  v0.4.19: the focus goes to the row that now stands where the one acted on was (the next one), or to the list. */
/** v0.4.20: the map moved or the switch changed: the schedule is drawn again from what it has. */
export function redrawListWindowForMap(){if(mode==='schedule'&&dialog().open&&board)renderSchedule();}
export function refreshListWindow(){if(mode&&dialog().open&&h&&h.portfolio()===pid){want='row';void load();}else if(mode&&dialog().open)dialog().close();}
export function initListWindow(hooks:ListHooks){
  h=hooks;const d=dialog();
  scopeLine=createScopeLine();$('lw-list').before(scopeLine.root);
  $('lw-close').addEventListener('click',()=>d.close());
  d.addEventListener('close',()=>{const was=mode;mode=null;board=null;++seq;scopeLine?.update(null);if(was==='schedule')scheduleWindow(false);$('lw-list').replaceChildren();$('lw-msg').textContent='';window.setTimeout(giveFocusBack,0);});
  // the row of the last gesture, to find the next one when the list is drawn again
  const remember=(ev:Event)=>{const r=(ev.target as HTMLElement|null)?.closest('.lw-row');if(r)rowIndex=[...$('lw-list').querySelectorAll('.lw-row')].indexOf(r);};
  $('lw-list').addEventListener('focusin',remember);$('lw-list').addEventListener('click',remember,true);
  $('lw-prev').addEventListener('click',()=>{want='list';
    if(mode==='schedule'){if(page>1){page--;renderSchedule();}}else{const b=keyPagesBack(keys);if(b){keys=b;void load();}}
    $('lw-list').scrollTop=0;});
  $('lw-next').addEventListener('click',()=>{want='list';
    if(mode==='schedule'){page++;renderSchedule();}else{const f=keyPagesForward(keys);if(f){keys=f;void load();}}
    $('lw-list').scrollTop=0;});
  $<HTMLInputElement>('lw-search').addEventListener('input',ev=>{const v=(ev.target as HTMLInputElement).value;
    if(timer!==undefined)window.clearTimeout(timer);timer=window.setTimeout(()=>{query=v;page=1;if(mode==='schedule')renderSchedule();},150);});
}
