/** v0.4.29 · «Togli dal portafoglio» on the building sheet: a button, and a confirmation dialog that says what happens. The server decides
 *  who may (the membership answers `can_remove`) and refuses with a sentence; the dialog shows it. Texts: remove-building-model.ts. DOM API only (CSP). */
import {isFinalRefusal,refusalMeansGone,refusalText,removeBusy,removeButtonAria,removeButtonLabel,removeCancelLabel,removeLines,removeTitle,removedNote,
  type RemoveResponse} from './remove-building-model';

export type RemoveHooks={
  request:<T>(path:string,init?:RequestInit)=>Promise<T>;
  portfolio:()=>number|null;portfolioName:()=>string;
  notice:(message:string,kind?:'error')=>void;
  /** The building left the portfolio (or was not in it any more): the sheet closes, the lists and the map are read again. */
  removed:()=>Promise<void>|void;
};
let hooks:RemoveHooks|null=null;
let opener:HTMLElement|null=null;
let current:{buildingId:number;name:string;pid:number}|null=null;
const byId=<T extends HTMLElement>(id:string)=>document.getElementById(id) as T;

export function initRemoveBuilding(h:RemoveHooks){
  hooks=h;const dialog=byId<HTMLDialogElement>('rb-dialog');
  byId('rb-cancel').addEventListener('click',()=>dialog.close());
  dialog.addEventListener('close',()=>{
    // focus goes back to where it was; the button itself may be gone after a removal: then to the sheet title
    const back=opener&&opener.isConnected?opener:document.getElementById('detail-title');
    if(back instanceof HTMLElement){if(back.id==='detail-title')back.tabIndex=-1;back.focus();}
    opener=null;current=null;
  });
  byId<HTMLFormElement>('rb-form').addEventListener('submit',ev=>{ev.preventDefault();void confirmRemove();});
}

/** The button for one building of the selected portfolio; the caller has already checked that the server says it can be removed. */
export function removeAction(buildingId:number,name:string):HTMLElement{
  const wrap=document.createElement('div');wrap.className='rb-action';
  const btn=document.createElement('button');btn.type='button';btn.className='rb-open';btn.textContent=removeButtonLabel;
  btn.setAttribute('aria-label',removeButtonAria(name));btn.setAttribute('aria-haspopup','dialog');
  btn.addEventListener('click',()=>ask(buildingId,name,btn));
  wrap.append(btn);return wrap;
}
function ask(buildingId:number,name:string,from:HTMLElement){
  if(!hooks)return;const pid=hooks.portfolio();if(pid===null)return;
  opener=from;current={buildingId,name,pid};
  byId('rb-title').textContent=removeTitle(name);
  const body=byId('rb-lines');body.replaceChildren();
  for(const line of removeLines(hooks.portfolioName())){const p=document.createElement('p');p.className='iv-sub';p.textContent=line;body.append(p);}
  byId('rb-msg').textContent='';
  const ok=byId<HTMLButtonElement>('rb-ok');ok.disabled=false;byId<HTMLButtonElement>('rb-cancel').textContent=removeCancelLabel;
  byId<HTMLDialogElement>('rb-dialog').showModal();
  byId<HTMLButtonElement>('rb-cancel').focus();   // the safe answer first
}
async function confirmRemove(){
  const h=hooks,c=current;if(!h||!c)return;
  const ok=byId<HTMLButtonElement>('rb-ok'),cancel=byId<HTMLButtonElement>('rb-cancel'),msg=byId('rb-msg');
  if(h.portfolio()!==c.pid){msg.textContent='Il portafoglio è cambiato: chiudi e riapri la scheda dell’edificio.';return;}
  ok.disabled=true;msg.textContent=removeBusy();
  try{
    await h.request<RemoveResponse>('/api/buildings/remove',{method:'POST',headers:{'Idempotency-Key':crypto.randomUUID()+'-rb'},
      body:JSON.stringify({portfolio_id:c.pid,building_id:c.buildingId})});
    byId<HTMLDialogElement>('rb-dialog').close();
    h.notice(removedNote(c.name));
    await h.removed();
  }catch(e){
    const err=e as {message?:string;status?:number;code?:string};
    msg.textContent=refusalText(err.message,err.status);
    ok.disabled=false;
    // a refusal by rule will not change by pressing again: only «Chiudi» is left; if the building is no longer in the portfolio the page is read again
    if(isFinalRefusal(err.code)){ok.disabled=true;cancel.textContent='Chiudi';}
    if(refusalMeansGone(err.code))void h.removed();
    cancel.focus();
  }
}
