/** v0.4.10 · The words around a contract decision, without any DOM so that they can be tested alone.
 *  The rules themselves (what may be decided, what a sent notice does) are the server's. */
export type Decision={code:'RENEW'|'TERMINATE'|'RENEGOTIATE';term_end:string;sent_on:string|null;note:string;by:string;at_utc:string;
  /** v0.4.19: a notice recorded after its last day (v0.4.29: a late notice confirmed by a second person) */
  late?:boolean};
/** v0.4.29 · A late notice waiting for a second person. The program says who proposed it and whether the person asking may confirm it. */
export type LatePending={id:number;term_end:string;sent_on:string|null;received_on:string;last_day:string|null;proof:string;proposed_by:string;proposed_at_utc:string;
  proposed_by_you:boolean;stale:boolean;can_confirm:boolean;can_reject:boolean};
/** v0.4.29 · A late notice confirmed: the contract ended on its term. */
export type LateDone={id:number;term_end:string;sent_on:string|null;received_on:string;last_day:string|null;proof:string;proposed_by:string;confirmed_by:string|null;confirmed_at_utc:string|null};
/** v0.4.29 · The invoices dated after the term of a confirmed late notice. */
export type LateInvoices={count:number;total_chf:string;after:string;sentence:string;truncated:boolean;items:Array<{id:number;document_ref:string;document_date:string;supplier:string;gross_chf:string;status:string}>};
/** v0.4.19 · The term just passed for a notice: a notice sent by its last day can still be recorded, with a note giving the proof. */
export type PreviousTerm={ends_on:string;notice_by:string;earliest_send:string|null};
export type DecidableContract={id:number;provider:string;contract_ref:string;state:string;ends_on:string|null;notice_by:string|null;send_by:string|null;
  options:string[];can_send:boolean;decision:Decision|null;renewed?:{from:string;decision:string|null}|null;previous_term?:PreviousTerm|null;
  late_pending?:LatePending|null;late?:LateDone|null;late_invoices?:LateInvoices|null};
/** v0.4.29 · The shortest proof accepted for a late notice (the server checks the same). */
export const LATE_PROOF_MIN=10;
/** v0.4.29 · The shortest reason for rejecting a late notice. */
export const LATE_REASON_MIN=5;
/** LATE proposes a late notice; LATE_CONFIRM and LATE_REJECT answer a request waiting for a second person. */
export type DecisionCode='RENEW'|'TERMINATE'|'RENEGOTIATE'|'REOPEN'|'LATE'|'LATE_CONFIRM'|'LATE_REJECT';
const it=(iso:string|null)=>iso?`${iso.slice(8,10)}.${iso.slice(5,7)}.${iso.slice(0,4)}`:'';
const dayBefore=(iso:string)=>new Date(Date.UTC(Number(iso.slice(0,4)),Number(iso.slice(5,7))-1,Number(iso.slice(8,10))-1)).toISOString().slice(0,10);

