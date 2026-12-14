/** v0.4.10 · The decision on a contract (renew, terminate, renegotiate) from "Oggi" and from the building sheet.
 *  One small window, shared; no letter is produced. The server decides what is allowed. DOM API only (CSP).
 *  v0.4.29 · The same window records a late notice (received by the last day of the last term passed: reception date and proof) and lets a
 *  second person confirm or reject it. */
import {LATE_PROOF_MIN,LATE_REASON_MIN,decisionChoices,decisionEffect,decisionLabel,lateNoticeText,lateProblem,noticeToSend,type DecidableContract,type DecisionCode} from './contract-model';
export type {DecidableContract} from './contract-model';
export type DecisionHooks={
  request:<T>(path:string,init?:RequestInit)=>Promise<T>;
  portfolio:()=>number|null;portfolioName:()=>string;canWrite:()=>boolean;notice:(message:string)=>void;
  /** A decision was saved: whatever shows contracts reloads. */
  changed:()=>void;
};
let h:DecisionHooks|null=null;let current:{c:DecidableContract;code:DecisionCode}|null=null;let returnFocus:HTMLElement|null=null;
const $=<T extends HTMLElement>(id:string)=>document.getElementById(id) as T;
const today=()=>{const d=new Date();return `${d.getFullYear()}-${String(d.getMonth()+1).padStart(2,'0')}-${String(d.getDate()).padStart(2,'0')}`;};
const errorText=(e:unknown)=>e instanceof Error?e.message:String(e);
const itDay=(iso:string)=>`${iso.slice(8,10)}.${iso.slice(5,7)}.${iso.slice(0,4)}`;
const isLate=(code:DecisionCode)=>code==='LATE';
const isAnswer=(code:DecisionCode)=>code==='LATE_CONFIRM'||code==='LATE_REJECT';

