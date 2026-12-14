/**
 * Presentation helpers (v0.3.8b): Swiss dates, person initials, short notices.
 * No DOM — tested from tools/test_ui_format_v038b.mjs.
 */

/** Calendar date as dd.mm.yyyy (it-CH / de-CH). Accepts YYYY-MM-DD or a longer ISO prefix. */
export function formatSwissDate(iso:string|null|undefined):string{
  if(!iso)return '—';
  const m=/^(\d{4})-(\d{2})-(\d{2})/.exec(iso);
  return m?`${m[3]}.${m[2]}.${m[1]}`:iso;
}

/**
 * One or two initials from a display name or username.
 * "Laura Ferrari" → "LF"; "M. Rossi" → "MR"; "reviewer" → "RE".
 */
export function personInitials(name:string|null|undefined):string{
  const raw=(name??'').normalize('NFKD').replace(/\p{M}/gu,'').trim();
  if(!raw)return '';
  const parts=raw.split(/[\s._-]+/u).filter(p=>/[\p{L}\p{N}]/u.test(p));
  if(!parts.length)return '';
  const letter=(s:string)=>{
    const ch=[...s].find(c=>/\p{L}|\p{N}/u.test(c));
    return ch?ch.toLocaleUpperCase('it-CH'):'';
  };
  if(parts.length===1){
    const chars=[...parts[0]].filter(c=>/\p{L}|\p{N}/u.test(c));
    if(chars.length>=2)return (chars[0]+chars[1]).toLocaleUpperCase('it-CH');
    return letter(parts[0]);
  }
  return letter(parts[0])+letter(parts[parts.length-1]);
}

export function shortenNotice(text:string,max=88):string{
  const t=text.replace(/\s+/g,' ').trim();
  if(t.length<=max)return t;
  return t.slice(0,Math.max(1,max-1)).trimEnd()+'…';
}


/** v0.4.24 · The one number primitive of the web: rounds to `decimals` (0–3, always written), thousands separated by ’ from four digits
 *  (the browser's own rule leaves 1493 alone), a point for the decimals, U+2212 for a negative value (never −0), — when not finite: −1’493.5.
 *  Screen text only: exports and input fields stay raw. */
export function swissNumber(value:number,decimals=0):string{
  if(!Number.isFinite(value))return '—';
  const d=Math.min(3,Math.max(0,Math.trunc(decimals)));
  const [int,dec]=Math.abs(value).toFixed(d).split('.');
  const out=int.replace(/\B(?=(\d{3})+(?!\d))/g,'’')+(dec?'.'+dec:'');
  return (value<0&&/[1-9]/.test(int+(dec??''))?'−':'')+out;
}

/** At most `maxDecimals` decimals, trailing zeros dropped (12.50 → «12.5», 12.00 → «12»): measured and energy figures, where «12.0» would claim a precision. */
export function swissMax(value:number,maxDecimals:number):string{
  const t=swissNumber(value,maxDecimals);
  return t.includes('.')?t.replace(/0+$/,'').replace(/\.$/,''):t;
}

/** Whole number: swissNumber(value, 0). 1493 → «1’493»; −1493 → «−1’493»; not finite → «—». */
export function swissInt(value:number):string{return swissNumber(value,0);}

/** Rappen (whole hundredths of a franc, as the server stores them) → francs. Every rappen amount goes through here before it is written. */
export function fromRappen(rappen:number):number{return rappen/100;}

/** The one amount: `CHF ` + swissNumber of FRANCS. Rappen: chf(fromRappen(rp), 2). Negative → «−CHF 12.50»; not finite, null or undefined → «—». */
export function chf(francs:number|null|undefined,decimals=0):string{
  if(francs===null||francs===undefined)return '—';
  const t=swissNumber(francs,decimals);
  if(t==='—')return t;
  return t.startsWith('−')?`−CHF ${t.slice(1)}`:`CHF ${t}`;
}

/** Drop a trailing " (prova …)" (or similar parenthetical) so phone selects stay readable. */
export function compactPortfolioLabel(name:string):string{
  const trimmed=(name??'').trim();
  const compact=trimmed.replace(/\s*\([^)]*prova[^)]*\)\s*/gi,' ').replace(/\s+/g,' ').trim();
  return compact||trimmed;
}

/** v0.4.27 · An amount that is never rounded away: whole francs when it is whole, otherwise always with rappen (CHF 0.05 stays «CHF 0.05», never «CHF 0»). */
export function chfFit(francs:number|null|undefined):string{
  if(francs===null||francs===undefined||!Number.isFinite(francs))return chf(francs);
  return chf(francs,Math.round(Math.abs(francs)*100)%100===0?0:2);
}

/** v0.4.27 · «1 voce» / «5 voci»: the count is written with its noun, singular at exactly one. */
export function plural(n:number,one:string,many:string):string{return n===1?`1 ${one}`:`${swissInt(n)} ${many}`;}
