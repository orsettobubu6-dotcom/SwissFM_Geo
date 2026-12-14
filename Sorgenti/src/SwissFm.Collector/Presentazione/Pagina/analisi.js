// v0.4.32 - the «Analisi» view (v0.4.33: plus the views «Letture escluse» and «Confronto con il modello», and the openable «Raffronto»). Read-only. It shows what the server calculated (the rules live in the library SwissFm.Analisi, not here);
// the only thing decided here is the choice of whole days in the local time of this computer.
// v0.4.34 - after the reviews: a negative duration keeps its sign (accessibilita 1); the focus never falls on the body when a view is drawn again (2, 3); the scrolling zones are
// named regions (6); at most one decimal (7); texts without paths, files or columns outside the line «Base» and errors in Italian (8); the changes are announced (11);
// the view «Letture escluse» asks for everything in ONE request (prestazioni 2) and no request is made by the page for the other views.
// v0.4.35 - the views have simple names (Adesso, Qualità dei dati, Letture scartate, Misurato e previsto, Impostazioni); the line «Base» is short, the rest is under «dettagli»; the view
// «Impostazioni» is opened by impostazioni.js.
'use strict';
(function () {
  var C = window.PaginaComune;
  if (!C) return;
  var el = C.el, svg = C.svg, num = C.num, local = C.local, two = C.two, get = C.get, scorri = C.scorri;
  var periodo = '7', loading = 0;
  var UNIT_NAMES = { sopra: 'sopra', sotto: 'sotto' };

  function iso(d) { return d.toISOString().replace(/\.\d{3}Z$/, 'Z'); }
  function dayStart(offset) { var n = new Date(); return new Date(n.getFullYear(), n.getMonth(), n.getDate() + offset, 0, 0, 0, 0); }
  function range() {
    if (periodo === 'oggi') return [dayStart(0), dayStart(1)];
    if (periodo === 'ieri') return [dayStart(-1), dayStart(0)];
    var n = parseInt(periodo, 10);
    return [dayStart(1 - n), dayStart(1)];
  }
  function dayText(d) { return two(d.getDate()) + '.' + two(d.getMonth() + 1) + '.' + d.getFullYear(); }

  // «2 h 15 min»: the two most significant units that are not zero.
  function duration(sec) {
    if (typeof sec !== 'number' || !isFinite(sec)) return '—';
    if (sec < 0) return '−' + duration(-sec);   // v0.4.34 (accessibilita 1): the sign is never lost (a negative time used to be read as «23 h»)
    var u = [['g', 86400], ['h', 3600], ['min', 60], ['s', 1]], parts = [], rest = Math.round(sec), started = 0, i;
    for (i = 0; i < u.length && started < 2; i++) {
      var q = Math.floor(rest / u[i][1]);
      rest -= q * u[i][1];
      if (started === 0 && q === 0) continue;
      started++;
      if (q > 0) parts.push(num(q, 0) + ' ' + u[i][0]);
    }
    return parts.length ? parts.join(' ') : '0 min';
  }
  // v0.4.34 (accessibilita 1) · a difference of time: «+5 min (5 min in più)», «−5 min (5 min in meno)» (sign U+2212 AND a word), «0 min» when there is none.
  function effectDuration(sec) {
    if (typeof sec !== 'number' || !isFinite(sec)) return '—';
    if (Math.round(sec) === 0) return '0 min';
    return sec > 0 ? '+' + duration(sec) + ' (' + duration(sec) + ' in più)' : duration(sec) + ' (' + duration(-sec) + ' in meno)';
  }
  function pct(p) {
    if (typeof p !== 'number' || !isFinite(p)) return '—';
    return num(p, 1).indexOf('.') < 0 ? num(p, 0) + '.0' : num(p, 1);
  }
  // v0.4.34 (design 15.1) · how many readings have the instant of ARRIVAL (the sensor sent no clock, or one that could not be believed), and how many have an unrecorded source
  function oraText(b) {
    var a = b.letture_ora_arrivo, n = b.letture_ora_non_registrata;
    var t = ' · letture con l\'ora di arrivo: ' + num(a || 0, 0);
    if (n > 0) t += ' · con l\'ora non registrata (scritte prima della versione 0.4.34): ' + num(n, 0);
    return t;
  }
  // v0.4.35 · «Base: 28 letture valide · copertura 77.4 %», and the method, the period and the readings with the instant of arrival under «dettagli» (a <details>, closed)
  function baseLine(b) {
    var t = 'Base: ' + num(b.letture_valide, 0) + (b.letture_valide === 1 ? ' lettura valida' : ' letture valide') + ' · copertura '
      + (b.copertura_pct === null ? 'non calcolabile' : pct(b.copertura_pct) + ' %');
    var box = el('div', { 'class': 'base' });
    box.appendChild(el('span', null, t));
    var d = el('details', { 'class': 'base-dettagli' });
    d.appendChild(el('summary', null, 'dettagli'));
    d.appendChild(el('p', { 'class': 'piccolo' }, 'metodo ' + b.metodo + ' · periodo dal ' + local(b.da_utc) + ' al ' + local(b.a_utc) + oraText(b)));
    box.appendChild(d);
    return box;
  }

  // Shape and colour together, always with the word next to it.
  var CLASSES = {
    BUONA: { word: 'Buona', shape: 'circle', color: 'var(--ok)' },
    CON_BUCHI: { word: 'Con buchi', shape: 'triangle', color: 'var(--attenzione)' },
    INSUFFICIENTE: { word: 'Insufficiente', shape: 'diamond', color: 'var(--critico)' },
    NONC: { word: 'Non calcolabile', shape: 'square', color: 'var(--neutro)' }
  };
  function shape(kind) {
    var s = svg('svg', { 'class': 'forma', width: 20, height: 20, viewBox: '0 0 22 22', 'aria-hidden': 'true', focusable: 'false' });
    if (kind.shape === 'circle') s.appendChild(svg('circle', { cx: 11, cy: 11, r: 9, fill: kind.color }));
    else if (kind.shape === 'triangle') s.appendChild(svg('polygon', { points: '11,2 21,20 1,20', fill: kind.color }));
    else if (kind.shape === 'diamond') s.appendChild(svg('polygon', { points: '11,1 21,11 11,21 1,11', fill: kind.color }));
    else s.appendChild(svg('rect', { x: 3, y: 3, width: 16, height: 16, fill: kind.color }));
    return s;
  }
  function label(kind, text) {
    var s = el('span', { 'class': 'etichetta' });
    s.appendChild(shape(kind)); s.appendChild(el('span', null, text));
    return s;
  }

  function query(r) { return 'da=' + encodeURIComponent(iso(r[0])) + '&a=' + encodeURIComponent(iso(r[1])); }

  function coverageCell(c) {
    var td = el('td');
    if (!c.calcolabile) {
      td.appendChild(label(CLASSES.NONC, 'non calcolabile'));
      td.appendChild(el('div', { 'class': 'piccolo' }, c.motivo || ''));
      return td;
    }
    var k = CLASSES[c.classe] || CLASSES.NONC;
    td.appendChild(label(k, k.word + ' · ' + pct(c.base.copertura_pct) + ' %'));
    return td;
  }

  function holesCell(sensor, c, range) {
    var td = el('td');
    if (!c.calcolabile) { td.textContent = 'non calcolabile'; return td; }
    if (c.buchi.numero === 0) { td.textContent = 'nessun buco'; return td; }
    var d = el('details');
    var sm = el('summary', null, num(c.buchi.numero, 0) + (c.buchi.numero === 1 ? ' buco' : ' buchi') + ', ' + duration(c.buchi.durata_totale_secondi) + ' in tutto');
    d.appendChild(sm);
    var box = el('div');
    d.appendChild(box);
    var done = false;
    d.addEventListener('toggle', function () {
      if (!d.open || done) return;
      done = true;
      box.textContent = 'Caricamento…';
      get('/pagina/analisi/copertura?codice=' + encodeURIComponent(sensor.codice) + '&' + query(range)).then(function (r) {
        box.textContent = '';
        var list = r.buchi.piu_lunghi;
        box.appendChild(el('p', { 'class': 'piccolo' }, list.length < r.buchi.numero ? 'I ' + num(list.length, 0) + ' buchi più lunghi, dal più lungo.' : 'Tutti i buchi, dal più lungo.'));
        var ul = el('ul');
        list.forEach(function (h) {
          ul.appendChild(el('li', null, 'dal ' + local(h.inizio_utc) + ' al ' + local(h.fine_utc) + ' (' + duration(h.durata_secondi) + ')'));
        });
        box.appendChild(ul);
      }).catch(function (e) { done = false; box.textContent = 'Non si riesce a caricare l\'elenco: ' + e.message; });
    });
    td.appendChild(d);
    return td;
  }

  function excludedCell(c) {
    var l = c.letture, n = l.da_verificare + l.rifiutate;
    if (n === 0) return el('td', null, 'nessuna');
    var t = num(n, 0) + (n === 1 ? ' esclusa' : ' escluse') + ' (' + num(l.da_verificare, 0) + ' da verificare, ' + num(l.rifiutate, 0) + ' rifiutate';
    if (l.quota_escluse_pct !== null) t += '; ' + pct(l.quota_escluse_pct) + ' % del totale';
    return el('td', null, t + ')');
  }
  function muteCell(c) {
    var m = c.sensore_muto;
    if (!m.muto) return el('td', null, c.calcolabile ? 'trasmette' : 'non valutabile');
    if (m.da_utc) return el('td', null, 'Sensore muto da ' + local(m.da_utc) + ' (ultima lettura valida: ' + local(m.ultima_lettura_valida_utc) + ')');
    return el('td', null, 'Sensore muto: nessuna lettura valida finora');
  }

  function episodesBox(sensor, limit, res, range, partial) {
    var d = el('details');
    var n = res.episodi_trovati;
    d.appendChild(el('summary', null, (partial ? 'Episodi trovati (parziali): ' : 'Elenco degli episodi: ') + num(n, 0)));
    var box = el('div'); d.appendChild(box);
    var done = false;
    d.addEventListener('toggle', function () {
      if (!d.open || done) return;
      done = true; box.textContent = 'Caricamento…';
      get('/pagina/analisi/superamenti?codice=' + encodeURIComponent(sensor.codice) + '&soglia=' + encodeURIComponent(limit.codice) + '&' + query(range)).then(function (r) {
        box.textContent = '';
        if (partial) box.appendChild(el('p', { 'class': 'nonc' }, 'Parziali: i dati sono troppo pochi, quindi questi episodi possono essere incompleti.'));
        var tbl = el('table'), cap = el('caption', { 'class': 'solo-lettori' }, 'Episodi sopra o sotto la soglia ' + limit.nome);
        tbl.appendChild(cap);
        var hr = el('tr');
        ['Inizio', 'Fine', 'Durata', limit.confronto === 'sotto' ? 'Valore più basso' : 'Valore più alto', 'Note'].forEach(function (h) { hr.appendChild(el('th', { scope: 'col' }, h)); });
        var th = el('thead'); th.appendChild(hr); tbl.appendChild(th);
        var tb = el('tbody');
        r.episodi.forEach(function (e) {
          var tr = el('tr');
          tr.appendChild(el('td', { 'class': 'num' }, local(e.inizio_utc)));
          tr.appendChild(el('td', { 'class': 'num' }, local(e.fine_utc)));
          tr.appendChild(el('td', { 'class': 'num' }, duration(e.durata_secondi)));
          tr.appendChild(el('td', { 'class': 'num' }, e.estremo === null ? '—' : C.value(e.estremo, sensor.unita)));
          var notes = [];
          if (e.chiuso_da_buco) notes.push('chiuso da un buco nei dati');
          if (e.in_corso) notes.push('in corso alla fine del periodo');
          tr.appendChild(el('td', null, notes.join('; ')));
          tb.appendChild(tr);
        });
        tbl.appendChild(tb);
        box.appendChild(scorri(tbl, 'Episodi sopra o sotto la soglia ' + limit.nome + ' di ' + sensor.nome));
        // v0.4.39 (design 21.5) · the events: episodes closer than the pause are one event; the time over the threshold stays the sum of the episodes
        if (r.eventi && r.eventi.pausa_minuti > 0 && r.eventi.elenco.length > 0) {
          box.appendChild(el('p', { 'class': 'piccolo' }, 'Eventi (' + r.eventi.metodo + '): gli episodi a meno di ' + duration(r.eventi.pausa_minuti * 60) + ' dal precedente contano come un solo evento.'));
          box.appendChild(makeTable('Eventi della soglia ' + limit.nome + ' di ' + sensor.nome, ['Inizio', 'Fine', 'Durata', 'Tempo oltre soglia', 'Episodi'],
            r.eventi.elenco.map(function (e) { return [local(e.inizio_utc), local(e.fine_utc), duration(e.durata_secondi), duration(e.tempo_oltre_soglia_secondi), num(e.episodi, 0)]; }), [0, 1, 2, 3, 4]));
        }
      }).catch(function (e) { done = false; box.textContent = 'Non si riesce a caricare l\'elenco: ' + e.message; });
    });
    return d;
  }

  function limitBlock(sensor, limit, range) {
    var s = el('section', { 'class': 'soglia', 'aria-label': 'Soglia ' + limit.nome });
    s.appendChild(el('h4', null, limit.nome));
    var minutes = limit.durata_minima_minuti;
    s.appendChild(el('p', { 'class': 'piccolo' }, 'Si conta quando il valore è ' + (UNIT_NAMES[limit.confronto] || limit.confronto) + ' ' + C.value(limit.valore, sensor.unita)
      + (minutes > 0 ? ', per almeno ' + duration(minutes * 60) : ', senza durata minima')
      + (limit.pausa_minuti > 0 ? '; i superamenti a meno di ' + duration(limit.pausa_minuti * 60) + ' dal precedente sono lo stesso evento' : '') + '.'));
    if (limit.calcolabile) {
      var p = el('p');
      p.appendChild(document.createTextNode('Tempo oltre soglia: '));
      p.appendChild(el('strong', null, duration(limit.totali.tempo_oltre_soglia_secondi)));
      p.appendChild(document.createTextNode(' · Episodi: '));
      p.appendChild(el('strong', null, num(limit.totali.episodi, 0)));
      s.appendChild(p);
    } else {
      var q = el('p');
      q.appendChild(el('span', { 'class': 'nonc' }, 'Tempo oltre soglia: non calcolabile'));
      q.appendChild(document.createTextNode(' · Episodi: '));
      q.appendChild(el('span', { 'class': 'nonc' }, 'non calcolabile'));
      s.appendChild(q);
      s.appendChild(el('p', { 'class': 'piccolo' }, limit.motivo || ''));
    }
    if (limit.episodi_brevi > 0)
      s.appendChild(el('p', { 'class': 'piccolo' }, num(limit.episodi_brevi, 0) + (limit.episodi_brevi === 1 ? ' episodio più breve' : ' episodi più brevi') + ' di ' + duration(minutes * 60) + ': non conta.'));
    // v0.4.39 (design 21.5) · the events of «superamenti v2» (shown when the threshold has a pause: without one every episode is an event)
    if (limit.eventi && limit.pausa_minuti > 0) {
      var ev = el('p', { 'class': 'eventi' });
      ev.appendChild(document.createTextNode('Eventi: '));
      ev.appendChild(limit.eventi.calcolabile ? el('strong', null, num(limit.eventi.numero, 0)) : el('span', { 'class': 'nonc' }, 'non calcolabile' + (limit.eventi.trovati > 0 ? ' (trovati, parziali: ' + num(limit.eventi.trovati, 0) + ')' : '')));
      ev.appendChild(document.createTextNode(' · metodo ' + limit.eventi.metodo));
      s.appendChild(ev);
    }
    if (limit.episodi_trovati > 0) s.appendChild(episodesBox(sensor, limit, limit, range, !limit.calcolabile));
    s.appendChild(baseLine(limit.base));
    return s;
  }

  function sensorBlock(sensor, range) {
    var a = el('article', { 'class': 'blocco', 'data-sensore': sensor.codice });   // v0.4.40: the enlarged tile of «Grafici» leads here
    var h = el('h3', null, sensor.nome);
    if (sensor.locale) h.appendChild(el('span', { 'class': 'piccolo' }, ' · ' + sensor.locale));
    a.appendChild(h);
    a.appendChild(family('certi'));
    var c = sensor.copertura;
    var tbl = el('table');
    tbl.appendChild(el('caption', { 'class': 'solo-lettori' }, 'Copertura dei dati di ' + sensor.nome));
    var hr = el('tr');
    ['Copertura', 'Buchi nei dati', 'Letture escluse', 'Stato del sensore'].forEach(function (t) { hr.appendChild(el('th', { scope: 'col' }, t)); });
    var th = el('thead'); th.appendChild(hr); tbl.appendChild(th);
    var tr = el('tr');
    tr.appendChild(coverageCell(c)); tr.appendChild(holesCell(sensor, c, range)); tr.appendChild(excludedCell(c)); tr.appendChild(muteCell(c));
    var tb = el('tbody'); tb.appendChild(tr); tbl.appendChild(tb);
    a.appendChild(scorri(tbl, 'Copertura dei dati di ' + sensor.nome));
    a.appendChild(baseLine(c.base));
    if (sensor.silenzio) a.appendChild(silenceBox(sensor, range));   // v0.4.39 (design 21.5)
    sensor.soglie.forEach(function (limit) { a.appendChild(limitBlock(sensor, limit, range)); });
    a.appendChild(totalsBox(sensor, range));   // v0.4.39 (design 21.3)
    a.appendChild(compareBox(sensor, range));
    return a;
  }

  // ---------------- v0.4.39 (design 21.3, 21.5) ----------------
  // «silenzio v1»: no valid reading for longer than the limit of the sensor. The numbers are the program's; the list is asked when it is opened.
  function silenceBox(sensor, range) {
    var z = sensor.silenzio, lim = duration(z.dopo_secondi);
    var head = 'Silenzi (nessuna lettura valida per più di ' + lim + '): ';
    if (!z.calcolabile) { var q = el('p', { 'class': 'silenzio' }); q.appendChild(el('span', { 'class': 'nonc' }, head + 'non calcolabile')); return q; }
    if (z.numero === 0) return el('p', { 'class': 'silenzio' }, head + 'nessuno.');
    var d = el('details', { 'class': 'silenzio' });
    d.appendChild(el('summary', null, head + num(z.numero, 0) + ', ' + duration(z.durata_totale_secondi) + ' in tutto'));
    var box = el('div'); d.appendChild(box);
    var done = false;
    d.addEventListener('toggle', function () {
      if (!d.open || done) return;
      done = true; box.textContent = 'Caricamento…';
      get('/pagina/analisi/silenzio?codice=' + encodeURIComponent(sensor.codice) + '&' + query(range)).then(function (r) {
        box.textContent = '';
        if (!r.elenco_completo) box.appendChild(el('p', { 'class': 'piccolo' }, 'I primi ' + num(r.elenco.length, 0) + ' silenzi, in ordine di tempo.'));
        var ul = el('ul');
        r.elenco.forEach(function (x) { ul.appendChild(el('li', null, 'dal ' + local(x.inizio_utc) + ' al ' + local(x.fine_utc) + ' (' + duration(x.durata_secondi) + ')' + (x.in_corso ? ', in corso' : ''))); });
        box.appendChild(ul);
        box.appendChild(el('p', { 'class': 'base' }, 'Base: metodo ' + r.metodo + ' · un silenzio comincia ' + duration(r.dopo_secondi) + ' dopo l\'ultima lettura valida'
          + (r.dopo_predefinito ? ' (12 volte l\'intervallo del sensore)' : '') + ' · ' + periodLine(r)));
      }).catch(function (e) { done = false; box.textContent = 'Non si riesce a caricare l\'elenco: ' + e.message; });
    });
    return d;
  }

  var MOTIVI_AUMENTI = C.motiviAumenti || {};
  function monthLabel(s) { var p = String(s).split('-'); return p.length === 2 ? p[1] + '.' + p[0] : dayLabel(s); }
  function hours(sec) { return num(Math.round(sec / 3600), 0) + ' h'; }
  function amount(v, unit) { return v === null || v === undefined ? 'non calcolabile' : C.value(v, unit); }
  // one cell of a total: the number, or «non calcolabile» in words (never a zero), with what was found when it is partial
  function totalCell(p, unit) {
    if (p.calcolabile) return amount(p.totale, unit);
    return p.parziale ? 'non calcolabile (parziale: ' + C.value(p.totale_parziale, unit) + ')' : 'non calcolabile';
  }
  function statCell(p, key, unit) {
    if (p.calcolabile) return amount(p[key], unit);
    var found = key === 'minimo' ? p.minimo_trovato : key === 'massimo' ? p.massimo_trovato : null;
    return p.parziale && found !== null && found !== undefined ? 'non calcolabile (parziale: ' + C.value(found, unit) + ')' : 'non calcolabile';
  }
  function coverageText(p) { return p.copertura_pct === null || p.copertura_pct === undefined ? '—' : pct(p.copertura_pct) + ' %'; }
  function increments(list, unit) {
    var ul = el('ul');
    list.forEach(function (x) {
      ul.appendChild(el('li', null, (MOTIVI_AUMENTI[x.motivo] || x.motivo) + ': dal ' + local(x.da_utc) + ' (' + C.value(x.da_valore, unit) + ') al ' + local(x.a_utc) + ' (' + C.value(x.a_valore, unit) + '), differenza ' + C.value(x.aumento, unit)));
    });
    return ul;
  }
  function totalsPart(sensor, r, label) {
    var sec = el('section', { 'class': 'totali-passo', 'aria-label': 'Totali ' + label + ' di ' + sensor.nome });
    var isDay = r.passo === 'giorno', name = isDay ? dayLabel : monthLabel, first = isDay ? 'Giorno' : 'Mese';
    sec.appendChild(el('h4', null, isDay ? 'Per giorno (ora svizzera)' : 'Per mese (ora svizzera, mesi interi)'));
    sec.appendChild(family('certi'));
    if (r.tipo === 'CONTATORE') {
      sec.appendChild(makeTable('Totali ' + label + ' di ' + sensor.nome, [first, 'Durata', 'Consumo', 'Copertura', 'Note'], r.periodi.map(function (p) {
        var notes = [];
        if (!p.calcolabile && p.motivo) notes.push(p.motivo);
        if (p.a_cavallo.numero > 0) notes.push(num(p.a_cavallo.numero, 0) + (p.a_cavallo.numero === 1 ? ' aumento' : ' aumenti') + ' a cavallo di un buco e del confine (' + C.value(p.a_cavallo.somma, r.unita) + '): a parte, non nel totale');
        return [name(p.periodo), hours(p.secondi), totalCell(p, r.unita), coverageText(p), notes.join(' ')];
      }), [1, 2, 3]));
      if (r.a_cavallo.length > 0) {
        var dc = el('details');
        dc.appendChild(el('summary', null, 'Aumenti a cavallo di un buco e del confine di un periodo: ' + num(r.a_cavallo.length, 0)));
        dc.appendChild(el('p', { 'class': 'piccolo' }, 'Il consumo c\'è stato, ma non si può dire di quale ' + (isDay ? 'giorno' : 'mese') + ' sia: non è spartito e non è buttato, sta qui.'));
        dc.appendChild(increments(r.a_cavallo, r.unita));
        sec.appendChild(dc);
      }
      // family «letture escluse»: the increments that are not counted
      var ex = r.aumenti_esclusi, pm = ex.per_motivo;
      var box = el('div', { 'class': 'aumenti-esclusi' });
      box.appendChild(family('escluse'));
      var n = pm.INCREMENTO_FUORI_LIMITE.numero + pm.INCREMENTO_DOPO_CALO.numero + pm.INDICE_IN_CALO.numero;
      if (n === 0) box.appendChild(el('p', null, 'Aumenti esclusi: nessuno (è un risultato certo).'));
      else {
        box.appendChild(el('p', null, 'Aumenti esclusi dal consumo certo: ' + num(pm.INCREMENTO_FUORI_LIMITE.numero, 0) + ' fuori dal limite orario (' + C.value(pm.INCREMENTO_FUORI_LIMITE.somma, r.unita) + '), '
          + num(pm.INCREMENTO_DOPO_CALO.numero, 0) + ' con il contatore sceso nel mezzo (' + C.value(pm.INCREMENTO_DOPO_CALO.somma, r.unita) + '), ' + num(pm.INDICE_IN_CALO.numero, 0) + (pm.INDICE_IN_CALO.numero === 1 ? ' calo.' : ' cali.')));
        var de = el('details');
        de.appendChild(el('summary', null, 'Elenco degli aumenti esclusi' + (ex.elenco_completo ? '' : ' (i primi ' + num(ex.elenco.length, 0) + ')')));
        de.appendChild(increments(ex.elenco, r.unita));
        box.appendChild(de);
      }
      sec.appendChild(box);
      // family «raffronto»
      var cf = el('div', { 'class': 'totali-raffronto' });
      cf.appendChild(family('raffronto'));
      cf.appendChild(makeTable('Raffronto dei totali ' + label + ' di ' + sensor.nome, [first, 'Solo valide', 'Tutte le letture', 'Effetto delle escluse', 'Cali con tutte le letture'], r.raffronto.periodi.map(function (p) {
        var e = p.effetto;
        return [name(p.periodo), amount(p.solo_valide.totale, r.unita), amount(p.tutte.totale, r.unita),
          e.calcolabile ? (parseFloat(e.totale) >= 0 ? '+' : '') + C.value(e.totale, r.unita) : 'non calcolabile', num(p.tutte.cali, 0)];
      }), [1, 2, 3, 4]));
      if (r.raffronto.non_contati_tutte.length > 0) {
        var dt = el('details');
        dt.appendChild(el('summary', null, 'Con tutte le letture: cali e aumenti non contati' + (r.raffronto.non_contati_tutte_completo ? ': ' + num(r.raffronto.non_contati_tutte.length, 0) : ' (i primi ' + num(r.raffronto.non_contati_tutte.length, 0) + ')')));
        dt.appendChild(increments(r.raffronto.non_contati_tutte, r.unita));
        cf.appendChild(dt);
      }
      sec.appendChild(cf);
      var b = r.base, lim = b.limite_orario_min === null && b.limite_orario_max === null ? 'nessun limite orario'
        : 'limite orario ' + (b.limite_orario_min === null ? '' : 'da ' + C.value(b.limite_orario_min, r.unita) + ' ') + (b.limite_orario_max === null ? '' : 'fino a ' + C.value(b.limite_orario_max, r.unita));
      sec.appendChild(el('p', { 'class': 'base' }, 'Base: ' + num(b.letture_valide, 0) + (b.letture_valide === 1 ? ' lettura valida' : ' letture valide') + ' · metodo ' + r.metodo + ' (aumenti: ' + b.metodo_aumenti + ') · '
        + lim + ' · sotto il ' + num(b.copertura_minima_pct, 0) + ' % di copertura il totale è «non calcolabile»'));
    } else {
      sec.appendChild(makeTable('Minimo, media e massimo ' + label + ' di ' + sensor.nome, [first, 'Letture valide', 'Minimo', 'Media', 'Massimo', 'Copertura', 'Note'], r.periodi.map(function (p) {
        return [name(p.periodo), num(p.letture, 0), statCell(p, 'minimo', r.unita), statCell(p, 'media', r.unita), statCell(p, 'massimo', r.unita), coverageText(p), p.calcolabile ? '' : (p.motivo || '')];
      }), [1, 2, 3, 4, 5]));
      var cv = el('div', { 'class': 'totali-raffronto' });
      cv.appendChild(family('raffronto'));
      cv.appendChild(makeTable('Raffronto della media ' + label + ' di ' + sensor.nome, [first, 'Media, solo valide', 'Media, tutte le letture', 'Effetto delle escluse'], r.raffronto.periodi.map(function (p) {
        var e = p.effetto;
        return [name(p.periodo), amount(p.solo_valide.media, r.unita), amount(p.tutte.media, r.unita), e.calcolabile ? (parseFloat(e.media) >= 0 ? '+' : '') + C.value(e.media, r.unita) : 'non calcolabile'];
      }), [1, 2, 3]));
      sec.appendChild(cv);
      sec.appendChild(el('p', { 'class': 'base' }, 'Base: ' + num(r.base.letture_valide, 0) + (r.base.letture_valide === 1 ? ' lettura valida' : ' letture valide') + ' · metodo ' + r.metodo + ' (su ' + r.base.metodo_copertura
        + ') · media aritmetica delle letture · sotto il ' + num(r.base.copertura_minima_pct, 0) + ' % di copertura «non calcolabile»'));
    }
    // v0.4.40 (design 22.4) · on a phone these tables are one card for each row (the name of the column in front of each cell): no column hidden, nothing scrolls sideways
    Array.prototype.forEach.call(sec.querySelectorAll('table'), function (t) { t.classList.add('schede'); });
    return sec;
  }
  // «totali v1» / «min-media-max v1»: an openable section under each sensor; two requests (days, then whole months) made when it is opened, never before
  function totalsBox(sensor, range) {
    var d = el('details', { 'class': 'totali' });
    d.appendChild(el('summary', null, sensor.contatore ? 'Totali per giorno e per mese' : 'Minimo, media e massimo per giorno e per mese'));
    var box = el('div', { 'class': 'totali-corpo' }); d.appendChild(box);
    var done = false;
    d.addEventListener('toggle', function () {
      if (!d.open || done) return;
      done = true; box.textContent = 'Caricamento…';
      var base = '/pagina/analisi/totali?codice=' + encodeURIComponent(sensor.codice) + '&' + query(range);
      get(base + '&passo=giorno').then(function (g) {
        return get(base + '&passo=mese').then(function (m) {
          box.textContent = '';
          box.appendChild(el('p', { 'class': 'piccolo' }, 'Calcolati adesso dalle letture, mai conservati. Giorni e mesi sono quelli del calendario svizzero, interi (un giorno del cambio dell\'ora dura 23 o 25 ore).'));
          box.appendChild(totalsPart(sensor, g, 'per giorno'));
          box.appendChild(totalsPart(sensor, m, 'per mese'));
        });
      }).catch(function (e) { done = false; box.textContent = 'Non si riesce a caricare i totali: ' + e.message; });
    });
    return d;
  }

  // ---------------- v0.4.33 ----------------
  // The three families of results are never mixed and always told apart by a word (never by colour alone): «dati certi» (solid frame),
  // «raffronto» (dashed frame), «letture escluse» (dotted frame).
  var FAMILIES = {
    certi: { text: 'dati certi', cls: 'fam-certi' },
    raffronto: { text: 'raffronto', cls: 'fam-raffronto' },
    escluse: { text: 'letture escluse', cls: 'fam-escluse' }
  };
  function family(key) {
    var f = FAMILIES[key];
    return el('span', { 'class': 'famiglia ' + f.cls }, 'Famiglia: ' + f.text);
  }
  var MOTIVI = C.motivi;   // v0.4.36 (design 18.3): one vocabulary of the reasons for the whole page, in pagina.js
  var SCARTI = { ILLEGGIBILE: 'messaggio illeggibile', DOPPIONE: 'doppione', TROPPO_VICINA: 'troppo vicina alla precedente',
    RIPETUTA: 'ripetuta senza ora del sensore', INDIRIZZO_SCONOSCIUTO: 'indirizzo senza sensore' };
  function dayLabel(s) { var p = String(s).split('-'); return p.length === 3 ? p[2] + '.' + p[1] + '.' + p[0] : s; }
  function kwh(v) { return v === null || v === undefined ? 'non calcolabile' : num(v, 1) + ' kWh'; }   // v0.4.34: one decimal on screen, the complete value is in the files
  function pctText(v) { return v === null || v === undefined ? 'non calcolabile' : num(v, 1) + ' %'; }

  function makeTable(caption, heads, rows, numeric) {
    var tbl = el('table');
    tbl.appendChild(el('caption', { 'class': 'solo-lettori' }, caption));
    var hr = el('tr');
    heads.forEach(function (h) { hr.appendChild(el('th', { scope: 'col' }, h)); });
    var th = el('thead'); th.appendChild(hr); tbl.appendChild(th);
    var tb = el('tbody');
    rows.forEach(function (row) {
      var tr = el('tr');
      row.forEach(function (c, k) {
        var td = el('td', numeric && numeric.indexOf(k) >= 0 ? { 'class': 'num' } : null);
        td.setAttribute('data-label', heads[k] || '');   // v0.4.40 (design 22.4): on a phone a table marked «schede» shows the name of the column in front of each cell
        if (c && c.nodeType) td.appendChild(c); else td.textContent = c;
        tr.appendChild(td);
      });
      tb.appendChild(tr);
    });
    tbl.appendChild(tb);
    return scorri(tbl, caption);
  }
  function periodLine(b) { return 'periodo dal ' + local(b.da_utc) + ' al ' + local(b.a_utc); }

  // ---- «raffronto»: only valid / all readings, openable under each sensor of the «Analisi» view ----
  function compareBox(sensor, range) {
    var d = el('details', { 'class': 'raffronto' });
    d.appendChild(el('summary', null, 'Raffronto: solo valide e tutte le letture'));
    var box = el('div'); d.appendChild(box);
    var done = false;
    d.addEventListener('toggle', function () {
      if (!d.open || done) return;
      done = true; box.textContent = 'Caricamento…';
      get('/pagina/analisi/raffronto?codice=' + encodeURIComponent(sensor.codice) + '&' + query(range)).then(function (r) {
        box.textContent = '';
        box.appendChild(family('raffronto'));
        box.appendChild(el('p', { 'class': 'piccolo' }, 'Gli stessi calcoli fatti due volte: con le sole letture valide e con tutte le letture. L\'ultima colonna è la differenza («effetto delle escluse»). Se uno dei due risultati non è calcolabile, anche la differenza non lo è.'));
        var c = r.copertura;
        function cov(x) { return x.calcolabile ? pct(x.base.copertura_pct) + ' %' : 'non calcolabile'; }
        var rows = [['Copertura', cov(c.solo_valide), cov(c.tutte), c.effetto.calcolabile ? (c.effetto.punti >= 0 ? '+' : '') + num(c.effetto.punti, 1) + ' punti' : 'non calcolabile']];
        r.soglie.forEach(function (t) {
          function time(x) { return x.calcolabile ? duration(x.totali.tempo_oltre_soglia_secondi) : 'non calcolabile'; }
          function eps(x) { return x.calcolabile ? num(x.totali.episodi, 0) : 'non calcolabile'; }
          rows.push([t.soglia.nome + ': tempo oltre soglia', time(t.solo_valide), time(t.tutte), t.effetto.calcolabile ? effectDuration(t.effetto.tempo_oltre_soglia_secondi) : 'non calcolabile']);
          rows.push([t.soglia.nome + ': episodi', eps(t.solo_valide), eps(t.tutte), t.effetto.calcolabile ? (t.effetto.episodi >= 0 ? '+' : '') + num(t.effetto.episodi, 0) : 'non calcolabile']);
        });
        box.appendChild(makeTable('Raffronto di ' + sensor.nome, ['Misura', 'Solo valide', 'Tutte le letture', 'Effetto delle escluse'], rows, [1, 2, 3]));
        box.appendChild(el('p', { 'class': 'base' }, 'Base: ' + periodLine(c.solo_valide.base) + ' · metodo ' + r.metodo + ' (su copertura v1 e superamenti v1) · solo valide: '
          + num(c.solo_valide.base.letture_valide, 0) + ' letture, di cui con l\'ora di arrivo ' + num(c.solo_valide.base.letture_ora_arrivo || 0, 0) + ' · tutte le letture: '
          + num(c.tutte.base.letture_usate, 0) + ' letture, di cui con l\'ora di arrivo ' + num(c.tutte.base.letture_ora_arrivo || 0, 0)));
      }).catch(function (e) { done = false; box.textContent = 'Non si riesce a caricare il raffronto: ' + e.message; });
    });
    return d;
  }

  // ---- «letture escluse» ----
  function excludedBlock(r) {
    var a = el('article', { 'class': 'blocco' });
    a.appendChild(el('h3', null, r.nome));
    a.appendChild(family('escluse'));
    if (!r.calcolabile) {
      a.appendChild(el('p', { 'class': 'nonc' }, 'Non calcolabile: ' + (r.motivo || '')));
      return a;
    }
    var l = r.letture;
    if (l.escluse === 0) {
      a.appendChild(el('p', null, 'Nessuna lettura esclusa in questo periodo (' + num(l.totali, 0) + (l.totali === 1 ? ' lettura' : ' letture') + ' in tutto): è un risultato certo.'));
    } else {
      a.appendChild(el('p', null, num(l.escluse, 0) + (l.escluse === 1 ? ' lettura esclusa' : ' letture escluse') + ' su ' + num(l.totali, 0) + ' (' + pct(l.quota_escluse_pct) + ' % del totale): '
        + num(l.da_verificare, 0) + ' da verificare e ' + num(l.rifiutate, 0) + ' rifiutate.'));
      var rows = Object.keys(MOTIVI).map(function (k) { return [MOTIVI[k], num(r.per_motivo[k] || 0, 0)]; });
      Object.keys(r.per_motivo).forEach(function (k) { if (!MOTIVI[k]) rows.push([k, num(r.per_motivo[k], 0)]); });
      a.appendChild(makeTable('Letture escluse di ' + r.nome + ' per motivo', ['Motivo', 'Letture'], rows, [1]));
      if (r.serie_piu_lunga) {
        var s = r.serie_piu_lunga;
        a.appendChild(el('p', null, 'Serie più lunga di escluse una dopo l\'altra: ' + num(s.numero, 0) + ', dal ' + local(s.inizio_utc) + ' al ' + local(s.fine_utc) + '.'));
      }
      if (r.valori) {
        a.appendChild(el('p', null, 'Valore delle escluse: più basso ' + C.value(r.valori.minimo, r.unita) + ', più alto ' + C.value(r.valori.massimo, r.unita)
          + ', mediano ' + C.value(r.valori.mediano, r.unita) + ' (mediana: metodo del rango più vicino).'));
      }
      var dd = el('details');
      dd.appendChild(el('summary', null, 'Escluse per giorno (ora svizzera)'));
      dd.appendChild(makeTable('Letture escluse di ' + r.nome + ' per giorno', ['Giorno', 'Escluse', 'Da verificare', 'Rifiutate'],
        r.per_giorno.map(function (g) { return [dayLabel(g.giorno), num(g.escluse, 0), num(g.da_verificare, 0), num(g.rifiutate, 0)]; }), [1, 2, 3]));
      a.appendChild(dd);
      var dh = el('details');
      dh.appendChild(el('summary', null, 'Escluse per ora del giorno (ora svizzera)'));
      dh.appendChild(makeTable('Letture escluse di ' + r.nome + ' per ora del giorno', ['Ora', 'Escluse'],
        r.per_ora.map(function (o) { return [two(o.ora) + ':00', num(o.escluse, 0)]; }), [1]));
      a.appendChild(dh);
    }
    a.appendChild(el('p', { 'class': 'base' }, 'Base: ' + periodLine(r.base) + ' · letture ' + num(r.base.letture_totali, 0) + ' (' + num(r.base.letture_valide, 0) + ' valide, '
      + num(r.base.letture_escluse, 0) + ' escluse) · metodo ' + r.metodo + oraText(r.base)));
    return a;
  }

  function discardBlock(r) {
    var a = el('article', { 'class': 'blocco' });
    a.appendChild(el('h3', null, 'Messaggi scartati (non sono diventati letture)'));
    a.appendChild(family('escluse'));
    a.appendChild(el('p', null, num(r.totale, 0) + (r.totale === 1 ? ' messaggio scartato' : ' messaggi scartati') + ' in questo periodo.'));
    var rows = Object.keys(SCARTI).map(function (k) { return [SCARTI[k], num(r.per_motivo[k] || 0, 0)]; });
    a.appendChild(makeTable('Messaggi scartati per motivo', ['Motivo', 'Messaggi'], rows, [1]));
    var dd = el('details');
    dd.appendChild(el('summary', null, 'Scartati per giorno (ora svizzera)'));
    dd.appendChild(makeTable('Messaggi scartati per giorno', ['Giorno', 'Messaggi'], r.per_giorno.map(function (g) { return [dayLabel(g.giorno), num(g.totale, 0)]; }), [1]));
    a.appendChild(dd);
    a.appendChild(el('p', { 'class': 'piccolo' }, 'Il contenuto dei messaggi scartati non è in questa pagina: lo può leggere chi gestisce il programma, con la chiave se è impostata, dall\'interfaccia di lettura del programma.'));
    a.appendChild(el('p', { 'class': 'base' }, 'Base: ' + periodLine(r.base) + ' · metodo ' + r.metodo + ' · conta il momento di arrivo del messaggio'));
    return a;
  }

  // ---- «confronto con il modello» ----
  var modelli = null, modello = null;
  function totalsRow(label, t, partial) {
    return [label, (partial ? 'parziale: ' : '') + kwh(t.misurato_kwh), kwh(t.modello_kwh), kwh(t.scarto_kwh), pctText(t.scarto_pct)];
  }
  function seriesBlock(s) {
    var sec = el('section', { 'class': 'serie-confronto', 'aria-label': 'Confronto: ' + s.etichetta });
    sec.appendChild(el('h4', null, s.etichetta === 'solo valide' ? 'Solo valide' : 'Tutte le letture'));
    sec.appendChild(el('p', { 'class': 'ore-usate' }, 'Ore usate: ' + num(s.ore_usate, 0) + ' su ' + num(s.ore_del_periodo, 0)));
    var t = s.totale || s.totale_parziale;
    if (t) {
      sec.appendChild(makeTable('Totale ' + s.etichetta, ['', 'Totale misurato', 'Modello sulle stesse ore', 'Scarto', 'Scarto in percento del modello'], [totalsRow(s.totale ? 'Totale' : 'Parziale', t, !s.totale)], [1, 2, 3, 4]));
    }
    if (!s.calcolabile) sec.appendChild(el('p', { 'class': 'nonc' }, (s.totale ? '' : 'Totale non calcolabile. ') + (s.motivo || '')));
    // per day (the same numbers for each local day)
    var dd = el('details');
    dd.appendChild(el('summary', null, 'Per giorno (ora svizzera): ' + s.etichetta));
    dd.appendChild(makeTable('Confronto per giorno, ' + s.etichetta, ['Giorno', 'Ore usate', 'Misurato', 'Modello sulle stesse ore', 'Scarto', 'Scarto in percento'],
      s.per_giorno.map(function (g) {
        var x = g.totale || g.totale_parziale;
        return [dayLabel(g.giorno), num(g.ore_usate, 0) + ' su ' + num(g.ore_del_giorno, 0),
          x ? (g.totale ? '' : 'parziale: ') + kwh(x.misurato_kwh) : 'non calcolabile', x ? kwh(x.modello_kwh) : '—', x ? kwh(x.scarto_kwh) : '—', x ? pctText(x.scarto_pct) : '—'];
      }), [1, 2, 3, 4, 5]));
    sec.appendChild(dd);
    // statistics of the hourly difference
    var st = s.scarto_orario;
    function row(label, x) { return [label, num(x.ore, 0), x.media_kwh === null ? '—' : kwh(x.media_kwh), x.mediana_kwh === null ? '—' : kwh(x.mediana_kwh),
      x.p10_kwh === null ? '—' : kwh(x.p10_kwh), x.p90_kwh === null ? '—' : kwh(x.p90_kwh), num(x.ore_sopra_il_modello, 0), num(x.ore_sotto_il_modello, 0)]; }
    sec.appendChild(makeTable('Scarto orario (misurato meno modello), ' + s.etichetta, ['Ore considerate', 'Ore', 'Media', 'Mediana', '10° percentile', '90° percentile', 'Ore sopra il modello', 'Ore sotto il modello'],
      [row('Tutte le ore usate', st.ore_usate), row('Ore senza letture escluse', st.ore_senza_escluse), row('Ore con almeno una lettura esclusa', st.ore_con_escluse)], [1, 2, 3, 4, 5, 6, 7]));
    return sec;
  }
  function limitsBlock(limiti) {
    var s = el('section', { 'class': 'limiti', 'aria-labelledby': 'titolo-limiti' });
    s.appendChild(el('h4', { id: 'titolo-limiti' }, 'Limiti di questo confronto'));
    var ul = el('ul');
    limiti.forEach(function (t) { ul.appendChild(el('li', null, t)); });
    s.appendChild(ul);
    return s;
  }
  function confrontBlock(r) {
    var a = el('article', { 'class': 'blocco' });
    var m = r.modello;
    a.appendChild(el('h3', null, 'Misurato e previsto: ' + m.nome));
    a.appendChild(family('raffronto'));
    a.appendChild(el('p', { 'class': 'piccolo' }, 'Modello con l\'ora ' + m.ora_del_modello + '. Sensori: ' + m.sensori.map(C.nomeSensore).join(', ') + ' ('
      + (m.tipo === 'CONTATORE' ? 'contatori in kWh' : 'potenze') + ').'));
    // v0.4.40 (design 22.2) · the format of the model file, recognised by the program and declared in every result
    if (m.formato_frase) a.appendChild(el('p', { 'class': 'piccolo formato-modello' }, m.formato_frase));
    if (!r.calcolabile) {
      a.appendChild(el('p', { 'class': 'nonc' }, 'Non calcolabile: ' + (r.motivo || '')));
    } else {
      a.appendChild(el('p', { 'class': 'ore-usate-base' }, 'Il modello conta solo le ore in cui il misurato è calcolabile (le stesse ore). Ore del periodo: ' + num(r.base.ore_del_periodo, 0) + '.'));
      a.appendChild(seriesBlock(r.solo_valide));
      a.appendChild(seriesBlock(r.tutte_le_letture));
      var e = r.effetto_delle_escluse;
      var p = el('p', { 'class': 'effetto' });
      p.appendChild(el('strong', null, 'Effetto delle escluse: '));
      p.appendChild(document.createTextNode(e.calcolabile
        ? 'ore usate ' + (e.ore_usate >= 0 ? '+' : '') + num(e.ore_usate, 0) + ', scarto ' + (parseFloat(e.scarto_kwh) >= 0 ? '+' : '') + kwh(e.scarto_kwh)
          + (e.scarto_pct_punti === null ? '' : ', ' + (e.scarto_pct_punti >= 0 ? '+' : '') + num(e.scarto_pct_punti, 1) + ' punti percentuali') + '. ' + (e.motivo || '')
        : 'non calcolabile. ' + (e.motivo || '')));
      a.appendChild(p);
      a.appendChild(el('p', { 'class': 'piccolo' }, 'Ore che contengono almeno una lettura esclusa: ' + num(r.ore_con_escluse, 0) + '.'));
      a.appendChild(el('p', { 'class': 'base' }, 'Base: ' + periodLine(r.base) + ' · ore usate (solo valide) ' + num(r.base.ore_usate, 0) + ' su ' + num(r.base.ore_del_periodo, 0) + ' · metodo ' + r.metodo
        + ' · file ' + m.file + ', colonna ' + m.colonna + oraText(r.base)));
    }
    a.appendChild(limitsBlock(r.limiti));
    return a;
  }

  // ---- loading of the views ----
  var view = 'letture';
  var VISTE = { letture: 'Adesso', grafici: 'Grafici', analisi: 'Qualità dei dati', escluse: 'Letture scartate', confronto: 'Misurato e previsto', verdetto: 'Misure contro modello', impostazioni: 'Impostazioni' };   // v0.4.42: «Misure contro modello» (verdetto.js)
  var PERIODI = { oggi: 'Oggi', ieri: 'Ieri', '7': 'Ultimi 7 giorni', '30': 'Ultimi 30 giorni' };
  function periodoNome() { return PERIODI[periodo] || periodo; }
  function setStatus(prefix, ok, text) {
    var st = document.getElementById(prefix + '-stato');
    st.className = ok ? 'piccolo' : 'errore-analisi'; st.textContent = text;
  }
  function setPeriod(prefix, r) {
    document.getElementById(prefix + '-periodo').textContent = 'Periodo: dal ' + dayText(r[0]) + ' al ' + dayText(new Date(r[1].getTime() - 1)) + ' (giorni interi, ora di questo computer).';
  }
  // v0.4.34 (accessibilita 11) · the live region of the view says WHICH period is shown, at the start and at the end of every loading (a change of period, a click on «Aggiorna»)
  function startAt(prefix, r) { setStatus(prefix, true, 'Caricamento: ' + periodoNome() + '…'); }
  function doneAt(prefix, r) {
    var n = new Date();
    setStatus(prefix, true, 'Aggiornato alle ' + two(n.getHours()) + ':' + two(n.getMinutes()) + '. ' + periodoNome() + ', dal ' + dayText(r[0]) + ' al ' + dayText(new Date(r[1].getTime() - 1)) + '.');
  }

  function loadAnalisi() {
    var r = range(), ticket = ++loading;
    var body = document.getElementById('analisi-corpo');
    setPeriod('analisi', r); startAt('analisi', r);
    get('/pagina/analisi/riepilogo?' + query(r)).then(function (j) {
      if (ticket !== loading) return;
      body.textContent = '';
      if (j.sensori.length === 0) body.appendChild(el('p', { 'class': 'piccolo' }, 'Nessun sensore nella configurazione.'));
      if (C.collegare) body.appendChild(C.collegare.sezioni(r));   // v0.4.41 (design 23.6): «Albero dei contatori» and «Coerenza potenza–contatore», before the sensors, only if there are links
      j.sensori.forEach(function (s) { body.appendChild(sensorBlock(s, r)); });
      doneAt('analisi', r);
    }).catch(function (e) { if (ticket === loading) setStatus('analisi', false, 'L\'analisi non si può caricare in questo momento: ' + e.message); });
  }

  // v0.4.34 (prestazioni 2) · ONE request for all the sensors and the discarded messages (it used to be one for each sensor, plus the state)
  function loadEscluse() {
    var r = range(), ticket = ++loading;
    var body = document.getElementById('escluse-corpo');
    setPeriod('escluse', r); startAt('escluse', r);
    get('/pagina/analisi/escluse/riepilogo?' + query(r)).then(function (all) {
      if (ticket !== loading) return;
      body.textContent = '';
      if (all.sensori.length === 0) body.appendChild(el('p', { 'class': 'piccolo' }, 'Nessun sensore nella configurazione.'));
      all.sensori.forEach(function (x) { body.appendChild(excludedBlock(x)); });
      body.appendChild(discardBlock(all.scarti));
      doneAt('escluse', r);
    }).catch(function (e) { if (ticket === loading) setStatus('escluse', false, 'Le letture escluse non si possono caricare in questo momento: ' + e.message); });
  }

  // v0.4.34 (accessibilita 3) · the buttons of the models are made only when the list of the models changes; choosing one only changes «aria-pressed», so the focus stays where it is
  var sceltaCodici = '';
  function loadConfronto() {
    var r = range(), ticket = ++loading;
    var body = document.getElementById('confronto-corpo'), choice = document.getElementById('confronto-scelta');
    setPeriod('confronto', r); startAt('confronto', r);
    var first = modelli === null ? get('/pagina/analisi/modelli').then(function (j) { modelli = j; }) : Promise.resolve();
    first.then(function () {
      if (ticket !== loading) return null;
      if (modelli.modelli.length === 0) {
        choice.textContent = ''; sceltaCodici = '';
        body.textContent = '';
        body.appendChild(el('p', null, 'Nessun modello di riferimento è dichiarato nella configurazione del programma. Chi gestisce il programma ne può aggiungere uno seguendo le istruzioni che accompagnano il programma.'));
        body.appendChild(limitsBlock(modelli.limiti));
        doneAt('confronto', r);
        return null;
      }
      if (!modello || !modelli.modelli.some(function (m) { return m.codice === modello; })) modello = modelli.modelli[0].codice;
      var codes = modelli.modelli.map(function (m) { return m.codice; }).join('|');
      if (codes !== sceltaCodici) {
        var active = document.activeElement, keep = active && active.getAttribute ? active.getAttribute('data-modello') : null;
        sceltaCodici = codes;
        choice.textContent = '';
        modelli.modelli.forEach(function (m) {
          var b = el('button', { type: 'button', 'class': 'periodo', 'data-modello': m.codice, 'aria-pressed': 'false' }, m.nome);
          b.addEventListener('click', function () { modello = m.codice; loadConfronto(); });
          choice.appendChild(b);
        });
        if (keep !== null) {
          var again = Array.prototype.filter.call(choice.querySelectorAll('button'), function (x) { return x.getAttribute('data-modello') === keep; })[0];
          if (again) again.focus();
        }
      }
      Array.prototype.forEach.call(choice.querySelectorAll('button'), function (b) { b.setAttribute('aria-pressed', b.getAttribute('data-modello') === modello ? 'true' : 'false'); });
      return get('/pagina/analisi/confronto?modello=' + encodeURIComponent(modello) + '&' + query(r));
    }).then(function (j) {
      if (!j || ticket !== loading) return;
      body.textContent = '';
      body.appendChild(confrontBlock(j));
      doneAt('confronto', r);
    }).catch(function (e) { if (ticket === loading) setStatus('confronto', false, 'Il confronto non si può caricare in questo momento: ' + e.message); });
  }

  // Views and period buttons (real buttons: keyboard works).
  var LOADERS = { analisi: loadAnalisi, escluse: loadEscluse, confronto: loadConfronto };
  var started = { analisi: false, escluse: false, confronto: false };
  function show(name) {
    view = name;
    ['letture', 'grafici', 'analisi', 'escluse', 'confronto', 'verdetto', 'impostazioni'].forEach(function (v) {
      document.getElementById('vista-' + v).hidden = v !== name;
      document.getElementById('b-' + v).setAttribute('aria-pressed', v === name ? 'true' : 'false');
    });
    if (C.vistaInVista) C.vistaInVista();   // v0.4.38 (design 20.F): on a narrow screen the row of the views scrolls sideways and the chosen view is brought into sight
    try { history.replaceState(null, '', name === 'letture' ? location.pathname + location.search : '#' + name); } catch (e) { /* not important */ }
    C.titolo(name === 'letture' ? '' : VISTE[name]);
    C.annuncia('Vista aperta: ' + VISTE[name] + '.');
    if (C.impostazioni && C.impostazioni.aggiornaVista) C.impostazioni.aggiornaVista();   // v0.4.43.3 (RR-27): leaving «Impostazioni» with unsaved changes is warned (the changes stay: the view is only hidden)
    if (name === 'letture') C.riprendi();   // the readings are asked again at once when this view is looked at again (and only then)
    if (name === 'impostazioni') { if (C.impostazioni) C.impostazioni.apri(); }   // v0.4.35: always read again when opened (the configuration may have changed)
    else if (LOADERS[name] && !started[name]) { started[name] = true; LOADERS[name](); }
    // v0.4.40 (design 22.1) · the view «Grafici» asks the program only while it is open
    if (C.grafici) { if (name === 'grafici') C.grafici.apri(); else C.grafici.chiudi(); }
    // v0.4.42 (design 24.6) · «Misure contro modello» (verdetto.js) asks the program when it is opened the first time and when the person chooses a model or a period
    if (name === 'verdetto' && C.verdetto) C.verdetto.apri();
  }
  C.mostra = show;   // v0.4.35 · impostazioni.js opens a view (for example «Adesso» after the first sensor)
  C.vistaAperta = function () { return view; };
  ['letture', 'grafici', 'analisi', 'escluse', 'confronto', 'verdetto', 'impostazioni'].forEach(function (v) {
    document.getElementById('b-' + v).addEventListener('click', function () { show(v); });
  });
  Array.prototype.forEach.call(document.querySelectorAll('button.aggiorna'), function (b) {
    b.addEventListener('click', function () { if (LOADERS[view]) { C.annuncia('Aggiornamento richiesto: ' + VISTE[view] + ', ' + periodoNome() + '.'); LOADERS[view](); } });
  });
  Array.prototype.forEach.call(document.querySelectorAll('button[data-periodo]'), function (b) {
    b.addEventListener('click', function () {
      periodo = b.getAttribute('data-periodo');
      Array.prototype.forEach.call(document.querySelectorAll('button[data-periodo]'), function (o) { o.setAttribute('aria-pressed', o.getAttribute('data-periodo') === periodo ? 'true' : 'false'); });
      C.annuncia('Periodo scelto: ' + periodoNome() + '.');
      // the other views are loaded again when they are opened
      started.analisi = started.escluse = started.confronto = false; started[view] = true;
      LOADERS[view]();
    });
  });
  // v0.4.41 · what the sections of the links between sensors (collegare.js) use of this view: one way of making tables, labels of the families, dates and periods
  C.analisi = { tabella: makeTable, famiglia: family, query: query, giorno: dayLabel, mese: monthLabel, ore: hours };
  var hash = location.hash.replace(/^#/, '');
  if (hash.indexOf('confronto=') === 0) { modello = decodeURIComponent(hash.slice(10)); show('confronto'); }
  else if (LOADERS[hash] || hash === 'impostazioni' || hash === 'grafici') show(hash);
})();
