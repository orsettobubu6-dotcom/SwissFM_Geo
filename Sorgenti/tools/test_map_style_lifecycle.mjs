// No DOM, npm packages or CDN needed. Tests public overlay lifecycle contract.
// Node 22+: node --experimental-strip-types tools/test_map_style_lifecycle.mjs
import assert from 'node:assert/strict';
import {installOverlayRecovery} from '../web/src/map-style-lifecycle.ts';
class FakeMap {
  events=new Map(); source=new Set(); layer=new Set(); styleReady=false;
  on(name,callback){let list=this.events.get(name)||[];list.push(callback);this.events.set(name,list);}
  emit(name){for(const callback of this.events.get(name)||[])callback();}
  isStyleLoaded(){return this.styleReady;}
  getSource(id){return this.source.has(id)?{}:undefined;}
  getLayer(id){return this.layer.has(id)?{}:undefined;}
  removeStyle(){this.source.clear();this.layer.clear();this.styleReady=false;}
}
const map=new FakeMap();let rebuilds=0,errors=0;
const rebuild=()=>{
  rebuilds++;
  map.source.add('rea');map.source.add('rea-highlight');map.source.add('rea-measure');map.source.add('rea-hover');
  map.layer.add('rea-points');map.layer.add('rea-cluster-count');map.layer.add('rea-highlight');map.layer.add('rea-hover');
  map.emit('styledata'); // Real MapLibre may emit styledata synchronously during addLayer.
};
installOverlayRecovery(map,rebuild,()=>{errors++;});
map.emit('styledata');assert.equal(rebuilds,0,'do not add layers before style ready');
map.styleReady=true;map.emit('style.load');assert.equal(rebuilds,1,'first style restore');
map.emit('styledata');assert.equal(rebuilds,1,'idempotent styledata');
map.removeStyle();map.styleReady=true;map.emit('style.load');assert.equal(rebuilds,2,'replace basemap');
map.removeStyle();map.styleReady=true;map.emit('styledata');assert.equal(rebuilds,3,'fallback styledata');
map.layer.delete('rea-points');map.emit('styledata');assert.equal(rebuilds,4,'restore lost layer');
map.removeStyle();map.emit('style.load');assert.equal(rebuilds,4,'style not ready');
map.styleReady=true;map.emit('idle');assert.equal(rebuilds,5,'idle fallback');
assert.equal(errors,0);
console.log('PASS lifecycle: first load, style swap, styledata fallback, missing layer, no recursion');
