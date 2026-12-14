import {swissInt,swissMax} from './ui-format.ts';
/** v0.4.30 · Live sensors and estimated occupants: logic without DOM (the screen is live-ui.ts). */
export type Channel={id:number;label:string;origin:string;state?:string;unit_code:string;reading_kind:string};
export type Binding={id:number;point_id:number;state:string};
export type OccupancyModel={co2_point_id:number;state:string};
export type StatusClass='NONE'|'WARN'|'OK';
export const SENSOR_ORIGINS=['SENSOR','METER'];
export const OFF_HELP='Per accenderlo si indica l\'indirizzo del punto di raccolta dei sensori nel file di avvio (vedi LEGGIMI).';
export const OCCUPANCY_NOTE='È una stima dal bilancio della CO₂: dipende dal volume e dai ricambi d\'aria indicati e peggiora con le finestre aperte. Non è un conteggio delle persone.';
/** Channels of the building that can be linked to a sensor: sensor or meter origin, active, without an active link. */
export function linkableChannels(points:Channel[],bindings:Binding[]):Channel[]{
  const used=new Set(bindings.filter(b=>b.state==='ACTIVE').map(b=>b.point_id));
  return points.filter(p=>SENSOR_ORIGINS.includes(p.origin)&&(p.state??'ACTIVE')==='ACTIVE'&&!used.has(p.id));
}
/** Active CO2 channels (ppm, instant readings) without an active estimate. */
export function co2ChannelsWithoutEstimate(points:Channel[],models:OccupancyModel[]):Channel[]{
  const used=new Set(models.filter(m=>m.state==='ACTIVE').map(m=>m.co2_point_id));
  return points.filter(p=>p.unit_code==='ppm'&&p.reading_kind==='INSTANT'&&(p.state??'ACTIVE')==='ACTIVE'&&!used.has(p.id));
}
/** Same rule as the server: 1-200 characters, no space or control character, no + or #, not starting with $ or /, not ending with /, no //.
 *  Returns an Italian sentence, or '' when the address is acceptable. */
export function checkTopic(topic:string):string{
  if(topic.length<1||topic.length>200)return 'L’indirizzo del sensore deve avere da 1 a 200 caratteri.';
  if(/[\s\u0000-\u001f\u007f]/.test(topic))return 'L’indirizzo del sensore non può contenere spazi né caratteri di controllo.';
  if(topic.includes('+')||topic.includes('#'))return 'L’indirizzo del sensore non può contenere i segni + e #.';
  if(topic.startsWith('$')||topic.startsWith('/'))return 'L’indirizzo del sensore non può iniziare con $ o con /.';
  if(topic.endsWith('/'))return 'L’indirizzo del sensore non può finire con /.';
  if(topic.includes('//'))return 'L’indirizzo del sensore non può contenere due / di seguito.';
  return '';
}
/** The name of the value in the message: empty, or words made of letters, digits, _ and -, joined by dots; at most 80 characters. */
export function checkValueKey(key:string):string{
  if(key==='')return '';
  if(key.length>80||!/^[A-Za-z0-9_-]+(\.[A-Za-z0-9_-]+)*$/.test(key))
    return 'Il nome del valore può avere al massimo 80 caratteri: lettere, cifre, trattino e trattino basso, separati da punti.';
  return '';
}
/** Positive number typed with a point or a comma (as people type it); returns the text for the server, or null. */
export function positiveNumberText(raw:string):string|null{
  const t=raw.trim().replace(',','.');
  return /^\d+(\.\d+)?$/.test(t)&&Number(t)>0?t:null;
}
/** Colour and shape of the state line (rule 16): connected = green circle, waiting = amber triangle, off or unknown = grey square. */
export function statusClass(state:string):StatusClass{return state==='CONNECTED'?'OK':state==='WAITING'?'WARN':'NONE';}
export const STATUS_SHAPE:Record<StatusClass,string>={OK:'●',WARN:'▲',NONE:'■'};
export const STATUS_WORD:Record<StatusClass,string>={OK:'Collegato',WARN:'In attesa',NONE:'Spento'};
/** Last estimate of the occupants, from the value in thousandths. */
export function estimateText(latestMilli:number|null|undefined):string{
  if(latestMilli==null||!Number.isFinite(latestMilli))return 'nessuna stima';
  const n=Math.max(0,Math.round(latestMilli/1000));
  return `${swissInt(n)} ${n===1?'persona':'persone'} (stima)`;
}
export const volumeText=(milliM3:number)=>`${swissMax(milliM3/1000,3)} m³`;
export const airChangesText=(milliPerHour:number)=>`${swissMax(milliPerHour/1000,3)} ricambi all’ora`;
export function countText(n:number,one:string,many:string){return n===1?`1 ${one}`:`${swissInt(n)} ${many}`;}
