// v0.4.41 (design 23.4) - «Raggruppa per zona» for the views «Adesso» and «Grafici». The zone of a sensor is a free text of the configuration; the page only GROUPS and COUNTS:
// which of the three groups a sensor belongs to (aggiornato / in ritardo / fermo) is decided by the program («freschezza v1», field freschezza.gruppo). No analysis by zone.
// The state of the switch is ONE for the two views and is remembered in this browser (localStorage); off at the start; the switch is shown only if a sensor has a zone.
'use strict';
(function () {
  var C = window.PaginaComune, el = C.el, num = C.num;
  var CHIAVE = 'raccoglitore.raggruppa-per-zona', SENZA = 'Senza zona';
  var acceso = false;
  try { acceso = window.localStorage.getItem(CHIAVE) === '1'; } catch (e) { /* no storage: the switch works until the page is closed */ }

  function conZone(list) { return (list || []).some(function (s) { return !!s.zona; }); }
  function attivo(list) { return acceso && conZone(list); }
  // the groups: the zones in alphabetical order, «Senza zona» last; inside a group the order of the configuration.
  // v0.4.41 (design 23.10, point 5) · grouped with a Map: a zone called «__proto__», «constructor» or «toString» is just a name. The group of the sensors WITHOUT a zone has the key null,
  // which no text can have, and the program refuses a zone written «Senza zona» (so the two headings can never be the same).
  function gruppi(list, zonaDi) {
    var by = new Map(), nulla = null;
    list.forEach(function (x) {
      var z = zonaDi(x) || null;
      if (!by.has(z)) by.set(z, []);
      by.get(z).push(x);
    });
    var names = Array.from(by.keys()).filter(function (z) { return z !== null; });
    names.sort(function (a, b) { var c = a.localeCompare(b, 'it'); return c !== 0 ? c : (a < b ? -1 : a > b ? 1 : 0); });
    if (by.has(nulla)) names.push(nulla);
    return names.map(function (z) { return { zona: z, nome: z === null ? SENZA : z, voci: by.get(z) }; });
  }
  function parola(n, uno, molti) { return num(n, 0) + ' ' + (n === 1 ? uno : molti); }
  // «3 sensori: 2 aggiornati, 1 in ritardo, 0 fermi» (the three counts are always written: a zero is information too)
  function riepilogo(sensori) {
    var n = { aggiornato: 0, in_ritardo: 0, fermo: 0 };
    sensori.forEach(function (s) { var g = s.freschezza && s.freschezza.gruppo; if (g === 'aggiornato' || g === 'in_ritardo' || g === 'fermo') n[g]++; });
    return parola(sensori.length, 'sensore', 'sensori') + ': ' + parola(n.aggiornato, 'aggiornato', 'aggiornati') + ', ' + num(n.in_ritardo, 0) + ' in ritardo, ' + parola(n.fermo, 'fermo', 'fermi');
  }

  // «Adesso»: one header row for each zone, then the rows of its sensors
  function tabella(body, righe, colonne) {
    gruppi(righe, function (x) { return x.sensore.zona; }).forEach(function (g) {
      var tr = el('tr', { 'class': 'zona-riga' });
      var th = el('th', { colspan: String(colonne), scope: 'colgroup', 'class': 'zona-titolo', 'data-zona': g.nome });
      th.appendChild(el('span', { 'class': 'zona-nome' }, g.nome));
      th.appendChild(el('span', { 'class': 'zona-riepilogo' }, riepilogo(g.voci.map(function (x) { return x.sensore; }))));
      tr.appendChild(th); body.appendChild(tr);
      g.voci.forEach(function (x) { body.appendChild(x.riga); });
    });
  }
  // «Grafici»: a title across the grid for each zone, then its tiles (the name of a tile becomes a heading one level below the title of the zone)
  function griglia(box, tessere, costruisci) {
    gruppi(tessere, function (t) { return t.zona; }).forEach(function (g) {
      var testa = el('div', { 'class': 'zona-testata', 'data-zona': g.nome });
      testa.appendChild(el('h3', { 'class': 'zona-nome' }, g.nome));
      testa.appendChild(el('p', { 'class': 'zona-riepilogo' }, riepilogo(g.voci)));
      box.appendChild(testa);
      g.voci.forEach(function (t) {
        var art = costruisci(t), h = art.querySelector('.tessera-nome');
        if (h) h.setAttribute('aria-level', '4');
        box.appendChild(art);
      });
    });
  }
  // after an update of the tiles: the summaries follow the freshness (written again only when the text changes)
  function riepiloghi(box, tessere) {
    if (!attivo(tessere)) return;
    // v0.4.41 (design 23.10, point 5) · by position, never by the text of the name (two titles with the same text would overwrite each other's summary)
    var teste = box.querySelectorAll('.zona-testata'), gr = gruppi(tessere, function (t) { return t.zona; });
    if (teste.length !== gr.length) return;
    gr.forEach(function (g, k) {
      var p = teste[k].querySelector('.zona-riepilogo'), text = riepilogo(g.voci);
      if (p && p.textContent !== text) p.textContent = text;
    });
  }
  // the switch of a view: shown only if a sensor has a zone; both switches always say the same
  function comando(vista, list) {
    var p = document.getElementById('zona-comando-' + vista), i = document.getElementById('raggruppa-' + vista);
    if (!p || !i) return;
    var serve = conZone(list);
    if (p.hidden === serve) p.hidden = !serve;
    if (i.checked !== acceso) i.checked = acceso;
  }
  function imposta(valore) {
    acceso = !!valore;
    try { window.localStorage.setItem(CHIAVE, acceso ? '1' : '0'); } catch (e) { /* not remembered, still applied */ }
    ['letture', 'grafici'].forEach(function (v) { var i = document.getElementById('raggruppa-' + v); if (i && i.checked !== acceso) i.checked = acceso; });
    C.annuncia(acceso ? 'Sensori raggruppati per zona.' : 'Sensori non più raggruppati per zona.');
    if (C.ridisegnaTabella) C.ridisegnaTabella();
    if (C.grafici && C.grafici.ridisponi) C.grafici.ridisponi();
  }
  ['letture', 'grafici'].forEach(function (v) {
    var i = document.getElementById('raggruppa-' + v);
    if (i) { i.checked = acceso; i.addEventListener('change', function () { imposta(i.checked); }); }
  });
  C.zone = { attivo: attivo, tabella: tabella, griglia: griglia, riepiloghi: riepiloghi, comando: comando, riepilogo: riepilogo, acceso: function () { return acceso; } };
  // the first answer of the program may have arrived before this file: the table is drawn again with the switch
  if (C.ridisegnaTabella) C.ridisegnaTabella();
})();
