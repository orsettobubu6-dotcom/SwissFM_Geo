// v0.4.20 · Position of a building: reading coordinates in every form, swapped values, outside Switzerland,
// LV95 <-> WGS84, distance and direction of a move, the texts, and the comparison with the federal register.
// node --experimental-strip-types tools/test_position_v0420.mjs
import assert from 'node:assert/strict';
const M=await import('../web/src/position-model.ts');
const {swissInt}=await import('../web/src/ui-format.ts');   // v0.4.21: the one formatter lives in ui-format
let n=0;const eq=(a,b,m)=>{assert.deepEqual(a,b,m);n++;};const near=(a,b,tol,m)=>{assert.ok(Math.abs(a-b)<=tol,`${m}: ${a} vs ${b}`);n++;};
const ok=(r,m)=>{assert.equal(r.ok,true,m+' -> '+JSON.stringify(r));n++;return r;};
const no=(r,re,m)=>{assert.equal(r.ok,false,m+' accepted');assert.match(r.error,re,m);n++;return r;};

// numbers as people write them
for(const [raw,v] of [['2720183',2720183],['2’720’183',2720183],["2'720'183.18",2720183.18],['2 720 183',2720183],['2 720 183',2720183],
  ['2720183,18',2720183.18],['45,87164',45.87164],['45.87164',45.87164],['  1081187 ',1081187],['E 2’720’183',2720183],['N 1’081’187',1081187],['45.87164°',45.87164],['+8.98638',8.98638]])
  eq(M.parseNumber(raw),v,'number '+raw);
for(const raw of ['','abc','1,2,3','2.720,183','12-34','1e5','--3','2’720’18x'])eq(M.parseNumber(raw),null,'not a number '+raw);

// a pair in one field
eq(M.splitPair('2720183 1081187'),['2720183','1081187'],'pair with space');
eq(M.splitPair('2720183, 1081187'),['2720183','1081187'],'pair with comma and space');
eq(M.splitPair('2720183,1081187'),['2720183','1081187'],'pair with bare comma');
eq(M.splitPair('2720183.18;1081187.06'),['2720183.18','1081187.06'],'semicolon');
eq(M.splitPair('E 2’720’183 / N 1’081’187'),['2’720’183','1’081’187'],'our own text pasted back');
eq(M.splitPair('45.87164, 8.98638'),['45.87164','8.98638'],'WGS pair');
eq(M.splitPair('45,87164 8,98638'),['45,87164','8,98638'],'WGS pair with decimal commas');
eq(M.splitPair('45.87164,8.98638'),['45.87164','8.98638'],'WGS bare comma');
eq(M.splitPair('45.87164° N, 8.98638° E'),['45.87164','8.98638'],'WGS with degree signs');
eq(M.splitPair('2720183,18'),null,'a decimal comma is not a pair');
eq(M.splitPair('2 720 183'),null,'a number with spaces is not a pair');
eq(M.splitPair('2720183'),null,'one number');eq(M.splitPair(''),null,'empty');

// LV95 resolution
let r=ok(M.resolveLv95('2720183','1081187'),'plain');near(r.lat,45.8716,0.003,'lat');near(r.lon,8.9864,0.003,'lon');eq(r.send,{e:2720183,n:1081187},'sent as written');
r=ok(M.resolveLv95("2'720'183.18",'1’081’187,06'),'swiss separators');eq(r.send,{e:2720183.18,n:1081187.06},'decimals');
ok(M.resolveLv95('E 2’720’183','N 1’081’187'),'with labels');
no(M.resolveLv95('1081187','2720183'),/^Sembra che Est e Nord siano scambiati: Est comincia con 2, Nord con 1\.$/,'swapped');
no(M.resolveLv95('','1081187'),/Scrivere la coordinata Est/,'empty E');no(M.resolveLv95('2720183',' '),/Scrivere la coordinata Nord/,'empty N');
no(M.resolveLv95('abc','1081187'),/Est non è un numero/,'E text');no(M.resolveLv95('2720183','x1'),/Nord non è un numero/,'N text');
no(M.resolveLv95('2600000','1500000'),/Nord è fuori dalla Svizzera/,'N too far');
no(M.resolveLv95('2300000','1081187'),/Est è fuori dalla Svizzera/,'E too far (France)');
no(M.resolveLv95('0','0'),/fuori dalla Svizzera/,'zero');
no(M.resolveLv95('720183','81187'),/vecchio sistema LV03/,'old LV03 system');
no(M.resolveLv95('2720183','2720183'),/fuori dalla Svizzera/,'same value twice');
// borders of the box
ok(M.resolveLv95('2485000','1075000'),'corner');ok(M.resolveLv95('2834000','1296000'),'opposite corner');no(M.resolveLv95('2834001','1200000'),/Est/,'just outside');

