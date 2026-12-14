/** v0.4.18 · Date and time of telemetry. The database keeps UTC; people read and write Swiss time (Europe/Zurich), the same
 *  zone the Energia page already uses. No DOM here. The zone is fixed, so the result does not depend on the clock settings
 *  of the computer. */
export const ZONE='Europe/Zurich';
const pad=(n:number,len=2)=>String(n).padStart(len,'0');
const FMT=new Intl.DateTimeFormat('en-CA',{timeZone:ZONE,hourCycle:'h23',year:'numeric',month:'2-digit',day:'2-digit',hour:'2-digit',minute:'2-digit',second:'2-digit'});
type Wall={y:number;mo:number;d:number;h:number;mi:number;s:number};
/** The wall clock in Switzerland at an instant. */
function wall(ms:number):Wall{
  const p:Record<string,number>={};for(const part of FMT.formatToParts(new Date(ms)))if(part.type!=='literal')p[part.type]=Number(part.value);
  return {y:p.year,mo:p.month,d:p.day,h:p.hour%24,mi:p.minute,s:p.second};
}
const same=(a:Wall,b:Wall)=>a.y===b.y&&a.mo===b.mo&&a.d===b.d&&a.h===b.h&&a.mi===b.mi&&a.s===b.s;
const isoUtc=(ms:number)=>new Date(ms).toISOString().slice(0,19)+'Z';

/** Reads "2026-11-15T09:00", "2026-11-15 09:00:30" or "15.11.2026 09:00" as a wall clock; null when it is none of them. */
export function parseWall(text:string):Wall|null{
  const t=text.trim();
  let m=/^(\d{4})-(\d{2})-(\d{2})[T ](\d{2}):(\d{2})(?::(\d{2}))?$/.exec(t);
  let w:Wall|null=m?{y:+m[1],mo:+m[2],d:+m[3],h:+m[4],mi:+m[5],s:+(m[6]??0)}:null;
  if(!w){m=/^(\d{1,2})\.(\d{1,2})\.(\d{4})[ ,]+(\d{1,2}):(\d{2})(?::(\d{2}))?$/.exec(t);if(m)w={y:+m[3],mo:+m[2],d:+m[1],h:+m[4],mi:+m[5],s:+(m[6]??0)};}
  if(!w||w.mo<1||w.mo>12||w.d<1||w.h>23||w.mi>59||w.s>59)return null;
  const check=new Date(Date.UTC(w.y,w.mo-1,w.d));
  return check.getUTCFullYear()===w.y&&check.getUTCMonth()===w.mo-1&&check.getUTCDate()===w.d?w:null;   // no 30 February
}
/**
 * Swiss time → the UTC stamp the server stores ("2026-11-15T08:00:00Z"). Switzerland is one or two hours ahead of UTC, so
 * there are two candidates and the one whose Swiss wall clock is the time written is the answer. In the hour repeated when
 * the clocks go back both fit: the first one (still summer time) is taken. In the hour skipped when they go forward none fits.
 */
export function swissToUtc(text:string):string{
  const w=parseWall(text);if(!w)throw new Error('Data e ora non valide: scrivere giorno, mese, anno, ore e minuti.');
  const naive=Date.UTC(w.y,w.mo-1,w.d,w.h,w.mi,w.s);
  for(const hours of [2,1]){const utc=naive-hours*3600000;if(same(wall(utc),w))return isoUtc(utc);}
  throw new Error(`Alle ${pad(w.h)}:${pad(w.mi)} del ${pad(w.d)}.${pad(w.mo)}.${w.y} l'ora non esiste: quella notte gli orologi passano dalle 02:00 alle 03:00.`);
}
/** A UTC stamp → Swiss time as read on a clock: "15.11.2026 09:00"; seconds only when they are not zero. */
export function utcToSwiss(utc:string|null|undefined):string{
  if(!utc)return '—';
  const ms=Date.parse(utc);if(Number.isNaN(ms))return '—';
  const w=wall(ms);return `${pad(w.d)}.${pad(w.mo)}.${w.y} ${pad(w.h)}:${pad(w.mi)}`+(w.s?`:${pad(w.s)}`:'');
}
/** v0.4.19 · Like utcToSwiss, but in the hour that repeats when the clocks go back the two 02:30 read differently:
 *  "25.10.2026 02:30 (ora legale)" and "25.10.2026 02:30 (ora solare)". Every other time reads as utcToSwiss. */
