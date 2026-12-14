// Node 22+: node --experimental-strip-types tools/test_add_buildings_v0426.mjs
// v0.4.26 · add buildings from the search results: entry date, row state, selection, bar text, sequential batch with a fake server,
// stop on «too many requests» / network, retry with new keys, summary by outcome, status reading in chunks of 50.
import assert from 'node:assert/strict';
const M=await import('../web/src/add-buildings-model.ts');
let n=0;const eq=(a,b,m)=>{assert.deepEqual(a,b,m);n++;};

// ---- entry date: 1 January of the current year, at most today, not before 2000 (same rule as the server parser)
eq(M.defaultEntryDate('2026-11-29'),'2026-01-01','default date');
eq(M.defaultEntryDate('2026-01-01'),'2026-01-01','default date on 1 January');
eq(M.validateEntryDate('2026-01-01','2026-11-29'),null,'valid date');
eq(M.validateEntryDate('2026-11-29','2026-11-29'),null,'today is valid');
eq(M.validateEntryDate('2000-01-01','2026-11-29'),null,'2000 is valid');
assert.match(M.validateEntryDate('2026-11-30','2026-11-29'),/futuro|oggi/,'future');n++;
assert.match(M.validateEntryDate('1999-12-31','2026-11-29'),/2000/,'before 2000');n++;
assert.match(M.validateEntryDate('','2026-11-29'),/data/i,'empty');n++;
assert.match(M.validateEntryDate('2026-02-30','2026-11-29'),/data/i,'impossible day');n++;
assert.match(M.validateEntryDate('29.11.2026','2026-11-29'),/data/i,'wrong format');n++;

// ---- state of a row
eq(M.rowState({known:true,in_portfolio:true,in_other:false}),'in_portfolio','in this portfolio');
eq(M.rowState({known:true,in_portfolio:true,in_other:true}),'in_portfolio','in both: this one wins');
eq(M.rowState({known:true,in_portfolio:false,in_other:true}),'shared','in another one');
eq(M.rowState({known:true,in_portfolio:false,in_other:false}),'new','known, in none');
eq(M.rowState({known:false,in_portfolio:false,in_other:false}),'new','unknown');
eq(M.rowState(undefined),'new','status not read: the server decides (409)');
eq(M.canSelect('in_portfolio'),false,'no box for a building already in');
eq(M.canSelect('shared'),true,'box for a shared one');
eq(M.canSelect('new'),true,'box for a new one');
eq(M.rowLabel('in_portfolio'),'Nel portafoglio','label in');
eq(M.rowLabel('shared'),'In un altro portafoglio: sarà condiviso','label shared');
eq(M.rowLabel('new'),null,'no label for a new one');

// ---- rows with the same EGID (more entrances): one state, one submission
eq(M.uniqueEgids([5,3,5,9,3]),[5,3,9],'unique, in order');
eq(M.uniqueEgids([]),[],'unique of nothing');
eq(M.pageSelectable([5,3,5,9],new Map([[3,{known:true,in_portfolio:true,in_other:false}]])),[5,9],'selectable of a page');

// ---- selection
let sel=new Set();
sel=M.toggled(sel,5);sel=M.toggled(sel,9);eq([...sel],[5,9],'toggle on');
sel=M.toggled(sel,5);eq([...sel],[9],'toggle off');
eq([...M.pruned(new Set([5,9,12]),[9,12])],[9,12],'pruned to what can still be chosen');
eq(M.allChosen(new Set([5,9]),[5,9]),true,'all chosen');
eq(M.allChosen(new Set([5]),[5,9]),false,'not all chosen');
eq(M.allChosen(new Set(),[]),false,'nothing to choose is not «all chosen»');

// ---- texts
eq(M.barText(0,'Comune di Mendrisio'),'Scegli uno o più edifici da aggiungere a «Comune di Mendrisio».','bar with none');
eq(M.barText(1,'Comune di Mendrisio'),'Aggiungi 1 edificio a «Comune di Mendrisio»','bar with one');
eq(M.barText(7,'Comune di Mendrisio'),'Aggiungi 7 edifici a «Comune di Mendrisio»','bar with seven');
eq(M.barText(1493,'X'),'Aggiungi 1’493 edifici a «X»','bar with a big number');
eq(M.progressText(3,7),'3 di 7','progress');
eq(M.progressText(1234,1500),'1’234 di 1’500','progress with separators');

// ---- the batch, against a fake server (the real contract: POST /api/buildings/add, one EGID, one Idempotency-Key)
const fake=(script,log=[])=>async(body,key)=>{
  log.push({body,key});
  const r=script[body.egid];
  if(r instanceof Error)throw r;
  if(typeof r==='function')return r(body,key);
  return {building_id:1000+body.egid,membership_id:1,created:true,name:'Edificio '+body.egid,located:true,coordinate_source:'BUILDING',shared:false,...(r??{})};
};
const fail=(status,message)=>Object.assign(new Error(message),{status});
let k=0;const newKey=()=>'key-'+(++k);
const run=(egids,script,extra={})=>{const log=[],prog=[];
  return M.runBatch({egids,portfolioId:7,validFrom:'2026-01-01',post:fake(script,log),newKey,onProgress:(d,t)=>prog.push([d,t]),...extra}).then(res=>({res,log,prog}));};

