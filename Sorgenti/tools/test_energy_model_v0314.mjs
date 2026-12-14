import assert from 'node:assert/strict';
import {dayChart,weekChart,sparkPoints,boardKpis,boardBanner,flowSteps,primaryThreshold,ruleSentence,ruleState,formatDuration,formatNumber,
  localTime,localDay,nowPosition,unitLabel,CHART_BOX,evaluationState} from '../web/src/energy-model.ts';
const H=(hour,measured,reference=null,spread=0.1)=>({hour,measured,intervals:measured===null?0:4,reference,
  reference_low:reference===null?null:reference*(1-spread),reference_high:reference===null?null:reference*(1+spread),reference_days:reference===null?0:20});
const profile=[9,8,8,8,9,12,22,38,30,24];
const hours=Array.from({length:24},(_,h)=>H(h,h<profile.length?profile[h]:null,[9,8,8,8,9,11,16,22,24,23,22,21,20,21,22,21,20,22,24,23,18,14,11,10][h]));
const th=[{rule_id:1,rule_code:'PICCO',severity:'CRITICAL',value:32},{rule_id:2,rule_code:'NOTTE',severity:'WARNING',value:20}];
assert.equal(primaryThreshold(th).rule_id,1,'most severe threshold');
assert.equal(primaryThreshold([{rule_id:1,rule_code:'A',severity:'HIGH',value:50},{rule_id:2,rule_code:'B',severity:'HIGH',value:40}]).rule_id,2,'lowest on a tie');
assert.equal(primaryThreshold([]),null);
const c=dayChart(hours,th,9.75,'kW');
assert.equal(c.max,50,'axis rounded above the peak');
assert.equal(c.segments.length,1);assert.equal(c.segments[0].split(' ').length,10,'only measured hours are drawn');
assert.equal(c.over.length,1,'one region above the primary threshold');
assert.equal(c.over[0].split(' ').length,3,'crossing, peak, crossing');
assert.ok(c.band.split(' ').length===48&&c.reference.split(' ').length===24);
assert.equal(c.thresholds.filter(t=>t.primary).length,1);
assert.equal(c.peak.hour,7);assert.equal(c.peak.value,38);
assert.equal(c.gaps.length,0);
assert.ok(c.nowX>c.last.x&&c.nowX<CHART_BOX.x1);
// a hole in the morning: the line breaks and the hours are hatched
const holed=hours.map(h=>h.hour===3||h.hour===4?H(h.hour,null,h.reference):h);
const g=dayChart(holed,[],9.75,'kW');
assert.equal(g.segments.length,2,'line broken at the gap');
assert.equal(g.gaps.length,1,'adjacent missing hours merge');assert.ok(g.gaps[0].width>50);
assert.equal(g.over.length,0,'no threshold, no highlighted area');
// data stopped: later elapsed hours are a gap too, future hours are not
const stopped=hours.map(h=>h.hour>=7?H(h.hour,null,h.reference):h);
assert.equal(dayChart(stopped,[],9.75,'m3/h').gaps.length,1);
assert.equal(dayChart(hours.map(h=>H(h.hour,null)),[],9.75,'kW').segments.length,0);
// week
const days=['2026-11-12','2026-11-13','2026-11-14','2026-11-15','2026-11-16','2026-11-17','2026-11-18'].map((date,i)=>({date,valid_intervals:i===6?43:96,consumption:i===3?null:400+i,peak_rate:30,mean_rate:17}));
const w=weekChart(days,true,'2026-11-18');
assert.equal(w.bars.length,7);assert.equal(w.bars[6].label,'oggi');assert.equal(w.bars[0].label,'gio 12');
assert.equal(w.bars[3].height,0,'a day without data stays empty');assert.ok(w.bars[6].partial&&!w.bars[0].partial);
assert.equal(weekChart(days,false,'2026-11-18').bars[3].value,17,'spot readings use the mean power');
assert.equal(sparkPoints([1,2,null,4]).split(' ').length,3);assert.equal(sparkPoints([null,5]),'');assert.equal(sparkPoints(null),'');
// figures
const quality={expected_intervals:43,valid_intervals:43,coverage_percent:100,suspect:0,rejected:0,last_sample_utc:'2026-11-18T09:30:00Z',interval_seconds:900};
const instant={point_id:1,analysable:true,rate_unit:'kW',consumption_unit:null,hours,quality,thresholds:th,peak_rate:38,peak_at_utc:'2026-11-18T06:00:00Z',rules:[],flow:null};
const k=boardKpis(instant);
assert.deepEqual(k.map(x=>x.label),['Potenza media di oggi','Picco di oggi','Letture ricevute'],'spot power is never shown as energy');
assert.ok(k[0].note.startsWith('+'));assert.equal(k[1].tone,'crit');assert.ok(k[1].note.includes('07:00')&&k[1].note.includes('oltre la soglia di 32'));
assert.equal(k[2].value,'43 su 43');assert.equal(k[2].tone,'ok');
const cumulative={...instant,consumption_unit:'m3',rate_unit:'m3/h',observed_today:3.286,delta_percent:6.3,thresholds:[],peak_rate:1.42,quality:{...quality,valid_intervals:30,expected_intervals:42,coverage_percent:71.4}};
const kc=boardKpis(cumulative);
assert.equal(kc[0].label,'Da mezzanotte');assert.equal(kc[0].value,'3.29 m³');assert.equal(kc[0].tone,'warn');assert.equal(kc[2].tone,'crit');
assert.equal(boardKpis({...cumulative,delta_percent:null})[0].note,'Riferimento non disponibile');
assert.deepEqual(boardKpis({point_id:9,analysable:false,rules:[],flow:null}),[]);
// banner and path
const point={id:1,label:'El',channel_code:'EL',unit_code:'kW',reading_kind:'INSTANT',analysable:true,rate_unit:'kW',latest_value:22,latest_utc:'2026-11-18T09:30:00Z',data_state:'VALID',state:'CRIT',open_cases:1,spark:null};
const flow={case_id:3,status:'RAISED',raised_at_utc:'2026-11-18T06:15:40Z',closed_at_utc:null,rule_id:1,rule_code:'PICCO',severity:'CRITICAL',comparator:'GT',threshold:32,
  raised_value:37.8,raised_sample_utc:'2026-11-18T06:15:00Z',rule_outcome:'BREACH',unit_code:'kW',work_order:null};
