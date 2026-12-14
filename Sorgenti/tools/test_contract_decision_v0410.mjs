// v0.4.10 · words and buttons around a contract decision. node --experimental-strip-types tools/test_contract_decision_v0410.mjs
import assert from 'node:assert/strict';
import {decisionLabel,decisionSummary,decisionChoices,decisionEffect,decisionAuthor,noticeToSend,renewedText} from '../web/src/contract-model.ts';
let n=0;const eq=(a,b,m)=>{assert.deepEqual(a,b,m);n++;};const ok=(v,m)=>{assert.ok(v,m);n++;};
const k=(state,decision=null,extra={})=>({id:1,provider:'P',contract_ref:'R',state,ends_on:'2026-12-31',notice_by:state==='ENDS'?null:'2026-09-30',send_by:state==='ENDS'?null:'2026-09-23',
  options:state==='ENDS'?['TERMINATE','RENEGOTIATE']:state==='TERMINABLE'||state==='DECIDE'?['RENEW','TERMINATE','RENEGOTIATE']:[],can_send:state==='TERMINABLE',decision,...extra});
const d=(code,sent=null,note='')=>({code,term_end:'2026-12-31',sent_on:sent,note,by:'anna',at_utc:'2026-09-08T07:00:00Z'});
// labels follow the contract
eq(decisionLabel('RENEW','TERMINABLE'),'Lascia rinnovare');eq(decisionLabel('RENEW','DECIDE'),'Rinnova');
eq(decisionLabel('TERMINATE','TERMINABLE'),'Disdici');eq(decisionLabel('TERMINATE','DECIDE'),'Lascia terminare');eq(decisionLabel('TERMINATE','ENDS'),'Lascia terminare');
eq(decisionLabel('RENEGOTIATE','ENDS'),'Rinegozia');eq(decisionLabel('REOPEN','TERMINATED'),'Annulla la decisione');
// buttons
eq(decisionChoices(k('TERMINABLE')),['RENEW','TERMINATE','RENEGOTIATE']);eq(decisionChoices(k('ENDS')),['TERMINATE','RENEGOTIATE']);
eq(decisionChoices(k('INSUFFICIENT')),[]);eq(decisionChoices(k('ENDED')),[]);
eq(decisionChoices(k('TERMINABLE',d('RENEW'))),['REOPEN']);eq(decisionChoices(k('DECIDE',d('TERMINATE'))),['REOPEN']);
eq(decisionChoices(k('TERMINABLE',d('TERMINATE'))),['TERMINATE','REOPEN'],'notice decided, not sent: record the sending');
eq(decisionChoices(k('TERMINATED',d('TERMINATE','2026-09-08'))),['REOPEN']);
eq(decisionChoices(k('TERMINABLE',d('RENEGOTIATE'))),['RENEW','TERMINATE','REOPEN'],'a negotiation ends in one of the others');
eq(decisionChoices(k('ENDS',d('RENEGOTIATE'))),['TERMINATE','REOPEN']);
// what stands decided
eq(decisionSummary(k('TERMINABLE')),null);eq(decisionSummary(k('TERMINABLE',d('RENEW'))),'Deciso: lasciar rinnovare');eq(decisionSummary(k('DECIDE',d('RENEW'))),'Deciso: rinnovare');
eq(decisionSummary(k('TERMINABLE',d('TERMINATE'))),'Disdetta decisa, non ancora spedita');eq(decisionSummary(k('TERMINATED',d('TERMINATE','2026-09-08'))),'Disdetta spedita il 08.09.2026');
eq(decisionSummary(k('ENDS',d('TERMINATE'))),'Deciso: lasciar terminare');eq(decisionSummary(k('DECIDE',d('RENEGOTIATE'))),'In rinegoziazione');
ok(noticeToSend(k('TERMINABLE',d('TERMINATE')))&&!noticeToSend(k('TERMINABLE',d('TERMINATE','2026-09-08')))&&!noticeToSend(k('DECIDE',d('TERMINATE')))&&!noticeToSend(k('TERMINABLE')),'notice to send');
eq(decisionAuthor(d('RENEW')),'anna, 08.09.2026');eq(decisionAuthor(d('RENEW',null,'Offerta')),'anna, 08.09.2026 · «Offerta»');
// effects said before confirming
ok(decisionEffect('TERMINATE',k('TERMINABLE')).includes('termina il 31.12.2026')&&decisionEffect('TERMINATE',k('TERMINABLE')).includes('non scrive la lettera'),'terminate tacit');
ok(decisionEffect('TERMINATE',k('ENDS')).includes('non serve disdetta'),'let end');ok(decisionEffect('RENEW',k('TERMINABLE')).includes('Non serve fare nulla'),'let renew');
ok(decisionEffect('RENEW',k('DECIDE')).includes('finché il rinnovo firmato non viene registrato'),'renew manual');
ok(decisionEffect('RENEGOTIATE',k('TERMINABLE')).includes('30.09.2026')&&decisionEffect('RENEGOTIATE',k('ENDS')).includes('31.12.2026'),'renegotiate names the date that still counts');
ok(decisionEffect('REOPEN',k('TERMINATED',d('TERMINATE','2026-09-08'))).includes('torna a rinnovarsi')&&decisionEffect('REOPEN',k('DECIDE',d('RENEW'))).includes('avviso ricompare'),'reopen');
// how the running term began
eq(renewedText(k('TERMINABLE')),null);
eq(renewedText(k('TERMINABLE',null,{renewed:{from:'2026-01-01',decision:null}})),'Periodo in corso dal 01.01.2026 per rinnovo tacito, senza una decisione registrata.');
eq(renewedText(k('TERMINABLE',null,{renewed:{from:'2026-01-01',decision:'RENEW'}})),'Periodo in corso dal 01.01.2026 per rinnovo tacito, come deciso.');
ok(renewedText(k('TERMINABLE',null,{renewed:{from:'2026-01-01',decision:'TERMINATE'}})).includes('non risulta spedita'),'notice never sent');
console.log(`contract decision v0.4.10: ${n} checks passed`);