{const {res,log,prog}=await run([11,12,11,13],{12:{shared:true,created:false}});
 eq(log.map(l=>l.body),[{portfolio_id:7,egid:11,valid_from:'2026-01-01'},{portfolio_id:7,egid:12,valid_from:'2026-01-01'},{portfolio_id:7,egid:13,valid_from:'2026-01-01'}],'one call per EGID, in order, same body shape');
 eq(new Set(log.map(l=>l.key)).size,3,'a new key for every EGID');
 eq(res.map(r=>[r.egid,r.outcome]),[[11,'added'],[12,'shared'],[13,'added']],'outcomes');
 eq(res[0].response.building_id,1011,'response kept');
 eq(prog,[[0,3],[1,3],[2,3],[3,3]],'progress: 0 of 3 … 3 of 3');}

// errors that stay on one building: the batch goes on
{const {res,log}=await run([1,2,3,4,5],{1:fail(409,'Edificio già nel portafoglio.'),2:fail(404,'EGID non trovato nel registro.'),
   3:fail(502,'Il registro non indica il Comune: edificio non aggiungibile.'),4:fail(400,'Data non valida.')});
 eq(log.length,5,'all five tried');
 eq(res.map(r=>r.outcome),['already','not_found','no_municipality','failed','added'],'409 already, 404 not found, 502 with «Comune» missing municipality, other failed');
 eq(res[1].message,'EGID non trovato nel registro.','server message kept');
 eq(res[3].message,'Data non valida.','message of a failure kept');}
{const {res}=await run([1],{1:fail(502,'Registro non raggiungibile.')});eq(res[0].outcome,'not_found','502 without «Comune»: not found');}

// 429: the batch stops; the one refused and the rest wait for «Riprova»
{const {res,log,prog}=await run([1,2,3,4],{3:fail(429,'Troppe richieste.')});
 eq(log.length,3,'stops at the 429');
 eq(res.map(r=>[r.egid,r.outcome]),[[1,'added'],[2,'added'],[3,'retry'],[4,'retry']],'refused and remaining to retry');
 eq(prog[prog.length-1],[2,4],'progress ends at what was done');}
// network down (status 0 or no status): same
{const {res}=await run([1,2],{1:fail(0,'Programma non raggiungibile.')});eq(res.map(r=>r.outcome),['retry','retry'],'network: all to retry');}
{const {res}=await run([1,2],{1:new TypeError('boom')});eq(res.map(r=>r.outcome),['retry','retry'],'unknown error: stop, nothing lost');}
// no rights or no session: stop, the one refused is a failure, the rest wait
{const {res}=await run([1,2,3],{2:fail(403,'Non autorizzato.')});eq(res.map(r=>r.outcome),['added','failed','retry'],'403 stops');}
// the person stops the batch
{let stop=false;const {res,log}=await run([1,2,3],{1:()=>{stop=true;return {building_id:1,membership_id:1,created:true,name:'a',located:true,shared:false};}},{shouldStop:()=>stop});
 eq(log.length,1,'stopped after the first');eq(res.map(r=>r.outcome),['added','retry','retry'],'stopped: rest to retry');}
eq((await run([],{})).res,[],'nothing to add');

// «Riprova»: only the ones to retry, with new keys
{const first=await run([1,2,3],{2:fail(429,'x')});
 const again=M.retryEgids(first.res);eq(again,[2,3],'retry list');
 const second=await run(again,{});
 eq(second.res.map(r=>r.outcome),['added','added'],'retry succeeds');
 eq(second.log.some(l=>first.log.some(f=>f.key===l.key)),false,'retry uses new keys');
 eq(M.mergeResults(first.res,second.res).map(r=>[r.egid,r.outcome]),[[1,'added'],[2,'added'],[3,'added']],'results merged: the retry replaces «retry»');}

