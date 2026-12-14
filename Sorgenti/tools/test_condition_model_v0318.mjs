import assert from 'node:assert/strict';
import {gradeText,gradeTone,gradeSegments,buildingSentence,lifeBar,lifeText,sortComponents,planTotals,planChart,axisLabel,fundSentence,groupItems,boardKpis,PLAN_BOX,lifeNote,completionText,planCsv} from '../web/src/condition-model.ts';
let n=0;const eq=(a,b,m)=>{assert.deepEqual(a,b,m);n++;};
eq(gradeText(null),'Non valutato');eq(gradeText(4),'4 · Scadente');eq([1,2,3,4,5,null].map(gradeTone),['ok','ok','neutral','warn','crit','none']);
eq(gradeSegments([0,0,0,0,0]),[]);eq(gradeSegments([1,1,0,2,0]),[{grade:1,count:1,percent:25},{grade:2,count:1,percent:25},{grade:4,count:2,percent:50}]);
const B=(o)=>({id:1,name:'Scuola',municipality:'M',components:5,unassessed:0,assessed_elements:6,grades:[1,1,5,4,0],worst_grade:4,past_end_of_life:1,state:'CRIT',plan_approved_chf:0,plan_draft_chf:0,fund_chf:null,fund_as_of:null,fund_document:null,...o});
eq(buildingSentence(B({})),'4 voci in stato scadente o critico · 1 oltre la vita utile dichiarata (1 da rivalutare).');
eq(buildingSentence(B({grades:[1,1,5,1,0],element_grades:[0,2,1,2,1],past_unchecked:0,stale_assessments:2})),'4 voci in stato scadente o critico · 1 oltre la vita utile dichiarata (già rivalutati) · 2 valutazioni da aggiornare.');
eq(buildingSentence(B({grades:[2,1,1,0,0],worst_grade:3,past_end_of_life:0,unassessed:2})),'Stato peggiore: discreto · 2 da valutare.');
eq(buildingSentence(B({worst_grade:null,grades:[0,0,0,0,0],components:1})),'1 componente, nessuno ancora valutato.');
eq(buildingSentence(B({worst_grade:null,grades:[0,0,0,0,0],components:0})),'Nessun componente registrato e nessun elemento valutato.');
eq(lifeBar({life_used_percent:null,past_end_of_life:false}),null);eq(lifeBar({life_used_percent:110,past_end_of_life:true}),{percent:100,tone:'crit'});
eq(lifeBar({life_used_percent:86,past_end_of_life:false}),{percent:86,tone:'warn'});eq(lifeBar({life_used_percent:0,past_end_of_life:false}),{percent:2,tone:'ok'});
const C=(o)=>({asset_id:1,building_id:1,name:'Caldaia',criticality:'HIGH',grade:4,grade_source:'ASSESSMENT',assessed_on:'2026-10-10',assessor:'x',note:'',installed_year:2004,installed_year_from_sheet:null,
  expected_life_years:20,end_of_life_year:2024,age_years:22,life_used_percent:110,past_end_of_life:true,replacement_cost_chf:85000,lifecycle_basis:'scheda',...o});
eq(lifeText(C({}),2026),'22 anni su 20 · fine vita nel 2024, superata da 2 anni');
eq(lifeText(C({installed_year:1998,expected_life_years:30,end_of_life_year:2028,age_years:28}),2026),'28 anni su 30 · fine vita nel 2028, tra 2 anni');
eq(lifeText(C({end_of_life_year:2026,age_years:20}),2026),'20 anni su 20 · fine vita quest’anno');eq(lifeText(C({end_of_life_year:2027,age_years:1,expected_life_years:2}),2026),'1 anno su 2 · fine vita nel 2027, tra 1 anno');
eq(lifeText(C({installed_year:null,expected_life_years:null,end_of_life_year:null}),2026),'Vita utile non dichiarata');
eq(lifeText(C({installed_year:null,expected_life_years:null,end_of_life_year:null,installed_year_from_sheet:2011}),2026),'Installato nel 2011 · vita utile non dichiarata');
eq(sortComponents([C({asset_id:1,name:'B',grade:2,past_end_of_life:false}),C({asset_id:2,name:'A',grade:null,past_end_of_life:false}),C({asset_id:3,name:'Z',grade:3,past_end_of_life:true}),
  C({asset_id:4,name:'A',grade:5,past_end_of_life:false})]).map(c=>c.asset_id),[3,4,1,2]);
