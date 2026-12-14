import assert from 'node:assert/strict';
import {clusterLabelFont,numberOrMissing} from '../web/src/map-style-guards.ts';
assert.deepEqual(clusterLabelFont(null),['Frutiger Neue Condensed Bold']);
assert.deepEqual(clusterLabelFont({layers:[{type:'symbol',layout:{'text-font':['Frutiger Neue Condensed Bold']}}]}),
  ['Frutiger Neue Condensed Bold']);
assert.deepEqual(clusterLabelFont({layers:[{type:'symbol',layout:{'text-font':['Other Available Font']}}]}),
  ['Other Available Font']);
assert.deepEqual(numberOrMissing('area_sup_m2'),
  ['case',['==',['typeof',['get','area_sup_m2']],'number'],['get','area_sup_m2'],-1]);
console.log('PASS map font and numeric-null guards');
