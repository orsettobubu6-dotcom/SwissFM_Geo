// v0.4.41 (design 23.2, 23.3, 23.6) - the links between sensors on the page: in «Qualità dei dati» the sections «Albero dei contatori» (the tree, the balance of the last whole
// day, the balance per day and per month with its comparison) and «Coerenza potenza–contatore»; in the enlarged tile of «Grafici» the line of a main counter.
// Read-only. Every number, verdict, finding and note comes from the program («albero v1», «bilancio v1», «coerenza v1»): the page formats and lays out, it computes nothing.
'use strict';
(function () {
  var C = window.PaginaComune, el = C.el, svg = C.svg, num = C.num, get = C.get;
  var NC = 'non calcolabile';
  var fine = C.valueFine;   // v0.4.41 (design 23.10, 11a): three decimals below 10, one from 10 up
  function A() { return C.analisi; }
  function quantita(v, unita) { return v === null || v === undefined ? NC : fine(v, unita); }
  function conSegno(v, unita) { return v === null || v === undefined ? NC : (parseFloat(v) > 0 ? '+' : '') + fine(v, unita); }
  function pct(v) { return v === null || v === undefined ? '—' : num(v, 1) + ' %'; }
  function giorno(s) { var p = String(s).split('-'); return p.length === 3 ? p[2] + '.' + p[1] + '.' + p[0] : p.length === 2 ? p[1] + '.' + p[0] : s; }
  // shape AND word: full circle = fine, triangle = to check, diamond = a finding of inconsistency, empty circle = not computable (nothing is wrong: it cannot be said)
  function forma(tipo) {
    var s = svg('svg', { 'class': 'forma', width: 20, height: 20, viewBox: '0 0 22 22', 'aria-hidden': 'true', focusable: 'false', 'data-forma': tipo });
    if (tipo === 'cerchio') s.appendChild(svg('circle', { cx: 11, cy: 11, r: 9, fill: 'var(--ok)' }));
    else if (tipo === 'triangolo') s.appendChild(svg('polygon', { points: '11,2 21,20 1,20', fill: 'var(--attenzione)' }));
    else if (tipo === 'rombo') s.appendChild(svg('polygon', { points: '11,1 21,11 11,21 1,11', fill: 'var(--critico)' }));
    else s.appendChild(svg('circle', { cx: 11, cy: 11, r: 8, fill: 'none', stroke: 'var(--tenue)', 'stroke-width': 2 }));
    return s;
  }
  var FORME_ESITO = { COERENTI: 'cerchio', DA_CONTROLLARE: 'triangolo', NON_CALCOLABILE: 'vuoto' };
  function esito(codice, parola) {
    var e = el('span', { 'class': 'esito', 'data-esito': codice });
    e.appendChild(forma(FORME_ESITO[codice] || 'vuoto')); e.appendChild(el('span', null, parola));
    return e;
  }
  function rilievo(r) {
    var p = el('p', { 'class': 'rilievo', 'data-rilievo': r.codice });
    p.appendChild(forma(r.codice === 'SOTTOCONTATORI_SUPERANO' ? 'rombo' : 'triangolo')); p.appendChild(el('span', null, r.frase));
    return p;
  }
  // the cell of the notes of a row of the balance: findings first (shape and words), then the notes of the program
  function noteCella(p) {
    var d = el('div');
    (p.rilievi || []).forEach(function (r) { d.appendChild(rilievo(r)); });
    (p.note || []).forEach(function (t) { d.appendChild(el('p', { 'class': 'nota-bilancio' }, t)); });
    return d.childNodes.length ? d : '';
  }
  function totaleVoce(v, unita) {
    if (v.calcolabile) return quantita(v.totale, unita);
    return v.parziale ? NC + ' (parziale: ' + fine(v.totale_parziale, unita) + ')' : NC;
  }
  // the share of a sub-counter is the program's (quota_pct); empty when the balance of the period is not computable
  function quotaVoce(p, v) { return !p.calcolabile ? '' : pct(v.quota_pct); }

  // ---------------- the tree with the numbers of the last whole day ----------------
  function alberoDi(radice, tutti, ultimo) {
    function nodo(n) {
      var li = el('li', { 'data-contatore': n.codice, 'data-livello': String(n.livello) });
      var riga = el('div', { 'class': 'albero-voce' });
      riga.appendChild(el('span', { 'class': 'albero-nome' }, n.nome));
      var b = n.bilancio, sopra = tutti.filter(function (x) { return x.codice === n.padre; })[0];
      // the number next to a counter: its consumption of the last whole day, from the balance of its parent (or from its own when it is a root)
      var voce = null;
      if (sopra && sopra.bilancio) voce = sopra.bilancio.sottocontatori.filter(function (v) { return v.codice === n.codice; })[0];
      else if (b) voce = b.principale;
      if (voce) riga.appendChild(el('span', { 'class': 'albero-numero' }, totaleVoce(voce, n.unita) + (sopra && sopra.bilancio && quotaVoce(sopra.bilancio, voce) ? ' · ' + quotaVoce(sopra.bilancio, voce) + ' del principale' : '')));
      li.appendChild(riga);
      // v0.4.42 (SP-1): a counter that is not calculable for the day says why right under its name (e.g. «ha letture solo dalle 12:00»): never a number with a coverage of 100 %
      if (voce && !voce.calcolabile && voce.motivo) li.appendChild(el('p', { 'class': 'nota-bilancio' }, voce.motivo));
      var figli = tutti.filter(function (x) { return x.padre === n.codice; });
      if (figli.length) {
        var ul = el('ul');
        figli.forEach(function (f) { ul.appendChild(nodo(f)); });
        var resto = el('li', { 'class': 'albero-resto', 'data-resto-di': n.codice });
        var rr = el('div', { 'class': 'albero-voce' });
        rr.appendChild(el('span', { 'class': 'albero-nome' }, 'Resto (non attribuito)'));
        rr.appendChild(el('span', { 'class': 'albero-numero' }, !b ? '—' : b.calcolabile ? quantita(b.resto, n.unita) + (b.quota_pct === null ? '' : ' · ' + pct(b.quota_pct) + ' del principale') : NC));
        resto.appendChild(rr);
        if (b && !b.calcolabile && b.motivo) resto.appendChild(el('p', { 'class': 'nota-bilancio' }, b.motivo));
        if (b) { var nc = noteCella(b); if (nc) resto.appendChild(nc); }
        ul.appendChild(resto); li.appendChild(ul);
      }
      return li;
    }
    var ul = el('ul', { 'class': 'albero', 'aria-label': 'Albero di ' + radice.nome + (ultimo ? ', giorno ' + giorno(ultimo.periodo) : '') });
    ul.appendChild(nodo(radice));
    return ul;
  }

  // ---------------- the balance per day and per month of one main counter ----------------
  function parteBilancio(r) {
    var T = A(), isDay = r.passo === 'giorno', first = isDay ? 'Giorno' : 'Mese';
    var sec = el('section', { 'class': 'bilancio-passo', 'aria-label': 'Bilancio ' + (isDay ? 'per giorno' : 'per mese') + ' di ' + r.nome });
    sec.appendChild(el('h5', null, isDay ? 'Per giorno (ora svizzera)' : 'Per mese (ora svizzera, mesi interi)'));
    sec.appendChild(T.famiglia('certi'));
    var righe = [];
    r.periodi.forEach(function (p) {
      var g = giorno(p.periodo);
      righe.push({ cls: 'voce-principale', celle: [g, 'Principale: ' + p.principale.nome, totaleVoce(p.principale, r.unita), '', pct(p.principale.copertura_pct), p.principale.calcolabile ? '' : (p.principale.motivo || '')] });
      p.sottocontatori.forEach(function (v) {
        righe.push({ cls: 'voce-figlio', celle: [g, '└ ' + v.nome, totaleVoce(v, r.unita), quotaVoce(p, v), pct(v.copertura_pct), v.calcolabile ? '' : (v.motivo || '')] });
      });
      var note = p.calcolabile ? noteCella(p) : (p.motivo || '');
      righe.push({ cls: 'voce-resto', celle: [g, 'Resto (non attribuito)', p.calcolabile ? quantita(p.resto, r.unita) : NC, p.calcolabile ? pct(p.quota_pct) : '', '', note] });
    });
    var w = T.tabella('Bilancio ' + (isDay ? 'per giorno' : 'per mese') + ' di ' + r.nome, [first, 'Voce', 'Consumo', 'Quota del principale', 'Copertura', 'Note'], righe.map(function (x) { return x.celle; }), [2, 3, 4]);
    Array.prototype.forEach.call(w.querySelectorAll('tbody tr'), function (tr, k) { tr.classList.add(righe[k].cls); tr.children[1].classList.add(righe[k].cls); });
    sec.appendChild(w);
    // family «raffronto»: the same balance with all the readings, side by side
    var cf = el('div', { 'class': 'totali-raffronto' });
    cf.appendChild(T.famiglia('raffronto'));
    cf.appendChild(T.tabella('Raffronto del resto ' + (isDay ? 'per giorno' : 'per mese') + ' di ' + r.nome, [first, 'Resto, solo valide', 'Resto, tutte le letture', 'Effetto delle escluse'],
      r.raffronto.periodi.map(function (x) {
        return [giorno(x.periodo), quantita(x.solo_valide.resto, r.unita), quantita(x.tutte.resto, r.unita), x.effetto.calcolabile ? conSegno(x.effetto.resto, r.unita) : NC];
      }), [1, 2, 3]));
    sec.appendChild(cf);
    Array.prototype.forEach.call(sec.querySelectorAll('table'), function (t) { t.classList.add('schede'); });
    return sec;
  }
  function scatolaBilancio(n, range) {
    var d = el('details', { 'class': 'bilancio', 'data-contatore': n.codice });
    d.appendChild(el('summary', null, 'Bilancio per giorno e per mese'));
    var box = el('div', { 'class': 'bilancio-corpo' }); d.appendChild(box);
    var done = false;
    d.addEventListener('toggle', function () {
      if (!d.open || done) return;
      done = true; box.textContent = 'Caricamento…';
      var base = '/pagina/analisi/bilancio?codice=' + encodeURIComponent(n.codice) + '&' + A().query(range);
      get(base + '&passo=giorno').then(function (g) {
        return get(base + '&passo=mese').then(function (m) {
          box.textContent = '';
          box.appendChild(el('p', { 'class': 'piccolo' }, 'Calcolato adesso dai totali di ogni contatore, mai conservato. Resto = principale meno la somma dei sottocontatori diretti. Se anche un solo contatore non è calcolabile, il bilancio di quel periodo non si calcola: il resto non viene mai da dati parziali.'
            + ' Un resto negativo oltre ' + fine(g.tolleranza.assoluta, g.unita) + ' più il ' + num(g.tolleranza.percento, 0) + ' % del principale è un rilievo e resta scritto negativo.'));
          box.appendChild(parteBilancio(g));
          box.appendChild(parteBilancio(m));
          box.appendChild(el('p', { 'class': 'base' }, 'Base: metodo ' + g.metodo + ' su ' + g.metodo_totali + ' · sottocontatori diretti ' + num(g.sottocontatori.length, 0) + (g.resto_massimo_percento === null ? '' : ' · resto massimo atteso ' + pct(g.resto_massimo_percento)) + '.'));
        });
      }).catch(function (e) { done = false; box.textContent = 'Non si riesce a caricare il bilancio: ' + e.message; });
    });
    return d;
  }

  // ---------------- the coherence of one pair ----------------
  function parteCoerenza(r) {
    var T = A(), isDay = r.passo === 'giorno', first = isDay ? 'Giorno' : 'Mese';
    var sec = el('section', { 'class': 'coerenza-passo', 'aria-label': 'Coerenza ' + (isDay ? 'per giorno' : 'per mese') + ' di ' + r.potenza.nome });
    sec.appendChild(el('h5', null, isDay ? 'Per giorno (ora svizzera)' : 'Per mese (ora svizzera, mesi interi)'));
    sec.appendChild(T.tabella('Coerenza ' + (isDay ? 'per giorno' : 'per mese') + ' fra ' + r.potenza.nome + ' e ' + r.contatore.nome,
      [first, 'Energia dalla potenza', 'Energia dal contatore', 'Differenza', 'Copertura della potenza', 'Tolleranza', 'Esito', 'Note'],
      r.periodi.map(function (p) {
        var ep = p.energia_potenza !== null ? fine(p.energia_potenza, 'kWh') : p.energia_potenza_parziale !== null ? NC + ' (parziale: ' + fine(p.energia_potenza_parziale, 'kWh') + ')' : NC;
        var diff = p.differenza === null ? NC : conSegno(p.differenza, 'kWh') + (p.differenza_pct === null ? '' : ' (' + (p.differenza_pct > 0 ? '+' : '') + pct(p.differenza_pct) + ')');
        var tol = p.tolleranza === null ? '' : fine(p.tolleranza, 'kWh') + ' (' + pct(p.tolleranza_pct) + ' più ' + fine(r.regola.soglia_assoluta_kwh, 'kWh') + ')';
        return [giorno(p.periodo), ep, quantita(p.energia_contatore, 'kWh'), diff, pct(p.copertura_potenza_pct), tol, esito(p.esito, p.parola), p.motivo || ''];
      }), [1, 2, 3, 4, 5]));
    Array.prototype.forEach.call(sec.querySelectorAll('table'), function (t) { t.classList.add('schede'); });
    return sec;
  }
  function scatolaCoerenza(c, range) {
    var art = el('div', { 'class': 'albero-uno', 'data-potenza': c.potenza.codice });
    art.appendChild(el('h4', null, c.potenza.nome + ' e ' + c.contatore.nome));
    var d = el('details', { 'class': 'coerenza' });
    d.appendChild(el('summary', null, 'Coerenza per giorno e per mese'));
    var box = el('div', { 'class': 'coerenza-corpo' }); d.appendChild(box);
    var done = false;
    d.addEventListener('toggle', function () {
      if (!d.open || done) return;
      done = true; box.textContent = 'Caricamento…';
      var base = '/pagina/analisi/coerenza?codice=' + encodeURIComponent(c.potenza.codice) + '&' + A().query(range);
      get(base + '&passo=giorno').then(function (g) {
        return get(base + '&passo=mese').then(function (m) {
          box.textContent = '';
          box.appendChild(el('p', { 'class': 'piccolo' }, 'L\'energia dalla potenza è la somma di potenza per tempo fra una lettura valida e la seguente (la potenza letta vale fino alla lettura dopo; un buco non si attraversa). Si confronta con il consumo certo del contatore nello stesso periodo. È un rilievo: non cambia la qualità di nessuna lettura.'));
          box.appendChild(parteCoerenza(g));
          box.appendChild(parteCoerenza(m));
          box.appendChild(el('p', { 'class': 'base' }, 'Base: metodo ' + g.metodo + ' su ' + g.metodo_totali + ' · letture valide della potenza ' + num(g.base.letture_valide_potenza, 0) + ' · sotto il ' + num(g.regola.copertura_minima_pct, 0) + ' % di copertura della potenza l\'esito è «non calcolabile».'));
        });
      }).catch(function (e) { done = false; box.textContent = 'Non si riesce a caricare la coerenza: ' + e.message; });
    });
    art.appendChild(d);
    return art;
  }

  // ---------------- the two sections of «Qualità dei dati» (empty and hidden when there is no link) ----------------
  function sezioni(range) {
    var wrap = el('div', { id: 'collegare' }); wrap.hidden = true;
    get('/pagina/analisi/albero').then(function (j) {
      var T = A(), ultimo = j.ultimo_giorno_intero;
      var radici = j.contatori.filter(function (n) { return n.livello === 1; });
      if (radici.length) {
        var sa = el('section', { 'class': 'collegare', id: 'albero-contatori', 'aria-labelledby': 't-albero' });
        sa.appendChild(el('h3', { id: 't-albero', tabindex: '-1' }, 'Albero dei contatori'));
        sa.appendChild(T.famiglia('certi'));
        sa.appendChild(el('p', { 'class': 'piccolo' }, 'Ogni contatore principale con i suoi sottocontatori e il resto, cioè il consumo del principale che nessun sottocontatore ha misurato.'
          + (ultimo ? ' I numeri accanto ai nomi sono dell\'ultimo giorno intero, il ' + giorno(ultimo.periodo) + '.' : '')));
        radici.forEach(function (radice) {
          var uno = el('div', { 'class': 'albero-uno', 'data-contatore': radice.codice });   // v0.4.41 (23.10, 11b): no heading with the name of the main counter: the first row of the tree has it
          uno.appendChild(alberoDi(radice, j.contatori, ultimo));
          // one openable balance for every counter of this tree that has sub-counters
          j.contatori.filter(function (n) { return n.sottocontatori > 0 && (n.codice === radice.codice || discende(n, radice, j.contatori)); }).forEach(function (n) {
            if (n.codice !== radice.codice) uno.appendChild(el('p', { 'class': 'piccolo' }, 'Sotto: ' + n.nome));
            uno.appendChild(scatolaBilancio(n, range));
          });
          sa.appendChild(uno);
        });
        wrap.appendChild(sa);
      }
      if (j.coppie.length) {
        var sc = el('section', { 'class': 'collegare', id: 'coerenza-potenza', 'aria-labelledby': 't-coerenza' });
        sc.appendChild(el('h3', { id: 't-coerenza', tabindex: '-1' }, 'Coerenza potenza–contatore'));
        sc.appendChild(T.famiglia('raffronto'));
        sc.appendChild(el('p', { 'class': 'piccolo' }, 'Un sensore di potenza e il contatore di energia dello stesso circuito devono raccontare la stessa energia. L\'esito è in tre parole: «coerenti», «da controllare», «non calcolabile».'));
        j.coppie.forEach(function (c) { sc.appendChild(scatolaCoerenza(c, range)); });
        wrap.appendChild(sc);
      }
      wrap.hidden = wrap.childNodes.length === 0;
    }).catch(function (e) {
      wrap.hidden = false; wrap.textContent = '';
      wrap.appendChild(el('p', { 'class': 'errore-analisi' }, 'L\'albero dei contatori non si può caricare in questo momento: ' + e.message));
    });
    return wrap;
  }
  function discende(n, radice, tutti) {
    for (var x = n, giri = 0; x && giri < 10; giri++) {
      if (x.padre === radice.codice) return true;
      x = tutti.filter(function (y) { return y.codice === x.padre; })[0];
    }
    return false;
  }

  // ---------------- the enlarged tile of a main counter ----------------
  function apriBilancio(codice) {
    var giri = 0;
    C.mostra('analisi');
    (function cerca() {
      var sez = document.getElementById('albero-contatori'), uno = null;
      if (sez) Array.prototype.forEach.call(sez.querySelectorAll('details.bilancio'), function (x) { if (x.getAttribute('data-contatore') === codice) uno = x; });
      if (uno) {
        uno.open = true;
        var s = uno.querySelector('summary'); if (s) s.focus();
        try { uno.scrollIntoView({ block: 'start' }); } catch (e) { /* not important */ }
        return;
      }
      if (++giri < 60 && C.vistaAperta() === 'analisi') setTimeout(cerca, 250);
    })();
  }
  function rigaTessera(box, b, tessera) {
    var g = b.giorno;
    box.appendChild(el('h4', null, 'Bilancio dei sottocontatori'));
    box.appendChild(el('span', { 'class': 'famiglia fam-certi' }, 'Famiglia: dati certi'));
    var testo = g.calcolabile
      ? 'Resto dell\'ultimo giorno intero (' + giorno(g.periodo) + '): ' + fine(g.resto, b.unita) + (g.quota_pct === null ? '' : ' (' + pct(g.quota_pct) + ' del principale)') + '.'
      : 'Resto dell\'ultimo giorno intero (' + giorno(g.periodo) + '): ' + NC + '. ' + (g.motivo || '');
    box.appendChild(el('p', { id: 'dettaglio-resto' }, testo));
    (g.rilievi || []).forEach(function (r) { box.appendChild(rilievo(r)); });
    var p = el('p'), bt = el('button', { type: 'button', 'class': 'collegamento', id: 'dettaglio-apri-bilancio' }, 'Apri il bilancio in «Qualità dei dati»');
    bt.addEventListener('click', function () { apriBilancio(tessera.codice); });
    p.appendChild(bt); box.appendChild(p);
  }

  C.collegare = { sezioni: sezioni, rigaTessera: rigaTessera, apriBilancio: apriBilancio };
})();
