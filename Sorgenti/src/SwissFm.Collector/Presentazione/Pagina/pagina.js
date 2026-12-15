// v0.4.31 - the local page of the collector. Read-only; refreshes every 30 s; no external requests.
// v0.4.34 - after the reviews: no request while the tab is hidden or another view is open (prestazioni 1); the focus never falls on the body when the table is redrawn
// (accessibilita 2); the table of the sensors is stacked on a phone (accessibilita 4); the texts of the chart are never smaller than 11 px (accessibilita 5);
// the scrolling zones have a role and a name (accessibilita 6); at most one decimal on screen (accessibilita 7); network errors in Italian (accessibilita 8).
// v0.4.35 - the line of the summary on top, the state of each sensor (transmitting / mute / never transmitted) with shape, colour and word, the warnings of the file, the axis of the chart
// with «ieri» / «oggi», and the hooks the view «Impostazioni» (impostazioni.js) uses.
// v0.4.36 (design 18) - «da fare» is an empty grey circle (the amber triangle is only for faults and warnings); in «Adesso» the reason why a reading is «da verificare»; with one
// reading only the chart is a sentence; the words of the reasons live here, once, for every view.
// v0.4.38 (design 20) - at the first start only the title and «Primi passi» (the program says what is shown at the top: in_alto); the row of the views keeps the chosen view in sight
// when it scrolls sideways; «Persone presenti» only for a sensor with an estimate configured; the reason of a quality on a line of its own.
'use strict';
(function () {
  var SEP = '’', MINUS = '−', NS = 'http://www.w3.org/2000/svg';
  var selected = null, lastState = null, lastSig = '', lastSeries = null;
  var QUALITA = { VALID: 'valida', SUSPECT: 'da verificare', REJECTED: 'rifiutata' };
  // v0.4.36 (design 18.3) · why a reading is excluded, in words: ONE vocabulary for the whole page (the view «Letture scartate» reads it from here).
  var MOTIVI = { VALORE_IMPOSSIBILE: 'valore impossibile', INDICE_NEGATIVO: 'contatore negativo', INDICE_IN_CALO: 'contatore che torna indietro',
    INDICE_FUORI_ORDINE: 'contatore fuori ordine', MOTIVO_NON_REGISTRATO: 'motivo non registrato',
    ORA_INCERTA: 'ora incerta: arrivata subito dopo un ricollegamento, senza l\'ora del sensore' };
  // v0.4.39 (design 21.1, 21.2) · why an INCREMENT of a counter is not counted, in words: the same place as the reasons of the readings (one vocabulary), a list of its own because
  // these are reasons of a difference between two readings, never of a reading (they do not appear in the table of the reasons of the readings).
  var MOTIVI_AUMENTI = { INCREMENTO_FUORI_LIMITE: 'aumento fuori dal limite orario del contatore', INCREMENTO_DOPO_CALO: 'aumento fra due letture valide con il contatore sceso nel mezzo',
    INDICE_IN_CALO: 'contatore che torna indietro (azzeramento o sostituzione)', INCREMENTO_A_CAVALLO: 'aumento a cavallo di un buco e del confine del periodo' };
  // In «Adesso» the reason stands next to the LATEST reading of a sensor: for an uncertain time it also says what happens next.
  var MOTIVI_ADESSO = { ORA_INCERTA: 'ora incerta: arrivata subito dopo il collegamento; le prossime saranno valide' };
  function motivoAdesso(code) {
    if (!code) return '';
    if (Object.prototype.hasOwnProperty.call(MOTIVI_ADESSO, code)) return MOTIVI_ADESSO[code];
    return Object.prototype.hasOwnProperty.call(MOTIVI, code) ? MOTIVI[code] : '';
  }
  var UNITA = { pct: '%', C: '°C', K: 'K', m3: 'm³', 'm3/h': 'm³/h', degdays: 'gradi-giorno', count: '', bool: '' };
  var MSG_RETE = 'Il programma non risponde: riprovare fra poco.';
  var MSG_RISPOSTA = 'Il programma non ha risposto come previsto: riprovare fra poco.';

  // Swiss number: apostrophe thousands, decimal point, true minus sign, at most `max` decimals.
  function num(text, max, fisso) {
    var n = typeof text === 'number' ? text : parseFloat(text);
    if (!isFinite(n)) return '—';
    var s = Math.abs(n).toFixed(max);
    if (!fisso && s.indexOf('.') >= 0) s = s.replace(/0+$/, '').replace(/\.$/, '');
    var p = s.split('.');
    p[0] = p[0].replace(/\B(?=(\d{3})+(?!\d))/g, SEP);
    return (n < 0 && parseFloat(s) !== 0 ? MINUS : '') + p.join('.');
  }
  function two(n) { return n < 10 ? '0' + n : '' + n; }
  function local(iso) {
    var d = new Date(iso);
    if (isNaN(d.getTime())) return '—';
    return two(d.getDate()) + '.' + two(d.getMonth() + 1) + '.' + d.getFullYear() + ' ' + two(d.getHours()) + ':' + two(d.getMinutes());
  }
  function hm(iso) { var d = new Date(iso); return two(d.getHours()) + ':' + two(d.getMinutes()); }
  // v0.4.35 · the ends of the axis of the chart say the day: «oggi 19:47», «ieri 19:57» (the chart covers 24 hours, so the two ends are never on the same day), another day as «gg.mm hh:mm»
  function asse(ms) {
    var d = new Date(ms), n = new Date(), t0 = new Date(n.getFullYear(), n.getMonth(), n.getDate()).getTime(), day = 86400000, h = two(d.getHours()) + ':' + two(d.getMinutes());
    if (ms >= t0) return 'oggi ' + h;
    if (ms >= t0 - day) return 'ieri ' + h;
    return two(d.getDate()) + '.' + two(d.getMonth() + 1) + ' ' + h;
  }
  function el(name, attrs, text) {
    var e = document.createElement(name);
    if (attrs) for (var k in attrs) e.setAttribute(k, attrs[k]);
    if (text !== undefined) e.textContent = text;
    return e;
  }
  function svg(name, attrs) {
    var e = document.createElementNS(NS, name);
    if (attrs) for (var k in attrs) e.setAttribute(k, attrs[k]);
    return e;
  }
  // v0.4.34 (accessibilita 7) · values on screen have at most ONE decimal (the complete values stay in the CSV files and in the answers of the program).
  function value(v, unit) {
    var u = Object.prototype.hasOwnProperty.call(UNITA, unit) ? UNITA[unit] : unit;
    if (unit === 'bool') return parseFloat(v) === 1 ? 'sì' : 'no';
    return num(v, 1) + (u ? ' ' + u : '');
  }

  // v0.4.41 (design 23.10, point 11a) · for the quantities of the tree, the balance and the coherence: THREE decimals below 10 and one from 10 up, always written (3.000, not 3), so that the lines
  // of a balance visibly add up; a line may differ from the sum by one unit of its last digit (rounding): the exact number is in the CSV. The unit is written as in «value».
  function valueFine(v, unit) {
    var u = Object.prototype.hasOwnProperty.call(UNITA, unit) ? UNITA[unit] : unit;
    var n = typeof v === 'number' ? v : parseFloat(v);
    if (!isFinite(n)) return '—';
    return num(n, Math.abs(n) < 10 ? 3 : 1, true) + (u ? ' ' + u : '');
  }

  // v0.4.34 (accessibilita 8) · every request of the page goes through here: a network problem or an answer that is not JSON becomes a sentence in Italian,
  // never «Failed to fetch» or «http 500». The sentence of the program (it is in Italian) is kept when there is one.
  function get(path) {
    return fetch(path, { cache: 'no-store' }).then(function (r) {
      return r.json().then(function (j) {
        if (!r.ok) throw new Error(j && j.errore ? j.errore : MSG_RISPOSTA);
        return j;
      }, function () { throw new Error(MSG_RISPOSTA); });
    }, function () { throw new Error(MSG_RETE); });
  }

  // v0.4.34 (accessibilita 6) · a zone that scrolls sideways is a named region that can take the focus (so that it can be scrolled with the keyboard).
  function scorri(child, label) {
    var w = el('div', { 'class': 'scorri', role: 'region', 'aria-label': label, tabindex: '0' });
    w.appendChild(child);
    return w;
  }

  // v0.4.34 (accessibilita 11) · what is said to a screen reader when the view, the period or the data change (a polite live region), and the title of the tab.
  function annuncia(text) { var a = document.getElementById('annuncio'); if (a) a.textContent = text; }
  function titolo(vista) { document.title = (vista ? vista + ' · ' : '') + 'Raccoglitore dei sensori'; }

  // v0.4.36 (design 18.2) · three shapes, always with a word next to them: a full green circle (done, fine), an EMPTY grey circle («da fare», «in attesa», «da configurare»: not a fault)
  // and the amber triangle, which is only for faults and warnings. «ok» is true, false or the word 'fare'.
  function shape(ok) {
    var s = svg('svg', { 'class': 'forma', width: 22, height: 22, viewBox: '0 0 22 22', 'aria-hidden': 'true', focusable: 'false' });
    if (ok === 'fare') { s.setAttribute('data-forma', 'da-fare'); s.appendChild(svg('circle', { cx: 11, cy: 11, r: 8, fill: 'none', stroke: 'var(--tenue)', 'stroke-width': 2 })); }
    else if (ok) { s.setAttribute('data-forma', 'fatto'); s.appendChild(svg('circle', { cx: 11, cy: 11, r: 9, fill: 'var(--ok)' })); }
    else { s.setAttribute('data-forma', 'avviso'); s.appendChild(svg('polygon', { points: '11,2 21,20 1,20', fill: 'var(--attenzione)' })); }
    return s;
  }
  var lastLink = '';
  function showLink(state, sentence) {
    if (lastLink === state + '|' + sentence) return;   // an unchanged sentence is not written again (a screen reader would read it again)
    lastLink = state + '|' + sentence;
    var p = document.getElementById('collegamento');
    p.textContent = '';
    p.appendChild(shape(state === 'CONNECTED' ? true : state === 'UNCONFIGURED' ? 'fare' : false));   // v0.4.36 (design 18.2): «da configurare» is not a fault: the empty circle, with the words
    p.appendChild(el('span', null, sentence));
  }

  // v0.4.35 (design 17) · the state of a sensor: shape AND colour AND word, never colour alone. The sentence for «mai trasmesso» is the one of the program.
  function statoForma(kind) {
    var s = svg('svg', { 'class': 'forma', width: 20, height: 20, viewBox: '0 0 22 22', 'aria-hidden': 'true', focusable: 'false' });
    if (kind === 'ok') s.appendChild(svg('circle', { cx: 11, cy: 11, r: 9, fill: 'var(--ok)' }));
    else if (kind === 'muto') s.appendChild(svg('polygon', { points: '11,2 21,20 1,20', fill: 'var(--attenzione)' }));
    else s.appendChild(svg('polygon', { points: '11,1 21,11 11,21 1,11', fill: 'var(--critico)' }));
    return s;
  }
  // v0.4.39 (design 21.4) · the freshness of a sensor: the state, its word and its sentence are the PROGRAM's (freschezza v1); here only the shape for each state. Shape, colour and word,
  // never colour alone: full green circle «aggiornato», amber triangle «in ritardo» / «molto in ritardo» / «ora nel futuro» / «senza letture utilizzabili», red diamond «fermo» / «mai trasmesso».
  var FORME_FRESCHEZZA = { AGGIORNATO: 'ok', IN_RITARDO: 'muto', MOLTO_IN_RITARDO: 'muto', ORA_NEL_FUTURO: 'muto', SENZA_UTILIZZABILI: 'muto', FERMO: 'mai', MAI: 'mai' };
  var NOMI_FORME = { ok: 'cerchio', muto: 'triangolo', mai: 'rombo' };
  function maiuscola(t) { return t ? t.charAt(0).toUpperCase() + t.slice(1) : t; }
  function statoCell(s) {
    var fr = s.freschezza;
    if (fr && Object.prototype.hasOwnProperty.call(FORME_FRESCHEZZA, fr.stato)) {
      var cella = el('td', { 'data-label': 'Stato', 'class': 'con-freschezza' });
      var forma = FORME_FRESCHEZZA[fr.stato];
      var e = el('span', { 'class': 'etichetta freschezza', 'data-freschezza': fr.stato, 'data-forma': NOMI_FORME[forma] });
      e.appendChild(statoForma(forma)); e.appendChild(el('span', { 'class': 'freschezza-parola' }, maiuscola(fr.parola)));
      cella.appendChild(e);
      // the words of before stay («Trasmette», «Muto da …», the sentence for a sensor that never transmitted), followed by the sentence of the program («Ultima lettura 12 minuti fa.»)
      var prima = s.stato === 'trasmette' ? 'Trasmette' : s.stato === 'muto' ? (s.muto_da_utc ? 'Muto da ' + local(s.muto_da_utc) : 'Muto: nessuna lettura valida') : '';
      cella.appendChild(el('div', { 'class': 'piccolo freschezza-frase' }, s.stato === 'mai' ? (s.frase || fr.frase) : prima + ' · ' + fr.frase));
      return cella;
    }
    var td = el('td', { 'data-label': 'Stato' });
    var box = el('span', { 'class': 'etichetta' });
    var kind = s.stato === 'trasmette' ? 'ok' : s.stato === 'muto' ? 'muto' : 'mai';
    var word = s.stato === 'trasmette' ? 'Trasmette' : s.stato === 'muto' ? (s.muto_da_utc ? 'Muto da ' + local(s.muto_da_utc) : 'Muto: nessuna lettura valida') : 'Mai trasmesso';
    box.appendChild(statoForma(kind)); box.appendChild(el('span', null, word));
    td.appendChild(box);
    if (s.frase) td.appendChild(el('div', { 'class': 'piccolo' }, s.frase));
    return td;
  }
  // v0.4.40 (design 22.3, rule 4) · the name of an invented sensor always ends with «(finto)» (the program writes it). Where the mark «finto» is drawn next to the name, the name
  // is shown without that ending; everywhere else (tables, text alternatives, files) the whole name is used.
  function nomeCorto(s) { return s && s.finto && typeof s.nome === 'string' ? s.nome.replace(/ \(finto\)$/, '') : (s ? s.nome : ''); }
  // v0.4.40 (design 22.1) · the freshness of a sensor as shape and word, for the tiles of «Grafici» (the same shapes as in «Adesso»)
  function etichettaFreschezza(fr) {
    var forma = Object.prototype.hasOwnProperty.call(FORME_FRESCHEZZA, fr.stato) ? FORME_FRESCHEZZA[fr.stato] : 'muto';
    var e = el('span', { 'class': 'etichetta freschezza', 'data-freschezza': fr.stato, 'data-forma': NOMI_FORME[forma] });
    e.appendChild(statoForma(forma)); e.appendChild(el('span', { 'class': 'freschezza-parola' }, maiuscola(fr.parola)));
    return e;
  }
  function plurale(n, uno, molti) { return num(n, 0) + ' ' + (n === 1 ? uno : molti); }
  // The line at the top: how many sensors transmit, how many are mute and since when, how many never transmitted. Counts come from the program.
  function riepilogo(st) {
    var p = document.getElementById('riepilogo'), r = st.riepilogo, text, ok;
    // v0.4.40 (design 22.3, rule 8) · the counts are of the REAL sensors only; the invented ones are said apart, never mixed in
    var finti = st.sensori_di_prova && st.sensori_di_prova.attivi ? st.sensori_di_prova.sensori : 0;
    var codaFinti = finti > 0 ? ' · più ' + num(finti, 0) + (finti === 1 ? ' sensore finto (di prova)' : ' sensori finti (di prova)') : '';
    if ((!r || r.sensori === 0) && finti > 0) { text = 'Nessun sensore vero ancora' + codaFinti + '.'; ok = 'fare'; }
    else if (!r || r.sensori === 0) { text = 'Nessun sensore ancora: cominciare dai «Primi passi».'; ok = 'fare'; }   // v0.4.36 (design 18.2): nothing is wrong yet, so no warning triangle
    else {
      var parts = [];
      parts.push(r.trasmettono === 0 ? 'Nessun sensore trasmette' : plurale(r.trasmettono, 'sensore trasmette', 'sensori trasmettono'));
      if (r.muti > 0) {
        var since = st.sensori.filter(function (s) { return s.stato === 'muto' && s.muto_da_utc && !s.finto; }).map(function (s) { return s.muto_da_utc; }).sort()[0];
        parts.push(r.muti === 1 ? '1 sensore è muto' + (since ? ' da ' + local(since) : '') : num(r.muti, 0) + ' sensori sono muti' + (since ? ' (il primo da ' + local(since) + ')' : ''));
      }
      if (r.mai_trasmesso > 0) parts.push(r.mai_trasmesso === 1 ? '1 sensore non ha mai trasmesso (controllare l\'indirizzo)' : num(r.mai_trasmesso, 0) + ' sensori non hanno mai trasmesso (controllare gli indirizzi)');
      text = parts.join(' · ') + codaFinti;
      ok = r.muti === 0 && r.mai_trasmesso === 0 && r.trasmettono > 0;
    }
    if (p.getAttribute('data-testo') === text) return;
    p.setAttribute('data-testo', text);
    p.textContent = '';
    p.appendChild(shape(ok));
    p.appendChild(el('span', null, text));
  }
  // The warnings of the program: the file written by hand that is not valid (the previous configuration stays in force), and the listening address that needs a restart.
  function avviso(id, sentence) {
    var p = document.getElementById(id);
    if (!sentence) { p.hidden = true; return; }
    if (p.textContent !== sentence) p.textContent = sentence;
    p.hidden = false;
  }
  var ascoltatori = [];
  // v0.4.38 (design 20.2) · what is shown at the top is decided by the program (RiepilogoSensori.InAlto): the line of the summary, the box of the connection and the row of the views.
  // Without the field (an older program) everything is shown. A fault is never hidden: the program shows the box whenever the collection point is set.
  function inAlto(st) {
    var a = st.in_alto || { riepilogo: true, collegamento: true, viste: true }, nav = document.querySelector('nav.viste'), era = nav.hidden;
    document.getElementById('riepilogo').hidden = !a.riepilogo;
    document.getElementById('sez-collegamento').hidden = !a.collegamento;
    nav.hidden = !a.viste;
    if (era && !nav.hidden) vistaInVista();
  }
  // v0.4.38 (design 20.F) · on a narrow screen the row of the views scrolls sideways: the chosen view, and the button that takes the focus, are brought wholly into sight (only the
  // row moves, never the page).
  function vistaInVista(quale) {
    var nav = document.querySelector('nav.viste'), b = quale || nav.querySelector('button.vista[aria-pressed="true"]');
    if (!b || nav.hidden || nav.scrollWidth <= nav.clientWidth) return;
    var n = nav.getBoundingClientRect(), r = b.getBoundingClientRect(), bordo = 16;
    if (r.left < n.left + bordo) nav.scrollLeft -= n.left + bordo - r.left;
    else if (r.right > n.right - bordo) nav.scrollLeft += r.right - (n.right - bordo);
  }
  document.querySelector('nav.viste').addEventListener('focusin', function (ev) { if (ev.target && ev.target.classList && ev.target.classList.contains('vista')) vistaInVista(ev.target); });
  // v0.4.39 · the delay in seconds changes at every answer: it is left out, so the table is drawn again only when something that is SHOWN changes (the sentence changes once a minute)
  // v0.4.41 (design 23.4) · «Raggruppa per zona» changes what is shown: it is part of the signature
  function raggruppa(list) { var z = window.PaginaComune && window.PaginaComune.zone; return !!(z && z.attivo(list)); }
  function signature(st) { return JSON.stringify([st.versione, st.collegamento, st.sensori, selected, raggruppa(st.sensori)], function (k, v) { return k === 'ritardo_secondi' ? undefined : v; }); }
  function setPressed() {
    Array.prototype.forEach.call(document.querySelectorAll('button.sensore'), function (b) {
      b.setAttribute('aria-pressed', b.getAttribute('data-codice') === selected ? 'true' : 'false');
    });
  }

  function render(st) {
    lastState = st;
    showLink(st.collegamento.stato, st.collegamento.frase);
    riepilogo(st);
    inAlto(st);   // v0.4.38 (design 20.2)
    avviso('avviso-file', st.avviso_file ? 'Il file di configurazione scritto a mano non è valido, resta in vigore la configurazione di prima. ' + st.avviso_file : '');
    avviso('avviso-riavvio', st.avviso_riavvio);
    // R0 REV11 · the MQTT delivery ledger: the sentences are those of the program
    avviso('avviso-senza-identita', st.consegne_mqtt && st.consegne_mqtt.avviso_senza_identita);
    avviso('ricevute-mqtt', st.consegne_mqtt && st.consegne_mqtt.frase);
    ascoltatori.forEach(function (f) { try { f(st); } catch (e) { /* a listener never stops the page */ } });
    // v0.4.36 · the chosen sensor was taken away from the configuration: its chart goes away too, and the first sensor left (if any) is chosen below (the page used to keep asking for it: 404)
    if (selected !== null && !st.sensori.some(function (s) { return s.codice === selected; })) {
      selected = null; lastSeries = null; lastStamp = '';
      document.getElementById('grafico').textContent = ''; document.getElementById('titolo-grafico').textContent = 'Scegliere un sensore nella tabella.';
    }
    var sig = signature(st);
    if (sig === lastSig) return;   // nothing changed: the table is left as it is (and so is the focus)
    lastSig = sig;
    // v0.4.34 (accessibilita 2) · the buttons are made again: the focus goes back to the equivalent button, never to the body of the page
    var active = document.activeElement, keep = active && active.getAttribute ? active.getAttribute('data-codice') : null;
    document.getElementById('versione').textContent = 'Versione ' + st.versione;
    var body = document.querySelector('#tabella tbody');
    body.textContent = '';
    document.getElementById('vuoto').hidden = st.sensori.length > 0;
    // v0.4.38 (design 20.I) · «Persone presenti» only where an estimate is configured: the column exists only if at least one sensor has one; on a narrow screen the line is not there for the others
    var conStima = st.sensori.some(function (s) { return s.stima_configurata; });
    document.getElementById('th-persone').hidden = !conStima;
    var righe = [];   // v0.4.41 (design 23.4): the rows are made first, then put in the table as they are or under the title of their zone
    st.sensori.forEach(function (s) {
      var tr = el('tr');
      function cell(label, text, cls) {
        var a = { 'data-label': label };
        if (cls) a['class'] = cls;
        return el('td', a, text);
      }
      var td = el('td', { 'data-label': 'Sensore' });
      var b = el('button', { type: 'button', 'class': 'sensore', 'data-codice': s.codice, 'aria-pressed': s.codice === selected ? 'true' : 'false', 'aria-label': 'Mostra il grafico di ' + s.nome }, nomeCorto(s));
      b.addEventListener('click', function () {
        selected = s.codice; lastSig = signature(lastState); setPressed(); loadSeries();   // in place: the button that was pressed keeps the focus
      });
      td.appendChild(b);
      if (s.finto) td.appendChild(el('span', { 'class': 'tag-finto' }, 'finto'));   // v0.4.40 (design 22.3, rule 4): the mark next to the name
      tr.appendChild(td);
      tr.appendChild(statoCell(s));   // v0.4.35
      if (s.ultima) {
        tr.appendChild(cell('Ultimo valore', value(s.ultima.valore, s.unita), 'num'));
        tr.appendChild(cell('Rilevato il', local(s.ultima.osservata_utc), 'num'));
        // v0.4.36 (design 18.3) · next to «da verificare» (or «rifiutata») the reason, in words
        var why = s.ultima.qualita === 'VALID' ? '' : motivoAdesso(s.ultima.motivo);
        var q = cell('Qualità', why ? undefined : (QUALITA[s.ultima.qualita] || s.ultima.qualita));
        if (why) {
          // v0.4.38 (design 20.I) · the reason has a line of its own, as wide as the card, left aligned, under the quality (it used to be squeezed in the right column)
          q.className = 'con-motivo';
          q.appendChild(el('span', { 'class': 'qualita-parola' }, QUALITA[s.ultima.qualita] || s.ultima.qualita));
          q.appendChild(el('span', { 'class': 'piccolo motivo-lettura' }, why));
        }
        tr.appendChild(q);
      } else {
        tr.appendChild(cell('Ultimo valore', s.stato === 'mai' ? 'mai trasmesso' : 'nessuna lettura'));
        tr.appendChild(cell('Rilevato il', '—'));
        tr.appendChild(cell('Qualità', '—'));
      }
      if (conStima) {
        var n = s.stima_occupanti ? s.stima_occupanti.persone : null;
        var testo = !s.stima_configurata ? '' : n === null ? '—' : num(n, 0) + (n === 1 ? ' persona' : ' persone') + ' (stima)';
        tr.appendChild(cell('Persone presenti', testo, s.stima_configurata ? undefined : 'senza-stima'));
        if (!s.stima_configurata) tr.className = 'riga-senza-stima';
      }
      righe.push({ sensore: s, riga: tr });
    });
    // v0.4.41 (design 23.4) · grouped by zone when the switch is on (zone.js decides the groups and writes their one-line summary); otherwise the table of before
    var zone = window.PaginaComune && window.PaginaComune.zone;
    if (zone && zone.attivo(st.sensori)) zone.tabella(body, righe, conStima ? 6 : 5);
    else righe.forEach(function (x) { body.appendChild(x.riga); });
    if (zone) zone.comando('letture', st.sensori);
    if (keep !== null) {
      var again = Array.prototype.filter.call(document.querySelectorAll('button.sensore'), function (x) { return x.getAttribute('data-codice') === keep; })[0];
      if (again) again.focus();
    }
    if (selected === null && st.sensori.length > 0) { selected = st.sensori[0].codice; lastSig = ''; render(st); loadSeries(); }
    else if (selected !== null && stampOf(st) !== lastStamp && guardata()) loadSeries();
  }

  function loadState() {
    return get('/pagina/stato').then(function (st) {
      var first = lastState === null; render(st); document.getElementById('aggiornato').textContent = 'Aggiornato alle ' + hm(new Date().toISOString()) + '. La pagina si aggiorna da sola ogni 30 secondi.';
      return first;
    }).catch(function (e) {
      document.getElementById('sez-collegamento').hidden = false;   // v0.4.38 (design 20.2): a fault is never hidden
      showLink('WAITING', e.message === MSG_RETE ? 'Il Raccoglitore non risponde: la pagina riprova da sola fra 30 secondi.' : e.message);
    });
  }

  // v0.4.35 · the chart is drawn again as soon as the latest reading of the chosen sensor changes (the first reading of a new sensor must not wait for the 30-second timer)
  var lastStamp = '';
  function stampOf(st) {
    var cur = st && selected !== null ? st.sensori.filter(function (x) { return x.codice === selected; })[0] : null;
    return selected + '|' + (cur && cur.ultima ? cur.ultima.osservata_utc : '');
  }
  function loadSeries() {
    var box = document.getElementById('grafico'), title = document.getElementById('titolo-grafico');
    if (selected === null) return;
    lastStamp = stampOf(lastState);
    var code = selected;
    // v0.4.39 (design 21.6) · at most 500 points: the program reduces a longer series keeping first, last and peaks, and says so
    get('/pagina/serie?ore=24&punti=' + PUNTI_GRAFICO + '&codice=' + encodeURIComponent(code)).then(function (data) {
      if (code !== selected) return;
      var info = lastState && lastState.sensori.filter(function (s) { return s.codice === code; })[0];
      title.textContent = (info ? info.nome : code) + ' – ultime 24 ore';   // an invented sensor has «(finto)» in its name
      draw(box, data, info ? info.nome : code);
    }).catch(function () { title.textContent = 'Il grafico non si può caricare in questo momento.'; });
  }

  var PUNTI_GRAFICO = 500;
  function draw(box, data, name) {
    lastSeries = { box: box, data: data, name: name };
    box.textContent = '';
    var rid = data.riduzione || null;   // v0.4.39 (design 21.6): what the program says about the reduction (null: an answer without it)
    var pts = data.punti.filter(function (p) { return p.qualita !== 'REJECTED'; });
    var rejected = rid ? rid.rifiutate : data.punti.length - pts.length;
    if (pts.length === 0) { box.appendChild(el('p', { 'class': 'piccolo' }, 'Nessuna lettura valida nelle ultime 24 ore.')); return; }
    // v0.4.36 (design 18.9) · one reading is not a line: a sentence instead of an empty drawing
    if (pts.length === 1) { box.appendChild(el('p', { 'class': 'piccolo', id: 'grafico-una' }, 'Una sola lettura: il grafico compare dalla seconda.')); return; }
    // v0.4.34 (accessibilita 5) · the drawing is made as wide as the box (at most 720): the texts are drawn at 12 px and shown at 12 px, whatever the screen.
    var W = Math.round(Math.max(280, Math.min(720, box.clientWidth || 720))), H = W >= 600 ? 260 : Math.round(W * 0.62), L = 56, R = 12, T = 12, B = 28;
    var xs = pts.map(function (p) { return new Date(p.osservata_utc).getTime(); });
    var ys = pts.map(function (p) { return parseFloat(p.valore); });
    var x0 = xs[0], x1 = xs[xs.length - 1], y0 = Math.min.apply(null, ys), y1 = Math.max.apply(null, ys);
    if (x1 === x0) x1 = x0 + 1;
    if (y1 === y0) { y0 -= 1; y1 += 1; }
    var pad = (y1 - y0) * 0.08; y0 -= pad; y1 += pad;
    function X(t) { return L + (t - x0) / (x1 - x0) * (W - L - R); }
    function Y(v) { return T + (1 - (v - y0) / (y1 - y0)) * (H - T - B); }
    var s = svg('svg', { 'class': 'grafico', viewBox: '0 0 ' + W + ' ' + H, role: 'img',
      'aria-label': 'Grafico di ' + name + ': ' + num(pts.length, 0) + ' valori' + (rid && rid.ridotto ? ' (ridotto: ' + num(rid.punti_mostrati, 0) + ' punti su ' + num(rid.punti_totali, 0) + ')' : '')
        + ', da ' + value(Math.min.apply(null, ys), data.unita) + ' a ' + value(Math.max.apply(null, ys), data.unita) });
    for (var i = 0; i <= 4; i++) {
      var v = y0 + (y1 - y0) * i / 4, y = Y(v);
      s.appendChild(svg('line', { 'class': 'griglia', x1: L, x2: W - R, y1: y, y2: y }));
      var t = svg('text', { x: L - 6, y: y + 4, 'text-anchor': 'end' }); t.textContent = num(v, Math.abs(y1 - y0) < 10 ? 1 : 0); s.appendChild(t);
    }
    // v0.4.39 (design 21.6) · a hole stays a hole: the line starts again at the first point of every stretch (the program marks it), it is never drawn across the hole
    function inizio(k) { return k === 0 || pts[k].inizio_tratto === true; }
    var d = pts.map(function (p, k) { return (inizio(k) ? 'M' : 'L') + X(xs[k]).toFixed(1) + ' ' + Y(ys[k]).toFixed(1); }).join(' ');
    s.appendChild(svg('path', { 'class': 'serie', d: d }));
    pts.forEach(function (p, k) {
      var solo = inizio(k) && (k === pts.length - 1 || inizio(k + 1));   // a stretch of one point has no line: its point is always drawn
      if (pts.length > 300 && p.qualita === 'VALID' && !solo) return;
      var cx = X(xs[k]), cy = Y(ys[k]);
      if (p.qualita === 'SUSPECT') s.appendChild(svg('polygon', { 'class': 'dubbio', points: cx + ',' + (cy - 5) + ' ' + (cx + 5) + ',' + (cy + 4) + ' ' + (cx - 5) + ',' + (cy + 4) }));
      else s.appendChild(svg('circle', { 'class': 'punto', cx: cx, cy: cy, r: 2.5 }));
    });
    var a = svg('text', { x: L, y: H - 8 }); a.textContent = asse(x0); s.appendChild(a);
    var b = svg('text', { x: W - R, y: H - 8, 'text-anchor': 'end' }); b.textContent = asse(x1); s.appendChild(b);
    box.appendChild(s);
    var note = 'Unità: ' + (Object.prototype.hasOwnProperty.call(UNITA, data.unita) ? (UNITA[data.unita] || 'numero') : data.unita) + '. I triangoli ambra sono letture da verificare.';
    if (rejected > 0) note += ' ' + num(rejected, 0) + (rejected === 1 ? ' lettura rifiutata non è disegnata.' : ' letture rifiutate non sono disegnate.');
    if (rid && rid.tratti > 1) note += ' La linea si interrompe dove mancano le letture (' + num(rid.tratti - 1, 0) + (rid.tratti === 2 ? ' buco' : ' buchi') + ').';
    box.appendChild(el('p', { 'class': 'piccolo' }, note));
    // the sentence is the program's: «Grafico ridotto a N punti su M…»
    if (rid && rid.frase) box.appendChild(el('p', { 'class': 'piccolo', id: 'grafico-ridotto' }, rid.frase));
  }
  var resizeTimer = null;
  window.addEventListener('resize', function () {
    clearTimeout(resizeTimer);
    resizeTimer = setTimeout(function () { if (lastSeries && lastSeries.box.firstChild) draw(lastSeries.box, lastSeries.data, lastSeries.name); }, 150);
  });

  // v0.4.34 (prestazioni 1) · the page asks the program only when it is looked at: the tab is visible AND the view «Ultime letture» is open. It asks at once when it is looked at again.
  function guardata() { return !document.hidden && !document.getElementById('vista-letture').hidden; }
  // v0.4.40 · while «Grafici» is open the line at the top (and the banner of the invented sensors) keeps being asked every 30 seconds too
  function inGrafici() { var g = document.getElementById('vista-grafici'); return !document.hidden && g && !g.hidden; }
  function tick() { if (inGrafici()) { loadState(); return; } if (!guardata()) return; loadState().then(function () { if (selected !== null && guardata()) loadSeries(); }); }

  // v0.4.32 - the helpers the «Analisi» view (analisi.js) shares, so number and date rules live in one place.
  // v0.4.35 · after a change of the configuration the page asks for the state every 3 seconds for three minutes, so that the first reading of a new sensor shows up without reloading
  var fastUntil = 0, fastTimer = null;
  function accelera(ms) {
    fastUntil = Date.now() + ms;
    if (fastTimer === null) fastTimer = setTimeout(fast, 0);
  }
  function fast() {
    fastTimer = null;
    if (Date.now() > fastUntil) return;
    // the line at the top is on every view: while the person is in «Impostazioni» (where the change was made) the state is asked too, for these three minutes only
    if (guardata() || (!document.hidden && !document.getElementById('vista-impostazioni').hidden)) loadState();
    fastTimer = setTimeout(fast, 3000);
  }
  window.PaginaComune = { num: num, two: two, local: local, el: el, svg: svg, value: value, valueFine: valueFine, get: get, scorri: scorri, annuncia: annuncia, titolo: titolo, riprendi: tick,
    accelera: accelera, aggiornaStato: loadState, vistaInVista: function () { vistaInVista(); }, motivi: MOTIVI, motiviAumenti: MOTIVI_AUMENTI, suStato: function (f) { ascoltatori.push(f); if (lastState) f(lastState); }, stato: function () { return lastState; }, shape: shape, nomeCorto: nomeCorto, freschezza: etichettaFreschezza,
    ridisegnaTabella: function () { if (lastState) { lastSig = ''; render(lastState); } },   // v0.4.41 (design 23.4): the switch «Raggruppa per zona» was moved
    nomeSensore: function (code) { var s = lastState && lastState.sensori.filter(function (x) { return x.codice === code; })[0]; return s ? s.nome : code; } };

  tick();
  setInterval(tick, 30000);
  document.addEventListener('visibilitychange', function () { if (!document.hidden) tick(); });
})();
