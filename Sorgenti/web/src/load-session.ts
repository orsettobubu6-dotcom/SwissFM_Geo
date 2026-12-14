/** A monotonic token so an older in-flight request cannot apply over a newer selection. */

export type LoadCtx={portfolio_id:number;year:number;region:string};

export function beginLoad(previousId:number):number{
  return previousId+1;
}

export function sameLoadCtx(a:LoadCtx,b:LoadCtx|null):boolean{
  return b!==null&&a.portfolio_id===b.portfolio_id&&a.year===b.year&&a.region===b.region;
}

/** The response may be applied only if this is still the latest load and the filters still match. */
export function shouldApplyLoad(startedId:number,currentId:number,started:LoadCtx,current:LoadCtx|null):boolean{
  return startedId===currentId&&sameLoadCtx(started,current);
}