const Y=(year,a,d,e=0,n=0,w=0)=>({year,approved_chf:a,draft_chf:d,end_of_life_components:n,end_of_life_cost_chf:e,end_of_life_without_cost:w});
const years=[Y(2026,0,0,85000,1),Y(2027,165000.1,24000.2),Y(2028,240000,80000,95000,2,1)];
eq(planTotals(years),{approved:405000.1,draft:104000.2,endOfLifeCost:180000,endOfLifeComponents:3,endOfLifeWithoutCost:1});
const pc=planChart(years);eq(pc.max,500000);eq(pc.bars.length,3);eq(pc.bars[0].marker,PLAN_BOX.y0-28.9);eq(pc.bars[1].marker,null);eq(pc.bars[2].approved.height,81.6);eq(pc.bars[2].draft.height,27.2);
eq(pc.bars[2].draft.y,Math.round((PLAN_BOX.y0-81.6-27.2)*10)/10);eq(planChart([Y(2026,0,0)]).max,1000);eq(planChart([]).bars,[]);
eq([500,25000,500000,1000000,2500000].map(axisLabel),['500','25k','500k','1 mio','2.5 mio']);
eq(fundSentence(null,null,100,{from:2026,to:2035}),'Nessun saldo del fondo di rinnovamento registrato.');
eq(fundSentence(420000,'2025-12-31',810000,{from:2026,to:2035}),'Fondo di rinnovamento CHF 420’000 al 31.12.2025: pari al 52% del piano approvato 2026–2035 (CHF 810’000).');
eq(fundSentence(420000,'2025-12-31',0,{from:2026,to:2035}),'Fondo di rinnovamento CHF 420’000 al 31.12.2025. Nessun investimento approvato tra 2026 e 2035.');
const I=(id,year,amount,status)=>({id,building_id:1,building:'Scuola',asset_id:null,asset:null,title:'t'+id,planned_year:year,amount_chf:amount,priority:'NECESSARY',reason:'',status,withdrawn_note:null,
  evidence_ref:'e',created_by_name:'w',created_at:'',can_approve:false,can_withdraw:false});
const g=groupItems([I(1,2028,10,'DRAFT'),I(2,2027,5,'WITHDRAWN'),I(3,2027,7.5,'APPROVED'),I(4,2027,20.25,'DRAFT')]);
eq(g.map(x=>[x.year,x.items.map(i=>i.id),x.total,x.overdue]),[[2027,[4,3,2],27.75,false],[2028,[1],10,false]]);
const g2=groupItems([{...I(5,2025,100,'APPROVED'),overdue:true},I(6,2025,50,'COMPLETED'),I(7,2025,9,'WITHDRAWN'),I(8,2025,70,'DRAFT')]);
eq(g2.map(x=>[x.year,x.items.map(i=>i.id),x.total,x.overdue]),[[2025,[5,8,6,7],170,true]]);
eq(boardKpis([B({element_grades:[0,1,0,2,0],past_unchecked:0,stale_assessments:3}),B({grades:[0,1,0,0,1],components:2,unassessed:1,past_end_of_life:0})],years),
  {grades:[1,2,5,4,1],elementGrades:[0,1,0,2,0],components:7,unassessed:1,past:1,pastUnchecked:0,stale:3,bad:7,assessed:16,approved:405000.1,draft:104000.2});
eq(lifeNote({life_status:'PAST_UNCHECKED',grade:null}),'da rivalutare: nessuna valutazione dopo la fine vita');eq(lifeNote({life_status:'PAST_ASSESSED',grade:2}),'rivalutato dopo la fine vita: resta in servizio');
eq(lifeNote({life_status:'PAST_ASSESSED',grade:4}),'');eq(lifeNote({life_status:'WITHIN',grade:2}),'');eq(lifeNote({grade:2}),'');
eq(completionText({completed_on:'2026-11-19',actual_chf:251300.4,amount_chf:240000,completion_ref:'x'}),'Realizzato il 19.11.2026 · consuntivo CHF 251’300.40, CHF 11’300 sopra il preventivo');
eq(completionText({completed_on:'2026-11-19',actual_chf:230000,amount_chf:240000,completion_ref:'x'}),'Realizzato il 19.11.2026 · consuntivo CHF 230’000, CHF 10’000 sotto il preventivo');
eq(completionText({completed_on:'2026-11-19',actual_chf:240000,amount_chf:240000,completion_ref:'x'}),'Realizzato il 19.11.2026 · consuntivo CHF 240’000, pari al preventivo');
eq(completionText({completed_on:'2026-11-19',actual_chf:null,amount_chf:240000,completion_ref:'x'}),'Realizzato il 19.11.2026 · consuntivo non dichiarato (preventivo CHF 240’000)');
const csv=planCsv([{...I(1,2027,165000,'APPROVED'),asset:'Caldaia',reason:'=SUM(A1)',overdue:false},{...I(2,2025,10.5,'APPROVED'),overdue:true},{...I(3,2026,5,'COMPLETED'),completed_on:'2026-11-19',actual_chf:6.25,title:'Tetto; lato "nord"'}]).split('\r\n');
eq(csv.length,5);eq(csv[0].split(';').length,12);eq(csv[1],"2027;Scuola;Caldaia;t1;Necessario;165000.00;Approvato;;;'=SUM(A1);e;w");
eq(csv[2].split(';')[6],'Approvato, in ritardo');eq(csv[3],'2026;Scuola;;"Tetto; lato ""nord""";Necessario;5.00;Realizzato;2026-11-19;6.25;;e;w');
console.log(`PASS condition model: grades, sentences, life cycle, plan chart, fund, grouping (${n} assertions)`);