// WGS84 resolution
r=ok(M.resolveWgs('45,87164','8,98638'),'decimal comma');near(r.e,2720183,3,'E');near(r.n,1081187,3,'N');eq(r.send,{lat:45.87164,lon:8.98638},'sent as written');
no(M.resolveWgs('8.98638','45.87164'),/latitudine e longitudine siano scambiate/,'lat/lon swapped');
no(M.resolveWgs('48.85','2.35'),/latitudine è fuori dalla Svizzera/,'Paris');no(M.resolveWgs('46.9','12.5'),/longitudine è fuori/,'Austria east');
no(M.resolveWgs('','8'),/Scrivere la latitudine/,'empty lat');no(M.resolveWgs('46','  '),/Scrivere la longitudine/,'empty lon');no(M.resolveWgs('a','8'),/latitudine non è un numero/,'text lat');

// conversions (swisstopo test point and round trips in Ticino, Bern, Geneva, Basel, Chur)
let w=M.lv95ToWgs(2600000,1200000);near(w.lat,46.95108,0.00002,'Bern lat');near(w.lon,7.43864,0.00002,'Bern lon');
let p=M.wgsToLv95(46.95108,7.43864);near(p.e,2600000,2,'Bern E');near(p.n,1200000,2,'Bern N');
for(const [e,nn] of [[2720183,1081187],[2500000,1117000],[2611000,1267000],[2759000,1190000],[2716930,1078900]]){
  const q=M.lv95ToWgs(e,nn),b=M.wgsToLv95(q.lat,q.lon);near(b.e,e,2,'round trip E '+e);near(b.n,nn,2,'round trip N '+nn);}

// formats
eq(swissInt(2720183.18),'2’720’183','whole metres');eq(swissInt(1081187.6),'1’081’188','rounded');eq(swissInt(999),'999','small');eq(swissInt(0),'0','zero');
eq(M.lv95Text(2720183.18,1081187.06),'E 2’720’183 / N 1’081’187','the line');
eq(M.wgsText(45.871641,8.986384),'45.87164, 8.98638','WGS line');
eq(M.copyText(2720183.18,1081187.06),'2720183.18, 1081187.06','copied text');eq(M.copyText(2720183,1081187),'2720183.00, 1081187.00','two decimals');
eq(M.sourceWords('REA'),'Posizione dal registro federale','REA');eq(M.sourceWords('manual'),'Posizione inserita a mano','manual');
eq(M.sourceWords(null),'Origine della posizione non indicata','unknown');
// what is written can be read back
const back=M.splitPair(M.lv95Text(2720183.18,1081187.06));eq(back.map(M.parseNumber),[2720183,1081187],'our line is readable');

// distance and direction
const O={e:2720000,n:1081000};
for(const [dE,dN,dir] of [[0,10,'nord'],[10,10,'nord-est'],[10,0,'est'],[10,-10,'sud-est'],[0,-10,'sud'],[-10,-10,'sud-ovest'],[-10,0,'ovest'],[-10,10,'nord-ovest']])
  eq(M.moveBetween(O,{e:O.e+dE,n:O.n+dN}).direction,dir,'direction '+dir);
near(M.moveBetween(O,{e:O.e+3,n:O.n+4}).meters,5,1e-9,'3-4-5');
eq(M.moveText(M.moveBetween(O,{e:O.e+8.5,n:O.n+8.5})),'Spostamento: 12 m verso nord-est','12 m north-east');
eq(M.moveText(M.moveBetween(O,{e:O.e+3200,n:O.n})),'Spostamento: 3.2 km verso est','km');
eq(M.moveText(M.moveBetween(O,{e:O.e+0.2,n:O.n})),'Spostamento: nessuno, la posizione resta la stessa.','no move');
eq(M.lengthText(999.4),'999 m','just below the km');eq(M.lengthText(1000),'1.0 km','the km');eq(M.lengthText(37.4),'37 m','metres');
eq([M.needsConfirm(500),M.needsConfirm(500.5),M.needsConfirm(3200)],[false,true,true],'confirmation beyond 500 m');
eq(M.confirmText(3200),'L’edificio si sposta di 3.2 km: confermare?','confirmation sentence');

