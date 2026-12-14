// v0.4.40 (design 22.1, 22.2) - the view «Grafici»: one small chart («tessera») for every sensor, all on the same time axis, updated every few seconds without reloading the page.
// The program decides everything that is a rule (what a tile is made of, the reduction, the steps of a counter, the curve of the model, the freshness, the sentences); here the
// tiles are drawn. Repeated short requests (no stream): only while this view is open and the tab is visible; only the tiles that changed are drawn again. One tap or Enter on the
// name of a tile enlarges it under the grid: the point under the pointer or the arrow keys, minimum / mean / maximum, coverage, difference from the model, a table of the points.
// One announced zone for the whole view, used only when the STATE of a sensor changes. No animation at all (prefers-reduced-motion has nothing to switch off).
'use strict';
(function () {
  var C = window.PaginaComune, el = C.el, svg = C.svg, num = C.num, two = C.two;
  var PERIODI = { '15m': '15 minuti', '1h': '1 ora', '6h': '6 ore', '24h': '24 ore', '7g': '7 giorni' };
  var NEL = { '15m': 'negli ultimi 15 minuti', '1h': 'nell\'ultima ora', '6h': 'nelle ultime 6 ore', '24h': 'nelle ultime 24 ore', '7g': 'negli ultimi 7 giorni' };
  var QUALITA = ['valida', 'da verificare'];
  var ETICHETTA_MODELLO = 'Previsto dal modello (anno tipo)';
  var MSG_FERMO = 'Aggiornamento fermo: i grafici non cambiano finché non si preme «Riprendi l\'aggiornamento».';
  var griglia = document.getElementById('grafici-griglia'), statoP = document.getElementById('grafici-stato'), aggiornatoP = document.getElementById('grafici-aggiornato');
  var erroreP = document.getElementById('grafici-errore'), fermaB = document.getElementById('grafici-ferma'), annuncioP = document.getElementById('grafici-annuncio');
  var pannello = document.getElementById('grafici-dettaglio');
  var periodo = '1h', aperta = false, fermo = false, timer = null, inCorso = false, biglietto = 0;
  var tessere = [], perCodice = {}, cursore = null, da = 0, a = 0, ogni = 5, ultimoCompleto = 0, inErrore = false;
  var dett = null;   // the enlarged tile: { codice, dati (answer of the program), tile, scelto (index of the point read), punti (the points that can be read) }

  function ora(sec, conGiorno) {
    var d = new Date(sec * 1000), h = two(d.getHours()) + ':' + two(d.getMinutes());
    return conGiorno ? two(d.getDate()) + '.' + two(d.getMonth() + 1) + ' ' + h : h;
  }
  function oraSecondi(sec) { var d = new Date(sec * 1000); return two(d.getHours()) + ':' + two(d.getMinutes()) + ':' + two(d.getSeconds()); }
  function istante(sec) { var d = new Date(sec * 1000); return two(d.getDate()) + '.' + two(d.getMonth() + 1) + ' ' + oraSecondi(sec); }
  function unitaDisegno(t) { return t.unita_disegno || t.unita; }
  function valore(milli, unita) { return C.value(milli / 1000, unita); }
  function nomeCorto(t) { return C.nomeCorto ? C.nomeCorto(t) : t.nome; }
  function guardata() { return aperta && !document.hidden; }

  // ---------------- what a tile says in words (the text alternative of its drawing) ----------------
  function testo(t) {
    var c = t.conteggi || { valide: 0, da_verificare: 0, rifiutate: 0 }, parts = [];
    var v = t.ultima ? C.value(t.ultima.valore, t.unita) + (t.ultima.qualita === 'VALID' ? '' : t.ultima.qualita === 'SUSPECT' ? ' (da verificare)' : ' (rifiutata)') : 'nessuna lettura';
    parts.push(t.nome + ': ' + v + ', ' + (t.freschezza ? t.freschezza.parola : '—') + '.');
    parts.push(num(c.valide, 0) + (c.valide === 1 ? ' lettura valida ' : ' letture valide ') + NEL[periodo]
      + (c.da_verificare > 0 ? ', ' + num(c.da_verificare, 0) + ' da verificare (triangoli)' : '')
      + (c.rifiutate > 0 ? ', ' + num(c.rifiutate, 0) + (c.rifiutate === 1 ? ' rifiutata non disegnata' : ' rifiutate non disegnate') : '') + '.');
    if (t.disegno === 'gradini') {
      var n = t.non_disegnati || {}, fuori = (n.su_un_buco || 0) + (n.cali || 0) + (n.fuori_limite || 0) + (n.dopo_un_calo || 0);
      parts.push('Contatore: il disegno è il consumo all\'ora (' + unitaDisegno(t) + ') fra una lettura e la seguente, ' + num(t.gradini.length, 0) + (t.gradini.length === 1 ? ' gradino' : ' gradini') + '.'
        + (fuori > 0 ? ' ' + num(fuori, 0) + (fuori === 1 ? ' aumento non è disegnato' : ' aumenti non sono disegnati') + ' (su un buco, calo o fuori limite): lì il disegno ha un vuoto.' : ''));
    }
    if (t.soglie && t.soglie.length) parts.push((t.soglie.length === 1 ? 'Soglia: ' : 'Soglie: ') + t.soglie.map(function (s) { return s.nome + ' (' + C.value(s.valore, t.unita) + ')'; }).join(', ') + '.');
    if (t.modello && t.modello.disegnata) parts.push('Linea a tratti corti: «' + ETICHETTA_MODELLO + '», ' + t.modello.modello.nome + ' (famiglia raffronto).');
    return parts.join(' ');
  }

  // ---------------- the drawing ----------------
  // the points that can be read one by one (crosshair, table): for a line its points, for a counter the end of each step
  function leggibili(t) {
    if (t.disegno === 'gradini') return t.gradini.filter(function (g) { return g[1] > da; }).map(function (g) { return { t: g[1], t0: g[0], v: g[2] / 1000, q: 0 }; });
    return t.punti.filter(function (p) { return p[0] >= da; }).map(function (p) { return { t: p[0], v: p[1] / 1000, q: p[2] }; });
  }
  function previstoAl(t, sec) {
    if (!t.modello || !t.modello.disegnata) return null;
    var c = t.modello.curva;
    for (var i = 0; i < c.length; i++) if (sec >= c[i][0] && sec < c[i][0] + 3600) return c[i][1] === null ? null : c[i][1] / 1000;
    return null;
  }
  function disegna(box, t, grande, scelto) {
    box.textContent = '';
    var pts = leggibili(t), W = Math.round(Math.max(260, Math.min(grande ? 960 : 520, box.clientWidth || 320))), H = grande ? Math.round(Math.max(220, Math.min(340, W * 0.45))) : 150;
    var L = 52, R = 10, T = 12, B = 24, k, i;
    var ys = pts.map(function (p) { return p.v; });
    (t.soglie || []).forEach(function (s) { ys.push(s.valore_milli / 1000); });
    var curva = t.modello && t.modello.disegnata ? t.modello.curva.filter(function (c) { return c[1] !== null && c[0] + 3600 > da && c[0] < a; }) : [];
    curva.forEach(function (c) { ys.push(c[1] / 1000); });
    if (pts.length === 0 && curva.length === 0) { box.appendChild(el('p', { 'class': 'piccolo tessera-vuota' }, 'Nessuna lettura da disegnare ' + NEL[periodo] + '.')); return null; }
    var y0 = Math.min.apply(null, ys), y1 = Math.max.apply(null, ys);
    if (y1 === y0) { y0 -= 1; y1 += 1; }
    var pad = (y1 - y0) * 0.1; y0 -= pad; y1 += pad;
    function X(s) { return L + (Math.max(da, Math.min(a, s)) - da) / (a - da) * (W - L - R); }
    function Y(v) { return T + (1 - (v - y0) / (y1 - y0)) * (H - T - B); }
    var s = svg('svg', { 'class': 'grafico tessera-svg', viewBox: '0 0 ' + W + ' ' + H, width: W, height: H, role: 'img', 'aria-label': testo(t) });
    var righe = grande ? 4 : 2;
    for (i = 0; i <= righe; i++) {
      var v = y0 + (y1 - y0) * i / righe, y = Y(v);
      s.appendChild(svg('line', { 'class': 'griglia', x1: L, x2: W - R, y1: y, y2: y }));
      var tx = svg('text', { x: L - 6, y: y + 4, 'text-anchor': 'end' }); tx.textContent = num(v, Math.abs(y1 - y0) < 10 ? 1 : 0); s.appendChild(tx);
    }
    // thresholds: long dashes, with the name written (shape and word, not colour alone)
    (t.soglie || []).forEach(function (g) {
      var yy = Y(g.valore_milli / 1000);
      s.appendChild(svg('line', { 'class': 'soglia', x1: L, x2: W - R, y1: yy, y2: yy, 'stroke-dasharray': '12 5' }));
      var n = svg('text', { 'class': 'soglia-nome', x: W - R - 2, y: yy - 4, 'text-anchor': 'end' }); n.textContent = g.nome; s.appendChild(n);
    });
    // the curve of the model: hourly steps, short dashes; nothing where the model has no value
    if (curva.length) {
      var dm = '', prima = null;
      curva.forEach(function (c) {
        var xa = X(c[0]), xb = X(c[0] + 3600), yy = Y(c[1] / 1000);
        dm += (prima !== null && prima === c[0] ? 'L' : 'M') + xa.toFixed(1) + ' ' + yy.toFixed(1) + 'H' + xb.toFixed(1);
        prima = c[0] + 3600;
      });
      s.appendChild(svg('path', { 'class': 'modello', d: dm, 'stroke-dasharray': '3 4' }));
    }
    if (t.disegno === 'gradini') {
      var dg = '', fine = null;
      t.gradini.forEach(function (g) {
        if (g[1] <= da) return;
        var yy = Y(g[2] / 1000);
        dg += (fine !== null && fine === g[0] ? 'L' : 'M') + X(g[0]).toFixed(1) + ' ' + yy.toFixed(1) + 'H' + X(g[1]).toFixed(1);
        fine = g[1];
      });
      if (dg) s.appendChild(svg('path', { 'class': 'serie gradini', d: dg }));
    } else {
      var raw = t.punti.filter(function (p) { return p[0] >= da; });
      var d = raw.map(function (p, j) { return (j === 0 || p[3] === 1 ? 'M' : 'L') + X(p[0]).toFixed(1) + ' ' + Y(p[1] / 1000).toFixed(1); }).join(' ');
      if (raw.length > 1) s.appendChild(svg('path', { 'class': 'serie', d: d }));
      raw.forEach(function (p, j) {
        var solo = (j === 0 || p[3] === 1) && (j === raw.length - 1 || raw[j + 1][3] === 1);
        var cx = X(p[0]), cy = Y(p[1] / 1000);
        if (p[2] === 1) s.appendChild(svg('polygon', { 'class': 'dubbio', points: cx + ',' + (cy - 6) + ' ' + (cx + 6) + ',' + (cy + 5) + ' ' + (cx - 6) + ',' + (cy + 5) }));
        else if (solo || raw.length <= 80) s.appendChild(svg('circle', { 'class': 'punto', cx: cx, cy: cy, r: solo ? 3 : 2 }));
      });
    }
    var lungo = a - da > 86400;
    var ta = svg('text', { x: L, y: H - 6 }); ta.textContent = ora(da, lungo); s.appendChild(ta);
    var tb = svg('text', { x: W - R, y: H - 6, 'text-anchor': 'end' }); tb.textContent = ora(a, lungo); s.appendChild(tb);
    // the point that is read (enlarged tile): a vertical line, a ring and a box with the words
    if (grande && scelto !== null && scelto !== undefined && pts[scelto]) {
      var p = pts[scelto], px = X(p.t), py = Y(p.v), parole = descrivi(t, p);
      s.appendChild(svg('line', { 'class': 'mirino', x1: px, x2: px, y1: T, y2: H - B }));
      s.appendChild(svg('circle', { 'class': 'mirino-punto', cx: px, cy: py, r: 6 }));
      var largo = Math.min(W - L - R, parole.length * 7 + 16), bx = Math.max(L, Math.min(W - R - largo, px - largo / 2)), by = py > T + 40 ? py - 34 : py + 12;
      s.appendChild(svg('rect', { 'class': 'mirino-riquadro', x: bx, y: by, width: largo, height: 22, rx: 4 }));
      var tt = svg('text', { 'class': 'mirino-testo', x: bx + 8, y: by + 15 }); tt.textContent = parole; s.appendChild(tt);
    }
    box.appendChild(s);
    return { X: X, L: L, R: R, W: W, pts: pts };
  }
  function descrivi(t, p) {
    var u = unitaDisegno(t), base = t.disegno === 'gradini'
      ? 'dalle ' + oraSecondi(p.t0) + ' alle ' + oraSecondi(p.t) + ' · ' + C.value(p.v, u)
      : oraSecondi(p.t) + ' · ' + C.value(p.v, u) + ' · ' + QUALITA[p.q];
    var m = previstoAl(t, t.disegno === 'gradini' ? p.t0 : p.t);
    return base + (m === null ? '' : ' · previsto ' + C.value(m, u));
  }

  // ---------------- one tile of the grid ----------------
  function legenda(t) {
    var p = el('p', { 'class': 'tessera-legenda' });
    function campione(cls, dash, parola) {
      var s = svg('svg', { width: 34, height: 12, viewBox: '0 0 34 12', 'aria-hidden': 'true', focusable: 'false' });
      var a1 = { 'class': cls, x1: 1, x2: 33, y1: 6, y2: 6 }; if (dash) a1['stroke-dasharray'] = dash;
      s.appendChild(svg('line', a1));
      var sp = el('span', { 'class': 'voce' }); sp.appendChild(s); sp.appendChild(el('span', null, parola)); p.appendChild(sp);
    }
    campione('serie', null, t.disegno === 'gradini' ? 'Misurato (consumo all\'ora)' : 'Misurato');
    campione('modello', '3 4', ETICHETTA_MODELLO);
    p.appendChild(el('span', { 'class': 'famiglia fam-raffronto' }, 'Famiglia: raffronto'));
    return p;
  }
  function riempiTestata(t, r) {
    var v = t.ultima ? C.value(t.ultima.valore, t.unita) : '—';
    if (r.valore.textContent !== v) r.valore.textContent = v;
    var q = t.ultima && t.ultima.qualita !== 'VALID' ? (t.ultima.qualita === 'SUSPECT' ? 'ultima lettura da verificare' : 'ultima lettura rifiutata') : '';
    if (r.qualita.textContent !== q) r.qualita.textContent = q;
    r.qualita.hidden = !q;
    var st = t.freschezza ? t.freschezza.stato : '';
    if (r.stato.getAttribute('data-freschezza') !== st) {
      r.stato.textContent = ''; r.stato.setAttribute('data-freschezza', st);
      if (t.freschezza && C.freschezza) r.stato.appendChild(C.freschezza(t.freschezza)); else if (t.freschezza) r.stato.textContent = t.freschezza.parola;
    }
  }
  function costruisci(t) {
    var art = el('article', { 'class': 'tessera' + (t.finto ? ' tessera-finta' : ''), 'data-codice': t.codice });
    var h = el('h3', { 'class': 'tessera-nome' });
    var b = el('button', { type: 'button', 'class': 'tessera-apri', 'aria-expanded': 'false', 'aria-controls': 'grafici-dettaglio', 'aria-label': 'Ingrandisci il grafico di ' + t.nome }, nomeCorto(t));
    b.addEventListener('click', function () { ingrandisci(t.codice, b); });
    h.appendChild(b);
    if (t.finto) h.appendChild(el('span', { 'class': 'tag-finto' }, 'finto'));
    art.appendChild(h);
    var r = { art: art, apri: b };
    var riga = el('p', { 'class': 'tessera-riga' });
    r.valore = el('span', { 'class': 'tessera-valore' }); r.stato = el('span', { 'class': 'tessera-stato' });
    riga.appendChild(r.valore); riga.appendChild(r.stato); art.appendChild(riga);
    r.qualita = el('p', { 'class': 'piccolo tessera-qualita' }); r.qualita.hidden = true; art.appendChild(r.qualita);
    r.box = el('div', { 'class': 'tessera-disegno' }); art.appendChild(r.box);
    r.box.addEventListener('click', function () { ingrandisci(t.codice, b); });   // a tap anywhere on the drawing does the same as the name (the keyboard uses the name)
    if (t.modello && t.modello.disegnata) art.appendChild(legenda(t));
    else if (t.modello && t.modello.nota) art.appendChild(el('p', { 'class': 'piccolo tessera-nota' }, t.modello.nota));
    r.testo = el('p', { 'class': 'piccolo tessera-testo' }); art.appendChild(r.testo);
    r.ridotto = el('p', { 'class': 'piccolo tessera-ridotto' }); r.ridotto.hidden = true; art.appendChild(r.ridotto);
    t.ref = r;
    return art;
  }
  function ridisegna(t) {
    var r = t.ref; if (!r) return;
    riempiTestata(t, r);
    disegna(r.box, t, false, null);
    var parole = testo(t);
    if (r.testo.textContent !== parole) r.testo.textContent = parole;
    var frase = t.riduzione && t.riduzione.frase ? t.riduzione.frase : '';
    if (r.ridotto.textContent !== frase) r.ridotto.textContent = frase;
    r.ridotto.hidden = !frase;
    t.disegnataA = a;
  }

  // ---------------- what arrived after the last answer is added to a tile ----------------
  function aggiungi(t, u, contaNuovi) {
    var cambiata = false, i;
    if (JSON.stringify(t.ultima) !== JSON.stringify(u.ultima)) { t.ultima = u.ultima; cambiata = true; }
    if (!t.freschezza || t.freschezza.stato !== u.freschezza.stato) cambiata = true;
    t.freschezza = u.freschezza;
    if (u.punti_nuovi && t.punti) {
      for (i = 0; i < u.punti_nuovi.length; i++) {
        var p = u.punti_nuovi[i];
        if (t.punti.length === 0 || t.punti[t.punti.length - 1][0] < p[0]) { t.punti.push(p); cambiata = true; }
      }
    }
    if (u.gradini_nuovi && t.gradini) {
      for (i = 0; i < u.gradini_nuovi.length; i++) {
        var g = u.gradini_nuovi[i];
        if (t.gradini.length === 0 || t.gradini[t.gradini.length - 1][1] < g[1]) { t.gradini.push(g); cambiata = true; }
      }
    }
    if (contaNuovi && u.conteggi_nuovi && t.conteggi) {
      t.conteggi = { valide: t.conteggi.valide + u.conteggi_nuovi.valide, da_verificare: t.conteggi.da_verificare + u.conteggi_nuovi.da_verificare, rifiutate: t.conteggi.rifiutate + u.conteggi_nuovi.rifiutate };
    }
    return cambiata;
  }
  // what left the window is dropped (the first point left starts a stretch: the line is not drawn from outside the window)
  function taglia(t) {
    if (t.punti) {
      var k = 0; while (k < t.punti.length && t.punti[k][0] < da) k++;
      if (k > 0) { t.punti.splice(0, k); if (t.punti.length) t.punti[0] = [t.punti[0][0], t.punti[0][1], t.punti[0][2], 1]; }
    }
    if (t.gradini) { var j = 0; while (j < t.gradini.length && t.gradini[j][1] <= da) j++; if (j > 0) t.gradini.splice(0, j); }
  }

  // ---------------- asking the program ----------------
  function segnaAggiornato() {
    aggiornatoP.textContent = 'Aggiornato alle ' + oraSecondi(Date.now() / 1000) + '. ' + (fermo ? MSG_FERMO : 'I grafici si aggiornano da soli ogni ' + ogni + ' secondi.');
    if (inErrore) { inErrore = false; erroreP.hidden = true; erroreP.textContent = ''; }
  }
  function segnaErrore(e) {
    if (inErrore) return;   // said once, when it begins: the last drawing stays
    inErrore = true;
    erroreP.textContent = 'Il programma non risponde dalle ' + oraSecondi(Date.now() / 1000) + ': i grafici restano quelli dell\'ultimo aggiornamento. La pagina riprova da sola.'
      + (e && e.message && e.message.indexOf('non risponde') < 0 ? ' (' + e.message + ')' : '');
    erroreP.hidden = false;
  }
  function completo(j) {
    var fuoco = document.activeElement, codiceFuoco = fuoco && fuoco.classList && fuoco.classList.contains('tessera-apri') ? fuoco.parentNode.parentNode.getAttribute('data-codice') : null;
    tessere = j.tessere; perCodice = {}; cursore = j.cursore; da = j.da_secondi; a = j.a_secondi; ogni = j.ogni_secondi || 5; ultimoCompleto = Date.now();
    tessere.forEach(function (t) { perCodice[t.codice] = t; });
    disponi();
    statoP.textContent = tessere.length === 0 ? 'Nessun sensore ancora: aprire «Primi passi» per aggiungere il primo, oppure provare con i sensori finti.'
      : num(tessere.length, 0) + (tessere.length === 1 ? ' sensore' : ' sensori') + ', ' + PERIODI[periodo] + ': dalle ' + ora(da, a - da > 86400) + ' alle ' + ora(a, a - da > 86400) + ' (lo stesso asse del tempo per tutti).';
    if (codiceFuoco && perCodice[codiceFuoco]) perCodice[codiceFuoco].ref.apri.focus();   // the tiles are made again: the focus goes back to the same name
    if (dett) { if (perCodice[dett.codice]) { perCodice[dett.codice].ref.apri.setAttribute('aria-expanded', 'true'); caricaDettaglio(); } else chiudiDettaglio(false); }
  }
  // v0.4.41 (design 23.4) · the tiles in the grid: as they come, or under the title of their zone when «Raggruppa per zona» is on (zone.js decides the groups and their summary)
  function disponi() {
    griglia.textContent = '';
    var zone = C.zone;
    if (zone && zone.attivo(tessere)) zone.griglia(griglia, tessere, costruisci);
    else tessere.forEach(function (t) { griglia.appendChild(costruisci(t)); });
    tessere.forEach(ridisegna);
    if (zone) zone.comando('grafici', tessere);
  }
  function parziale(j) {
    var prima = a, cambi = [];
    cursore = j.cursore; da = j.da_secondi; a = j.a_secondi;
    j.tessere.forEach(function (u) {
      var t = perCodice[u.codice]; if (!t) return;
      var era = t.freschezza ? t.freschezza.stato : null;
      var cambiata = aggiungi(t, u, true);
      taglia(t);
      if (era !== null && era !== t.freschezza.stato) cambi.push(t.nome + ': ' + t.freschezza.parola + '.');
      // only the tiles with something new are drawn again; a tile without news is drawn again only when the common axis moved by more than a hundredth of the period
      if (cambiata || a - (t.disegnataA || prima) > (a - da) / 100) ridisegna(t);
      if (dett && dett.codice === u.codice && dett.tile) {
        if (aggiungi(dett.tile, u, true)) { taglia(dett.tile); disegnaDettaglio(true); }
      }
    });
    if (cambi.length) annuncioP.textContent = cambi.join(' ');   // announced only when the state of a sensor changes, never at every update
    if (C.zone) C.zone.riepiloghi(griglia, tessere);   // v0.4.41 (design 23.4): the one-line summary of each zone follows the freshness of its sensors
  }
  function carica(tutto) {
    if (inCorso) return Promise.resolve();
    inCorso = true;
    var mio = ++biglietto, intero = tutto || cursore === null || Date.now() - ultimoCompleto > 300000;
    var url = '/pagina/grafici?periodo=' + encodeURIComponent(periodo) + (intero ? '' : '&dopo=' + encodeURIComponent(cursore));
    return C.get(url).then(function (j) {
      inCorso = false;
      if (mio !== biglietto || j.periodo !== periodo) return;
      if (C.sensoriFinti) C.sensoriFinti(j.sensori_di_prova);
      if (!intero && j.ricarica) return carica(true);
      if (intero) completo(j); else parziale(j);
      segnaAggiornato();
    }).catch(function (e) { inCorso = false; if (mio === biglietto) segnaErrore(e); });
  }
  function programma() {
    clearTimeout(timer); timer = null;
    if (!guardata() || fermo) return;
    timer = setTimeout(function () { timer = null; if (!guardata() || fermo) return; carica(false).then(programma); }, ogni * 1000);
  }
  function riprendi(tutto) { clearTimeout(timer); timer = null; if (!guardata()) return; if (fermo) { if (cursore === null || tutto) carica(true); return; } carica(tutto).then(programma); }

  // ---------------- the enlarged tile ----------------
  var D = {};
  ['titolo', 'chiudi', 'valore', 'stato', 'disegno', 'punto', 'legenda', 'statistiche', 'copertura', 'confronto', 'qualita', 'tabella', 'dettagli', 'ridotto', 'testo', 'nota'].forEach(function (k) { D[k] = document.getElementById('dettaglio-' + k); });
  var DB = document.getElementById('dettaglio-bilancio');   // v0.4.41 (design 23.6): for a main counter, the rest of the last whole day and the link to its balance
  function ingrandisci(codice, bottone) {
    Array.prototype.forEach.call(griglia.querySelectorAll('button.tessera-apri'), function (x) { x.setAttribute('aria-expanded', 'false'); });
    dett = { codice: codice, dati: null, tile: null, scelto: null, bottone: bottone };
    if (bottone) bottone.setAttribute('aria-expanded', 'true');
    var t = perCodice[codice];
    pannello.hidden = false;
    D.titolo.textContent = ''; D.titolo.appendChild(document.createTextNode(nomeCorto(t)));
    if (t.finto) D.titolo.appendChild(el('span', { 'class': 'tag-finto' }, 'finto'));
    D.disegno.textContent = ''; D.disegno.appendChild(el('p', { 'class': 'piccolo' }, 'Caricamento…'));
    D.punto.textContent = ''; D.statistiche.textContent = ''; D.copertura.textContent = ''; D.confronto.textContent = ''; D.tabella.textContent = ''; D.legenda.textContent = ''; D.nota.textContent = '';
    DB.textContent = '';
    D.titolo.focus();
    try { pannello.scrollIntoView({ block: 'start' }); } catch (e) { /* not important */ }
    caricaDettaglio();
  }
  function chiudiDettaglio(conFuoco) {
    var b = dett && perCodice[dett.codice] ? perCodice[dett.codice].ref.apri : null;
    dett = null; pannello.hidden = true;
    // nothing of the sensor stays in the closed panel (an invented sensor that is removed must leave no trace on the page)
    ['titolo', 'valore', 'stato', 'disegno', 'punto', 'legenda', 'statistiche', 'copertura', 'confronto', 'tabella', 'ridotto', 'testo', 'nota'].forEach(function (k) { D[k].textContent = ''; });
    D.stato.removeAttribute('data-freschezza'); DB.textContent = '';
    Array.prototype.forEach.call(griglia.querySelectorAll('button.tessera-apri'), function (x) { x.setAttribute('aria-expanded', 'false'); });
    if (conFuoco && b) b.focus();
  }
  function caricaDettaglio() {
    if (!dett) return;
    var codice = dett.codice;
    C.get('/pagina/grafici/dettaglio?periodo=' + encodeURIComponent(periodo) + '&codice=' + encodeURIComponent(codice)).then(function (j) {
      if (!dett || dett.codice !== codice || j.periodo !== periodo) return;
      var tempo = dett.scelto !== null && dett.punti && dett.punti[dett.scelto] ? dett.punti[dett.scelto].t : null;
      dett.dati = j; dett.tile = j.tessera; dett.caricatoIl = Date.now();
      if (j.a_secondi > a) { /* the detail is a little newer than the grid: the common axis stays the one of the grid until its next update */ }
      disegnaDettaglio(false, tempo);
      riempiDettaglio();
    }).catch(function (e) { if (dett && dett.codice === codice && !dett.tile) { D.disegno.textContent = ''; D.disegno.appendChild(el('p', { 'class': 'errore-analisi' }, 'Il grafico non si può caricare in questo momento: ' + e.message)); } });
  }
  function disegnaDettaglio(tieni, tempo) {
    if (!dett || !dett.tile) return;
    var t = dett.tile, vecchi = dett.punti, era = tempo !== undefined && tempo !== null ? tempo : (tieni && dett.scelto !== null && vecchi && vecchi[dett.scelto] ? vecchi[dett.scelto].t : null);
    dett.punti = leggibili(t);
    if (era !== null) {
      var trovato = -1;
      for (var i = 0; i < dett.punti.length; i++) if (dett.punti[i].t === era) { trovato = i; break; }
      dett.scelto = trovato >= 0 ? trovato : (dett.punti.length ? Math.min(dett.scelto || 0, dett.punti.length - 1) : null);
    } else if (dett.scelto !== null && dett.scelto >= dett.punti.length) dett.scelto = dett.punti.length ? dett.punti.length - 1 : null;
    dett.geo = disegna(D.disegno, t, true, dett.scelto);
    D.disegno.setAttribute('aria-label', 'Grafico di ' + t.nome + ', ' + PERIODI[periodo] + '. Con le frecce sinistra e destra si legge un punto alla volta; Inizio e Fine vanno al primo e all\'ultimo.');
    riempiTestata(t, { valore: D.valore, stato: D.stato, qualita: D.nota });
    D.testo.textContent = testo(t);
    var frase = t.riduzione && t.riduzione.frase ? t.riduzione.frase : '';
    D.ridotto.textContent = frase; D.ridotto.hidden = !frase;
    D.legenda.textContent = '';
    if (t.modello && t.modello.disegnata) { D.legenda.appendChild(legenda(t)); D.legenda.appendChild(el('p', { 'class': 'piccolo' }, t.modello.modello.formato_frase)); }
    else if (t.modello && t.modello.nota) D.legenda.appendChild(el('p', { 'class': 'piccolo' }, t.modello.nota));
    if (D.dettagli.open) tabella();
  }
  function leggiPunto(i, annuncia) {
    if (!dett || !dett.punti || dett.punti.length === 0) { D.punto.textContent = 'Nessun punto da leggere.'; return; }
    dett.scelto = Math.max(0, Math.min(dett.punti.length - 1, i));
    dett.geo = disegna(D.disegno, dett.tile, true, dett.scelto);
    var p = dett.punti[dett.scelto], parole = 'Punto ' + num(dett.scelto + 1, 0) + ' di ' + num(dett.punti.length, 0) + ': ' + istante(p.t).slice(0, 5) + ' ' + descrivi(dett.tile, p) + '.';
    if (annuncia !== false || D.punto.textContent !== parole) D.punto.textContent = parole;
  }
  D.disegno.addEventListener('keydown', function (ev) {
    if (!dett || !dett.punti) return;
    var n = dett.punti.length, i = dett.scelto;
    if (ev.key === 'ArrowLeft') i = i === null ? n - 1 : i - 1;
    else if (ev.key === 'ArrowRight') i = i === null ? n - 1 : i + 1;
    else if (ev.key === 'Home') i = 0;
    else if (ev.key === 'End') i = n - 1;
    else return;
    ev.preventDefault();
    leggiPunto(i);
  });
  function vicino(ev) {
    if (!dett || !dett.geo || !dett.punti || dett.punti.length === 0) return;
    var s = D.disegno.querySelector('svg'); if (!s) return;
    var r = s.getBoundingClientRect(), x = (ev.clientX - r.left) / r.width * dett.geo.W, best = 0, dist = Infinity;
    for (var i = 0; i < dett.punti.length; i++) { var dd = Math.abs(dett.geo.X(dett.punti[i].t) - x); if (dd < dist) { dist = dd; best = i; } }
    if (best !== dett.scelto) leggiPunto(best);
  }
  D.disegno.addEventListener('mousemove', vicino);
  D.disegno.addEventListener('click', vicino);
  function coppia(dl, nome, valore) { dl.appendChild(el('dt', null, nome)); dl.appendChild(el('dd', null, valore)); }
  function riempiDettaglio() {
    if (!dett || !dett.dati) return;
    var j = dett.dati, t = j.tessera, s = j.statistiche, c = j.copertura, cf = j.confronto;
    D.statistiche.textContent = '';
    D.statistiche.appendChild(el('span', { 'class': 'famiglia fam-certi' }, 'Famiglia: dati certi'));
    var dl = el('dl', { 'class': 'dettaglio-numeri' });
    coppia(dl, 'Letture valide ' + NEL[periodo], num(s.letture_valide, 0));
    coppia(dl, 'Minimo', s.minimo === null ? 'nessuna lettura valida' : C.value(s.minimo, t.unita));
    coppia(dl, 'Media', s.media === null ? 'nessuna lettura valida' : C.value(s.media, t.unita));
    coppia(dl, 'Massimo', s.massimo === null ? 'nessuna lettura valida' : C.value(s.massimo, t.unita));
    D.statistiche.appendChild(dl);
    if (s.nota) D.statistiche.appendChild(el('p', { 'class': 'piccolo' }, s.nota));
    D.copertura.textContent = '';
    var dc = el('dl', { 'class': 'dettaglio-numeri' });
    coppia(dc, 'Copertura ' + NEL[periodo], c.calcolabile && c.base.copertura_pct !== null ? num(c.base.copertura_pct, 1) + ' %' + (c.classe ? ' (' + c.classe + ')' : '') : 'non calcolabile' + (c.motivo ? ': ' + c.motivo : ''));
    if (c.calcolabile && c.buchi) coppia(dc, 'Buchi', num(c.buchi.numero, 0));
    D.copertura.appendChild(dc);
    D.copertura.appendChild(el('p', { 'class': 'base' }, 'Base: letture valide ' + num(c.base.letture_valide, 0) + ' · metodo ' + c.metodo + '.'));
    D.confronto.textContent = '';
    if (cf) {
      D.confronto.appendChild(el('h4', null, 'Misurato meno previsto, ' + NEL[periodo]));
      D.confronto.appendChild(el('span', { 'class': 'famiglia fam-raffronto' }, 'Famiglia: raffronto'));
      var v = cf.solo_valide;
      if (!v) D.confronto.appendChild(el('p', null, cf.motivo || 'Il confronto non è disponibile.'));
      else {
        D.confronto.appendChild(el('p', { 'class': 'ore-usate' }, 'Ore usate: ' + num(v.ore_usate, 0) + ' su ' + num(v.ore_del_periodo, 0) + ' ore intere del periodo (solo valide).'));
        var tot = v.calcolabile ? v.totale : v.totale_parziale;
        if (!v.calcolabile) D.confronto.appendChild(el('p', { 'class': 'nonc' }, 'Non calcolabile: ' + (v.motivo || '')));
        if (tot) D.confronto.appendChild(el('p', { id: 'dettaglio-scarto' }, (v.calcolabile ? '' : 'Parziale: ') + 'misurato ' + C.value(tot.misurato_kwh, 'kWh') + ', previsto ' + C.value(tot.modello_kwh, 'kWh')
          + ' nelle stesse ore: differenza ' + (parseFloat(tot.scarto_kwh) > 0 ? '+' : '') + C.value(tot.scarto_kwh, 'kWh') + (tot.scarto_pct === null ? '' : ' (' + (tot.scarto_pct > 0 ? '+' : '') + num(tot.scarto_pct, 1) + ' % del previsto)') + '.'));
        D.confronto.appendChild(el('p', { 'class': 'base' }, 'Metodo ' + cf.metodo + '. ' + (cf.modello.formato_frase || '')));
      }
      if (cf.limiti && cf.limiti.length) {
        var det = el('details'); det.appendChild(el('summary', null, 'Limiti del confronto con il modello'));
        var ul = el('ul'); cf.limiti.forEach(function (x) { ul.appendChild(el('li', null, x)); }); det.appendChild(ul); D.confronto.appendChild(det);
      }
    }
    DB.textContent = '';
    if (j.bilancio && C.collegare) C.collegare.rigaTessera(DB, j.bilancio, t);   // v0.4.41 (design 23.6): the numbers and the sentences are the program's
    if (D.dettagli.open) tabella();
  }
  // the table alternative of the drawn points
  function tabella() {
    D.tabella.textContent = '';
    if (!dett || !dett.tile) return;
    var t = dett.tile, pts = leggibili(t), conModello = !!(t.modello && t.modello.disegnata), u = unitaDisegno(t), gradini = t.disegno === 'gradini';
    var tbl = el('table', { 'class': 'schede' });
    tbl.appendChild(el('caption', { 'class': 'solo-lettori' }, 'Punti disegnati di ' + t.nome + ', ' + PERIODI[periodo]));
    var heads = gradini ? ['Dalle', 'Alle', 'Consumo all\'ora'] : ['Ora', 'Valore', 'Qualità'];
    if (conModello) heads.push(ETICHETTA_MODELLO);
    var hr = el('tr'); heads.forEach(function (h) { hr.appendChild(el('th', { scope: 'col' }, h)); });
    var th = el('thead'); th.appendChild(hr); tbl.appendChild(th);
    var tb = el('tbody');
    pts.forEach(function (p) {
      var tr = el('tr'), celle = gradini ? [istante(p.t0), istante(p.t), C.value(p.v, u)] : [istante(p.t), C.value(p.v, u), QUALITA[p.q]];
      if (conModello) { var m = previstoAl(t, gradini ? p.t0 : p.t); celle.push(m === null ? '—' : C.value(m, u)); }
      celle.forEach(function (x, k) { tr.appendChild(el('td', { 'data-label': heads[k], 'class': k > 0 && (gradini || k !== 2) ? 'num' : '' }, x)); });
      tb.appendChild(tr);
    });
    tbl.appendChild(tb);
    D.tabella.appendChild(el('p', { 'class': 'piccolo' }, num(pts.length, 0) + (pts.length === 1 ? ' punto' : ' punti') + (t.finto ? ' · dati inventati (sensore finto)' : '') + '.'));
    D.tabella.appendChild(C.scorri(tbl, 'Tabella dei punti disegnati di ' + t.nome));
  }
  D.dettagli.addEventListener('toggle', function () { if (D.dettagli.open) tabella(); });
  D.chiudi.addEventListener('click', function () { chiudiDettaglio(true); });
  pannello.addEventListener('keydown', function (ev) { if (ev.key === 'Escape') { ev.preventDefault(); chiudiDettaglio(true); } });
  // «Qualità dei dati» for this sensor: the view is opened and, when its blocks are there, the block of the sensor takes the focus
  D.qualita.addEventListener('click', function () {
    if (!dett) return;
    var codice = dett.codice, giri = 0;
    C.mostra('analisi');
    (function cerca() {
      var all = document.querySelectorAll('#analisi-corpo [data-sensore]'), blocco = null;
      Array.prototype.forEach.call(all, function (x) { if (x.getAttribute('data-sensore') === codice) blocco = x; });
      if (blocco) { var h = blocco.querySelector('h3'); if (h) { h.setAttribute('tabindex', '-1'); h.focus(); try { blocco.scrollIntoView({ block: 'start' }); } catch (e) { /* not important */ } } return; }
      if (++giri < 60 && C.vistaAperta() === 'analisi') setTimeout(cerca, 250);
    })();
  });

  // ---------------- the controls of the view ----------------
  Array.prototype.forEach.call(document.querySelectorAll('button[data-finestra]'), function (b) {
    b.addEventListener('click', function () {
      periodo = b.getAttribute('data-finestra');
      Array.prototype.forEach.call(document.querySelectorAll('button[data-finestra]'), function (o) { o.setAttribute('aria-pressed', o === b ? 'true' : 'false'); });
      annuncioP.textContent = 'Periodo dei grafici: ' + PERIODI[periodo] + '.';
      cursore = null; ++biglietto; inCorso = false;
      riprendi(true);
    });
  });
  fermaB.addEventListener('click', function () {
    fermo = !fermo;
    fermaB.textContent = fermo ? 'Riprendi l\'aggiornamento' : 'Ferma l\'aggiornamento';
    fermaB.setAttribute('aria-pressed', fermo ? 'true' : 'false');
    annuncioP.textContent = fermo ? 'Aggiornamento dei grafici fermato.' : 'Aggiornamento dei grafici ripreso.';
    if (fermo) { clearTimeout(timer); timer = null; aggiornatoP.textContent = aggiornatoP.textContent.replace(/\. .*$/, '. ' + MSG_FERMO); }
    else riprendi(true);
  });
  document.addEventListener('visibilitychange', function () { if (guardata()) riprendi(false); else { clearTimeout(timer); timer = null; } });
  var rt = null;
  window.addEventListener('resize', function () {
    clearTimeout(rt);
    rt = setTimeout(function () { if (!aperta) return; tessere.forEach(ridisegna); if (dett && dett.tile) disegnaDettaglio(true); }, 150);
  });
  C.grafici = {
    apri: function () { aperta = true; riprendi(cursore === null); },
    chiudi: function () { aperta = false; clearTimeout(timer); timer = null; },
    // the set of the sensors changed (invented sensors started or removed): nothing of before stays on the page, not even in the view when it is closed
    ricarica: function () {
      cursore = null; ++biglietto; inCorso = false;
      if (dett) chiudiDettaglio(false);
      tessere = []; perCodice = {}; griglia.textContent = ''; statoP.textContent = '';
      if (aperta) riprendi(true);
    },
    // v0.4.41 (design 23.4) · «Raggruppa per zona» was moved: the same tiles are laid out again (nothing is asked to the program; the enlarged tile stays open)
    ridisponi: function () {
      if (tessere.length === 0) return;
      disponi();
      if (dett && perCodice[dett.codice]) perCodice[dett.codice].ref.apri.setAttribute('aria-expanded', 'true');
    },
    stato: function () { return { periodo: periodo, fermo: fermo, tessere: tessere.length, cursore: cursore, da: da, a: a }; }
  };
})();
