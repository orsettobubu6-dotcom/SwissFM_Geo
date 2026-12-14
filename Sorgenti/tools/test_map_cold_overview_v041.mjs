/**
 * Regression: on a cold map, changing the portfolio select must paint the
 * overview and status legend without clicking Aggiorna. A later in-flight
 * response must not overwrite a newer selection.
 */
import assert from 'node:assert/strict';
import {createRequire} from 'node:module';

// v0.4.4.1 — portable set-up. Nothing here is tied to one machine:
//   Playwright   resolved from web/node_modules (npm i --no-save playwright-core in web/), or from SWISSFM_PLAYWRIGHT=<path to its index.mjs>
//   browser      SWISSFM_CHROME=<chrome or edge executable>; unset = the browser Playwright installed itself
//   server       SWISSFM_BASE (default http://127.0.0.1:8765), already running on a database with AT LEAST TWO portfolios
//   credentials  SWISSFM_TEST_USER / SWISSFM_TEST_PASSWORD: a user who can open both portfolios
// Missing prerequisites end the script with "SKIPPED" and exit code 0; with SWISSFM_REQUIRE_BROWSER=1 they are a failure (exit 1).
function skip(reason){
  const strict=process.env.SWISSFM_REQUIRE_BROWSER==='1';
  console.log(`${strict?'FAILED':'SKIPPED'} test_map_cold_overview_v041: ${reason}`);
  process.exit(strict?1:0);
}
async function loadChromium(){
  const explicit=process.env.SWISSFM_PLAYWRIGHT;
  if(explicit){try{return (await import(explicit)).chromium;}catch(e){skip(`SWISSFM_PLAYWRIGHT non caricabile (${e.code??e.message})`);}}
  const fromWeb=createRequire(new URL('../web/package.json',import.meta.url));
  for(const name of ['playwright','playwright-core']){
    try{const mod=fromWeb(name);if(mod?.chromium)return mod.chromium;}catch{/* try the next name */}
  }
  skip('Playwright non installato: in web/ eseguire  npm i --no-save playwright-core');
}
const chromium=await loadChromium();
const CHROME=process.env.SWISSFM_CHROME||undefined;
const BASE=process.env.SWISSFM_BASE||'http://127.0.0.1:8765';
if(!process.env.SWISSFM_TEST_USER||!process.env.SWISSFM_TEST_PASSWORD)skip('impostare SWISSFM_TEST_USER e SWISSFM_TEST_PASSWORD');
// The portfolio the test returns to; any other portfolio is the "other" one. SWISSFM_TEST_PORTFOLIO = part of its name (default: Ticino).
const MAIN=new RegExp((process.env.SWISSFM_TEST_PORTFOLIO||'Ticino').replace(/[.*+?^${}()|[\]\\]/g,'\\$&'),'i');
const creds={reviewer:{username:process.env.SWISSFM_TEST_USER,password:process.env.SWISSFM_TEST_PASSWORD}};
try{const health=await fetch(BASE+'/api/health');if(!health.ok)skip(`il programma su ${BASE} risponde ${health.status}`);}
catch{skip(`nessun programma in ascolto su ${BASE}`);}
const args=['--headless=new','--use-gl=swiftshader','--use-angle=swiftshader','--enable-unsafe-swiftshader','--ignore-gpu-blocklist','--no-sandbox'];
const COLD_TIMEOUT_MS=15000;
const REPEATS=5;

function collect(page,bag){
  page.on('console',x=>{const t=x.type();if(t==='error'||t==='warning')bag.push(`${t}: ${x.text().slice(0,220)}`);});
  page.on('pageerror',e=>bag.push('PE '+e.message.slice(0,220)));
}

async function newPage(browser,viewport={width:1280,height:800}){
  const ctx=await browser.newContext({viewport,locale:'it-CH',timezoneId:'Europe/Zurich',colorScheme:'light'});
  await ctx.addInitScript(()=>{try{localStorage.clear();sessionStorage.clear();}catch{}});
  const page=await ctx.newPage();
  const logs=[];collect(page,logs);
  return {ctx,page,logs};
}