/** The name of each choice depends on the contract: a tacit renewal is "left to renew", a fixed term is "left to end". */
export function decisionLabel(code:DecisionCode,state:string):string{
  if(code==='REOPEN')return 'Annulla la decisione';
  if(code==='LATE')return 'Disdetta tardiva';
  if(code==='LATE_CONFIRM')return 'Conferma la disdetta tardiva';
  if(code==='LATE_REJECT')return 'Rifiuta la disdetta tardiva';
  if(code==='RENEGOTIATE')return 'Rinegozia';
  if(code==='RENEW')return state==='TERMINABLE'?'Lascia rinnovare':'Rinnova';
  return state==='TERMINABLE'?'Disdici':'Lascia terminare';
}
/** A notice decided for a tacit renewal but not sent yet: the one decision that still asks for something. */
export function noticeToSend(c:DecidableContract):boolean{return c.state==='TERMINABLE'&&c.decision?.code==='TERMINATE'&&!c.decision.sent_on;}
/** What stands decided, in a few words; null when nothing is. */
export function decisionSummary(c:DecidableContract):string|null{
  const d=c.decision;
  if(!d)return c.late_pending?'Disdetta tardiva in attesa di conferma':null;
  if(d.code==='RENEGOTIATE')return 'In rinegoziazione';
  if(d.code==='RENEW')return c.state==='TERMINABLE'?'Deciso: lasciar rinnovare':'Deciso: rinnovare';
  if(c.late)return `Disdetta tardiva confermata, ricevuta il ${it(c.late.received_on)}`;
  if(d.sent_on)return `Disdetta spedita il ${it(d.sent_on)}`+(d.late?', registrata dopo l\'ultimo giorno utile con la prova':'');
  return c.state==='TERMINABLE'?'Disdetta decisa, non ancora spedita':'Deciso: lasciar terminare';
}
export function decisionAuthor(d:Decision):string{return `${d.by}, ${it(d.at_utc.slice(0,10))}`+(d.note?` · «${d.note}»`:'');}
/** The buttons offered next to a contract, in order. */
export function decisionChoices(c:DecidableContract):DecisionCode[]{
  const all=c.options.filter((o):o is 'RENEW'|'TERMINATE'|'RENEGOTIATE'=>o==='RENEW'||o==='TERMINATE'||o==='RENEGOTIATE');
  // v0.4.29: a late notice waiting for a second person: confirm (not the proposer), reject, take back (the proposer); the ordinary choices stay
  const waiting:DecisionCode[]=[];const lp=c.late_pending;
  if(lp){if(lp.can_confirm)waiting.push('LATE_CONFIRM');if(lp.can_reject)waiting.push('LATE_REJECT');if(lp.proposed_by_you)waiting.push('REOPEN');}
  // the late notice is offered for the last term passed, while there is one and nothing waits
  const late:DecisionCode[]=c.previous_term&&!lp&&c.state==='TERMINABLE'&&!c.decision?['LATE']:[];
  if(!c.decision)return [...all,...late,...waiting];
  if(c.decision.code==='RENEGOTIATE')return [...all.filter(o=>o!=='RENEGOTIATE'),...late,'REOPEN',...waiting]; // a negotiation ends in one of the others
  if(noticeToSend(c))return ['TERMINATE','REOPEN',...waiting];                                                 // "Registra la spedizione"
  return ['REOPEN'];
}
/** What the choice does, said before it is confirmed. */
export function decisionEffect(code:DecisionCode,c:DecidableContract):string{
  const end=it(c.ends_on);
  if(code==='REOPEN')return c.state==='TERMINATED'?'La disdetta registrata viene tolta: il contratto torna a rinnovarsi secondo le sue date. La decisione annullata resta nello storico.'
    :'Il contratto torna senza decisione e l\'avviso ricompare. La decisione annullata resta nello storico.';
  if(code==='LATE')return lateNoticeText(c);
  if(code==='LATE_CONFIRM'&&c.late_pending)return `Conferma la disdetta tardiva proposta da ${c.late_pending.proposed_by}: ricevuta dall'altra parte il ${it(c.late_pending.received_on)}, ultimo giorno utile ${it(c.late_pending.last_day)}; prova: «${c.late_pending.proof}». Il contratto risulta terminato il ${it(c.late_pending.term_end)}. Verifichi il contratto e la prova prima di confermare.`;
  if(code==='LATE_REJECT'&&c.late_pending)return `Rifiuta la disdetta tardiva proposta da ${c.late_pending.proposed_by}: il contratto continua secondo le sue date. La richiesta resta nello storico. Scrivere il motivo.`;
  if(code==='RENEGOTIATE')return `L'avviso resta aperto: la data del ${it(c.notice_by??c.ends_on)} vale comunque finché non si decide di rinnovare o disdire.`;
  if(code==='RENEW')return c.state==='TERMINABLE'?`Non serve fare nulla: senza disdetta il contratto continua dopo il ${end}. L'avviso si chiude.`
    :`L'avviso si chiude. Il contratto resta con scadenza ${end} finché il rinnovo firmato non viene registrato.`;
  return c.state==='TERMINABLE'?`Con la data di spedizione il contratto termina il ${end}. Senza data l'avviso resta aperto finché la spedizione non è registrata. Il programma non scrive la lettera.`
      +(c.previous_term&&!noticeToSend(c)&&!c.late_pending?` Una disdetta ricevuta dall'altra parte entro il ${it(c.previous_term.notice_by)} vale invece per il termine del ${it(c.previous_term.ends_on)}: si registra come disdetta tardiva.`:'')
    :`Il contratto termina il ${end}, non serve disdetta. L'avviso si chiude.`;
}
/**
 * v0.4.29 · What the late-notice window says. The rule is the server's; this only explains it in the owner's words. The day that counts is the day
 * the other party RECEIVED the notice, not the day it was sent.
 */
