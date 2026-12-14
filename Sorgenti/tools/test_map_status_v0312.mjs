import assert from 'node:assert/strict';
import {STATE_ORDER,STATE_STYLE,statusFeatureCollection,countStates,toggleState,stateSentence,searchBuildings,matchCommands} from '../web/src/map-status.ts';
const buildings=[
 {id:1,name:'Scuola Canavée',egid:1234567,municipality:'Mendrisio',lat:45.87,lon:8.98},
 {id:2,name:'Palazzo comunale',egid:7654321,municipality:'Mendrisio',lat:45.871,lon:8.981},
 {id:3,name:'Magazzino',egid:null,municipality:'Chiasso',lat:null,lon:null},
 {id:4,name:'Palestra',egid:1111111,municipality:'Stabio',lat:45.85,lon:8.93}];
const st=(id,state,o=0,ov=0,ds=0,al=0)=>[id,{building_id:id,state,orders_open:o,orders_overdue:ov,orders_due_soon:ds,alarms_open:al}];
const status=new Map([st(1,'CRIT',3,1,0,1),st(2,'WARN',1,0,1,0),st(3,'OK'),st(9,'OK')]);
const fc=statusFeatureCollection(buildings,status);
assert.equal(fc.features.length,2,'no coordinates or no status: not drawn');
assert.deepEqual(fc.features[0].properties,{id:1,state:'CRIT',rank:2,name:'Scuola Canavée'});
assert.deepEqual(fc.features[0].geometry.coordinates,[8.98,45.87]);
assert.deepEqual(countStates(buildings,status),{CRIT:1,WARN:1,OK:1},'counts include buildings without coordinates, ignore unknown ones');
assert.deepEqual(toggleState(STATE_ORDER,'OK'),['CRIT','WARN']);
assert.deepEqual(toggleState(['CRIT'],'OK'),['CRIT','OK']);
assert.deepEqual(toggleState(['WARN'],'WARN'),['CRIT','WARN','OK'],'never an empty map');
assert.deepEqual(toggleState(['OK','CRIT'],'WARN'),['CRIT','WARN','OK'],'stable order');
assert.equal(stateSentence(status.get(1)),'1 allarme aperto · 1 intervento in ritardo');
assert.equal(stateSentence(status.get(2)),'1 intervento in scadenza entro 7 giorni');
assert.equal(stateSentence(status.get(3)),'Nessuna urgenza');
assert.equal(new Set(Object.values(STATE_STYLE).map(s=>s.shape)).size,3,'every state has its own shape');
assert.deepEqual(searchBuildings('pal',buildings).map(b=>b.id),[2,4],'prefix match, alphabetical');
assert.deepEqual(searchBuildings('canavee',buildings).map(b=>b.id),[1],'accents ignored');
assert.deepEqual(searchBuildings('mendrisio scuola',buildings).map(b=>b.id),[1],'all words must match');
assert.deepEqual(searchBuildings('7654',buildings).map(b=>b.id),[2],'EGID');
assert.deepEqual(searchBuildings('  ',buildings),[]);
assert.equal(searchBuildings('a',buildings,2).length,2,'limit');
const cmds=[{id:'today',label:'Apri Oggi',keywords:'inbox urgenze'},{id:'new',label:'Nuovo intervento',keywords:'guasto segnala'}];
assert.deepEqual(matchCommands('',cmds).map(c=>c.id),['today','new']);
assert.deepEqual(matchCommands('guasto',cmds).map(c=>c.id),['new']);
assert.deepEqual(matchCommands('zzz',cmds),[]);
console.log('PASS map status: features, counts, legend toggle, sentences, building and command search (21 assertions)');
