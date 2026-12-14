// v0.4.19 · Telemetry: the period up to now, the two 02:30 of October, line numbers of a CSV file, words for codes and a true count.
// node --experimental-strip-types tools/test_telemetry_v0419.mjs — runs under four clock settings of the computer.
import assert from 'node:assert/strict';
import {execFileSync} from 'node:child_process';
import {fileURLToPath} from 'node:url';
if(!process.env.SWISSFM_TZ_CHILD){
  for(const tz of ['Europe/Zurich','UTC','America/Los_Angeles','Asia/Tokyo'])
    process.stdout.write(execFileSync(process.execPath,['--experimental-strip-types',fileURLToPath(import.meta.url)],{env:{...process.env,TZ:tz,SWISSFM_TZ_CHILD:tz},encoding:'utf8',stdio:['ignore','pipe','inherit']}));
  process.exit(0);
}
const {swissPeriodUtc,utcToSwissMarked,utcToSwiss,parseReadingsCsv,CSV_MAX_BYTES,swissToUtc}=await import('../web/src/time-model.ts');
const {telemetryWord,channelState,seriesCountText}=await import('../web/src/telemetry-text.ts');
let n=0;const eq=(a,b,m)=>{assert.deepEqual(a,b,m);n++;};const bad=(f,re,m)=>{assert.throws(f,re,m);n++;};

// Defect 1: when the last day is today the end is now, not the last second of the day (refused by the server as future)
const now=Date.parse('2026-11-26T13:34:56.789Z');   // 14:34 in Switzerland
eq(swissPeriodUtc('2026-10-27','2026-11-26',now),{from:'2026-10-26T23:00:00Z',to:'2026-11-26T13:34:56Z'},'today: the end is now');
eq(swissPeriodUtc('2026-11-26','2026-11-26',now),{from:'2026-11-25T23:00:00Z',to:'2026-11-26T13:34:56Z'},'only today');
eq(swissPeriodUtc('2026-11-01','2026-11-20',now),{from:'2026-10-31T23:00:00Z',to:'2026-11-20T22:59:59Z'},'a past day ends at its last second');
eq(swissPeriodUtc('2026-07-01','2026-07-01',now),{from:'2026-06-30T22:00:00Z',to:'2026-07-01T21:59:59Z'},'summer day');
eq(swissPeriodUtc('2026-10-25','2026-10-25',now).to,'2026-10-25T22:59:59Z','the 25-hour day');
eq(swissPeriodUtc('2026-11-27','2026-11-28',now),{from:'2026-11-26T23:00:00Z',to:'2026-11-26T23:00:00Z'},'a period all in the future is empty, not inverted');
// minutes after midnight in Switzerland, still the day before in UTC: today is the Swiss day
eq(swissPeriodUtc('2026-11-26','2026-11-26',Date.parse('2026-11-25T23:10:00Z')).to,'2026-11-25T23:10:00Z','00:10 Swiss time');
// Defect 4: an empty date is a sentence, not a page error; inverted days have their own sentence
for(const [a,b] of [['','2026-11-26'],['2026-11-01',''],['','']])bad(()=>swissPeriodUtc(a,b,now),/^Error: Scegliere un intervallo di date\.$/,'empty: '+a+'|'+b);
bad(()=>swissPeriodUtc('2026-11-20','2026-11-10',now),/la data «al» viene prima della data «dal»/,'inverted');

