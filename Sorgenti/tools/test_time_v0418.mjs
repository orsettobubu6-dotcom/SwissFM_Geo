// v0.4.18 · Swiss time ↔ UTC for telemetry. node --experimental-strip-types tools/test_time_v0418.mjs
// The result must not depend on the clock settings of the computer: the test runs under three of them.
import assert from 'node:assert/strict';
import {execFileSync} from 'node:child_process';
import {fileURLToPath} from 'node:url';
if(!process.env.SWISSFM_TZ_CHILD){
  for(const tz of ['Europe/Zurich','UTC','America/Los_Angeles','Asia/Tokyo'])
    process.stdout.write(execFileSync(process.execPath,['--experimental-strip-types',fileURLToPath(import.meta.url)],{env:{...process.env,TZ:tz,SWISSFM_TZ_CHILD:tz},encoding:'utf8',stdio:['ignore','pipe','inherit']}));
  process.exit(0);
}
const {swissToUtc,utcToSwiss,swissInputNow,swissDay,swissDayBounds,parseWall,parseReadingsCsv,CSV_HEADER_SWISS,CSV_HEADER_UTC}=await import('../web/src/time-model.ts');
let n=0;const eq=(a,b,m)=>{assert.deepEqual(a,b,m);n++;};const bad=(f,re,m)=>{assert.throws(f,re,m);n++;};
// winter (UTC+1) and summer (UTC+2)
eq(swissToUtc('2026-11-15T09:00'),'2026-11-15T08:00:00Z','winter');eq(swissToUtc('2026-07-15T09:00'),'2026-07-15T07:00:00Z','summer');
eq(swissToUtc('2026-11-15T09:00:30'),'2026-11-15T08:00:30Z','with seconds');eq(swissToUtc('2026-11-15 09:00'),'2026-11-15T08:00:00Z','space instead of T');
eq(swissToUtc('15.11.2026 09:00'),'2026-11-15T08:00:00Z','Swiss date');eq(swissToUtc('5.7.2026 9:05'),'2026-07-05T07:05:00Z','Swiss date, short');
eq(swissToUtc('2027-01-01T00:30'),'2026-12-31T23:30:00Z','across the year');eq(swissToUtc('2024-02-29T12:00'),'2024-02-29T11:00:00Z','leap day');
// the two nights of the year
eq(swissToUtc('2026-03-29T01:59'),'2026-03-29T00:59:00Z','last minute of winter time');eq(swissToUtc('2026-03-29T03:00'),'2026-03-29T01:00:00Z','first minute of summer time');
bad(()=>swissToUtc('2026-03-29T02:30'),/l'ora non esiste/,'the skipped hour is refused, in words');
eq(swissToUtc('2026-10-25T01:30'),'2026-10-24T23:30:00Z','before the clocks go back');
eq(swissToUtc('2026-10-25T02:30'),'2026-10-25T00:30:00Z','the repeated hour: the first one, still summer time');
eq(swissToUtc('2026-10-25T03:00'),'2026-10-25T02:00:00Z','after the clocks went back');
// wrong input
for(const x of ['','2026-11-15','2026-02-30T10:00','2026-13-01T10:00','2026-11-15T24:00','2026-11-15T10:60','31.4.2026 10:00','ieri alle 9','2026-11-15T08:00:00Z'])bad(()=>swissToUtc(x),/Data e ora non valide/,'refused: '+x);
eq(parseWall('2026-02-30T10:00'),null,'no 30 February');
// back to Swiss time
eq(utcToSwiss('2026-11-15T08:00:00Z'),'15.11.2026 09:00','shown in winter');eq(utcToSwiss('2026-07-15T07:00:00Z'),'15.07.2026 09:00','shown in summer');
eq(utcToSwiss('2026-11-15T08:00:30Z'),'15.11.2026 09:00:30','seconds shown when present');eq(utcToSwiss('2026-12-31T23:30:00Z'),'01.01.2027 00:30','the day changes');
eq(utcToSwiss(null),'—','nothing');eq(utcToSwiss('boh'),'—','not a time');
for(const t of ['2026-01-10T00:00','2026-03-29T03:30','2026-06-21T23:59','2026-10-25T03:15','2026-12-31T12:00']){const u=swissToUtc(t);eq(utcToSwiss(u),`${t.slice(8,10)}.${t.slice(5,7)}.${t.slice(0,4)} ${t.slice(11)}`,'there and back: '+t);}
// "now" and days, from an instant
const at=Date.UTC(2026,10,15,8,0,42);eq(swissInputNow(at),'2026-11-15T09:00','now, to the minute');eq(swissDay(at),'2026-11-15','today');eq(swissDay(at,-30),'2026-10-16','thirty days ago');
eq(swissDay(Date.UTC(2026,10,15,23,30,0)),'2026-11-16','half past midnight in Switzerland is already tomorrow');eq(swissInputNow(Date.UTC(2026,6,15,22,5,0)),'2026-07-16T00:05','summer midnight');
eq(swissToUtc(swissInputNow(at)),'2026-11-15T08:00:00Z','what the field proposes is the minute that is running');
// a day, as a period
eq(swissDayBounds('2026-11-15'),{from:'2026-11-14T23:00:00Z',to:'2026-11-15T22:59:59Z'},'winter day');eq(swissDayBounds('2026-07-15'),{from:'2026-07-14T22:00:00Z',to:'2026-07-15T21:59:59Z'},'summer day');
eq(swissDayBounds('2026-03-29'),{from:'2026-03-28T23:00:00Z',to:'2026-03-29T21:59:59Z'},'the day of 23 hours');eq(swissDayBounds('2026-10-25'),{from:'2026-10-24T22:00:00Z',to:'2026-10-25T22:59:59Z'},'the day of 25 hours');
bad(()=>swissDayBounds('15.11.2026'),/intervallo di date/,'a day in another form');bad(()=>swissDayBounds('2026-02-30'),/intervallo di date/,'a day that does not exist');
// files
const ok=parseReadingsCsv('﻿'+CSV_HEADER_SWISS+'\r\n15.11.2026 09:00;1234.5;VALID;imp-1;lettura\r\n2026-11-15 10:00;1240,25;VALID;imp-2;lettura\r\n\r\n');
eq(ok.samples?.map(s=>s.observed_at_utc),['2026-11-15T08:00:00Z','2026-11-15T09:00:00Z'],'Swiss time in a file, two ways of writing it');eq(ok.samples[1].value,'1240,25','value kept as written');
eq(parseReadingsCsv(CSV_HEADER_UTC+'\n2026-11-15T08:00:00Z;1;VALID;a;b').samples?.[0].observed_at_utc,'2026-11-15T08:00:00Z','UTC file, as before');
const err=x=>parseReadingsCsv(x).error??'';
assert.match(err('data;valore\n1;2'),/La prima riga del file deve essere observed_at;/);n++;
assert.match(err(CSV_HEADER_UTC+'\n15.11.2026 09:00;1;VALID;a;b'),/^Riga 2 del file: nella colonna observed_at_utc.*Per l'ora svizzera usare l'intestazione observed_at\.$/);n++;
assert.match(err(CSV_HEADER_SWISS+'\n15.11.2026 09:00;1;VALID;a;b\n29.03.2026 02:30;1;VALID;a;b'),/^Riga 3 del file: Alle 02:30 del 29\.03\.2026 l'ora non esiste/);n++;
assert.match(err(CSV_HEADER_SWISS+'\n2026-11-15T08:00:00Z;1;VALID;a;b'),/^Riga 2 del file: Data e ora non valide/);n++;
assert.match(err(CSV_HEADER_SWISS+'\n15.11.2026 09:00;abc;VALID;a;b'),/valore non valido/);n++;assert.match(err(CSV_HEADER_SWISS+'\n15.11.2026 09:00;1;VALID'),/cinque colonne/);n++;
assert.match(err(CSV_HEADER_SWISS),/da 1 a 500 letture/);n++;assert.match(err(CSV_HEADER_SWISS+'\n'+Array(501).fill('15.11.2026 09:00;1;VALID;a;b').join('\n')),/da 1 a 500 letture/);n++;
console.log(`ora svizzera v0.4.18 (orologio del computer: ${process.env.SWISSFM_TZ_CHILD}): ${n} controlli superati`);