// register against management
eq(M.registryGap({e:2720183,n:1081187},{e:2720183,n:1081187}),{meters:0,sentence:null},'same');
eq(M.registryGap({e:2720183,n:1081187},{e:2720185,n:1081189}).sentence,null,'3 m: the same place');
eq(M.registryGap({e:2720183,n:1081187},{e:2720183+22.2,n:1081187+29.6}).sentence,'La posizione nel gestionale dista 37 m da quella del registro federale.','37 m');
eq(M.registryGap({e:2720183,n:1081187},{e:2723383,n:1081187}).sentence,'La posizione nel gestionale dista 3.2 km da quella del registro federale.','km');
eq(M.registryGap({e:1,n:1},null),null,'no register');eq(M.registryGap({e:1,n:1},{e:null,n:null}),null,'register without coordinates');
eq(M.registryGap({e:2720183,n:1081187},{e:2720183,n:1081192}).sentence,null,'exactly 5 m is the same place');
eq(M.registryGap({e:2720183,n:1081187},{e:2720183,n:1081192.1}).sentence!==null,true,'5.1 m differs');

// note, missing box, CSV columns
eq(M.noteProblem('rilievo')===null&&M.noteProblem('  ab ')!==null&&M.noteProblem('')!==null&&M.noteProblem('abcd')!==null&&M.noteProblem('abcde')===null,true,'note of at least 5 characters');
eq(M.missingText(2),'2 edifici senza posizione: non compaiono sulla mappa.','missing plural');eq(M.missingText(1),'1 edificio senza posizione: non compare sulla mappa.','missing singular');
eq(M.csvPositionColumns({e:2720183.18,n:1081187.02,lat:45.87164,lon:8.9864,position_source:'REA'}),['2720183.18','1081187.02','45.87164','8.9864','registro federale'],'csv columns: origin in words (v0.4.21)');
eq(M.csvPositionColumns({e:2720183.18,n:1081187.02,lat:45.87164,lon:8.9864,position_source:'manual'})[4],'manuale','csv origin manual');
eq(M.csvPositionColumns({e:2720183.18,n:1081187.02,lat:null,lon:null,position_source:null})[4],'','csv origin not stated');
eq(M.csvPositionColumns({e:2720183.18,n:1081187.02,lat:null,lon:null,position_source:'sconosciuta'})[4],'','csv origin unknown code: no internal code leaks');
eq(M.csvPositionColumns({e:null,n:null,lat:null,lon:null,position_source:null}),['','','','',''],'csv without position');eq(M.csvPositionColumns(undefined),['','','','',''],'csv unknown');
eq(M.CSV_POSITION_HEADERS,['est_lv95','nord_lv95','latitudine','longitudine','origine_posizione'],'csv headers');