// ---- summary by outcome
{const res=[{egid:1,outcome:'added'},{egid:2,outcome:'added'},{egid:3,outcome:'shared'},{egid:4,outcome:'already'},{egid:5,outcome:'already'},
   {egid:6,outcome:'not_found',message:'EGID non trovato nel registro.'},{egid:7,outcome:'no_municipality',message:'Comune mancante.'},
   {egid:8,outcome:'failed',message:'Data non valida.'},{egid:9,outcome:'retry'},{egid:10,outcome:'retry'}];
 const lines=M.summaryLines(res);
 eq(lines.map(l=>[l.outcome,l.count]),[['added',2],['shared',1],['already',2],['not_found',1],['no_municipality',1],['failed',1],['retry',2]],'one line per outcome, fixed order, none for zero');
 eq(lines.map(l=>l.text),['2 edifici aggiunti.','1 edificio aggiunto e condiviso: era già in un altro portafoglio.','2 edifici erano già nel portafoglio.',
   '1 edificio non trovato nel registro.','1 edificio senza Comune nel registro: non si può aggiungere.','1 edificio non aggiunto.',
   '2 edifici da riprovare: troppe richieste o rete assente.'],'texts');
 eq(lines.find(l=>l.outcome==='not_found').egids,[6],'egids of a line');
 eq(lines.find(l=>l.outcome==='failed').messages,['Data non valida.'],'messages of a line');
 eq(M.summaryHeadline(res),'Lotto interrotto: 8 edifici su 10 elaborati.','headline of a stopped batch');
 eq(M.summaryHeadline(res.slice(0,3)),'Fatto: 3 edifici elaborati.','headline');
 eq(M.summaryHeadline(res.slice(0,1)),'Fatto: 1 edificio elaborato.','headline of one');
 eq(M.summaryLines([]),[],'empty summary');
 eq(M.summaryLines([{egid:1,outcome:'added'}])[0].text,'1 edificio aggiunto.','one added');
 eq(M.summaryLines(Array.from({length:1493},(_,i)=>({egid:i,outcome:'added'})))[0].text,'1’493 edifici aggiunti.','separator in the summary');}

// rows after a batch: what is in now has no box
{const st=new Map([[1,{known:false,in_portfolio:false,in_other:false}]]);
 const after=M.afterBatch(st,[{egid:1,outcome:'added'},{egid:2,outcome:'shared'},{egid:3,outcome:'already'},{egid:4,outcome:'not_found'},{egid:5,outcome:'retry'}]);
 eq([...after.keys()].sort(),[1,2,3],'only the ones now in the portfolio change');
 eq(after.get(1),{known:true,in_portfolio:true,in_other:false},'in the portfolio now');
 eq(st.get(1).in_portfolio,false,'the old map is not touched');
 eq(M.rowState(after.get(2)),'in_portfolio','shared added: in this portfolio');}

// ---- reading the status of a page: chunks of 50, never a failure of the page
{const calls=[];const get=async path=>{calls.push(path);const ids=new URL(path,'http://x').searchParams.get('egids').split(',').map(Number);
   return {items:ids.map(e=>({egid:e,known:true,in_portfolio:e%2===0,in_other:false}))};};
 const egids=Array.from({length:120},(_,i)=>i+1);
 const r=await M.fetchStatuses(7,[...egids,5,5],get);
 eq(calls.length,3,'120 EGID: three calls');
 eq(calls[0].startsWith('/api/portfolio/7/egid-status?egids=1,2,3'),true,'path');
 eq(calls.map(c=>c.split('=')[1].split(',').length),[50,50,20],'chunks of 50, repeated EGID once');
 eq(r.failed,false,'not failed');eq(r.status.size,120,'all read');eq(r.status.get(2).in_portfolio,true,'merged');}
{let i=0;const get=async path=>{if(++i===2)throw fail(500,'x');const ids=new URL(path,'http://x').searchParams.get('egids').split(',').map(Number);
   return {items:ids.map(e=>({egid:e,known:false,in_portfolio:false,in_other:false}))};};
 const r=await M.fetchStatuses(7,Array.from({length:60},(_,i)=>i+1),get);
 eq(r.failed,true,'one chunk failed: flagged');eq(r.status.size,50,'the others are kept');}
eq((await M.fetchStatuses(7,[],async()=>{throw new Error('no call')})).status.size,0,'no EGID, no call');

// ---- the sentence after one added building (building sheet): where it is on the map
eq(M.addedNote({building_id:1,membership_id:1,created:true,name:'Via Lugano 1',located:true,coordinate_source:'BUILDING',shared:false}),'«Via Lugano 1» aggiunto al portafoglio.','note, located');
eq(M.addedNote({building_id:1,membership_id:1,created:true,name:'A',located:false,shared:false}),'«A» aggiunto al portafoglio. Il registro non indica coordinate utilizzabili: non comparirà sulla mappa.','note, not located');
eq(M.addedNote({building_id:1,membership_id:1,created:true,name:'A',located:true,coordinate_source:'ENTRANCE',shared:false}),'«A» aggiunto al portafoglio. Sulla mappa è al punto dell’ingresso: il registro non indica il punto dell’edificio.','note, entrance');
eq(M.addedNote({building_id:1,membership_id:1,created:false,name:'A',located:true,coordinate_source:'BUILDING',shared:true}),'«A» aggiunto al portafoglio e condiviso con un altro portafoglio.','note, shared');

console.log(`ok: ${n} controlli`);
