// Node 22+: node --experimental-strip-types tools/test_shell_v037b.mjs
import assert from 'node:assert/strict';
import {
  formatSessionChip,sessionChipParts,resolvePortfolioBuildingByEgid,
  shellFactsKind,privateTabBlock,tabAfterSelection,shellEscapeAction
} from '../web/src/shell-logic.ts';

const casoro={id:1,egid:728736};
const other={id:2,egid:111};
const noEgid={id:3,egid:null};
const buildings=[casoro,other,noEgid];
const authed={loggedIn:true,portfolio:1,snapshotPortfolio:1,buildings,egid:728736};

assert.equal(resolvePortfolioBuildingByEgid(authed),1,'authorised EGID binds private id');
assert.equal(resolvePortfolioBuildingByEgid({...authed,egid:111}),2);
assert.equal(resolvePortfolioBuildingByEgid({...authed,egid:999999}),null,'unknown EGID stays public');
assert.equal(resolvePortfolioBuildingByEgid({...authed,loggedIn:false}),null,'anonymous never binds');
assert.equal(resolvePortfolioBuildingByEgid({...authed,loggedIn:false,buildings:[{id:1,egid:728736}]}),null,'anonymous ignores a would-be match');
assert.equal(resolvePortfolioBuildingByEgid({...authed,portfolio:null}),null,'no selected portfolio');
assert.equal(resolvePortfolioBuildingByEgid({...authed,snapshotPortfolio:null}),null,'no authorised snapshot');
assert.equal(resolvePortfolioBuildingByEgid({...authed,portfolio:1,snapshotPortfolio:2}),null,'snapshot of another portfolio is ignored');
assert.equal(resolvePortfolioBuildingByEgid({...authed,buildings:null}),null);
assert.equal(resolvePortfolioBuildingByEgid({...authed,buildings:undefined}),null);
assert.equal(resolvePortfolioBuildingByEgid({...authed,buildings:[]}),null);
assert.equal(resolvePortfolioBuildingByEgid({...authed,egid:Number.NaN}),null);
assert.equal(resolvePortfolioBuildingByEgid({...authed,buildings:[noEgid,casoro],egid:728736}),1,'null EGIDs are skipped');
assert.equal(resolvePortfolioBuildingByEgid({...authed,buildings:[{id:9,egid:728736},{id:8,egid:728736}]}),9,'first match wins');
assert.equal(resolvePortfolioBuildingByEgid({loggedIn:true,portfolio:1,snapshotPortfolio:1,buildings:[{id:1,egid:728736}],egid:728736.0}),1);

const named={username:'reviewer',role:'MANAGER',display_name:'Laura Ferrari'};
assert.equal(formatSessionChip(named),'Laura Ferrari (reviewer, MANAGER)');
assert.deepEqual(sessionChipParts(named),{label:'Laura Ferrari (reviewer, MANAGER)',name:'Laura Ferrari',meta:'(reviewer, MANAGER)'});
assert.equal(formatSessionChip({username:'author',role:'ADMIN',display_name:null}),'author (ADMIN)');
assert.equal(formatSessionChip({username:'author',role:'ADMIN'}),'author (ADMIN)');
assert.equal(formatSessionChip({username:'author',role:'ADMIN',display_name:'  '}),'author (ADMIN)');
assert.equal(formatSessionChip({username:'author',role:'ADMIN',display_name:'author'}),'author (ADMIN)');
assert.deepEqual(sessionChipParts({username:'author',role:'ANALYST',display_name:null}),{label:'author (ANALYST)',name:'author',meta:'(ANALYST)'});

const guest={loggedIn:false,role:null,portfolio:null,building:null,hasSelection:false};
assert.equal(shellFactsKind(guest),'none');
assert.equal(privateTabBlock(guest),'none-selected');
assert.equal(shellFactsKind({...guest,hasSelection:true}),'public');
assert.equal(privateTabBlock({...guest,hasSelection:true}),'login');
assert.equal(shellFactsKind({loggedIn:true,role:'MANAGER',portfolio:null,building:null,hasSelection:true}),'public');
assert.equal(privateTabBlock({loggedIn:true,role:'MANAGER',portfolio:null,building:null,hasSelection:true}),'portfolio');
assert.equal(shellFactsKind({loggedIn:true,role:'MANAGER',portfolio:1,building:null,hasSelection:true}),'public-other-portfolio');
assert.equal(privateTabBlock({loggedIn:true,role:'MANAGER',portfolio:1,building:null,hasSelection:true}),'not-in-portfolio');
assert.equal(shellFactsKind({loggedIn:true,role:'MANAGER',portfolio:1,building:1,hasSelection:true}),'private');
assert.equal(privateTabBlock({loggedIn:true,role:'MANAGER',portfolio:1,building:1,hasSelection:true}),null);
assert.equal(tabAfterSelection('energy',null),'dossier');
assert.equal(tabAfterSelection('maintenance',null),'dossier');
assert.equal(tabAfterSelection('dossier',null),'dossier');
assert.equal(tabAfterSelection('energy',1),'energy');
assert.equal(tabAfterSelection('telemetry',1),'telemetry');

assert.equal(shellEscapeAction({dialogOpen:true,maintenanceOpen:true,panelOpen:true,drawerOpen:true}),'none');
assert.equal(shellEscapeAction({dialogOpen:false,maintenanceOpen:true,panelOpen:true,drawerOpen:true}),'maintenance');
assert.equal(shellEscapeAction({dialogOpen:false,maintenanceOpen:false,panelOpen:true,drawerOpen:true}),'panel');
assert.equal(shellEscapeAction({dialogOpen:false,maintenanceOpen:false,panelOpen:false,drawerOpen:true}),'drawer');
assert.equal(shellEscapeAction({dialogOpen:false,maintenanceOpen:false,panelOpen:false,drawerOpen:false}),'none');

console.log('PASS shell logic: EGID binding, chip label, facts/tab/escape (42 assertions)');
