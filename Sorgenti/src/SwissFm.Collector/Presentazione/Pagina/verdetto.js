// v0.4.42 (design 24.6) - the view «Misure contro modello». Read-only: it shows the verdict «verdetto v1» that the PROGRAM calculated (the rules live in the library SwissFm.Analisi,
// never here); the only thing decided here is the choice of the period in whole Swiss days (Europe/Zurich, whatever the time zone of this computer: v0.4.42, correction SP-2). Shape, big word and sentence for the verdict (never colour
// alone); a small chart of the counted months (or days): measured with a solid line, the model with short dashes, as in «Grafici»; the table with its CSV; the hints; the limits.
'use strict';
(function () {
  var C = window.PaginaComune;
  if (!C) return;
  var el = C.el, svg = C.svg, num = C.num, two = C.two, get = C.get;
  var modelli = null, modello = null, intervallo = '12m', aperta = false, biglietto = 0, sceltaCodici = '';   // «aperta»: the view was opened at least once
  var NOMI = { '30g': 'Ultimi 30 giorni', '12m': 'Ultimi 12 mesi', anno: 'Anno civile scorso', libero: 'Personalizzato' };
  var stato = document.getElementById('verdetto-stato'), corpo = document.getElementById('verdetto-corpo'), scelta = document.getElementById('verdetto-modelli');
  var libero = document.getElementById('verdetto-libero'), dal = document.getElementById('verdetto-dal'), al = document.getElementById('verdetto-al');

  // v0.4.42 (SP-2) · Days and months are Swiss calendar days (design 24.2.2): the period is built in Europe/Zurich, never in the time zone of this computer. The Swiss wall clock of an
  // instant comes from Intl.DateTimeFormat (a zone, not a number format); the midnight of a Swiss civil date is found from its offset (a midnight never falls in the gap of the clock change).
  var FUSO = 'Europe/Zurich';
  var fmtZurigo = new Intl.DateTimeFormat('en-CA', { timeZone: FUSO, year: 'numeric', month: 'numeric', day: 'numeric', hour: 'numeric', minute: 'numeric', second: 'numeric', hourCycle: 'h23' });
  function zurigo(ms) {   // the Swiss wall clock of an instant: {y, m (0-11), d, h, mi}
    var o = {}; fmtZurigo.formatToParts(new Date(ms)).forEach(function (p) { if (p.type !== 'literal') o[p.type] = parseInt(p.value, 10); });
    return { y: o.year, m: o.month - 1, d: o.day, h: o.hour % 24, mi: o.minute, s: o.second };
  }
  function scarto(ms) {   // Swiss wall clock (read as UTC) minus the instant, in milliseconds
    var z = zurigo(ms); return Date.UTC(z.y, z.m, z.d, z.h, z.mi, z.s) - (ms - ((ms % 1000) + 1000) % 1000);
  }
  function iso(d) { return d.toISOString().replace(/\.\d{3}Z$/, 'Z'); }
  // «y-m-d» of a Date that is a Swiss midnight (or any instant): the Swiss civil date
  function giornoTesto(d) { var z = zurigo(d.getTime()); return two(z.d) + '.' + two(z.m + 1) + '.' + z.y; }
  function campoZ(z) { return z.y + '-' + two(z.m + 1) + '-' + two(z.d); }
  function campo(d) { return campoZ(zurigo(d.getTime())); }
  function mezzanotte(y, m, d) {   // 00:00 of the Swiss civil date (month 0-11; days and months out of range roll over), as an instant
    var base = Date.UTC(y, m, d, 0, 0, 0), t = base - scarto(base);
    t = base - scarto(t);
    return new Date(t);
  }
  function oggi() { return zurigo(Date.now()); }
  // the period: whole Swiss days; «a» is the midnight after the last day (the program never goes beyond now)
  function periodo() {
    var n = oggi(), y = n.y, m = n.m, d = n.d;
    if (intervallo === '30g') return [mezzanotte(y, m, d - 29), mezzanotte(y, m, d + 1)];
    if (intervallo === 'anno') return [mezzanotte(y - 1, 0, 1), mezzanotte(y, 0, 1)];
    if (intervallo === 'libero') {
      var p = /^(\d{4})-(\d{2})-(\d{2})$/.exec(dal.value || ''), q = /^(\d{4})-(\d{2})-(\d{2})$/.exec(al.value || '');
      if (!p || !q) return null;
      var a = mezzanotte(+p[1], +p[2] - 1, +p[3]), b = mezzanotte(+q[1], +q[2] - 1, +q[3] + 1);
      return b > a ? [a, b] : null;
    }
    return [mezzanotte(y, m - 11, 1), mezzanotte(y, m, d + 1)];
  }
  function query(r) { return 'modello=' + encodeURIComponent(modello) + '&da=' + encodeURIComponent(iso(r[0])) + '&a=' + encodeURIComponent(iso(r[1])); }
  function pct(v) { if (v === null || v === undefined) return '—'; var n = parseFloat(v); return (n > 0 ? '+' : '') + num(n, 1, true) + ' %'; }
  function pctPos(v) { return v === null || v === undefined ? '—' : num(v, 1, true) + ' %'; }
  function kwh(v) { return v === null || v === undefined ? '—' : num(v, 3, true) + ' kWh'; }
  function nomePeriodo(p, mese) { var s = String(p.nome).split('-'); return mese ? s[1] + '.' + s[0] : s[2] + '.' + s[1] + '.' + s[0]; }
  function setStato(ok, text) { stato.className = ok ? 'piccolo' : 'errore-analisi'; stato.textContent = text; }

  // the verdict: shape (full circle = coerente, triangle = da rivedere, empty circle = non calcolabile), big word, sentence
  function esito(j) {
    var box = el('div', { 'class': 'verdetto-esito', 'data-esito': j.esito });
    box.appendChild(C.shape(j.esito === 'COERENTE' ? true : j.esito === 'DA_RIVEDERE' ? false : 'fare'));
    var w = j.parola.charAt(0).toUpperCase() + j.parola.slice(1);
    box.appendChild(el('span', { 'class': 'verdetto-parola' }, w));
    return box;
  }
  function metriche(j) {
    var rows = [j.mensile, j.giornaliero].map(function (r) {
      var mese = r.risoluzione === 'mese';
      return [mese ? 'Totali mensili' : 'Totali giornalieri' + (r.provvisorio ? ' (limiti provvisori)' : ''),
        num(r.contati, 0) + ' (ne servono ' + num(r.minimo, 0) + ')',
        pct(r.nmbe_pct) + ' (limite ±' + num(r.limite_nmbe_pct, 0) + ' %)',
        pctPos(r.cv_rmse_pct) + ' (limite ' + num(r.limite_cv_rmse_pct, 0) + ' %)',
        r.parola + (r.calcolabile ? '' : ': ' + (r.motivo || ''))];
    });
    var t = C.analisi.tabella('Le due misure contro i loro limiti', ['Giudizio', 'Periodi contati', 'Scarto medio (NMBE)', 'Dispersione (CV(RMSE))', 'Esito'], rows, [1, 2, 3]);
    Array.prototype.forEach.call(t.querySelectorAll('table'), function (x) { x.classList.add('schede'); });
    return t;
  }
  // v0.4.43.1 (design 26.3) · the coverage figures that the PROGRAM calculated, next to the verdict (nothing is calculated here)
  function copertura(j) {
    var c = j.copertura;
    if (!c) return null;
    var rows = [
      ['Ore del periodo (teoriche)', num(c.ore_teoriche, 0)],
      ['Ore comparabili (energia misurata certa)', num(c.ore_comparabili, 0)],
      ['Copertura oraria complessiva', pctPos(c.copertura_oraria_pct) + ' (soglia ' + num(c.soglia_complessiva_pct, 0) + ' %, DA CONFERMARE DAL PROPRIETARIO: ' + (c.sopra_soglia ? 'raggiunta' : 'NON raggiunta') + ')'],
      ['Giorni contati', num(c.giorni_contati, 0) + ' su ' + num(c.giorni_totali, 0) + ' (' + pctPos(c.copertura_giornaliera_pct) + ')'],
      ['Mesi contati', num(c.mesi_contati, 0) + ' su ' + num(c.mesi_totali, 0) + ' (' + pctPos(c.copertura_mensile_pct) + ')'],
      ['Buchi (ore di fila senza energia certa)', num(c.buchi_numero, 0) + ', il più lungo ' + num(c.buco_piu_lungo_ore, 0) + ' ore' + (c.quota_buco_maggiore_pct === null ? '' : ' (' + pctPos(c.quota_buco_maggiore_pct) + ' delle ore mancanti)')],
      ['Osservazioni utili', num(c.osservazioni_utili, 0)]
    ];
    // v0.4.43.2 (design 27.2) · the qualification class and the method versions, as the PROGRAM calculated them (text only)
    var q = j.qualificazione_copertura;
    if (q) {
      rows.push(['Qualificazione della copertura (proposta, non una norma)', q.qualificazione + (q.declassata ? ' (declassata: ' + q.mesi_contati_insufficienti.concat(q.mesi_non_contati_insufficienti && q.mesi_non_contati_insufficienti.length > 0 ? q.mesi_non_contati_insufficienti : (q.mesi_senza_misure || [])).join(', ') + ')' : '')]);
      rows.push(['Mesi contati con copertura propria sotto il 50 %', q.mesi_contati_insufficienti.length === 0 ? 'nessuno' : q.mesi_contati_insufficienti.join(', ')]);
      if (q.mesi_senza_misure && q.mesi_senza_misure.length > 0) rows.push(['Mesi del periodo senza nessuna misura (limitano la classe a «parziale, con riserva»)', q.mesi_senza_misure.join(', ')]);   // v0.4.43.2 correction cycle 1 (G-16): only when there is one
      // v0.4.43.3 (design 28, G-16) · the rule of the qualification, and the months it names apart (data availability: not the same as the quality of the coverage nor the energy verdict)
      if (q.regola) rows.push(['Regola della qualificazione (proposta, DA CONFERMARE DAL PROPRIETARIO)', q.regola]);
      if (q.mesi_non_contati_insufficienti && q.mesi_non_contati_insufficienti.length > 0) rows.push(['Mesi del periodo non contati con copertura propria sotto il 50 % (limitano la classe a «parziale, con riserva»)', q.mesi_non_contati_insufficienti.join(', ')]);
      if (q.mesi_marginali && q.mesi_marginali.length > 0) rows.push(['Mesi ai margini del periodo (meno della metà delle loro ore nel periodo, non giudicati)', q.mesi_marginali.join(', ')]);
      q.mesi.forEach(function (m) { rows.push(['Copertura del mese ' + m.nome, pctPos(m.copertura_pct) + ' (' + num(m.ore_comparabili, 0) + ' ore su ' + num(m.ore_teoriche, 0) + '), classe ' + m.classe.toLowerCase() + (m.contato ? ', contato' : ', non contato')]); });
      q.distribuzione_buchi.forEach(function (b) { rows.push(['Buchi di ' + b.fascia, num(b.numero, 0) + ' (' + num(b.ore, 0) + ' ore)']); });
    }
    if (j.copertura_per_coppia) j.copertura_per_coppia.coppie.forEach(function (p) { rows.push(['Coppia ' + p.sensore + ' contro ' + p.modello, num(p.ore_con_energia, 0) + ' ore su ' + num(p.ore_teoriche, 0) + ' (' + pctPos(p.copertura_pct) + ')']); });
    rows.push(['Versione del metodo', j.versione_metodo || j.metodo]);
    if (q) rows.push(['Versione delle classi di copertura', q.metodo]);
    [j.mensile, j.giornaliero].forEach(function (r) {
      if (r && r.rmse_kwh !== undefined && r.n) rows.push(['Indicatori ' + (r.risoluzione === 'mese' ? 'mesi' : 'giorni') + ' (solo riportati)', 'n ' + num(r.n, 0) + ', gradi di libertà ' + num(r.gradi_liberta, 0) + ', RMSE ' + kwh(r.rmse_kwh) + ', MAE ' + kwh(r.mae_kwh) + ', scarto medio ' + kwh(r.bias_kwh)]);
    });
    var t = C.analisi.tabella('Copertura dei dati', ['Voce', 'Valore'], rows, []);
    Array.prototype.forEach.call(t.querySelectorAll('table'), function (x) { x.classList.add('schede', 'verdetto-copertura'); });
    return t;
  }
  // the small chart: one step for every month (or day) that counts; nothing where a period does not count (a gap, never a zero)
  function grafico(periodi, mese, box) {
    var contati = periodi.filter(function (p) { return p.contato; });
    if (contati.length === 0) { box.appendChild(el('p', { 'class': 'piccolo' }, 'Nessun ' + (mese ? 'mese' : 'giorno') + ' contato: non c\'è niente da disegnare.')); return; }
    var W = Math.round(Math.max(260, Math.min(960, box.clientWidth || corpo.clientWidth || 320))), H = Math.round(Math.max(180, Math.min(300, W * 0.4)));
    var L = 64, R = 10, T = 12, B = 26, n = periodi.length;
    var ys = []; contati.forEach(function (p) { ys.push(parseFloat(p.misurato_kwh), parseFloat(p.modello_kwh)); });
    var y0 = Math.min(0, Math.min.apply(null, ys)), y1 = Math.max.apply(null, ys);
    if (y1 === y0) y1 = y0 + 1;
    y1 += (y1 - y0) * 0.08;
    function X(i) { return L + i / n * (W - L - R); }
    function Y(v) { return T + (1 - (v - y0) / (y1 - y0)) * (H - T - B); }
    var parole = (mese ? 'Totali mensili' : 'Totali giornalieri') + ' contati: ' + contati.length + ' su ' + n + '. Misurato ' + kwh(contati.reduce(function (s, p) { return s + parseFloat(p.misurato_kwh); }, 0))
      + ', modello ' + kwh(contati.reduce(function (s, p) { return s + parseFloat(p.modello_kwh); }, 0)) + '. I numeri sono nella tabella.';
    var s = svg('svg', { 'class': 'grafico verdetto-svg', viewBox: '0 0 ' + W + ' ' + H, width: W, height: H, role: 'img', 'aria-label': parole });
    for (var i = 0; i <= 3; i++) {
      var v = y0 + (y1 - y0) * i / 3, y = Y(v);
      s.appendChild(svg('line', { 'class': 'griglia', x1: L, x2: W - R, y1: y, y2: y }));
      var tx = svg('text', { x: L - 6, y: y + 4, 'text-anchor': 'end' }); tx.textContent = num(v, Math.abs(y1 - y0) < 10 ? 1 : 0); s.appendChild(tx);
    }
    function scala(campoValore, cls, dash) {
      var d = '', prima = -2;
      periodi.forEach(function (p, k) {
        if (!p.contato) return;
        var yy = Y(parseFloat(p[campoValore]));
        d += (prima === k - 1 ? 'L' : 'M') + X(k).toFixed(1) + ' ' + yy.toFixed(1) + 'H' + X(k + 1).toFixed(1);
        prima = k;
      });
      var a = { 'class': cls, d: d }; if (dash) a['stroke-dasharray'] = dash;
      s.appendChild(svg('path', a));
    }
    scala('modello_kwh', 'modello', '3 4');
    scala('misurato_kwh', 'serie', null);
    var ta = svg('text', { x: L, y: H - 8 }); ta.textContent = nomePeriodo(periodi[0], mese); s.appendChild(ta);
    var tb = svg('text', { x: W - R, y: H - 8, 'text-anchor': 'end' }); tb.textContent = nomePeriodo(periodi[n - 1], mese); s.appendChild(tb);
    box.appendChild(s);
    var leg = el('p', { 'class': 'tessera-legenda' });
    function campione(cls, dash, parola) {
      var g = svg('svg', { width: 34, height: 12, viewBox: '0 0 34 12', 'aria-hidden': 'true', focusable: 'false' });
      var a1 = { 'class': cls, x1: 1, x2: 33, y1: 6, y2: 6 }; if (dash) a1['stroke-dasharray'] = dash;
      g.appendChild(svg('line', a1));
      var sp = el('span', { 'class': 'voce' }); sp.appendChild(g); sp.appendChild(el('span', null, parola)); leg.appendChild(sp);
    }
    campione('serie', null, 'Misurato (kWh per ' + (mese ? 'mese' : 'giorno') + ', solo letture valide)');
    campione('modello', '3 4', 'Previsto dal modello (anno tipo), nelle stesse ore');
    leg.appendChild(el('span', { 'class': 'famiglia fam-raffronto' }, 'Famiglia: raffronto'));
    box.appendChild(leg);
  }
  function tabella(periodi, mese) {
    var rows = periodi.map(function (p) {
      return [nomePeriodo(p, mese), kwh(p.misurato_kwh), kwh(p.modello_kwh), p.differenza_kwh === null ? '—' : (parseFloat(p.differenza_kwh) > 0 ? '+' : '') + kwh(p.differenza_kwh),
        p.contato ? 'sì' : 'no', p.contato ? (mese ? num(p.parti_usate, 0) + ' giorni su ' + num(p.parti, 0) : num(p.parti_usate, 0) + ' ore su ' + num(p.parti, 0)) : (p.motivo || '')];
    });
    var t = C.analisi.tabella((mese ? 'Mesi' : 'Giorni') + ': misurato e modello', [mese ? 'Mese' : 'Giorno', 'Misurato', 'Modello (stesse ore)', 'Differenza', 'Contato', 'Perché'], rows, [1, 2, 3]);
    Array.prototype.forEach.call(t.querySelectorAll('table'), function (x) { x.classList.add('schede'); });
    return t;
  }
  function disegna(j, r) {
    corpo.textContent = '';
    var a = el('article', { 'class': 'blocco', 'aria-labelledby': 'verdetto-titolo' });
    a.appendChild(el('h3', { id: 'verdetto-titolo' }, 'Verdetto: ' + j.modello.nome));
    a.appendChild(esito(j));
    a.appendChild(el('p', { 'class': 'verdetto-frase' }, j.frase));
    if (j.modello.formato_frase) a.appendChild(el('p', { 'class': 'piccolo formato-modello' }, j.modello.formato_frase));
    if (j.nota_finti) a.appendChild(el('p', { 'class': 'piccolo nota-finti' }, j.nota_finti));
    if (j.mensile) {
      a.appendChild(el('h4', null, 'Le due misure e i loro limiti'));
      a.appendChild(metriche(j));
      var cop = copertura(j); if (cop) a.appendChild(cop);
      var mese = j.base_del_giudizio !== 'giorno' && j.mesi.some(function (p) { return p.contato; });
      var periodi = mese ? j.mesi : j.giorni;
      a.appendChild(el('h4', null, mese ? 'Mese per mese' : 'Giorno per giorno'));
      var g = el('div', { 'class': 'verdetto-grafico' }); a.appendChild(g);
      grafico(periodi, mese, g);
      a.appendChild(tabella(j.mesi, true));
      var dd = el('details'); dd.appendChild(el('summary', null, 'Giorno per giorno (' + num(j.giorni.length, 0) + ' giorni)'));
      dd.appendChild(tabella(j.giorni, false)); a.appendChild(dd);
      var sc = el('p', { 'class': 'verdetto-scarica' });
      sc.appendChild(el('a', { href: '/pagina/verdetto?' + query(r) + '&formato=csv', download: '' }, 'Scarica la tabella (CSV)'));
      a.appendChild(sc);
    }
    var ind = el('section', { 'class': 'verdetto-indizi', 'aria-labelledby': 'verdetto-t-indizi' });
    ind.appendChild(el('h4', { id: 'verdetto-t-indizi' }, 'Indizi (non cambiano il verdetto)'));
    if (j.indizi.length === 0) ind.appendChild(el('p', { 'class': 'piccolo' }, 'Nessun indizio: né un fattore di unità, né uno spostamento d\'ora, né un segno diverso fra inverno ed estate.'));
    else { var ul = el('ul'); j.indizi.forEach(function (x) { ul.appendChild(el('li', { 'data-indizio': x.codice }, x.frase)); }); ind.appendChild(ul); }
    a.appendChild(ind);
    var lim = el('section', { 'class': 'limiti verdetto-limiti', 'aria-labelledby': 'verdetto-t-limiti' });
    lim.appendChild(el('h4', { id: 'verdetto-t-limiti' }, 'Limiti di questo verdetto'));
    var ul2 = el('ul'); j.limiti.concat([j.arrotondamenti]).forEach(function (x) { ul2.appendChild(el('li', null, x)); }); lim.appendChild(ul2);
    a.appendChild(lim);
    a.appendChild(el('p', { 'class': 'base' }, 'Base: ' + num(j.base.ore_usate, 0) + ' ore con energia misurata certa su ' + num(j.base.ore_del_periodo, 0) + ' · metodo ' + j.metodo + ' (su ' + j.su + ') · modello ' + j.modello.codice));
    corpo.appendChild(a);
  }

  function scegliModelli() {
    var codes = modelli.modelli.map(function (m) { return m.codice; }).join('|');
    if (codes === sceltaCodici) return;
    var keep = document.activeElement && document.activeElement.getAttribute ? document.activeElement.getAttribute('data-verdetto-modello') : null;
    sceltaCodici = codes; scelta.textContent = '';
    modelli.modelli.forEach(function (m) {
      var b = el('button', { type: 'button', 'class': 'periodo', 'data-verdetto-modello': m.codice, 'aria-pressed': 'false' }, m.nome);
      b.addEventListener('click', function () { modello = m.codice; carica(); });
      scelta.appendChild(b);
      if (keep === m.codice) b.focus();
    });
  }
  function carica() {
    var mio = ++biglietto;
    var first = modelli === null ? get('/pagina/analisi/modelli').then(function (j) { modelli = j; }) : Promise.resolve();
    setStato(true, 'Caricamento: ' + NOMI[intervallo] + '…');
    first.then(function () {
      if (mio !== biglietto) return null;
      if (modelli.modelli.length === 0) {
        scelta.textContent = ''; sceltaCodici = ''; corpo.textContent = '';
        corpo.appendChild(el('p', null, 'Nessun modello di simulazione è dichiarato nella configurazione del programma: non c\'è niente da giudicare. Chi gestisce il programma ne può aggiungere uno seguendo le istruzioni che accompagnano il programma; per provare senza sensori veri c\'è «Prova con sensori finti» in «Impostazioni».'));
        setStato(true, 'Nessun modello.');
        return null;
      }
      if (!modello || !modelli.modelli.some(function (m) { return m.codice === modello; })) modello = modelli.modelli[0].codice;
      scegliModelli();
      Array.prototype.forEach.call(scelta.querySelectorAll('button'), function (b) { b.setAttribute('aria-pressed', b.getAttribute('data-verdetto-modello') === modello ? 'true' : 'false'); });
      var r = periodo();
      if (!r) { setStato(false, 'Scrivere il primo e l\'ultimo giorno del periodo (l\'ultimo non prima del primo), poi premere «Calcola».'); return null; }
      document.getElementById('verdetto-periodo').textContent = 'Periodo: dal ' + giornoTesto(r[0]) + ' al ' + giornoTesto(new Date(r[1].getTime() - 1)) + ' (giorni interi, ora svizzera; il programma si ferma ad adesso).';
      return get('/pagina/verdetto?' + query(r)).then(function (j) { return { j: j, r: r }; });
    }).then(function (x) {
      if (!x || mio !== biglietto) return;
      disegna(x.j, x.r);
      var n = oggi();
      setStato(true, 'Aggiornato alle ' + two(n.h) + ':' + two(n.mi) + ' (ora svizzera). ' + NOMI[intervallo] + ': ' + x.j.parola + '.');
    }).catch(function (e) { if (mio === biglietto) setStato(false, 'Il verdetto non si può calcolare in questo momento: ' + e.message); });
  }

  Array.prototype.forEach.call(document.querySelectorAll('button[data-intervallo]'), function (b) {
    b.addEventListener('click', function () {
      intervallo = b.getAttribute('data-intervallo');
      Array.prototype.forEach.call(document.querySelectorAll('button[data-intervallo]'), function (o) { o.setAttribute('aria-pressed', o === b ? 'true' : 'false'); });
      libero.hidden = intervallo !== 'libero';
      C.annuncia('Periodo scelto: ' + NOMI[intervallo] + '.');
      if (intervallo === 'libero') {
        if (!dal.value || !al.value) { var n = oggi(); dal.value = campo(mezzanotte(n.y, n.m, n.d - 29)); al.value = campoZ(n); }
        dal.focus();
        return;
      }
      carica();
    });
  });
  document.getElementById('verdetto-calcola').addEventListener('click', carica);
  // every opening asks again (the models may have changed: for example the invented sensors were started meanwhile)
  C.verdetto = { apri: function () { aperta = true; modelli = null; carica(); }, ricarica: carica };
  if (location.hash === '#verdetto' && C.mostra) C.mostra('verdetto');
})();