export function utcToSwissMarked(utc:string|null|undefined):string{
  const text=utcToSwiss(utc);if(text==='—')return text;
  const ms=Date.parse(utc!),w=wall(ms),naive=Date.UTC(w.y,w.mo-1,w.d,w.h,w.mi,w.s);
  const fits=[2,1].filter(h=>same(wall(naive-h*3600000),w));
  return fits.length<2?text:`${text} (${ms===naive-2*3600000?'ora legale':'ora solare'})`;
}
/** The value for a date-and-time field: now in Switzerland, to the minute ("2026-11-15T09:00"). */
export function swissInputNow(nowMs:number):string{const w=wall(nowMs);return `${w.y}-${pad(w.mo)}-${pad(w.d)}T${pad(w.h)}:${pad(w.mi)}`;}
/** Today in Switzerland ("2026-11-15"), moved by a number of days. */
export function swissDay(nowMs:number,shiftDays=0):string{
  const w=wall(nowMs);return new Date(Date.UTC(w.y,w.mo-1,w.d+shiftDays)).toISOString().slice(0,10);
}
/** v0.4.19 · The period "dal … al" of the telemetry series as UTC stamps: from the first second of the first day to the last
 *  second of the last one, but never past now (when the last day is today the end is now, as in the energy section).
 *  An empty or inverted choice is refused in words. */
export function swissPeriodUtc(fromDay:string,toDay:string,nowMs:number):{from:string;to:string}{
  const a=swissDayBounds(fromDay),b=swissDayBounds(toDay);
  if(fromDay>toDay)throw new Error('Il periodo non è valido: la data «al» viene prima della data «dal».');
  const end=Math.max(Date.parse(a.from),Math.min(Date.parse(b.to),Math.floor(nowMs/1000)*1000));
  return {from:a.from,to:isoUtc(end)};
}
/** The UTC stamps of the first and of the last second of a Swiss day. */
export function swissDayBounds(day:string):{from:string;to:string}{
  if(!/^\d{4}-\d{2}-\d{2}$/.test(day)||!parseWall(day+'T00:00'))throw new Error('Scegliere un intervallo di date.');
  return {from:swissToUtc(day+'T00:00:00'),to:swissToUtc(day+'T23:59:59')};
}

export type CsvSample={observed_at_utc:string;value:string;quality:string;reset_flag:boolean;source_event_id:string;evidence_ref:string};
export const CSV_HEADER_SWISS='observed_at;value;quality;source_event_id;evidence_ref';
export const CSV_HEADER_UTC='observed_at_utc;value;quality;source_event_id;evidence_ref';
/** v0.4.19: the limit said "128 KiB" (131 072 bytes) and was applied at 128 000 bytes; now it is 128 KiB for real. */
export const CSV_MAX_BYTES=128*1024;
/**
 * A file of readings. The first column is either Swiss time (header "observed_at": 15.11.2026 09:00 or 2026-11-15 09:00)
 * or UTC as the instruments write it (header "observed_at_utc": 2026-11-15T08:00:00Z). One wrong line refuses the file.
 */
export function parseReadingsCsv(text:string):{samples:CsvSample[]}|{error:string}{
  // v0.4.19: keep the number of each line of the file, so a message points to the right one when there are empty lines
  const rows=text.replace(/^﻿/,'').split(/\r?\n/).map((line,i)=>({line,no:i+1})).filter(x=>x.line.trim());
  const header=rows[0]?.line.trim();const swiss=header===CSV_HEADER_SWISS;
  if(!swiss&&header!==CSV_HEADER_UTC)return {error:`La prima riga del file deve essere ${CSV_HEADER_SWISS} (ora svizzera) oppure ${CSV_HEADER_UTC} (UTC).`};
  if(rows.length<2||rows.length>501)return {error:'Il file deve contenere da 1 a 500 letture.'};
  const samples:CsvSample[]=[];
  for(const {line,no} of rows.slice(1)){
    const f=line.split(';');const where=`Riga ${no} del file`;
    if(f.length!==5)return {error:`${where}: servono cinque colonne separate da punto e virgola.`};
    if(!/^[-\d.,]+$/.test(f[1].trim()))return {error:`${where}: valore non valido.`};
    let at:string;
    if(swiss){try{at=swissToUtc(f[0]);}catch(e){return {error:`${where}: ${e instanceof Error?e.message:String(e)}`};}}
    else if(/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$/.test(f[0].trim()))at=f[0].trim();
    else return {error:`${where}: nella colonna observed_at_utc l'ora va scritta come 2026-11-15T08:00:00Z. Per l'ora svizzera usare l'intestazione observed_at.`};
    samples.push({observed_at_utc:at,value:f[1].trim(),quality:f[2].trim(),reset_flag:false,source_event_id:f[3],evidence_ref:f[4]});
  }
  return {samples};
}