export function initContractDecision(hooks:DecisionHooks){
  h=hooks;const dialog=$<HTMLDialogElement>('kd-dialog');
  $('kd-cancel').addEventListener('click',()=>dialog.close());
  dialog.addEventListener('close',()=>{returnFocus?.focus();returnFocus=null;current=null;});
  $<HTMLFormElement>('kd-form').addEventListener('submit',ev=>{ev.preventDefault();void save();});
  // v0.4.29: a sentence under the reception date (created here: the page markup stays as it is) that says in words what the server would refuse
  const late=document.createElement('p');late.id='kd-late';late.className='iv-sub kd-late';late.hidden=true;late.setAttribute('aria-live','polite');
  $('kd-received-row').after(late);
  // an old refusal is not left on screen once a date or the proof is changed
  for(const id of ['kd-sent','kd-received','kd-note'])for(const ev of ['input','change'])$(id).addEventListener(ev,()=>{$('kd-msg').textContent='';placeNotice();});
}
/** v0.4.29 · Under the dates of a late notice: the problem, if there is one, said before the server says it. */
function placeNotice(){
  const p=$('kd-late');
  if(!current||!isLate(current.code)){p.hidden=true;p.textContent='';return;}
  const received=$<HTMLInputElement>('kd-received').value;
  const bad=received?lateProblem(current.c,received,$<HTMLInputElement>('kd-sent').value,$<HTMLInputElement>('kd-note').value,today()):'';
  // while the proof is still being typed that is not yet a problem to shout about: only the dates are said here
  const dateOnly=bad.startsWith('Scrivere la prova')?'':bad;
  p.hidden=dateOnly==='';p.textContent=dateOnly;
}
function ask(c:DecidableContract,code:DecisionCode,from:HTMLElement){
  if(!h)return;
  if(h.portfolio()===null){h.notice('Scegliere prima un portafoglio.');return;}
  current={c,code};returnFocus=from;
  $('kd-pf').textContent=`Portafoglio: ${h.portfolioName()}`;
  const late=isLate(code),answer=isAnswer(code);
  const sending=code==='TERMINATE'&&c.can_send;const record=sending&&noticeToSend(c);
  $('kd-title').textContent=late?`Disdetta tardiva: ${c.provider}`:record?'Registra la spedizione della disdetta':code==='REOPEN'?(c.late_pending&&!c.decision?'Annulla la richiesta':'Annulla la decisione'):`${decisionLabel(code,c.state)}: ${c.provider}`;
  $('kd-sub').textContent=`${c.provider} · ${c.contract_ref}. ${decisionEffect(code,c)}`;
  const sent=$<HTMLInputElement>('kd-sent');$('kd-sent-row').hidden=!(sending||late);sent.max=today();sent.value=record?today():'';sent.required=record;
  const sentLabel=$('kd-sent-row').firstChild;if(sentLabel&&sentLabel.nodeType===Node.TEXT_NODE)sentLabel.textContent=late?'Spedita il (facoltativo)':'Disdetta spedita il (vuoto se non ancora spedita)';
  const received=$<HTMLInputElement>('kd-received');$('kd-received-row').hidden=!late;received.max=today();received.value='';received.required=late;received.setAttribute('aria-required',String(late));
  if(late&&c.previous_term){received.min=c.previous_term.earliest_send??'';}else received.removeAttribute('min');
  const note=$<HTMLInputElement>('kd-note');note.value='';
  const noteLabel=$('kd-note-row').firstChild;
  const reject=code==='LATE_REJECT';
  note.required=late||reject;note.setAttribute('aria-required',String(late||reject));note.minLength=late?LATE_PROOF_MIN:reject?LATE_REASON_MIN:0;
  note.placeholder=late?'Raccomandata n. …, conferma scritta del …':reject?'Perché si rifiuta':answer?'Controllato l\'avviso di ritorno':'Offerta accettata, raccomandata n. …';
  if(noteLabel&&noteLabel.nodeType===Node.TEXT_NODE)noteLabel.textContent=late?'Prova (obbligatoria): raccomandata, conferma scritta':reject?'Motivo del rifiuto (obbligatorio)':'Nota (facoltativa)';
  $('kd-msg').textContent='';placeNotice();
  const ok=$<HTMLButtonElement>('kd-ok');ok.disabled=false;
  ok.textContent=late?'Registra la richiesta':code==='LATE_CONFIRM'?'Conferma':code==='LATE_REJECT'?'Rifiuta':record?'Registra':code==='REOPEN'?(c.late_pending&&!c.decision?'Annulla la richiesta':'Annulla la decisione'):'Conferma';
  ok.classList.toggle('iv-danger',code==='REOPEN'||reject);ok.classList.toggle('iv-primary',code!=='REOPEN'&&!reject);
  $<HTMLDialogElement>('kd-dialog').showModal();(late?received:sending?sent:note).focus();
}
async function save(){
  if(!h||!current)return;const pid=h.portfolio();if(pid===null){$('kd-msg').textContent='Scegliere prima un portafoglio.';return;}
  const {c,code}=current;const ok=$<HTMLButtonElement>('kd-ok');ok.disabled=true;
  const note=$<HTMLInputElement>('kd-note').value.trim();// focus first: leaving a changed field fires its change event, which clears the old message
  const fail=(msg:string,focus:HTMLElement)=>{focus.focus();$('kd-msg').textContent=msg;ok.disabled=false;};
  // v0.4.19: the refusals are said by the program in Italian (the browser said "Please fill out this field." in its own language)
  const sentField=$<HTMLInputElement>('kd-sent');
  if(!$('kd-sent-row').hidden){
    const bad=sentField.required&&!sentField.value?'Indicare la data di spedizione della disdetta.':sentField.value&&sentField.value>today()?'La data di spedizione non può essere futura.':'';
    if(bad)return fail(bad,sentField);
  }
  try{
    if(isLate(code)){
      const received=$<HTMLInputElement>('kd-received').value;
      const bad=lateProblem(c,received,sentField.value,note,today());
      if(bad)return fail(bad,bad.startsWith('Scrivere la prova')?$('kd-note'):$('kd-received'));
      const term=c.previous_term!.ends_on;
      await h.request('/api/fm/contract-decision',{method:'POST',headers:{'Idempotency-Key':crypto.randomUUID()+':swissfm-kd'},
        body:JSON.stringify({portfolio_id:pid,contract_id:c.id,term_end:term,decision:'TERMINATE',sent_on:sentField.value||null,received_on:received,proof:note,note:null})});
      $<HTMLDialogElement>('kd-dialog').close();
      h.notice(`Disdetta tardiva registrata: ${c.provider} · ${c.contract_ref}. È in attesa di conferma di un'altra persona.`);h.changed();return;
    }
    if(isAnswer(code)){
      const lp=c.late_pending!;
      if(code==='LATE_REJECT'&&note.length<LATE_REASON_MIN)return fail(`Scrivere il motivo del rifiuto (almeno ${LATE_REASON_MIN} caratteri).`,$('kd-note'));
      await h.request('/api/fm/contract-late',{method:'POST',headers:{'Idempotency-Key':crypto.randomUUID()+':swissfm-kd'},
        body:JSON.stringify({portfolio_id:pid,contract_id:c.id,request_id:lp.id,action:code==='LATE_CONFIRM'?'CONFIRM':'REJECT',note:note||null})});
      $<HTMLDialogElement>('kd-dialog').close();
      h.notice(code==='LATE_CONFIRM'?`Disdetta tardiva confermata: ${c.provider} · ${c.contract_ref} termina il ${itDay(lp.term_end)}.`:`Disdetta tardiva rifiutata: ${c.provider} · ${c.contract_ref} continua.`);h.changed();return;
    }
    const term=code==='REOPEN'?(c.decision?.term_end??c.late_pending?.term_end):c.ends_on;
    await h.request('/api/fm/contract-decision',{method:'POST',headers:{'Idempotency-Key':crypto.randomUUID()+':swissfm-kd'},
      body:JSON.stringify({portfolio_id:pid,contract_id:c.id,term_end:term,decision:code,sent_on:sentField.value||null,note})});
    $<HTMLDialogElement>('kd-dialog').close();
    h.notice(code==='REOPEN'?'Decisione annullata.':`Decisione registrata: ${c.provider} · ${c.contract_ref}.`);h.changed();
  }catch(e){$('kd-msg').textContent=errorText(e);ok.disabled=false;}
}
/** The buttons for one contract; empty for read-only users and when nothing can be decided. */
export function decisionActions(c:DecidableContract):HTMLElement{
  const box=document.createElement('span');box.className='iv-actions kd-actions';
  if(!h||!h.canWrite())return box;
  for(const code of decisionChoices(c)){
    const b=document.createElement('button');b.type='button';b.className='mt-btn mt-small kd-btn';b.dataset.kd=code;
    b.textContent=code==='TERMINATE'&&noticeToSend(c)?'Registra la spedizione':code==='REOPEN'&&c.late_pending&&!c.decision?'Annulla la richiesta':decisionLabel(code,c.state);
    b.setAttribute('aria-label',`${b.textContent}: ${c.provider} ${c.contract_ref}`);
    b.addEventListener('click',()=>ask(c,code,b));box.append(b);
  }
  return box;
}
export {lateNoticeText};
