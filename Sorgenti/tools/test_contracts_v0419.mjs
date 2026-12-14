// v0.4.19 · contracts: schedule follows the one rule "running", not started yet, one word for ended, decided contracts,
// a notice recorded late, a renewal that starts later. node --experimental-strip-types tools/test_contracts_v0419.mjs
import assert from 'node:assert/strict';
import {SCHEDULE_FILTERS,scheduleCounts,scheduleList,scheduleText} from '../web/src/list-model.ts';
import {contractAlertText} from '../web/src/maintenance-model.ts';
import {decisionChoices,decisionEffect,decisionSummary,lateNoticeText,lateProblem,lateStatusText,renewedText,LATE_PROOF_MIN,LATE_REASON_MIN} from '../web/src/contract-model.ts';
let n=0;const eq=(a,b,m)=>{assert.deepEqual(a,b,m);n++;};const ok=(v,m)=>{assert.ok(v,m);n++;};
const T=(c,t='2026-11-26')=>scheduleText(c,t,contractAlertText);
const c=(id,state,extra={})=>({id,building_id:1,building:'Via Roma 1',provider:'Fornitore '+id,contract_ref:'R'+id,state,ends_on:'2027-03-31',notice_by:'2026-12-31',send_by:'2026-12-24',
  days_left:35,alert:null,options:[],can_send:false,decision:null,valid_from:'2025-01-01',running:true,...extra});
const dec=(code,extra={})=>({code,term_end:'2026-12-31',sent_on:null,note:'',by:'anna',at_utc:'2026-11-20T08:00:00Z',...extra});

// the schedule follows the server's rule: a contract that starts in 2027 is not running; contracts without enough data that run are
const board={as_of:'2026-11-26',total:6,
  dated:[c(1,'TERMINABLE'),c(2,'ENDS',{valid_from:'2027-01-04',running:false,ends_on:'2027-12-31',days_left:400}),c(3,'TERMINATED',{days_left:49})],
  insufficient:[c(4,'INSUFFICIENT',{ends_on:null,notice_by:null,send_by:null,running:true}),c(5,'INSUFFICIENT',{ends_on:null,notice_by:null,send_by:null,running:false})],
  ended:[c(6,'ENDED',{ends_on:'2026-06-30',running:false})]};
eq(SCHEDULE_FILTERS.map(f=>f[0]),['SOON','RUNNING','FUTURE','MISSING','ENDED'],'filters, with the contracts not started yet');
eq(SCHEDULE_FILTERS.find(f=>f[0]==='ENDED')[1],'Terminati','one word: terminated');
eq(scheduleCounts(board),{SOON:0,RUNNING:3,FUTURE:1,MISSING:2,ENDED:1},'counts: running by the server rule');
eq(scheduleList(board,'RUNNING','').map(x=>x.id),[1,3,4],'running: the not started one is out, the running one without data is in (last, no date)');
eq(scheduleList(board,'FUTURE','').map(x=>x.id),[2],'not started yet');
eq(scheduleList(board,'RUNNING','R4').map(x=>x.id),[4],'search still works');
eq(scheduleCounts({as_of:'2026-11-26',total:2,dated:[c(1,'TERMINABLE',{running:undefined})],insufficient:[c(4,'INSUFFICIENT',{running:undefined})]}).RUNNING,1,'an older server without the flag: as before');
// not started: said as such
ok(T(board.dated[1]).startsWith('Inizia il 04.01.2027. '),'not started, no reminder: '+T(board.dated[1]));
ok(T(c(7,'ENDS',{valid_from:'2027-01-04',running:false,alert:'D90',days_left:60,ends_on:'2027-01-25'})).startsWith('Inizia il 04.01.2027. Termina il 25.01.2027'),'not started, with a reminder');
ok(contractAlertText(c(7,'ENDS',{valid_from:'2027-01-04',alert:'D90',days_left:60}),'2026-11-26').startsWith('Inizia il 04.01.2027.'),'the same words in Oggi');
ok(!T(board.dated[0]).startsWith('Inizia'),'a running one does not say it starts');
// one word for an ended contract
eq(T(board.ended[0]),'Terminato il 30.06.2026','ended');
// after a decision, only what still holds
const renew=c(8,'TERMINABLE',{decision:dec('RENEW'),notice_by:'2026-11-30',send_by:'2026-11-23',ends_on:'2026-12-31'});
eq(T(renew),"Si rinnova da solo dopo il 31.12.2026, come deciso: non c'è nulla da spedire",'let renew: nothing to send');
ok(!T(renew).includes('23.11.2026'),'no past sending date');
eq(T(c(9,'DECIDE',{decision:dec('RENEW'),ends_on:'2027-01-31'})),'Deciso di rinnovare: registrare il rinnovo firmato, altrimenti termina il 31.01.2027','renew a manual one');
eq(T(c(10,'ENDS',{decision:dec('TERMINATE')})),'Termina il 31.03.2027, come deciso','let end');
eq(T(c(11,'TERMINABLE')),'Si rinnova da solo. Prossima disdetta possibile fino al 31.12.2026: spedirla entro il 24.12.2026','undecided: unchanged');
// a notice recorded late
const lateSent=dec('TERMINATE',{term_end:'2027-01-14',sent_on:'2026-11-10',note:'Raccomandata 98',late:true});
eq(T(c(12,'TERMINATED',{ends_on:'2027-01-14',decision:lateSent})),"Disdetto: termina il 14.01.2027 (disdetta spedita in tempo, registrata dopo l'ultimo giorno utile con la prova)",'schedule, late notice');
eq(decisionSummary(c(12,'TERMINATED',{decision:lateSent})),"Disdetta spedita il 10.11.2026, registrata dopo l'ultimo giorno utile con la prova",'summary, late notice');
eq(decisionSummary(c(12,'TERMINATED',{decision:{...lateSent,late:false}})),'Disdetta spedita il 10.11.2026','summary, in time');
// the late notice window (v0.4.29: the day that counts is the day the other party received it; it waits for a second person)
const k8=c(13,'TERMINABLE',{ends_on:'2027-07-14',notice_by:'2027-05-14',send_by:'2027-05-07',can_send:true,options:['RENEW','TERMINATE','RENEGOTIATE'],
  previous_term:{ends_on:'2027-01-14',notice_by:'2026-11-14',earliest_send:'2026-05-15'}});