async function login(page){
  const u=creds.reviewer;
  await page.locator('#sh-login-open').click();
  await page.locator('#username').waitFor({state:'visible',timeout:10000});
  await page.locator('#username').fill(u.username);
  await page.locator('#password').fill(u.password);
  await page.locator('#login-form button').first().click();
  await page.waitForFunction(()=>{
    const n=document.getElementById('whoami');
    return n&&!n.hidden&&(n.innerText||'').includes('(');
  },{timeout:15000});
  await page.waitForFunction(()=>{
    const sel=document.getElementById('portfolio');
    return sel&&[...sel.options].some(o=>o.value);
  },{timeout:10000});
}

async function portfolioOptions(page){
  return page.evaluate(()=>[...document.getElementById('portfolio').options].map(o=>({value:o.value,text:(o.textContent||'').trim()})).filter(o=>o.value));
}

async function selectByValue(page,value){
  // Do not click Aggiorna: the change handler must load the overview itself.
  await page.selectOption('#portfolio',value);
}

async function paneState(page){
  return page.evaluate(()=>{
    const numbers=document.getElementById('numbers');
    const legend=document.getElementById('fm-legend');
    const sel=document.getElementById('portfolio');
    const opt=sel?sel.options[sel.selectedIndex]:null;
    const first=document.querySelector('#building-list .item strong');
    return {
      numbers:(numbers?.innerText||'').replace(/\s+/g,' ').trim(),
      loading:/Caricamento/.test(numbers?.innerText||''),
      hasEdifici:/Edifici/.test(numbers?.innerText||''),
      hasRetry:[...document.querySelectorAll('#numbers button')].some(b=>/Riprova/.test(b.textContent||'')),
      legendVisible:!!legend&&!legend.hidden,
      legendText:(legend?.innerText||'').replace(/\s+/g,' ').trim(),
      selectedValue:sel?sel.value:'',
      selectedText:opt?(opt.textContent||'').trim():'',
      firstBuilding:(first?.textContent||'').trim(),
      refreshDisabled:document.getElementById('refresh')?false:false
    };
  });
}

async function waitOverviewAndLegend(page,expectValue,label){
  const started=Date.now();
  try{
    await page.waitForFunction(({expectValue})=>{
      const numbers=document.getElementById('numbers');
      const legend=document.getElementById('fm-legend');
      const sel=document.getElementById('portfolio');
      const text=numbers?.innerText||'';
      if(sel&&expectValue&&sel.value!==expectValue)return false;
      if(/Caricamento/.test(text))return false;
      if(!/Edifici/.test(text))return false;
      return !!legend&&!legend.hidden;
    },{expectValue},{timeout:COLD_TIMEOUT_MS});
  }catch(e){
    const st=await paneState(page);
    throw new Error(`${label}: overview/legend did not appear within ${COLD_TIMEOUT_MS}ms without Aggiorna. state=${JSON.stringify(st)}`);
  }
  const st=await paneState(page);
  const elapsed=Date.now()-started;
  assert.equal(st.loading,false,`${label}: still Caricamento… ${st.numbers}`);
  assert.equal(st.hasEdifici,true,`${label}: missing Edifici in ${st.numbers}`);
  assert.equal(st.legendVisible,true,`${label}: legend hidden (${st.legendText})`);
  if(expectValue)assert.equal(st.selectedValue,expectValue,`${label}: selected portfolio`);
  return {st,elapsed};
}