// v0.4.20 M8: shared building, far position (409), history of the positions
{
const T=await import('../web/src/time-model.ts');
eq(M.sharedText(2),'Questo edificio è anche in 2 altri portafogli: la posizione cambia per tutti.','plural');
eq(M.sharedText(1),'Questo edificio è anche in 1 altro portafoglio: la posizione cambia per tutti.','singular');
eq([M.sharedText(0),M.sharedText(undefined),M.sharedText(null),M.sharedText(-1),M.sharedText(NaN)],[null,null,null,null,null],'not shared: no line');
const far='La posizione dista 87 km dall’edificio più vicino del portafoglio: controllare le coordinate e confermare.';
eq(M.isFarConflict(409,far),true,'far from the portfolio');
eq(M.isFarConflict(409,'La posizione dista 3,4 km da quella del registro federale: controllare le coordinate e confermare.'),true,'far from the registry');
eq(M.isFarConflict(409,'Un altro utente ha già cambiato la posizione.'),false,'another 409');
eq(M.isFarConflict(400,far),false,'another code');eq(M.isFarConflict(undefined,far),false);eq(M.isFarConflict(409,null),false);
// v0.4.21: the server sends a code with the 409; the sentence is only the fallback for an old server
eq(M.isFarConflict(409,'Frase qualunque, riscritta dal server.','POSITION_FAR'),true,'code recognised without the ending');
eq(M.isFarConflict(409,far,'POSITION_FAR'),true,'code and ending');
eq(M.isFarConflict(409,far,undefined),true,'no code: old server, the ending decides');
eq(M.isFarConflict(409,far,'ALTRO_CODICE'),false,'another code is another case');
eq(M.isFarConflict(409,'Un altro utente ha già cambiato la posizione.','STALE_POSITION'),false,'another 409 with its code');
eq(M.isFarConflict(400,far,'POSITION_FAR'),false,'the code needs a 409');eq(M.isFarConflict(409,null,'POSITION_FAR'),true,'code without any sentence');
eq(M.FAR_CHECK_LABEL,'Confermo: le coordinate sono giuste');
const raw={building_id:5,current:{e:2720195,n:1081190,lat:45.87,lon:8.98,position_source:'manual'},history:[
 {at:'2026-11-27T10:15:00Z',by:'collega',note:'Rilievo del 12.11.2026',before:{e:2720183,n:1081187,lat:45.87,lon:8.98},after:{e:2720195,n:1081190,lat:45.87,lon:8.98},from_other_portfolio:false},
 {at:'2026-07-01T06:00:00Z',by:'capo',note:'',before:null,after:{e:2720183,n:1081187},from_other_portfolio:true},
 {nope:1}]};
const H=M.parseHistory(raw);assert.ok(H);n++;
eq(H.history.length,2,'unusable rows skipped');
eq(M.historyTitle(H.history.length),'Posizioni precedenti (2)');
eq(M.historyLine(H.history[0],T.utcToSwiss),'27.11.2026 11:15 · collega · da E 2’720’183 / N 1’081’187 a E 2’720’195 / N 1’081’190 (12 m) · Rilievo del 12.11.2026','Swiss time (winter +1) and distance');
eq(M.historyLine(H.history[1],T.utcToSwiss),'01.07.2026 08:00 · un altro portafoglio · prima posizione E 2’720’183 / N 1’081’187','summer +2, first position, other portfolio, no note');
eq(M.returnNote(H.history[0],T.utcToSwiss),'Ritorno alla posizione del 27.11.2026','note proposed for going back');
eq(M.returnNote({...H.history[0],at:'2026-12-31T23:30:00Z'},T.utcToSwiss),'Ritorno alla posizione del 01.01.2027','day in Swiss time');
eq(M.historyLine({...H.history[0],at:'2026-11-27T10:15:42Z'},T.utcToSwiss).slice(0,16),'27.11.2026 11:15','seconds are dropped');
eq(M.parseHistory(null),null);eq(M.parseHistory({history:'x'}),null);eq(M.parseHistory({building_id:1,current:null,history:[]}).history,[]);
}
// v0.4.20 (M9): metres are rounded to the metre (223,6 m is 224 m, never 223), also in the sentences of a move and of the history
eq(M.lengthText(223.6),'224 m');eq(M.lengthText(223.4),'223 m');eq(M.moveText(M.moveBetween({e:0,n:0},{e:200,n:100})),'Spostamento: 224 m verso nord-est');
eq(M.confirmText(550.5),'L’edificio si sposta di 551 m: confermare?');
// degrees, minutes, seconds: refused with their own sentence, never split into the two fields (the longitude used to overwrite the latitude)
for(const dms of ['8°56\'24"E','8°56\'24.5"','45°52\'18"N','8° 56′ 24″ E','8°56’24”'])assert.ok(M.isDms(dms),dms),n++;
for(const ok of ['8,98638','8.98638','2\'720\'183','2’720’183.18','45,87164','2720183 1081187','E 2’720’183 / N 1’081’187','8,98638°'])assert.ok(!M.isDms(ok),ok),n++;
eq(M.splitPair('8°56\'24"E'),null,'one DMS value is not a pair');eq(M.splitPair('45°52\'18"N 8°56\'24"E'),null);
eq(M.splitPair('45.87164, 8.98638'),['45.87164','8.98638'],'a decimal pair still splits');
{const r=M.resolveWgs('45,87164','8°56\'24"E');eq(r.ok,false);eq(r.field,'lon');eq(r.error,'La longitudine è scritta in gradi, minuti e secondi: scrivere i gradi decimali, ad esempio 8,98638.');}
{const r=M.resolveWgs('45°52\'18"N','8,98638');eq(r.field,'lat');assert.match(r.error,/gradi, minuti e secondi/);n++;}
eq(M.pickHint('X',false),'Cliccare sulla mappa il punto dell\'edificio «X». Esc per annullare.');eq(M.pickHint('X',true),'Toccare la mappa nel punto dell\'edificio «X», oppure Annulla.');
eq(M.READ_ONLY_WHY,'Il tuo profilo è in sola lettura: la posizione la imposta chi gestisce il portafoglio.');
// the CSV columns: coordinates with the decimal point, as every number of that file
eq(M.csvPositionColumns({e:2720183.18,n:1081187.06,lat:45.87164,lon:8.9864,position_source:'REA'}),['2720183.18','1081187.06','45.87164','8.9864','registro federale']);
// v0.4.21: positions not loaded yet: the export still works, with the five columns empty and a notice
const ready=[['1','2','3','4','manuale'],['','','','','']];
eq(M.csvPositionRows(ready),{rows:ready,notice:null},'positions ready: no notice');
eq(M.csvPositionRows([null,null,null]),{rows:[['','','','',''],['','','','',''],['','','','','']],notice:'Posizioni non ancora caricate: le colonne della posizione sono vuote.'},'positions not loaded: empty columns and the notice');
eq(M.csvPositionRows([]),{rows:[],notice:null},'no buildings: nothing to say');
console.log(`ok test_position_v0420: ${n} controlli`);
