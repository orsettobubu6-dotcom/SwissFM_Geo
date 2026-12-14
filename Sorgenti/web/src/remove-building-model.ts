/** v0.4.29 · «Togli dal portafoglio»: the texts and the small decisions, without DOM (tested by tools/test_remove_building_v0429.mjs). */

/** The answer of POST /api/buildings/remove. */
export type RemoveResponse={building_id:number;portfolio_id:number;membership_id:number;removed:boolean;removed_on:string;valid_to:string};

/** Codes the server gives with a 409 (stable, for programs); the sentence for the person comes with them. */
export const REFUSAL_CODES=['REMOVE_NOT_ADDED_BY_YOU','REMOVE_HAS_INTERVENTIONS','REMOVE_HAS_COSTS','BUILDING_NOT_IN_PORTFOLIO','REMOVE_PERIOD_CONFLICT'] as const;

const clean=(s:string)=>s.replace(/\s+/g,' ').trim();
const named=(name:string)=>{const n=clean(name);return n.length>0?n:'questo edificio';};

/** Who sees the action: the server says it (`can_remove` of the membership); nobody sees it without that answer. */
export function canShowRemove(role:string|null,portfolio:number|null,canRemove:boolean|undefined):boolean{
  return (role==='ADMIN'||role==='MANAGER')&&portfolio!==null&&canRemove===true;
}
export const removeButtonLabel='Togli dal portafoglio';
export function removeButtonAria(name:string):string{return `Togli ${named(name)} dal portafoglio`;}
export function removeTitle(name:string):string{return `Togliere «${named(name)}» dal portafoglio?`;}
/** What happens, in three short sentences: nothing is deleted, where it disappears, how it comes back. */
export function removeLines(portfolioName:string):string[]{
  const pf=clean(portfolioName);
  return [
    'L’edificio resta nello storico: non viene cancellato e i dati già registrati restano consultabili.',
    `Sparisce dagli elenchi, dalla mappa e da «Oggi»${pf?` di «${pf}»`:' del portafoglio'}.`,
    'Si può rimettere: cerca l’edificio e premi «Aggiungi».'];
}
export const removeConfirmLabel='Togli dal portafoglio';
export const removeCancelLabel='Annulla';
export function removeBusy():string{return 'Tolgo l’edificio dal portafoglio…';}
export function removedNote(name:string):string{return `«${named(name)}» tolto dal portafoglio. Resta nello storico: si può rimettere.`;}

/** The sentence shown in the dialog when the server refuses: the server's own sentence; a generic one only when it sent none. */
export function refusalText(message:string|undefined|null,status?:number):string{
  const m=clean(message??'');
  if(m.length>0&&!/^Richiesta non riuscita \(codice \d+\)\.?$/.test(m))return m;
  return status===403?'Non hai il permesso di togliere questo edificio dal portafoglio.':'L’edificio non è stato tolto dal portafoglio. Riprova.';
}
/** After a refusal the dialog stays open (the person reads it) unless the building is no longer in the portfolio: then the page is read again. */
export function refusalMeansGone(code:string|undefined|null):boolean{return code==='BUILDING_NOT_IN_PORTFOLIO';}
/** A refusal that comes from a rule (not from the network): pressing the same button again would only repeat it. */
export function isFinalRefusal(code:string|undefined|null):boolean{return (REFUSAL_CODES as readonly string[]).includes(code??'');}
