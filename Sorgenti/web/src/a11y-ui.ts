/** v0.4.28 · Text twin of a chart: a table with the same values, read by screen readers (the SVG itself is one picture for them).
 *  Rows come from a11y-model.ts, amounts already written with ui-format.ts. */
export function chartTable(caption:string,head:readonly string[],rows:ReadonlyArray<readonly string[]>):HTMLElement{
  // the wrapper clips the table: a table inside a 1 px box still lays out at full width and would widen the page on a phone
  const box=document.createElement('div');box.className='mt-sr';
  const t=document.createElement('table');t.className='mt-chart-table';
  t.createCaption().textContent=caption;
  const tr=t.createTHead().insertRow();
  for(const h of head){const th=document.createElement('th');th.scope='col';th.textContent=h;tr.append(th);}
  const body=t.createTBody();
  for(const r of rows){const row=body.insertRow();r.forEach((c,i)=>{const cell=i===0?document.createElement('th'):document.createElement('td');
    if(i===0)(cell as HTMLTableCellElement).scope='row';cell.textContent=c;row.append(cell);});}
  box.append(t);return box;
}
/** A chart that scrolls sideways on a narrow screen is a named region the keyboard can reach. */
export function nameScroller(host:HTMLElement,label:string){host.tabIndex=0;host.setAttribute('role','region');host.setAttribute('aria-label',label);}