const P=(rec,sent='',proof='Raccomandata n. 98.123',today='2026-11-26')=>lateProblem(k8,rec,sent,proof,today);
eq(P('2026-11-12'),'','received before the last day: nothing to say');
eq(P('2026-11-14'),'','on the last day itself');
ok(P('2026-11-15').startsWith("La disdetta è arrivata tardi: ricevuta il 15.11.2026, dopo l'ultimo giorno utile (14.11.2026). Conta la data di ricezione, non quella di spedizione."),'the day after: arrived late');
ok(P('2026-11-20','2026-11-01').includes('arrivata tardi'),'sent in time but received late: refused, the sending date does not help');
ok(P('2026-05-14').startsWith('Data di ricezione troppo vecchia'),'too old for the previous term');
eq(P('2026-11-27'),'La data di ricezione non può essere futura.','future');
eq(P('2026-11-12','2026-11-13'),'La disdetta non può arrivare prima di essere spedita.','received before sent');
ok(P('2026-11-12','','corta').startsWith('Scrivere la prova'),'a short proof');
eq(P(''),"Indicare la data in cui l'altra parte ha ricevuto la disdetta.",'no reception date');
ok(lateProblem({...k8,previous_term:null},'2026-11-12','','Raccomandata n. 98.123','2026-11-26').includes('non ha un termine passato'),'first term: nothing before');
ok(LATE_PROOF_MIN===10&&LATE_REASON_MIN===5,'shortest proof 10, shortest reason 5: as on the server');
const words=lateNoticeText(k8);
ok(words.includes('conta la data in cui l\'altra parte ha ricevuto la disdetta, non quella di spedizione: verifichi il contratto')||words.includes('Conta la data in cui l\'altra parte ha ricevuto la disdetta, non quella di spedizione: verifichi il contratto'),'the words asked: '+words);
ok(words.includes('solo per questo termine, l\'ultimo passato')&&words.includes('un\'altra persona')&&words.includes('Non è consulenza giuridica'),'only the last term, a second person, not legal advice');
ok(decisionEffect('TERMINATE',k8).includes('Una disdetta ricevuta dall\'altra parte entro il 14.11.2026 vale invece per il termine del 14.01.2027: si registra come disdetta tardiva'),'the window says it before the date is typed');
eq(decisionChoices(k8),['RENEW','TERMINATE','RENEGOTIATE','LATE'],'the late notice is offered for the last term passed');
eq(decisionChoices({...k8,previous_term:null}),['RENEW','TERMINATE','RENEGOTIATE'],'first term: nothing before');
// waiting for a second person: who can do what
const lp=(extra={})=>({id:7,term_end:'2027-01-14',sent_on:null,received_on:'2026-11-12',last_day:'2026-11-14',proof:'Raccomandata n. 98.123',proposed_by:'anna',proposed_at_utc:'2026-11-26T09:00:00Z',
  proposed_by_you:false,stale:false,can_confirm:true,can_reject:true,...extra});
