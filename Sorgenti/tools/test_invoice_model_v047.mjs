import assert from 'node:assert/strict';
import {chf,fromRappen} from '../web/src/ui-format.ts';
import {normalizeAmount,toRappen,rappenText,splitEqual,splitByArea,listBuildings,split} from '../web/src/invoice-model.ts';
let n=0;const eq=(a,b)=>{assert.deepEqual(a,b);n++;};
// amounts as people type them
eq(normalizeAmount('1250.50'),'1250.50');eq(normalizeAmount("1'250.50"),'1250.50');eq(normalizeAmount('1’250,5'),'1250.50');eq(normalizeAmount(' CHF 1 250 '),'1250.00');eq(normalizeAmount('0007.5'),'7.50');
for(const bad of['','abc','12.345','1.2.3','-5','1,2,3','1e3','12,','  ','1250.50.','99999999999'])eq(normalizeAmount(bad),null);
eq(toRappen('1250.5'),125050);eq(toRappen('x'),null);eq(rappenText(125050),'1250.50');eq(rappenText(5),'0.05');eq(chf(fromRappen(123456789),2),'CHF 1’234’567.89');eq(chf(fromRappen(-250),2),'−CHF 2.50');eq(chf(fromRappen(149300),2),chf(1493,2));
// equal parts always add up
eq(splitEqual(100000,4),[25000,25000,25000,25000]);eq(splitEqual(10000,3),[3334,3333,3333]);eq(splitEqual(2,3),[1,1,0]);eq(splitEqual(100,0),[]);
for(const [t,k] of [[1,7],[99999,7],[123457,13],[5,2]])eq(splitEqual(t,k).reduce((a,b)=>a+b,0),t);
// by area: proportional, to the cent, and refused when an area is missing
eq(splitByArea(100000,[100,300]),[25000,75000]);eq(splitByArea(10000,[1,1,1]),[3334,3333,3333]);eq(splitByArea(100,[1,2]),[33,67]);
eq(splitByArea(100000,[100,null]),null);eq(splitByArea(100000,[100,0]),null);eq(splitByArea(100000,[100,-5]),null);eq(splitByArea(100000,[]),null);eq(splitByArea(100000,[100,NaN]),null);
for(const areas of [[812.5,1282,400],[1,1000000],[3,3,3,3,3,3,3]])eq(splitByArea(98765,areas).reduce((a,b)=>a+b,0),98765);
eq(splitByArea(98765,[1,1000000])[0],0);                                   // a tiny building may get nothing: shown, not hidden
// the list under the search field
const B=[{id:1,name:'Via Municipio 13 · Edificio Comunale',municipality:'Mendrisio',egid:11158706},{id:2,name:'Via Lavizzari 2',municipality:'Mendrisio',egid:11159001},
  {id:3,name:'Via ai Grotti · Autorimessa',municipality:'Mendrisio',egid:191826446},{id:4,name:'Corso San Gottardo 5',municipality:'Chiasso',egid:2001},{id:5,name:'Àrea Sportiva',municipality:'Balerna',egid:null}];
const ids=l=>l.map(x=>x.building.id);
eq(ids(listBuildings('',B,[4,2])),[4,2,5,3,1]);eq(listBuildings('',B,[4,2]).map(x=>x.recent),[true,true,false,false,false]);   // recent first, then alphabetical (accents folded)
eq(ids(listBuildings('',B,[99,3])),[3,5,4,2,1]);                            // a recent building no longer in the list is skipped
eq(ids(listBuildings('',B,[],2)),[5,4]);
eq(ids(listBuildings('chiasso',B,[])),[4]);eq(ids(listBuildings('grotti',B,[])),[3]);eq(ids(listBuildings('11158706',B,[])),[1]);eq(ids(listBuildings('via mendrisio',B,[2])).sort(),[1,2,3]);
eq(ids(listBuildings('area',B,[])),[5]);eq(ids(listBuildings('zzz',B,[1])),[]);eq(listBuildings('lavizzari',B,[2])[0].recent,true);
// the sentence under the shares
eq(split(null,'equal',[1,1],[]).ok,false);eq(split(50000,'equal',[null],[]),{ok:true,parts:[50000],assigned:50000,difference:0,message:''});
eq(split(10000,'equal',[null,null,null],[]).parts,[3334,3333,3333]);eq(split(10000,'area',[100,null],[]).ok,false);eq(split(10000,'area',[100,300],[]).parts,[2500,7500]);
let m=split(10000,'manual',[1,1],[6000,3000]);eq([m.ok,m.difference],[false,1000]);eq(m.message,'Attribuiti CHF 90.00 su CHF 100.00: mancano CHF 10.00.');
m=split(10000,'manual',[1,1],[6000,5000]);eq([m.ok,m.difference],[false,-1000]);eq(m.message,'Attribuiti CHF 110.00 su CHF 100.00: CHF 10.00 di troppo.');
m=split(10000,'manual',[1,1],[6000,4000]);eq([m.ok,m.message],[true,'Attribuiti CHF 100.00: il totale torna.']);
eq(split(10000,'manual',[1,1],[10000,0]).ok,false);eq(split(10000,'manual',[1,1],[null,5000]).ok,false);
console.log(`PASS invoice model: ${n} checks`);
