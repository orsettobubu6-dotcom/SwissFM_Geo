/** v0.4.20 · Position of a building: reading what a person writes, converting LV95 <-> WGS84 for the preview,
 *  distance and direction of a move, and the sentences shown. No DOM here, so it can be tested.
 *  The conversions are the approximate swisstopo formulas (about one metre): only for the preview, what the server saves is what counts. */

import {swissInt,swissNumber} from './ui-format.ts';

export const LV95_E_MIN=2_485_000,LV95_E_MAX=2_834_000,LV95_N_MIN=1_075_000,LV95_N_MAX=1_296_000;
export const WGS_LAT_MIN=45.8,WGS_LAT_MAX=47.85,WGS_LON_MIN=5.95,WGS_LON_MAX=10.55;
/** Beyond this distance (metres) a move must be confirmed explicitly. */
export const CONFIRM_METERS=500;
/** Two positions closer than this (metres) are the same position. */
export const SAME_METERS=5;
export const NOTE_MIN=5;

export function lv95ToWgs(e:number,n:number):{lat:number;lon:number}{
  const y=(e-2_600_000)/1e6,x=(n-1_200_000)/1e6;
  const lon=2.6779094+4.728982*y+0.791484*y*x+0.1306*y*x*x-0.0436*y**3;
  const lat=16.9023892+3.238272*x-0.270978*y*y-0.002528*x*x-0.0447*y*y*x-0.0140*x**3;
  return {lat:lat*100/36,lon:lon*100/36};
}
export function wgsToLv95(lat:number,lon:number):{e:number;n:number}{
  const phi=(lat*3600-169028.66)/10000,lam=(lon*3600-26782.5)/10000;
  return {
    e:2600072.37+211455.93*lam-10938.51*lam*phi-0.36*lam*phi*phi-44.54*lam**3,
    n:1200147.07+308807.95*phi+3745.25*lam*lam+76.63*phi*phi-194.56*lam*lam*phi+119.79*phi**3};
}

export const lv95Text=(e:number,n:number)=>`E ${swissInt(e)} / N ${swissInt(n)}`;
export const wgsText=(lat:number,lon:number)=>`${lat.toFixed(5)}, ${lon.toFixed(5)}`;
/** What «Copia» puts in the clipboard: two decimals, ready for a GIS or a spreadsheet. */
export const copyText=(e:number,n:number)=>`${e.toFixed(2)}, ${n.toFixed(2)}`;

export function sourceWords(source:string|null|undefined):string{
  const s=(source??'').trim().toLowerCase();
  if(s==='rea')return 'Posizione dal registro federale';
  if(s==='manual'||s==='manuale')return 'Posizione inserita a mano';
  return 'Origine della posizione non indicata';
}

/** Distance in words: «12 m», «3.2 km». */
export function lengthText(meters:number):string{
  if(meters<1000)return `${Math.round(meters)} m`;
  return `${swissNumber(meters/1000,1)} km`;
}
const SECTORS=['nord','nord-est','est','sud-est','sud','sud-ovest','ovest','nord-ovest'];
/** Straight distance in LV95 metres and compass direction (0 = north, clockwise). */
export function moveBetween(from:{e:number;n:number},to:{e:number;n:number}):{meters:number;direction:string}{
  const dE=to.e-from.e,dN=to.n-from.n;
  const meters=Math.hypot(dE,dN);
  const deg=(Math.atan2(dE,dN)*180/Math.PI+360)%360;
  return {meters,direction:SECTORS[Math.round(deg/45)%8]};
}
export function moveText(m:{meters:number;direction:string}):string{
  if(m.meters<0.5)return 'Spostamento: nessuno, la posizione resta la stessa.';
  return `Spostamento: ${lengthText(m.meters)} verso ${m.direction}`;
}
export const needsConfirm=(meters:number)=>meters>CONFIRM_METERS;
export const confirmText=(meters:number)=>`L’edificio si sposta di ${lengthText(meters)}: confermare?`;

/** Registry (federal) position against the one of the management: a sentence only when they differ by more than 5 m. */
export function registryGap(own:{e:number;n:number},registry:{e:number|null;n:number|null}|null):{meters:number;sentence:string|null}|null{
  if(!registry||registry.e===null||registry.n===null||!Number.isFinite(registry.e)||!Number.isFinite(registry.n))return null;
  const meters=Math.hypot(own.e-registry.e,own.n-registry.n);
  return {meters,sentence:meters>SAME_METERS?`La posizione nel gestionale dista ${lengthText(meters)} da quella del registro federale.`:null};
}

