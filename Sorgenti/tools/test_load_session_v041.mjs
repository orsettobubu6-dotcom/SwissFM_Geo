import assert from 'node:assert/strict';
import {beginLoad,sameLoadCtx,shouldApplyLoad} from '../web/src/load-session.ts';

assert.equal(beginLoad(0),1);
assert.equal(beginLoad(3),4);

const a={portfolio_id:1,year:2026,region:'TI'};
assert.equal(sameLoadCtx(a,{portfolio_id:1,year:2026,region:'TI'}),true);
assert.equal(sameLoadCtx(a,{portfolio_id:2,year:2026,region:'TI'}),false);
assert.equal(sameLoadCtx(a,{portfolio_id:1,year:2025,region:'TI'}),false);
assert.equal(sameLoadCtx(a,{portfolio_id:1,year:2026,region:'CH'}),false);
assert.equal(sameLoadCtx(a,null),false);

assert.equal(shouldApplyLoad(4,4,a,{...a}),true);
assert.equal(shouldApplyLoad(3,4,a,{...a}),false,'older token must not overwrite a newer selection');
assert.equal(shouldApplyLoad(4,4,a,{portfolio_id:2,year:2026,region:'TI'}),false,'context changed');
assert.equal(shouldApplyLoad(4,4,a,null),false);
// A later response with the previous token must lose to the current load.
assert.equal(shouldApplyLoad(2,beginLoad(2),a,a),false);

console.log('PASS load-session: tokens, context match, stale responses rejected (10 assertions)');