// The two 02:30 of the night the clocks go back read differently, and only in that hour
eq(utcToSwissMarked('2026-10-25T00:30:00Z'),'25.10.2026 02:30 (ora legale)','first 02:30');
eq(utcToSwissMarked('2026-10-25T01:30:00Z'),'25.10.2026 02:30 (ora solare)','second 02:30');
eq(utcToSwissMarked('2026-10-25T00:00:00Z'),'25.10.2026 02:00 (ora legale)','02:00, first time');
eq(utcToSwissMarked('2026-10-25T01:59:59Z'),'25.10.2026 02:59:59 (ora solare)','last second of the repeated hour');
eq(utcToSwissMarked('2026-10-24T23:59:00Z'),'25.10.2026 01:59','01:59 is not repeated');
eq(utcToSwissMarked('2026-10-25T02:00:00Z'),'25.10.2026 03:00','03:00 is not repeated');
eq(utcToSwissMarked('2026-03-29T01:30:00Z'),'29.03.2026 03:30','March: nothing to mark');
eq(utcToSwissMarked('2026-11-15T08:00:00Z'),utcToSwiss('2026-11-15T08:00:00Z'),'an ordinary time as before');
eq(utcToSwissMarked(null),'—','nothing');eq(utcToSwissMarked('boh'),'—','not a time');
eq(swissToUtc('2026-10-25T02:30'),'2026-10-25T00:30:00Z','the conversion of v0.4.18 is unchanged');

// Defect 4, CSV: the line of the message is the line of the file, empty lines included
const H='observed_at;value;quality;source_event_id;evidence_ref';
eq(parseReadingsCsv(`${H}\n\n15.11.2026 09:00;1;VALID;;doc\n\n\n15.11.2026 10:00;x;VALID;;doc\n`),{error:'Riga 6 del file: valore non valido.'},'file 05_righe_vuote of the beta test: line 6');
eq(parseReadingsCsv(`${H}\r\n15.11.2026 09:00;1;VALID;;doc\r\n\r\n15.11.2026 10:00;2;VALID\r\n`),{error:'Riga 4 del file: servono cinque colonne separate da punto e virgola.'},'CRLF and an empty line');
eq(parseReadingsCsv(`\n${H}\n15.11.2026 09:00;1;VALID;;doc\n31.04.2026 10:00;2;VALID;;doc`).error.startsWith('Riga 4 del file:'),true,'empty first line');
eq(parseReadingsCsv(`${H}\n\n15.11.2026 09:00;1;VALID;;doc\n`).samples.length,1,'empty lines still ignored');
eq(CSV_MAX_BYTES,131072,'128 KiB are 131 072 bytes, as the text says');

// Defect 4: words, not codes
for(const [code,word] of [['VALID','valida'],['SUSPECT','da verificare'],['REJECTED','scartata'],['STALE','non aggiornato'],['MANUAL','manuale'],['METER','contatore'],['ACTIVE','attivo'],['MODBUS','MODBUS']])eq(telemetryWord(code),word,code);
eq(channelState('VALID'),'aggiornato','a channel up to date');eq(channelState('STALE'),'non aggiornato','stale channel');eq(channelState('UNAVAILABLE'),'nessuna lettura','no reading');
// Defect 4: the count says the truth
eq(seriesCountText(1,1,1,null),'1 lettura nel periodo.','singular');
eq(seriesCountText(0,0,0,null),'Nessuna lettura nel periodo scelto.','none');
eq(seriesCountText(5,5,5,null),'5 letture nel periodo.','all shown');
eq(seriesCountText(240,240,18,null),'240 letture nel periodo. La tabella mostra le 18 più recenti (18 di 240).','table shows part of them');
eq(seriesCountText(240,230,18,null),'240 letture nel periodo. La tabella mostra le 18 più recenti (18 di 240). Il grafico mostra solo le 230 letture valide.','chart shows only valid ones');
eq(seriesCountText(3,0,3,null),'3 letture nel periodo. Nessuna lettura valida da mostrare nel grafico.','no valid one');
eq(/Più di 500 letture/.test(seriesCountText(500,500,18,500)),true,'truncated');
for(const t of [seriesCountText(1,1,1,null),seriesCountText(240,230,18,500)])eq(/\b1 letture\b|VALID|STALE/.test(t),false,'no plural with 1, no codes: '+t);
console.log(`${process.env.SWISSFM_TZ_CHILD}: ${n} controlli superati`);