let b=boardBanner(point,{...instant,flow},'2026-11-18');
assert.equal(b.tone,'crit');assert.equal(b.primary.action,'ACKNOWLEDGE');assert.equal(b.secondary.action,'CREATE_ORDER');
assert.ok(b.text.startsWith('Oggi 07:15: 37.8 kW contro una soglia di 32 kW.'));
b=boardBanner(point,{...instant,flow:{...flow,status:'ACKNOWLEDGED'}},'2026-11-18');
assert.equal(b.primary.action,'CREATE_ORDER');assert.equal(b.secondary,null,'cannot close while the value is still out');
b=boardBanner(point,{...instant,flow:{...flow,status:'ACKNOWLEDGED',rule_outcome:'NORMAL',work_order:{id:18,status:'IN_PROGRESS',assignee:'reviewer',title:'x'}}},'2026-11-18');
assert.equal(b.primary.action,'OPEN_ORDER');assert.equal(b.secondary.action,'RESOLVE');assert.ok(b.text.includes('Il valore è rientrato.')&&b.text.includes('OL-0018 in corso, reviewer'));
b=boardBanner({...point,state:'WARN'},{...instant,flow:{...flow,comparator:'STALE',severity:'WARNING',threshold:null}},'2026-11-18');
assert.equal(b.tone,'warn');assert.ok(b.text.startsWith('Nessuna lettura valida dalle 07:15.'));
assert.equal(boardBanner({...point,data_state:'STALE',state:'NODATA'},{...instant,flow:null},'2026-11-18').tone,'warn');
// v0.3.16: "all fine" needs active rules that have looked at the newest reading (latest_utc 09:30Z).
const R=(evaluated_at_utc,status='ACTIVE')=>({id:1,rule_code:'PICCO',comparator:'GT',threshold:32,unit_code:'kW',severity:'CRITICAL',status,last_outcome:'NORMAL',evaluated_at_utc,open_case_id:null,stale_after_seconds:null,consecutive_samples:1});
const okPoint={...point,state:'OK'};
b=boardBanner(okPoint,{...instant,flow:null},'2026-11-18');assert.equal(b.tone,'info');assert.equal(b.title,'Punto non sorvegliato');assert.equal(b.primary,null);
assert.equal(boardBanner(okPoint,{...instant,rules:[R('2026-11-18T09:31:00Z','DISABLED')],flow:null},'2026-11-18').tone,'info','a disabled rule does not watch anything');
b=boardBanner(okPoint,{...instant,rules:[R(null)],flow:null},'2026-11-18');assert.equal(b.tone,'warn');assert.equal(b.title,'Soglie mai verificate');assert.equal(b.primary.action,'EVALUATE');
b=boardBanner(okPoint,{...instant,rules:[R('2026-11-18T09:31:00Z'),R('2026-11-18T09:20:00Z')],flow:null},'2026-11-18');
assert.equal(b.title,'Soglie da verificare','one rule behind the newest reading is enough');assert.equal(b.primary.action,'EVALUATE');assert.ok(b.text.includes('oggi 10:20')&&b.text.includes('oggi 10:30'));
assert.equal(boardBanner(okPoint,{...instant,rules:[R('2026-11-18T09:26:00Z')],flow:null},'2026-11-18',{worker:true}).tone,'ok','one background cycle of delay is normal');
assert.equal(boardBanner(okPoint,{...instant,rules:[R('2026-11-18T09:20:00Z')],flow:null},'2026-11-18',{worker:true}).tone,'warn');
b=boardBanner(okPoint,{...instant,rules:[R('2026-11-18T09:31:00Z')],flow:null},'2026-11-18');assert.equal(b.tone,'ok');assert.ok(b.text.startsWith('Soglie verificate oggi 10:31'));
b=boardBanner(okPoint,{...instant,rules:[R('2026-11-18T09:31:00Z')],flow:{...flow,status:'RESOLVED',closed_at_utc:'2026-11-17T10:00:00Z'}},'2026-11-18');
assert.equal(b.tone,'ok');assert.ok(b.text.includes('Ultimo allarme chiuso'));
assert.equal(evaluationState(okPoint,{...instant,rules:[R('2026-11-18T09:31:00Z')]}).state,'CURRENT');assert.equal(evaluationState(okPoint,{...instant,rules:[]}).state,'NONE');
// Several alarms on one point: the banner follows the one the page selected.
const second={...flow,case_id:9,rule_code:'NOTTE',severity:'WARNING',threshold:20};
b=boardBanner(point,{...instant,flow,flows:[flow,second]},'2026-11-18',{flow:second});assert.equal(b.tone,'warn');assert.ok(b.title.includes('NOTTE'));
// The hour that does not exist when the clocks go forward is not a gap in the data.
assert.equal(dayChart(hours.map(h=>h.hour===2?{...H(2,null,h.reference),skipped:true}:h),[],9.75,'kW').gaps.length,0);
assert.equal(dayChart(hours.map(h=>h.hour===2?H(2,null,h.reference):h),[],9.75,'kW').gaps.length,1);
assert.deepEqual(flowSteps(null,'2026-11-18').map(s=>s.state),['todo','todo','todo','todo']);
assert.deepEqual(flowSteps(flow,'2026-11-18').map(s=>s.state),['done','now','todo','todo']);
assert.deepEqual(flowSteps({...flow,status:'ACKNOWLEDGED'},'2026-11-18').map(s=>s.state),['done','done','now','todo']);
const withOrder={...flow,status:'ACKNOWLEDGED',rule_outcome:'NORMAL',work_order:{id:18,status:'IN_PROGRESS',assignee:'',title:'x'}};
assert.deepEqual(flowSteps(withOrder,'2026-11-18').map(s=>s.state),['done','done','now','todo']);
assert.equal(flowSteps(withOrder,'2026-11-18')[2].link,'ORDER');
assert.deepEqual(flowSteps({...withOrder,status:'RESOLVED',closed_at_utc:'2026-11-18T11:00:00Z'},'2026-11-18').map(s=>s.state),['done','done','done','done']);
assert.equal(flowSteps({...flow,status:'FALSE_POSITIVE',closed_at_utc:'2026-11-18T11:00:00Z'},'2026-11-18')[3].title,'Chiuso come falso allarme');
// small helpers
const rule={id:1,rule_code:'PICCO',comparator:'GT',threshold:32,unit_code:'kW',severity:'CRITICAL',status:'ACTIVE',last_outcome:'NORMAL',evaluated_at_utc:null,open_case_id:null,stale_after_seconds:null,consecutive_samples:2};
assert.equal(ruleSentence(rule),'oltre 32 kW per 2 letture consecutive');
assert.equal(ruleSentence({...rule,comparator:'STALE',threshold:null,stale_after_seconds:7200,consecutive_samples:1}),'nessuna lettura per 2 ore');
assert.equal(formatDuration(900),'15 minuti');assert.equal(formatDuration(3600),'1 ora');
assert.equal(ruleState(rule).label,'Regolare');assert.equal(ruleState({...rule,open_case_id:3}).tone,'crit');
assert.equal(ruleState({...rule,status:'DRAFT'}).label,'In attesa di approvazione');assert.equal(ruleState({...rule,last_outcome:null}).label,'Mai verificata');
assert.equal(localTime('2026-11-18T06:00:00Z'),'07:00');assert.equal(localTime('2026-07-01T06:00:00Z'),'08:00','summer time');assert.equal(localTime(null),'—');
assert.equal(localDay('2026-11-18T06:00:00Z','2026-11-18'),'oggi 07:00');assert.equal(localDay('2026-11-17T23:30:00Z','2026-11-18'),'oggi 00:30');
assert.equal(localDay('2026-11-16T15:30:00Z','2026-11-18'),'16.11.2026 16:30');
assert.equal(nowPosition('2026-11-18T09:45:00Z',10),10.75);assert.equal(nowPosition('2026-11-18T22:45:00Z',23),23);
assert.equal(unitLabel('m3'),'m³');assert.equal(formatNumber(null),'—');assert.match(formatNumber(12345.6),/^12.346$/);
console.log('PASS energy model: chart geometry, week bars, figures, banner, evaluation state, several alarms, clock change, path, helpers');