const waiting=(extra)=>({...k8,previous_term:null,late_pending:lp(extra)});
eq(decisionChoices(waiting()),['RENEW','TERMINATE','RENEGOTIATE','LATE_CONFIRM','LATE_REJECT'],'another person: confirm or reject');
eq(decisionChoices(waiting({proposed_by_you:true,can_confirm:false})),['RENEW','TERMINATE','RENEGOTIATE','LATE_REJECT','REOPEN'],'the proposer: no confirm, may reject or take back');
eq(decisionChoices(waiting({stale:true,can_confirm:false})),['RENEW','TERMINATE','RENEGOTIATE','LATE_REJECT'],'stale: only reject');
eq(decisionChoices(waiting({can_confirm:false,can_reject:false})),['RENEW','TERMINATE','RENEGOTIATE'],'no right: nothing');
eq(decisionSummary(waiting()),'Disdetta tardiva in attesa di conferma','summary, waiting');
eq(lateStatusText(waiting()),"Disdetta tardiva in attesa di conferma: ricevuta il 12.11.2026 per il termine del 14.01.2027, proposta da anna; la conferma spetta a un'altra persona.",'status line');
ok(lateStatusText(waiting({proposed_by_you:true})).endsWith("non può confermarla chi l'ha proposta."),'the proposer is told');
const done={...k8,state:'ENDED',previous_term:null,decision:dec('TERMINATE',{term_end:'2027-01-14',sent_on:'2026-11-12',late:true}),late:{id:7,term_end:'2027-01-14',sent_on:null,received_on:'2026-11-12',last_day:'2026-11-14',proof:'x',proposed_by:'anna',confirmed_by:'capo',confirmed_at_utc:'2027-02-01T09:00:00Z'}};
eq(decisionSummary(done),'Disdetta tardiva confermata, ricevuta il 12.11.2026','summary, confirmed');
eq(lateStatusText(done),'Disdetta tardiva confermata da capo: ricevuta il 12.11.2026, il contratto termina il 14.01.2027.','status line, confirmed');
eq(T(c(15,'ENDED',{ends_on:'2027-01-14',decision:done.decision,late:done.late,running:false})),'Terminato il 14.01.2027 per disdetta tardiva confermata (ricevuta il 12.11.2026)','schedule, confirmed');
ok(T(c(16,'TERMINABLE',{late_pending:lp()})).endsWith('. Disdetta tardiva in attesa di conferma (ricevuta il 12.11.2026 per il termine del 14.01.2027)'),'schedule, waiting: '+T(c(16,'TERMINABLE',{late_pending:lp()})));
// a renewal that starts later is not "running"
const renewed=c(14,'TERMINABLE',{ends_on:'2027-07-14',renewed:{from:'2027-01-15',decision:null}});
eq(renewedText(renewed,'2026-11-26'),'Rinnovo tacito già scattato: il contratto continua oltre il 14.01.2027 e il nuovo periodo inizia il 15.01.2027, senza una decisione registrata.','future period');
eq(renewedText(renewed,'2027-02-01'),'Periodo in corso dal 15.01.2027 per rinnovo tacito, senza una decisione registrata.','running period');
eq(renewedText({...renewed,renewed:{from:'2026-03-01',decision:'RENEW'}},'2026-11-26'),'Periodo in corso dal 01.03.2026 per rinnovo tacito, come deciso.','running, as decided');
eq(renewedText({...renewed,renewed:{from:'2026-03-01',decision:null}},'2026-11-26').slice(0,20),'Periodo in corso dal','first of the month: day before computed across months');
eq(renewedText({...renewed,renewed:{from:'2027-03-01',decision:null}},'2026-11-26').includes('oltre il 28.02.2027'),true,'day before 01.03.2027');
console.log(`contratti v0.4.19: ${n} controlli superati`);
