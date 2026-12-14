import assert from 'node:assert/strict';
import {coalesce,isCoalescible} from '../web/src/inflight.ts';

const tick=()=>new Promise(r=>setTimeout(r,5));
function deferred(){let resolve,reject;const promise=new Promise((a,b)=>{resolve=a;reject=b;});return {promise,resolve,reject};}

// Only a plain GET is shared.
assert.equal(isCoalescible(undefined),true);
assert.equal(isCoalescible('GET'),true);
assert.equal(isCoalescible('get'),true);
for(const m of ['POST','PUT','PATCH','DELETE'])assert.equal(isCoalescible(m),false);

// Same key in flight: one start, one answer for all; nothing kept afterwards.
{
  const map=new Map();let starts=0;const d=deferred();
  const start=()=>{starts++;return d.promise;};
  const a=coalesce(map,'/x',start);const b=coalesce(map,'/x',start);const c=coalesce(map,'/y',()=>Promise.resolve('y'));
  assert.equal(starts,1);assert.equal(map.size,2);
  d.resolve({n:1});
  const [ra,rb]=await Promise.all([a,b]);
  assert.deepEqual(ra,{n:1});assert.deepEqual(rb,{n:1});
  assert.equal(await c,'y');
  await tick();assert.equal(map.size,0);
  // after the answer a new call starts again (no cache)
  const e=coalesce(map,'/x',start);assert.equal(starts,2);
  d.resolve({n:2});await e;
}

// Later callers receive a copy: changing it does not reach the others.
{
  const map=new Map();const d=deferred();
  const a=coalesce(map,'/c',()=>d.promise,null,v=>structuredClone(v));
  const b=coalesce(map,'/c',()=>d.promise,null,v=>structuredClone(v));
  d.resolve({list:[1]});
  const [ra,rb]=await Promise.all([a,b]);
  rb.list.push(2);
  assert.deepEqual(ra.list,[1]);
}

// A failure reaches every caller and is not kept.
{
  const map=new Map();const d=deferred();
  const a=coalesce(map,'/f',()=>d.promise);const b=coalesce(map,'/f',()=>d.promise);
  d.reject(new Error('boom'));
  await assert.rejects(a,/boom/);await assert.rejects(b,/boom/);
  await tick();assert.equal(map.size,0);
}

// One caller leaving does not stop the others; the work stops only when all have left.
{
  const map=new Map();let seen=null;const d=deferred();
  const start=s=>{seen=s;return d.promise;};
  const c1=new AbortController(),c2=new AbortController();
  const a=coalesce(map,'/s',start,c1.signal);const b=coalesce(map,'/s',start,c2.signal);
  c1.abort();
  await assert.rejects(a,e=>e.name==='AbortError');
  assert.equal(seen.aborted,false);
  d.resolve('ok');
  assert.equal(await b,'ok');
}
{
  const map=new Map();let seen=null;
  const start=s=>{seen=s;return new Promise((_,rej)=>s.addEventListener('abort',()=>rej(Object.assign(new Error('x'),{name:'AbortError'}))));};
  const c1=new AbortController(),c2=new AbortController();
  const a=coalesce(map,'/s',start,c1.signal);const b=coalesce(map,'/s',start,c2.signal);
  c1.abort();c2.abort();
  await assert.rejects(a,e=>e.name==='AbortError');await assert.rejects(b,e=>e.name==='AbortError');
  assert.equal(seen.aborted,true);assert.equal(map.size,0);
  // a new call after everyone left starts fresh
  const d=coalesce(map,'/s',()=>Promise.resolve(7));assert.equal(await d,7);
}

// A signal already aborted never starts anything.
{
  const map=new Map();let starts=0;const c=new AbortController();c.abort();
  await assert.rejects(coalesce(map,'/z',()=>{starts++;return Promise.resolve(1);},c.signal),e=>e.name==='AbortError');
  assert.equal(starts,0);
}
console.log('test_perf_v0428: ok');
