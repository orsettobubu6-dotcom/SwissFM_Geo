/** v0.4.28: GET requests in flight with the same address share one answer. Nothing is kept after the answer arrives (no cache). */

export type Inflight<T>={promise:Promise<T>;ctrl:AbortController;subscribers:number};
export type InflightMap<T>=Map<string,Inflight<T>>;

/** Only a plain GET may share an answer: never POST, PUT, PATCH or DELETE. */
export function isCoalescible(method:string|undefined):boolean{
  return method===undefined||method.toUpperCase()==='GET';
}

function abortError():Error{
  const e=new Error('The operation was aborted.');e.name='AbortError';return e;
}

/**
 * Runs `start` once per key while it is pending; every caller gets the answer. A caller with its own `signal` can leave (AbortError) without
 * stopping the others; the shared work stops only when every caller has left. Callers after the first receive a copy (`copy`), so one of them
 * changing the data cannot reach the others.
 */
export function coalesce<T>(map:InflightMap<T>,key:string,start:(signal:AbortSignal)=>Promise<T>,signal?:AbortSignal|null,copy:(v:T)=>T=v=>v):Promise<T>{
  if(signal?.aborted)return Promise.reject(abortError());
  let entry=map.get(key);
  if(!entry){
    const ctrl=new AbortController();
    const created:Inflight<T>={promise:start(ctrl.signal),ctrl,subscribers:0};
    const done=()=>{if(map.get(key)===created)map.delete(key);};
    created.promise.then(done,done);
    map.set(key,created);
    entry=created;
  }
  const shared=entry;
  const first=shared.subscribers===0;
  shared.subscribers++;
  return new Promise<T>((resolve,reject)=>{
    let left=false;
    const leave=()=>{
      if(left)return;left=true;
      shared.subscribers--;
      if(shared.subscribers===0){if(map.get(key)===shared)map.delete(key);shared.ctrl.abort();}
    };
    const onAbort=()=>{leave();reject(abortError());};
    signal?.addEventListener('abort',onAbort,{once:true});
    shared.promise.then(v=>{
      if(left)return;left=true;signal?.removeEventListener('abort',onAbort);
      resolve(first?v:copy(v));
    },e=>{
      if(left)return;left=true;signal?.removeEventListener('abort',onAbort);
      reject(e);
    });
  });
}
