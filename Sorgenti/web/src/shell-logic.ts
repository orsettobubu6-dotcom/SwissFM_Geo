/**
 * Pure shell helpers (EGID binding, chip label, panel/drawer decisions).
 * No DOM: unit-tested from tools/test_shell_v037b.mjs.
 */

export type ShellContextState={
  loggedIn:boolean;
  role:string|null;
  portfolio:number|null;
  building:number|null;
  hasSelection:boolean;
};

export type PortfolioBuildingRef={id:number;egid:number|null};

/** Full chip text: "Nome (username, ROLE)" or "username (ROLE)" when no distinct display name. */
export function formatSessionChip(session:{username:string;role:string;display_name?:string|null}):string{
  return sessionChipParts(session).label;
}

export function sessionChipParts(session:{username:string;role:string;display_name?:string|null}):{label:string;name:string;meta:string}{
  const n=session.display_name?.trim()??'';
  const hasName=n.length>0&&n!==session.username;
  return{
    label:hasName?`${n} (${session.username}, ${session.role})`:`${session.username} (${session.role})`,
    name:hasName?n:session.username,
    meta:hasName?`(${session.username}, ${session.role})`:`(${session.role})`
  };
}

/**
 * Bind a public REA EGID to a private building id only from data already loaded
 * for the currently selected, authorised portfolio. Returns null for anonymous
 * users, missing/mismatched snapshots, or EGIDs not in that portfolio — never
 * invents an id and never consults any other source.
 */
export function resolvePortfolioBuildingByEgid(opts:{
  loggedIn:boolean;
  portfolio:number|null;
  snapshotPortfolio:number|null;
  buildings:ReadonlyArray<PortfolioBuildingRef>|null|undefined;
  egid:number;
}):number|null{
  if(!opts.loggedIn||opts.portfolio===null||opts.snapshotPortfolio===null)return null;
  if(opts.portfolio!==opts.snapshotPortfolio)return null;
  if(!opts.buildings||!Number.isFinite(opts.egid))return null;
  const needle=Number(opts.egid);
  const match=opts.buildings.find(b=>b.egid!==null&&Number(b.egid)===needle);
  return match?match.id:null;
}

export type ShellFactsKind='none'|'public'|'public-other-portfolio'|'private';

export function shellFactsKind(c:ShellContextState):ShellFactsKind{
  if(!c.hasSelection)return 'none';
  if(!c.loggedIn||c.portfolio===null||c.building===null){
    return c.loggedIn&&c.portfolio!==null?'public-other-portfolio':'public';
  }
  return 'private';
}

export type PrivateTabBlock='none-selected'|'login'|'portfolio'|'not-in-portfolio'|null;

export function privateTabBlock(c:ShellContextState):PrivateTabBlock{
  if(!c.hasSelection)return 'none-selected';
  if(!c.loggedIn)return 'login';
  if(c.portfolio===null)return 'portfolio';
  if(c.building===null)return 'not-in-portfolio';
  return null;
}

export type ShellTab='dossier'|'energy'|'maintenance'|'telemetry';

/** Private tabs fall back to the public dossier when no portfolio building is bound. */
export function tabAfterSelection(current:ShellTab,buildingId:number|null):ShellTab{
  return buildingId===null&&current!=='dossier'?'dossier':current;
}

export type ShellEscapeAction='none'|'maintenance'|'panel'|'drawer';

export function shellEscapeAction(s:{
  dialogOpen:boolean;
  maintenanceOpen:boolean;
  panelOpen:boolean;
  drawerOpen:boolean;
}):ShellEscapeAction{
  if(s.dialogOpen)return 'none';
  if(s.maintenanceOpen)return 'maintenance';
  if(s.panelOpen)return 'panel';
  if(s.drawerOpen)return 'drawer';
  return 'none';
}