const browser=await chromium.launch({...(CHROME?{executablePath:CHROME}:{}),headless:true,args});
const timings=[];
let ticino=null;
let other=null;
let ticinoSignature=null;
try{
  for(let i=1;i<=REPEATS;i++){
    const {ctx,page,logs}=await newPage(browser);
    try{
      await page.goto(BASE+'/',{waitUntil:'domcontentloaded',timeout:30000});
      await login(page);
      const opts=await portfolioOptions(page);
      assert.ok(opts.length>=2,`reviewer should have two portfolios, got ${JSON.stringify(opts)}`);
      ticino=opts.find(o=>MAIN.test(o.text));
      other=opts.find(o=>ticino&&o.value!==ticino.value);
      assert.ok(ticino,`Ticino not in ${JSON.stringify(opts)}`);
      const before=await paneState(page);
      assert.equal(before.hasEdifici,false,`run ${i}: overview must not be pre-loaded on a cold map`);
      await selectByValue(page,ticino.value);
      const {st,elapsed}=await waitOverviewAndLegend(page,ticino.value,`cold run ${i}`);
      timings.push(elapsed);
      ticinoSignature={numbers:st.numbers,firstBuilding:st.firstBuilding};
      const refreshClicks=await page.evaluate(()=>window.__swissfmRefreshClicks||0);
      assert.equal(refreshClicks,0,`run ${i}: Aggiorna must not be used`);
      if(logs.some(l=>l.startsWith('PE ')))console.warn(`run ${i} page errors`,logs.filter(l=>l.startsWith('PE ')));
    }finally{
      await ctx.close();
    }
  }

  // Fast double change: other then immediately Ticino — final pane must be Ticino.
  {
    const {ctx,page}=await newPage(browser);
    try{
      await page.goto(BASE+'/',{waitUntil:'domcontentloaded',timeout:30000});
      await login(page);
      const opts=await portfolioOptions(page);
      ticino=opts.find(o=>MAIN.test(o.text));
      other=opts.find(o=>ticino&&o.value!==ticino.value);
      assert.ok(ticino&&other,'need Ticino and a second portfolio for the double-change');
      await selectByValue(page,other.value);
      await selectByValue(page,ticino.value);
      const {st,elapsed}=await waitOverviewAndLegend(page,ticino.value,'fast double-change other→Ticino');
      timings.push(elapsed);
      assert.equal(st.selectedText,ticino.text,'double-change must finish on Ticino');
      if(ticinoSignature){
        assert.equal(st.numbers,ticinoSignature.numbers,`stale other-portfolio overview overwrote Ticino: ${st.numbers}`);
        assert.equal(st.firstBuilding,ticinoSignature.firstBuilding,'building list must match Ticino, not the other portfolio');
      }
    }finally{
      await ctx.close();
    }
  }

  // Fast double change the other way: Ticino then immediately the other — last selection wins.
  {
    const {ctx,page}=await newPage(browser);
    try{
      await page.goto(BASE+'/',{waitUntil:'domcontentloaded',timeout:30000});
      await login(page);
      await selectByValue(page,ticino.value);
      await selectByValue(page,other.value);
      const {st}=await waitOverviewAndLegend(page,other.value,'fast double-change Ticino→other');
      assert.equal(st.selectedValue,other.value);
      if(ticinoSignature){
        assert.notEqual(st.numbers,ticinoSignature.numbers,'Ticino overview must not overwrite the later selection');
      }
    }finally{
      await ctx.close();
    }
  }

  // Phone width must stay 390 after the same cold portfolio change.
  {
    const {ctx,page}=await newPage(browser,{width:390,height:844});
    try{
      await page.goto(BASE+'/',{waitUntil:'domcontentloaded',timeout:30000});
      await login(page);
      await selectByValue(page,ticino.value);
      await waitOverviewAndLegend(page,ticino.value,'phone cold change');
      const box=await page.evaluate(()=>({innerWidth:window.innerWidth,clientWidth:document.documentElement.clientWidth,scrollWidth:document.documentElement.scrollWidth}));
      assert.equal(box.scrollWidth,390,`phone scrollWidth ${box.scrollWidth} (inner ${box.innerWidth}, client ${box.clientWidth})`);
    }finally{
      await ctx.close();
    }
  }
}finally{
  await browser.close();
}

console.log(`PASS map-cold-overview: ${REPEATS} cold changes + 2 fast double-changes + phone 390; timings_ms=${JSON.stringify(timings)}`);