export function lateNoticeText(c:DecidableContract):string{
  const p=c.previous_term;if(!p)return '';
  return `Per il termine del ${it(p.ends_on)} l'ultimo giorno utile era il ${it(p.notice_by)}. Conta la data in cui l'altra parte ha ricevuto la disdetta, non quella di spedizione: verifichi il contratto. `
    +`Si può registrare solo per questo termine, l'ultimo passato. La richiesta resta in attesa finché un'altra persona non la conferma. Non è consulenza giuridica: la data che conta va confermata da chi segue i contratti.`;
}
/** v0.4.29 · The refusals the window says before asking the server (the server checks all of them again). */
export function lateProblem(c:DecidableContract,receivedIso:string,sentIso:string,proof:string,todayIso:string):string{
  const p=c.previous_term;if(!p)return 'Questo contratto non ha un termine passato per cui registrare una disdetta tardiva.';
  if(!receivedIso)return 'Indicare la data in cui l\'altra parte ha ricevuto la disdetta.';
  if(receivedIso>todayIso)return 'La data di ricezione non può essere futura.';
  if(receivedIso>p.notice_by)return `La disdetta è arrivata tardi: ricevuta il ${it(receivedIso)}, dopo l'ultimo giorno utile (${it(p.notice_by)}). Conta la data di ricezione, non quella di spedizione. Non vale per il termine del ${it(p.ends_on)}.`;
  if(p.earliest_send&&receivedIso<p.earliest_send)return `Data di ricezione troppo vecchia: al più presto il ${it(p.earliest_send)}.`;
  if(sentIso&&sentIso>todayIso)return 'La data di spedizione non può essere futura.';
  if(sentIso&&sentIso>receivedIso)return 'La disdetta non può arrivare prima di essere spedita.';
  if(proof.trim().length<LATE_PROOF_MIN)return `Scrivere la prova (per esempio «raccomandata n. …» o «conferma scritta del …»), almeno ${LATE_PROOF_MIN} caratteri.`;
  return '';
}
/** v0.4.29 · The line shown on a contract with a late notice waiting or confirmed, and the invoices to contest; null when there is none. */
export function lateStatusText(c:DecidableContract):string|null{
  const lp=c.late_pending;
  if(lp)return `Disdetta tardiva in attesa di conferma: ricevuta il ${it(lp.received_on)} per il termine del ${it(lp.term_end)}, proposta da ${lp.proposed_by}; la conferma spetta a un'altra persona`
    +(lp.stale?'. Il termine non è più l\'ultimo passato: si può solo rifiutare.':lp.proposed_by_you?': non può confermarla chi l\'ha proposta.':'.');
  if(c.late)return `Disdetta tardiva confermata da ${c.late.confirmed_by??'—'}: ricevuta il ${it(c.late.received_on)}, il contratto termina il ${it(c.late.term_end)}.`;
  return null;
}
/** How the running term began, when it began by itself. v0.4.19: a term that starts later is said to start, not to be running. */
export function renewedText(c:DecidableContract,todayIso?:string):string|null{
  if(!c.renewed)return null;
  const head=todayIso&&c.renewed.from>todayIso?`Rinnovo tacito già scattato: il contratto continua oltre il ${it(dayBefore(c.renewed.from))} e il nuovo periodo inizia il ${it(c.renewed.from)}`:`Periodo in corso dal ${it(c.renewed.from)} per rinnovo tacito`;
  return head+(c.renewed.decision==='RENEW'?', come deciso.':c.renewed.decision==='RENEGOTIATE'?': la rinegoziazione non si era conclusa prima del termine.'
    :c.renewed.decision==='TERMINATE'?': la disdetta era decisa ma non risulta spedita.':', senza una decisione registrata.');
}
