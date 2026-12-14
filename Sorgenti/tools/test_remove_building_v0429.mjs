// Node 22+: node --experimental-strip-types tools/test_remove_building_v0429.mjs
// v0.4.29 · «Togli dal portafoglio»: who sees the button, the texts of the confirmation, the sentence of a refusal.
import assert from 'node:assert/strict';
const M=await import('../web/src/remove-building-model.ts');
let n=0;const eq=(a,b,m)=>{assert.deepEqual(a,b,m);n++;};

// who sees the action: only a role that can write, a portfolio chosen, and the server's own «can_remove»
eq(M.canShowRemove('ADMIN',1,true),true,'admin');
eq(M.canShowRemove('MANAGER',1,true),true,'manager when the server says so');
eq(M.canShowRemove('MANAGER',1,false),false,'manager when the server says no');
eq(M.canShowRemove('MANAGER',1,undefined),false,'no answer: no button');
eq(M.canShowRemove('ANALYST',1,true),false,'analyst never');
eq(M.canShowRemove(null,1,true),false,'signed out');
eq(M.canShowRemove('ADMIN',null,true),false,'no portfolio');

// texts: what happens (nothing deleted, where it disappears, how it comes back)
eq(M.removeTitle('Via Uno 1'),'Togliere «Via Uno 1» dal portafoglio?','title');
eq(M.removeTitle('  '),'Togliere «questo edificio» dal portafoglio?','title without a name');
eq(M.removeButtonAria('Via Uno 1'),'Togli Via Uno 1 dal portafoglio','aria-label names the building');
const lines=M.removeLines('Comune di Mendrisio');
eq(lines.length,3,'three sentences');
assert.match(lines[0],/resta nello storico/);n++;
assert.match(lines[0],/non viene cancellato/);n++;
assert.match(lines[1],/elenchi.*mappa.*«Oggi» di «Comune di Mendrisio»/);n++;
assert.match(lines[2],/si può rimettere|Si può rimettere/);n++;
assert.match(M.removeLines('')[1],/del portafoglio/,'no portfolio name');n++;
eq(M.removedNote('Via Uno 1'),'«Via Uno 1» tolto dal portafoglio. Resta nello storico: si può rimettere.','confirmation');
for(const t of [...lines,M.removedNote('x'),M.removeTitle('x'),M.removeBusy()])assert.ok(!/\b(valid_to|removed_at|membership|409)\b/i.test(t),'no internal words: '+t);n++;

// refusal: the server's sentence, word for word; a generic one only when it sent none
eq(M.refusalText("L'edificio ha già 3 interventi: solo l'amministratore può toglierlo."),"L'edificio ha già 3 interventi: solo l'amministratore può toglierlo.",'server sentence');
eq(M.refusalText('Richiesta non riuscita (codice 409).',409),'L’edificio non è stato tolto dal portafoglio. Riprova.','generic 409');
eq(M.refusalText(undefined,403),'Non hai il permesso di togliere questo edificio dal portafoglio.','generic 403');
eq(M.refusalText('  frase   con   spazi  '),'frase con spazi','spaces folded');

// codes
for(const c of ['REMOVE_NOT_ADDED_BY_YOU','REMOVE_HAS_INTERVENTIONS','REMOVE_HAS_COSTS','BUILDING_NOT_IN_PORTFOLIO','REMOVE_PERIOD_CONFLICT'])eq(M.isFinalRefusal(c),true,'final '+c);
eq(M.isFinalRefusal('CONFLICT'),false,'a plain conflict can be retried');
eq(M.isFinalRefusal(undefined),false,'no code');
eq(M.refusalMeansGone('BUILDING_NOT_IN_PORTFOLIO'),true,'already out: the page is read again');
eq(M.refusalMeansGone('REMOVE_HAS_COSTS'),false,'a rule: the building is still there');
console.log(`ok ${n} controlli`);
