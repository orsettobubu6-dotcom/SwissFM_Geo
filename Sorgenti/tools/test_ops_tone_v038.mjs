// Node 22+: node --experimental-strip-types tools/test_ops_tone_v038.mjs
import assert from 'node:assert/strict';
import {DUE_SOON_DAYS,addIsoDays,localTodayIso,opsToneClass,scheduleTone} from '../web/src/ops-tone.ts';

assert.equal(DUE_SOON_DAYS,7);
assert.equal(addIsoDays('2026-11-17',7),'2026-11-24');
assert.equal(addIsoDays('2026-11-17',0),'2026-11-17');
assert.equal(addIsoDays('2026-12-31',1),'2027-01-01');
assert.equal(addIsoDays('2028-02-28',1),'2028-02-29','leap day');
assert.equal(localTodayIso(new Date(2026,10,17)),'2026-11-17');
assert.equal(opsToneClass('alert'),'mt-ops-alert');

const t='2026-11-17';
const s=(extra={})=>scheduleTone({today:t,...extra});

assert.equal(s({dueOn:'2026-11-16',status:'OPEN'}),'alert','past due is overdue');
assert.equal(s({dueOn:'2026-11-16',status:'IN_PROGRESS'}),'alert');
assert.equal(s({dueOn:'2026-11-16',status:'DONE'}),'neutral','completed work is not overdue');
assert.equal(s({dueOn:'2026-11-16',status:'CLOSED'}),'neutral');
assert.equal(s({dueOn:'2026-11-16',status:'CANCELLED'}),'neutral');
assert.equal(s({overdue:true,dueOn:'2026-12-01',status:'ACTIVE'}),'alert','explicit overdue wins');
assert.equal(s({overdue:1,status:'ACTIVE',dueOn:'2026-12-01'}),'alert');
assert.equal(s({priority:'URGENT',dueOn:'2026-12-31',status:'OPEN'}),'alert','urgent is red even if far');
assert.equal(s({priority:'urgent',status:'ASSIGNED'}),'alert','urgent without a date');
assert.equal(s({priority:'HIGH',dueOn:'2026-12-31',status:'OPEN'}),'ok','high is not urgent');
assert.equal(s({dueOn:'2026-11-17',status:'OPEN'}),'soon','due today is soon, not yet late');
assert.equal(s({dueOn:'2026-11-24',status:'OPEN'}),'soon','last day of the soon window');
assert.equal(s({dueOn:'2026-11-25',status:'OPEN'}),'ok','just beyond the soon window');
assert.equal(s({dueOn:'2027-01-01',status:'DRAFT'}),'ok');
assert.equal(s({status:'OPEN'}),'neutral','no due date, not urgent');
assert.equal(s({dueOn:null,priority:'NORMAL',status:'OPEN'}),'neutral');
assert.equal(s({dueOn:'2026-11-20',status:'DONE'}),'neutral');
assert.equal(s({dueOn:'2026-11-20',soonDays:2,status:'OPEN'}),'ok','custom window');
assert.equal(s({dueOn:'2026-11-19',soonDays:2,status:'OPEN'}),'soon');
assert.equal(s({dueOn:'2026-11-17T00:00:00Z',status:'OPEN'}),'soon','datetime prefix accepted');

console.log('PASS ops tone: overdue/urgent/soon/on-time classification (27 assertions)');
