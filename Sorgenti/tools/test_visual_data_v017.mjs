/** Regression for decorative cluster selection; never use this cap for official counts. */
import assert from 'node:assert/strict';
import {extractClusterHalos,validPosition} from '../web/src/visual-data.ts';
const cluster = (lon,lat,count,kind='cluster')=>({
  geometry:{type:'Point',coordinates:[lon,lat]},properties:{kind,count}});
assert.equal(validPosition([8.9,46]),true);
assert.equal(validPosition([NaN,46]),false);
assert.equal(validPosition([200,46]),false);
assert.equal(validPosition('8.9,46'),false);
const data=[cluster(8.95,46.0,500),cluster(8.96,46.01,2),
  cluster(8.97,46.02,1),cluster(8.99,46.03,9,'building'),
  cluster(NaN,46.03,3),{geometry:{type:'Polygon',coordinates:[]},properties:{kind:'cluster',count:4}}];
assert.deepEqual(extractClusterHalos(data).map(x=>x.count),[500,2]);
assert.deepEqual(extractClusterHalos(null),[]);
assert.equal(extractClusterHalos(Array.from({length:700},(_,i)=>cluster(8+i/100000,46,2))).length,500);
console.log('PASS visual presentation: finite geographic points, cluster identity, GPU cap and invalid-input filtering');
