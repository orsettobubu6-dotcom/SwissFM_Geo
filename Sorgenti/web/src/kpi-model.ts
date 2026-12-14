/** Portfolio KPI strip (v0.4.0b). Pure: no DOM. Fed by /queue and /inbox. */

import type {OpsTone} from './ops-tone';

export type KpiSection='today'|'orders'|'plans'|null;
export type KpiChip='OVERDUE'|'REVIEW'|null;

export type KpiQueue={
  work_orders_open:number;
  work_orders_overdue:number;
  maintenance_plans_due:number;
  contract_terms_90d:number;
  budgets_awaiting_approval?:number;
};

export type KpiInbox={
  dueTotal:number;
  approvalsTotal:number;
};

export type KpiItem={
  id:string;
  caption:string;
  label:string;
  value:number;
  tone:OpsTone;
  section:KpiSection;
  chip:KpiChip;
};

export function approvalsTotal(inbox:{
  orders_total:number;
  invoices_total:number;
  budgets_total:number;
  investments_total?:number;
}|null|undefined):number{
  if(!inbox)return 0;
  return (inbox.orders_total||0)+(inbox.invoices_total||0)+(inbox.budgets_total||0)+(inbox.investments_total||0);
}

function phrase(one:string,many:string,n:number):string{
  return n===1?one:many;
}

function toneFor(value:number,attention:OpsTone):OpsTone{
  return value>0?attention:'ok';
}

/** Build the five portfolio indicators. Returns [] when no source data has arrived yet. */
export function kpiItems(queue:KpiQueue|null,inbox:KpiInbox|null):KpiItem[]{
  if(!queue&&!inbox)return [];
  const q=queue??{work_orders_open:0,work_orders_overdue:0,maintenance_plans_due:0,contract_terms_90d:0};
  const due=inbox?.dueTotal??0;
  const appr=inbox?.approvalsTotal??0;
  return [
    {id:'overdue',caption:'In ritardo',value:q.work_orders_overdue,
      tone:toneFor(q.work_orders_overdue,'alert'),section:'orders',chip:'OVERDUE',
      label:phrase('intervento in ritardo','interventi in ritardo',q.work_orders_overdue)},
    {id:'due-today',caption:'Scadenza oggi',value:due,
      tone:toneFor(due,'soon'),section:'today',chip:null,
      label:phrase('intervento in scadenza oggi','interventi in scadenza oggi',due)},
    {id:'approvals',caption:'Da approvare',value:appr,
      tone:toneFor(appr,'soon'),section:'today',chip:null,
      label:phrase('approvazione in sospeso','approvazioni in sospeso',appr)},
    {id:'plans',caption:'Piani scaduti',value:q.maintenance_plans_due,
      tone:toneFor(q.maintenance_plans_due,'alert'),section:'plans',chip:null,
      label:phrase('piano periodico scaduto','piani periodici scaduti',q.maintenance_plans_due)},
    {id:'contracts',caption:'Contratti (90 giorni)',value:q.contract_terms_90d,
      tone:toneFor(q.contract_terms_90d,'soon'),section:'today',chip:null,
      label:phrase('contratto con un termine entro 90 giorni','contratti con un termine entro 90 giorni',q.contract_terms_90d)},
  ];
}

/** v0.4.20 (M9) · The same strip for ONE building (the page is filtered on it): only figures that are really the building's.
 *  The «Da approvare» of the portfolio mixes invoices and budgets that cannot be counted per building here, so the strip says what can be
 *  said exactly: its interventions waiting for a check. */
export type BuildingFigures={overdue:number;due:number;toVerify:number;plansDue:number;contracts:number};
export function kpiItemsForBuilding(f:BuildingFigures):KpiItem[]{
  return [
    {id:'overdue',caption:'In ritardo',value:f.overdue,tone:toneFor(f.overdue,'alert'),section:'orders',chip:'OVERDUE',
      label:phrase('intervento in ritardo','interventi in ritardo',f.overdue)},
    {id:'due-today',caption:'Scadenza oggi',value:f.due,tone:toneFor(f.due,'soon'),section:'orders',chip:null,
      label:phrase('intervento in scadenza oggi o in ritardo','interventi in scadenza oggi o in ritardo',f.due)},
    {id:'to-verify',caption:'Da verificare',value:f.toVerify,tone:toneFor(f.toVerify,'soon'),section:'orders',chip:'REVIEW',
      label:phrase('intervento da verificare','interventi da verificare',f.toVerify)},
    {id:'plans',caption:'Piani scaduti',value:f.plansDue,tone:toneFor(f.plansDue,'alert'),section:'plans',chip:null,
      label:phrase('piano periodico scaduto','piani periodici scaduti',f.plansDue)},
    {id:'contracts',caption:'Contratti (90 giorni)',value:f.contracts,tone:toneFor(f.contracts,'soon'),section:'today',chip:null,
      label:phrase('contratto con un termine entro 90 giorni','contratti con un termine entro 90 giorni',f.contracts)},
  ];
}
