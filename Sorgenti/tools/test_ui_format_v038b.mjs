// Node 22+: node --experimental-strip-types tools/test_ui_format_v038b.mjs
import assert from 'node:assert/strict';
import {formatSwissDate,personInitials,shortenNotice,swissInt} from '../web/src/ui-format.ts';
import {formatDate,statusLabel,priorityLabel,planStatusLabel,controlResultLabel,alarmStatusLabel,alarmSeverityLabel} from '../web/src/maintenance-model.ts';

assert.equal(formatSwissDate('2026-11-17'),'17.11.2026');
assert.equal(formatSwissDate('2026-01-05'),'05.01.2026');
assert.equal(formatSwissDate('2026-11-17T08:30:00Z'),'17.11.2026');
assert.equal(formatSwissDate(null),'—');
assert.equal(formatSwissDate(undefined),'—');
assert.equal(formatSwissDate(''),'—');
assert.equal(formatDate('2026-12-01'),'01.12.2026');
assert.equal(formatDate('2026-11-17T00:00:00Z'),'17.11.2026');

assert.equal(personInitials('Laura Ferrari'),'LF');
assert.equal(personInitials('Marco Bernasconi'),'MB');
assert.equal(personInitials('M. Rossi'),'MR');
assert.equal(personInitials('reviewer'),'RE');
assert.equal(personInitials('author'),'AU');
assert.equal(personInitials('Jean-Luc Picard'),'JP');
assert.equal(personInitials('A'),'A');
assert.equal(personInitials('  '),'');
assert.equal(personInitials(null),'');
assert.equal(personInitials('Ángela Müller'),'AM');

assert.equal(shortenNotice('Nome aggiornato.'),'Nome aggiornato.');
assert.equal(shortenNotice('x'.repeat(88)).length,88);
assert.equal(shortenNotice('x'.repeat(89)).endsWith('…'),true);
assert.equal(shortenNotice('x'.repeat(89)).length,88);

assert.equal(statusLabel('DRAFT'),'Bozza');
assert.equal(statusLabel('OPEN'),'Aperto');
assert.equal(statusLabel('ASSIGNED'),'Assegnato');
assert.equal(statusLabel('IN_PROGRESS'),'In esecuzione');
assert.equal(statusLabel('DONE'),'Da verificare');
assert.equal(statusLabel('CLOSED'),'Chiuso');
assert.equal(statusLabel('CANCELLED'),'Annullato');
assert.equal(priorityLabel('URGENT'),'Urgente');
assert.equal(priorityLabel('HIGH'),'Alta');
assert.equal(priorityLabel('NORMAL'),'Normale');
assert.equal(priorityLabel('LOW'),'Bassa');
assert.equal(planStatusLabel('ACTIVE'),'Attivo');
assert.equal(controlResultLabel('PASSED'),'Superato');
assert.equal(alarmStatusLabel('RAISED'),'Aperto');
assert.equal(alarmSeverityLabel('CRITICAL'),'Critica');
assert.equal(alarmSeverityLabel('WARNING'),'Avviso');   // v0.4.22: the value the rules store

console.log('PASS ui-format: Swiss dates, initials, short notices, Italian labels (37 assertions)');

// v0.4.21: one Swiss integer formatter (toLocaleString('it-CH') leaves 1493 without a separator)
assert.equal(swissInt(0),'0');
assert.equal(swissInt(999),'999');
assert.equal(swissInt(1000),'1’000');
assert.equal(swissInt(1493),'1’493');
assert.equal(swissInt(1493000),'1’493’000');
assert.equal(swissInt(-1),'−1');
assert.equal(swissInt(-1493),'−1’493');
assert.equal(swissInt(-0.4),'0');
assert.equal(swissInt(2720183.18),'2’720’183');
assert.equal(swissInt(1081187.6),'1’081’188');
assert.equal(swissInt(NaN),'—');
console.log('ok swissInt');
