/** v0.4.44.14: local, unsigned consolidated report; no server upload or calculation. */
export const MAX_REPORT_BYTES=16*1024*1024;
const MAX_PAYLOAD=8*1024*1024;
type Obj=Record<string,unknown>;
function object(v:unknown):Obj{
  if(v===null||typeof v!=='object'||Array.isArray(v))throw new Error('Struttura del rapporto non valida.');
  return v as Obj;
}
function label(v:unknown):string{
  if(typeof v!=='string'||!v.trim()||v.length>500||/[\u0000-\u001f\u007f]/.test(v))throw new Error('Identificativo non valido.');
  return v;
}
function choice<T extends string>(v:unknown,allowed:readonly T[]):T{
  if(typeof v!=='string'||!allowed.includes(v as T))throw new Error('Stato del rapporto non valido.');
  return v as T;
}
function amount(v:unknown):number|null{
  if(v===null)return null;
  if(typeof v!=='string'||v.length>100||!/^\d+(?:\.\d+)?$/.test(v))throw new Error('Importo o quantità non validi.');
  const n=Number(v);
  // Presentation only. Reject values beyond the precision of this screen, never round inputs on the server.
  if(!Number.isFinite(n)||n>1e12)throw new Error('Quantità oltre il dominio di visualizzazione.');
  return n;
}
function stamp(v:unknown):string{
  if(typeof v!=='string'||!/^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ$/.test(v)||!Number.isFinite(Date.parse(v))||new Date(v).toISOString().replace('.000Z','Z')!==v)throw new Error('Periodo non valido.');
  return v;
}
export type ImportedEnergyReport={
  sha256:string;site:string;boundary:string;sensor:string;start:string;end:string;
  energy:number|null;cost:number|null;carbon:number|null;cea:number|null;rmse:number|null;
  basis:string;evidence:string;weather:string|null;complete:boolean;
  statuses:{meter:string;cost:string;carbon:string;cea:string;regression:string};
};
export async function parseEnergyReport(raw:string):Promise<ImportedEnergyReport>{
  const enc=new TextEncoder();
  if(raw.length>MAX_REPORT_BYTES||enc.encode(raw).length>MAX_REPORT_BYTES)throw new Error('File troppo grande.');
  const envelope=object(JSON.parse(raw));
  if(envelope.format!=='swissfm_energy_bundle_envelope_v1'||typeof envelope.payload!=='string'||typeof envelope.sha256!=='string'||!/^[0-9a-f]{64}$/.test(envelope.sha256))throw new Error('Formato del rapporto non supportato.');
  if(envelope.payload.length>MAX_PAYLOAD)throw new Error('Rapporto troppo grande.');
  const bytes=enc.encode(envelope.payload);if(bytes.length>MAX_PAYLOAD)throw new Error('Rapporto troppo grande.');
  if(!globalThis.crypto?.subtle)throw new Error('Verifica SHA-256 non disponibile: usare localhost o HTTPS.');
  const hash=Array.from(new Uint8Array(await globalThis.crypto.subtle.digest('SHA-256',bytes)),b=>b.toString(16).padStart(2,'0')).join('');
  if(hash!==envelope.sha256)throw new Error('Impronta SHA-256 non corrispondente.');
  const p=object(JSON.parse(envelope.payload));
  if(p.schema!=='swissfm_energy_bundle_v1'||p.not_verified!==true)throw new Error('Schema del rapporto non supportato.');
  const complete=choice(p.status,['COMPLETE_DEV','INCOMPLETE_DEV'])==='COMPLETE_DEV';
  const s=object(p.summary),st=object(s.statuses);
  const statuses={meter:choice(st.meter,['COMPLETE','INCOMPLETE']),cost:choice(st.cost,['ESTIMATE_COMPLETE','INCOMPLETE']),carbon:choice(st.carbon,['ESTIMATE_COMPLETE','INCOMPLETE']),cea:choice(st.cea,['NOT_REQUESTED','COMPLETE','INCOMPLETE']),regression:choice(st.regression,['NOT_REQUESTED','VALIDATED_DEV','NOT_VALIDATED'])};
  const energy=amount(s.energy_kwh),cost=amount(s.gross_chf),carbon=amount(s.kgco2e),cea=amount(s.cea_kwh),rmse=amount(s.regression_rmse_kwh);
  const expected=statuses.meter==='COMPLETE'&&statuses.cost==='ESTIMATE_COMPLETE'&&statuses.carbon==='ESTIMATE_COMPLETE'&&statuses.cea!=='INCOMPLETE'&&statuses.regression!=='NOT_VALIDATED';
  if(complete!==expected||(energy!==null)!==(statuses.meter==='COMPLETE')||(cost!==null)!==(statuses.cost==='ESTIMATE_COMPLETE')||(carbon!==null)!==(statuses.carbon==='ESTIMATE_COMPLETE')||(cea!==null)!==(statuses.cea==='COMPLETE')||(rmse!==null&&statuses.regression==='NOT_REQUESTED')||(statuses.regression==='VALIDATED_DEV'&&rmse===null)||((cost!==null||carbon!==null||cea!==null)&&energy===null))throw new Error('Totali e stati del rapporto incoerenti.');
  // Cross-check displayed values against the embedded reports, without reimplementing their mathematics.
  const reports=object(p.reports),joint=object(reports.joint),tariff=object(joint.cost),emissions=object(joint.carbon),meter=object(tariff.meter_period),identity=object(tariff.identity);
  if(joint.method!=='cost_carbon_ch_dev_v1'||tariff.method!=='tariff_ch_dev_v1'||emissions.method!=='carbon_ch_dev_v1'||tariff.status!==statuses.cost||emissions.status!==statuses.carbon||meter.complete!==(energy!==null)||tariff.gross_chf!==s.gross_chf||emissions.total_kgco2e!==s.kgco2e||identity.site_id!==s.site_id||identity.boundary!==s.boundary||meter.sensor!==s.sensor||meter.start_utc!==s.start_utc||meter.end_utc!==s.end_utc||emissions.accounting_basis!==s.carbon_basis||emissions.evidence_kind!==s.factor_evidence||(energy===null?meter.total_milli!==null:typeof meter.total_milli!=='number'||!Number.isSafeInteger(meter.total_milli)||meter.total_milli/1000!==energy))throw new Error('Riepilogo e rapporti incorporati incoerenti.');
  if(statuses.cea==='NOT_REQUESTED' ? reports.cea!==null : object(reports.cea).full_period_model_kwh!==s.cea_kwh||object(reports.cea).complete!==(statuses.cea==='COMPLETE'))throw new Error('Riepilogo CEA incoerente.');
  if(statuses.regression==='NOT_REQUESTED' ? reports.regression!==null : object(reports.regression).method!=='fixed_base_hourly_energy_signature_dev_v1')throw new Error('Riepilogo regressione incoerente.');
  const start=stamp(s.start_utc),end=stamp(s.end_utc);
  if(Date.parse(end)<=Date.parse(start)||Date.parse(end)-Date.parse(start)>31*86400000)throw new Error('Periodo non valido.');
  const weather=s.weather_mode===null?null:choice(s.weather_mode,['SYNTHETIC','LOCAL_UNVERIFIED','HTTPS_FETCHED']);
  if((weather===null)!==(statuses.cea==='NOT_REQUESTED'))throw new Error('Provenienza meteo incoerente.');
  return {sha256:hash,site:label(s.site_id),boundary:label(s.boundary),sensor:label(s.sensor),start,end,energy,cost,carbon,cea,rmse,complete,statuses,weather,
    basis:choice(s.carbon_basis,['GRID_CONSUMPTION_OPERATIONAL','GRID_CONSUMPTION_LIFECYCLE','SUPPLIER_OPERATIONAL']),evidence:choice(s.factor_evidence,['SYNTHETIC','DECLARED_DOCUMENT'])};
}