/** A number as people write it: 2720183, 2’720’183, 2'720'183.18, 2 720 183, 45,87164. Null when it is not one. */
export function parseNumber(raw:string):number|null{
  let s=raw.normalize('NFKC').trim().replace(/^[EN]\s*[:=]?\s*/i,'').replace(/\s*°\s*[NEOW]?$/i,'');
  s=s.replace(/[’‘ʼ'`´\s  ]/g,'');
  if(s==='')return null;
  if(s.includes(',')&&s.includes('.'))return null;
  if((s.match(/,/g)??[]).length>1)return null;
  s=s.replace(',','.');
  if(!/^[+-]?\d+(\.\d+)?$/.test(s))return null;
  const v=Number(s);return Number.isFinite(v)?v:null;
}
/** v0.4.20 (M9) · Degrees, minutes and seconds («8°56'24"E») are not accepted: they are not split into the two fields (the apostrophe and the quote
 *  are minutes and seconds here, never the thousands separator of 2'720'183, which has no degree sign or quote with it). */
export function isDms(raw:string):boolean{
  const s=raw.normalize('NFKC');
  return /\d\s*°\s*\d/.test(s)||(/°/.test(s)&&/['′’"″”]/.test(s))||/\d\s*(?:"|″|”|''|′′)/.test(s);
}
export const dmsText=(field:'lat'|'lon')=>field==='lat'
  ?'La latitudine è scritta in gradi, minuti e secondi: scrivere i gradi decimali, ad esempio 45,87164.'
  :'La longitudine è scritta in gradi, minuti e secondi: scrivere i gradi decimali, ad esempio 8,98638.';
/** A pair written in one field: «2720183 1081187», «2720183, 1081187», «E 2’720’183 / N 1’081’187», «45.87164, 8.98638». Null if it is not a pair. */
export function splitPair(raw:string):[string,string]|null{
  if(isDms(raw))return null;   // v0.4.20 (M9): one value in degrees, minutes, seconds is not a pair
  // letters and degree signs are labels (E, N, LV95, °): they carry nothing the numbers do not say
  const s=raw.normalize('NFKC').replace(/[\u00a0\u202f]/g,' ').replace(/[A-Za-z°]+/g,' ').trim();
  if(s==='')return null;
  let parts:string[]|null=null;
  if(/[;\/]/.test(s))parts=s.split(/\s*[;\/]\s*/);
  else if(/,\s+/.test(s))parts=s.split(/\s*,\s+/);
  else if(/\s/.test(s))parts=s.split(/\s+/);
  else if((s.match(/,/g)??[]).length===1){
    const [a,b]=s.split(',');
    if(/\./.test(a)||/\./.test(b)||(a.replace(/\D/g,'').length>=6&&b.replace(/\D/g,'').length>=6))parts=[a,b];
  }
  if(!parts||parts.length!==2||parts.some(p=>p.trim()===''))return null;
  return [parts[0].trim(),parts[1].trim()];
}

export type Resolved={ok:true;e:number;n:number;lat:number;lon:number;
  /** What to send to the server: the numbers the person wrote, in the system they wrote them. */
  send:{e:number;n:number}|{lat:number;lon:number}}|{ok:false;error:string;field:'e'|'n'|'lat'|'lon'|null};
const fail=(error:string,field:'e'|'n'|'lat'|'lon'|null):Resolved=>({ok:false,error,field});

export function resolveLv95(eRaw:string,nRaw:string):Resolved{
  if(eRaw.trim()==='')return fail('Scrivere la coordinata Est (E).','e');
  if(nRaw.trim()==='')return fail('Scrivere la coordinata Nord (N).','n');
  const e=parseNumber(eRaw),n=parseNumber(nRaw);
  if(e===null)return fail('Est non è un numero: scrivere ad esempio 2’720’183.','e');
  if(n===null)return fail('Nord non è un numero: scrivere ad esempio 1’081’187.','n');
  const inE=(v:number)=>v>=LV95_E_MIN&&v<=LV95_E_MAX,inN=(v:number)=>v>=LV95_N_MIN&&v<=LV95_N_MAX;
  if(inN(e)&&inE(n))return fail('Sembra che Est e Nord siano scambiati: Est comincia con 2, Nord con 1.','e');
  if(e>=485_000&&e<=834_000&&n>=75_000&&n<=296_000)
    return fail('Questi valori sembrano del vecchio sistema LV03. Servono le coordinate LV95: Est comincia con 2 e Nord con 1 (si aggiungono 2’000’000 a Est e 1’000’000 a Nord).','e');
  if(!inE(e))return fail(`Est è fuori dalla Svizzera: deve stare fra ${swissInt(LV95_E_MIN)} e ${swissInt(LV95_E_MAX)}.`,'e');
  if(!inN(n))return fail(`Nord è fuori dalla Svizzera: deve stare fra ${swissInt(LV95_N_MIN)} e ${swissInt(LV95_N_MAX)}.`,'n');
  const w=lv95ToWgs(e,n);
  return {ok:true,e,n,lat:w.lat,lon:w.lon,send:{e,n}};
}
export function resolveWgs(latRaw:string,lonRaw:string):Resolved{
  if(latRaw.trim()==='')return fail('Scrivere la latitudine.','lat');
  if(lonRaw.trim()==='')return fail('Scrivere la longitudine.','lon');
  if(isDms(latRaw))return fail(dmsText('lat'),'lat');
  if(isDms(lonRaw))return fail(dmsText('lon'),'lon');
  const lat=parseNumber(latRaw),lon=parseNumber(lonRaw);
  if(lat===null)return fail('La latitudine non è un numero: scrivere ad esempio 45,87164.','lat');
  if(lon===null)return fail('La longitudine non è un numero: scrivere ad esempio 8,98638.','lon');
  const inLat=(v:number)=>v>=WGS_LAT_MIN&&v<=WGS_LAT_MAX,inLon=(v:number)=>v>=WGS_LON_MIN&&v<=WGS_LON_MAX;
  if(!inLat(lat)&&inLat(lon)&&inLon(lat))return fail('Sembra che latitudine e longitudine siano scambiate: in Svizzera la latitudine è fra 45,8 e 47,8 e la longitudine fra 6 e 10,5.','lat');
  if(!inLat(lat))return fail('La latitudine è fuori dalla Svizzera: deve stare fra 45,8 e 47,85.','lat');
  if(!inLon(lon))return fail('La longitudine è fuori dalla Svizzera: deve stare fra 5,95 e 10,55.','lon');
  const p=wgsToLv95(lat,lon);
  return {ok:true,e:p.e,n:p.n,lat,lon,send:{lat,lon}};
}
export const noteProblem=(note:string)=>note.trim().length<NOTE_MIN?`Scrivere da dove viene la posizione (rilievo, piano, ortofoto…): almeno ${NOTE_MIN} caratteri.`:null;

export function missingText(count:number):string{
  return count===1?'1 edificio senza posizione: non compare sulla mappa.':`${count} edifici senza posizione: non compaiono sulla mappa.`;
}
/** v0.4.21 · The origin in the CSV is in words, never the internal code («REA», «manual»); empty when it is not stated or not known. */
export function csvOriginWords(source:string|null|undefined):string{
  const s=(source??'').trim().toLowerCase();
  if(s==='rea')return 'registro federale';
  if(s==='manual'||s==='manuale')return 'manuale';
  return '';
}
/** The five columns added to the CSV of the portfolio (empty when the building has no position). */
export function csvPositionColumns(p:{e:number|null;n:number|null;lat:number|null;lon:number|null;position_source:string|null}|null|undefined):string[]{
  if(!p||p.e===null||p.n===null)return ['','','','',''];
  return [p.e.toFixed(2),p.n.toFixed(2),p.lat===null?'':String(p.lat),p.lon===null?'':String(p.lon),csvOriginWords(p.position_source)];
}
export const CSV_POSITIONS_NOT_LOADED='Posizioni non ancora caricate: le colonne della posizione sono vuote.';
/** v0.4.21 · Position columns of every row of the export. A row whose positions are not available (null) gets the five columns empty,
 *  and a notice is returned: the export is no longer refused. */
export function csvPositionRows(perBuilding:ReadonlyArray<string[]|null>):{rows:string[][];notice:string|null}{
  const rows=perBuilding.map(c=>c??['','','','','']);
  return {rows,notice:perBuilding.some(c=>c===null)?CSV_POSITIONS_NOT_LOADED:null};
}
export const CSV_POSITION_HEADERS=['est_lv95','nord_lv95','latitudine','longitudine','origine_posizione'];

// ---------------------------------------------------------------- v0.4.20: shared buildings, far positions, history

/** A building that belongs to other portfolios too: the position changes for all of them. Null when it is in this portfolio only. */
export function sharedText(others:number|null|undefined):string|null{
  const n=typeof others==='number'&&Number.isFinite(others)?Math.floor(others):0;
  if(n<=0)return null;
  return `Questo edificio è anche in ${n===1?'1 altro portafoglio':`${n} altri portafogli`}: la posizione cambia per tutti.`;
}
/** v0.4.21 · The server refuses a far position with 409 and `code: 'POSITION_FAR'` (and `confirm: 'confirm_far'`).
 *  The sentence ending is only the fallback for an older server that sends no code. */
export const FAR_CODE='POSITION_FAR';
export const FAR_ENDING='controllare le coordinate e confermare.';
export function isFarConflict(status:number|null|undefined,message:string|null|undefined,code?:string|null):boolean{
  if(status!==409)return false;
  if(typeof code==='string'&&code!=='')return code===FAR_CODE;
  return typeof message==='string'&&message.trim().endsWith(FAR_ENDING);
}
export const FAR_CHECK_LABEL='Confermo: le coordinate sono giuste';

export type PositionPoint={e:number;n:number;lat?:number;lon?:number};
export type HistoryEntry={at:string;by:string;note:string;before:PositionPoint|null;after:PositionPoint;from_other_portfolio:boolean};
export type PositionHistory={building_id:number;current:(PositionPoint&{position_source?:string})|null;history:HistoryEntry[]};
const pointOf=(v:unknown):PositionPoint|null=>{
  if(!v||typeof v!=='object')return null;const o=v as Record<string,unknown>;
  return typeof o.e==='number'&&typeof o.n==='number'&&Number.isFinite(o.e)&&Number.isFinite(o.n)?{e:o.e,n:o.n,
    lat:typeof o.lat==='number'?o.lat:undefined,lon:typeof o.lon==='number'?o.lon:undefined}:null;
};
/** Reads the answer of /positions defensively; null when it is not usable. */
export function parseHistory(raw:unknown):PositionHistory|null{
  if(!raw||typeof raw!=='object')return null;const r=raw as Record<string,unknown>;
  if(!Array.isArray(r.history))return null;
  const history:HistoryEntry[]=[];
  for(const x of r.history){
    if(!x||typeof x!=='object')continue;const o=x as Record<string,unknown>;
    const after=pointOf(o.after);if(!after||typeof o.at!=='string')continue;
    const other=o.from_other_portfolio===true;
    history.push({at:o.at,by:other?'un altro portafoglio':(typeof o.by==='string'&&o.by.trim()?o.by:'autore non indicato'),
      note:typeof o.note==='string'?o.note.trim():'',before:pointOf(o.before),after,from_other_portfolio:other});
  }
  return {building_id:typeof r.building_id==='number'?r.building_id:0,current:pointOf(r.current),history};
}
export const historyTitle=(n:number)=>`Posizioni precedenti (${n})`;
/** One line of the history: «27.11.2026 11:15 · collega · da E … / N … a E … / N … (12 m) · Rilievo del 12.11.2026».
 *  `when` turns the UTC stamp into Swiss time (utcToSwiss of time-model.ts, passed in so that this file needs no import). */
export function historyLine(h:HistoryEntry,when:(utc:string)=>string):string{
  const change=h.before
    ?`da ${lv95Text(h.before.e,h.before.n)} a ${lv95Text(h.after.e,h.after.n)} (${lengthText(moveBetween(h.before,h.after).meters)})`
    :`prima posizione ${lv95Text(h.after.e,h.after.n)}`;
  // minutes only: the time is read on a clock, seconds would only add noise
  return [when(h.at).slice(0,16),h.by,change,...(h.note?[h.note]:[])].join(' · ');
}
/** The note proposed when going back to the position a row started from: «Ritorno alla posizione del 12.11.2026» (the day shown on that row). */
export function returnNote(h:HistoryEntry,when:(utc:string)=>string):string{
  return `Ritorno alla posizione del ${when(h.at).slice(0,10)}`;
}

/** v0.4.20 (M9) · The strip over the map while a point is asked: a mouse clicks and Esc cancels; a touch screen has no Esc key, so it touches and uses «Annulla». */
export function pickHint(buildingName:string,touch:boolean):string{
  return touch?`Toccare la mappa nel punto dell'edificio «${buildingName}», oppure Annulla.`
    :`Cliccare sulla mappa il punto dell'edificio «${buildingName}». Esc per annullare.`;
}

/** v0.4.20 (M9) · Why the box «n edifici senza posizione» has no button for a person who can only read. */
export const READ_ONLY_WHY='Il tuo profilo è in sola lettura: la posizione la imposta chi gestisce il portafoglio.';
