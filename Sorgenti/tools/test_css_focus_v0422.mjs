// v0.4.22 · the focus ring is a colour (--focus-ring in style.css), so `outline:var(--focus-ring...)` without width and style draws nothing.
import {readdirSync,readFileSync} from 'node:fs';
import {join,dirname} from 'node:path';
import {fileURLToPath} from 'node:url';
const dir=join(dirname(fileURLToPath(import.meta.url)),'..','web','src');
const bad=[];let files=0;
for(const f of readdirSync(dir).filter(n=>n.endsWith('.css'))){
  files++;
  const text=readFileSync(join(dir,f),'utf8');
  const re=/outline\s*:\s*([^;}]*)/g;let m;
  while((m=re.exec(text))){
    const v=m[1];
    if(!v.includes('var(--focus-ring'))continue;
    // width and style must come before the colour: «3px solid var(--focus-ring)»
    if(!/^\s*\d+(\.\d+)?px\s+(solid|dashed|dotted|double|auto)\s+var\(--focus-ring\s*(,[^()]*)?\)\s*$/.test(v))
      bad.push(`${f}: outline:${v.trim()}`);
  }
}
if(files===0){console.error('nessun file .css letto');process.exit(1);}
if(bad.length){console.error('outline senza larghezza e stile:\n'+bad.join('\n'));process.exit(1);}
console.log(`ok: ${files} file .css`);
