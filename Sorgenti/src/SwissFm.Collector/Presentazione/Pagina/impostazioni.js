// v0.4.35 - the view «Impostazioni» (named «Primi passi» while there is no sensor): the collection point with «Prova il collegamento», the sensors (add, change, take away), «Prova» of the
// address of a sensor, the report to download. The page only SENDS what is typed: every rule (the sentences, what is valid, what is written in the file) is the program's; the sentence it answers
// is shown next to the field it is about. Forms: real labels, errors tied to the field (aria-describedby, aria-invalid), the focus goes to the first wrong field, Enter sends, a button that cannot
// be pressed says why, nothing typed is lost when a sending fails. The focus never falls on the body after a redraw or a sending.
// v0.4.36 (design 18) - second round of «Uso semplice»: ONE button «Prova e salva» for the collection point (it saves only if the test succeeds; «Salva lo stesso» is a second, explicit
// action), address and port already written (localhost, 1883) when nothing is set, «Ascolta tutto per 30 secondi» in the form of a sensor (the list of the addresses that transmitted: choosing
// one goes on like the result of «Prova»), the three steps shown compactly (only the step in progress is open) and decided by the program (primi_passi in the state), never by the page.
// v0.4.38 (design 20) - third round: in the form of a sensor first the address (with «Ascolta tutto per 30 secondi» as the main action and «Prova questo indirizzo» next to it), then the
// value, then the name, already written by the program; «Registra entrambi» prepares one sensor for each number of a message and saves them with ONE writing; a failed test says a short
// sentence first and the whole explanation under «Cosa fare»; the raw message is under «Dettagli»; the rules of the address appear only as the error of the field (asked to the program);
// «Avvia con Windows» is a switch (only where the program says it is available). Every sentence and every rule is still the program's.
// v0.4.43.3 (RR-27, design 28) · the view has an explicit STATE (INITIAL_LOADING, READY, DIRTY, SAVING, SAVED, ERROR, CONFLICT; see «the state of the view» below). The cause of RR-27 was that the
// answer to the reading of the configuration, whenever it arrived, filled the fields again (and drew the list of the sensors again): what the person had typed in the meantime was lost.
// Now: every reading has a sequence number and an AbortController, only the LATEST counts, a reading that arrives for a view with unsaved changes is DISCARDED (the form is never filled
// again over what was typed), the fields are disabled while the first reading is in progress, a save disables the save buttons (one request) and makes the readings in flight obsolete,
// every request has a time limit (15 s) and says in words what went wrong (error of the program, timeout, program not reachable), leaving the page or the view with unsaved changes
// is warned, and a write carries the fingerprint of the configuration that was read (header X-Impronta-Configurazione): if the file changed meanwhile the program answers 409 and the page
// shows both versions and lets the person reload or overwrite on purpose. Nothing typed is ever dropped without a sentence that says so.
'use strict';
(function () {
  var C = window.PaginaComune;
  if (!C) return;
  var el = C.el;
  var MSG_RETE = 'Il programma non risponde: riprovare fra poco.';
  var MSG_RISPOSTA = 'Il programma non ha risposto come previsto: riprovare fra poco.';
  var P = '/pagina/configurazione';
  var token = null, cfg = null, built = false, decided = false, busy = false;
  var mostraPassi = false, aperti = {};   // v0.4.36: whether the steps are on screen, and the steps opened or closed by hand (1 and 2)
  var corpo = document.getElementById('imp-corpo'), statoP = document.getElementById('imp-stato'), titolo = document.getElementById('t-impostazioni');
  var runs = {};       // the tests being made (an AbortController each), so that a page that is left stops them
  var ref = {};        // the elements the code needs again

  // ---------------- v0.4.43.3 (RR-27) · the state of the view ----------------
  // The time limit of a request of the configuration (reading and writing): 15 seconds. The tests of the collection point and of the addresses have their own, longer limits (10 and 30 s, decided by the program).
  var TEMPO_MAX_MS = 15000;
  var MSG_TEMPO = 'Il programma non ha risposto entro 15 secondi.';
  var MSG_RETE_SCRITTURA = 'Il programma non risponde: la connessione è interrotta o il programma è fermo. Non è certo che le modifiche siano state salvate.';
  var MSG_TEMPO_SCRITTURA = MSG_TEMPO + ' Non è certo che le modifiche siano state salvate: ricaricare le impostazioni per vederlo.';
  var impronta = null;           // the fingerprint of the configuration the page shows (it goes back with every write)
  var seqLettura = 0, ctlLettura = null, inLettura = 0;   // the readings: number of the latest, its AbortController, how many are in flight
  var ultimoEsito = null, messaggioErrore = '', erroreDiCaricamento = false;   // how the last attempt ended: 'SAVED', 'ERROR' or null (cleared by the next edit)
  var conflitto = null;          // the conflict being shown (null: none)
  var notaAltrove = false;       // a reading that was discarded showed that the configuration changed elsewhere while the form has unsaved changes
  var base = {};                 // form id -> its fields as they were read or saved: a form that differs from it is DIRTY
  var vistaStato = 'INITIAL_LOADING', bloccati = false, avvisatoFuori = false;
  var avvioInCorso = false;
  // the line of the state, the retry button (only when the reading failed) and the panel of a conflict live between the status line and the body of the view (the body is drawn again, they are not)
  var scatola = el('div', { id: 'imp-vista-box' });
  ref.vista = el('p', { id: 'imp-vista', 'class': 'piccolo', role: 'status', 'aria-live': 'polite', hidden: 'hidden' });
  ref.riprova = el('button', { type: 'button', 'class': 'azione', id: 'imp-riprova', hidden: 'hidden' }, 'Riprova a caricare le impostazioni');
  ref.conflitto = el('section', { id: 'imp-conflitto', 'class': 'conflitto', role: 'group', 'aria-labelledby': 'imp-conflitto-t', tabindex: '-1', hidden: 'hidden' });
  scatola.appendChild(ref.vista); scatola.appendChild(ref.riprova); scatola.appendChild(ref.conflitto);
  statoP.parentNode.insertBefore(scatola, statoP.nextSibling);

  // ---------------- the program ----------------
  // v0.4.43.3 (RR-27) · the reading of the configuration: a sequence number and an AbortController for each request; the previous one is aborted (only the latest counts); a time limit; and a
  // sentence for each way it can go wrong (the program answers with an error, it does not answer in time, it cannot be reached). An aborted request is «obsoleta»: not an error.
  function leggiConfigurazione() {
    if (ctlLettura) { try { ctlLettura.abort(); } catch (e) { /* already over */ } }
    var ctl = new AbortController(), mia = ++seqLettura, scaduto = false, fine = false;
    ctlLettura = ctl; inLettura++;
    var timer = setTimeout(function () { scaduto = true; ctl.abort(); }, TEMPO_MAX_MS);
    function chiudi() { if (!fine) { fine = true; clearTimeout(timer); inLettura--; if (ctlLettura === ctl) ctlLettura = null; } }
    function guasto2(e, quando) {
      if (scaduto) return new Error(MSG_TEMPO + ' Riprovare fra poco.');
      if (e && e.name === 'AbortError') { var o = new Error('obsoleta'); o.obsoleta = true; return o; }
      return new Error(quando === 'rete' ? MSG_RETE : MSG_RISPOSTA);
    }
    return fetch(P, { cache: 'no-store', signal: ctl.signal }).then(function (r) {
      return r.json().then(function (j) {
        if (!r.ok) throw new Error('Il programma ha risposto con un errore (HTTP ' + r.status + (j && j.errore ? ': ' + j.errore : '') + '): riprovare fra poco.');
        return { j: j, mia: mia };
      }, function (e) {
        if (scaduto || (e && e.name === 'AbortError')) throw guasto2(e, 'corpo');
        throw new Error(r.ok ? MSG_RISPOSTA : 'Il programma ha risposto con un errore (HTTP ' + r.status + '): riprovare fra poco.');
      });
    }, function (e) { throw guasto2(e, 'rete'); }).then(function (x) { chiudi(); return x; }, function (e) { chiudi(); throw e; });
  }
  // Every reading that is still in flight is obsolete from now on: a save has changed the configuration, what they bring is older than what the page shows.
  function invalidaLetture() { seqLettura++; if (ctlLettura) { try { ctlLettura.abort(); } catch (e) { /* already over */ } } }
  // «scrittura»: a write of the configuration (time limit, fingerprint of what was read: «impronta» overrides it, for «overwrite on purpose»); null for the other requests.
  function invia(path, body, signal, scrittura) {
    var h = { 'Content-Type': 'application/json', 'X-Gettone': token || '' }, scaduto = false, timer = null;
    if (scrittura) {
      var imp = scrittura.impronta !== undefined && scrittura.impronta !== null ? scrittura.impronta : impronta;
      if (imp) h['X-Impronta-Configurazione'] = imp;
      var ctl = new AbortController(); signal = ctl.signal;
      timer = setTimeout(function () { scaduto = true; ctl.abort(); }, TEMPO_MAX_MS);
    }
    function fine() { if (timer) clearTimeout(timer); }
    return fetch(path, { method: 'POST', headers: h, body: JSON.stringify(body), cache: 'no-store', signal: signal }).then(function (r) {
      return r.json().then(function (j) {
        fine();
        if (scrittura && r.status === 200 && j && typeof j.impronta === 'string') { impronta = j.impronta; invalidaLetture(); }
        return { stato: r.status, corpo: j };
      }, function () {
        fine();
        throw new Error(scaduto ? MSG_TEMPO_SCRITTURA : scrittura && r.status >= 500 ? 'Il programma ha risposto con un errore (HTTP ' + r.status + '): non è certo che le modifiche siano state salvate.' : MSG_RISPOSTA);
      });
    }, function (e) { fine(); if (scaduto) throw new Error(MSG_TEMPO_SCRITTURA); if (e && e.name === 'AbortError') throw e; throw new Error(scrittura ? MSG_RETE_SCRITTURA : MSG_RETE); });
  }
  // v0.4.36 · the program listens for one request at a time, and it needs a moment to notice that a listening was cancelled from here: a «già in corso» (409) that comes within five
  // seconds of a cancellation made by this page is asked again (at most five times, every 700 ms) instead of being shown.
  var annullatoIl = 0;
  function inviaAscolto(path, body, signal, giro) {
    return invia(path, body, signal).then(function (r) {
      if (r.stato !== 409 || (giro || 0) >= 5 || Date.now() - annullatoIl > 5000) return r;
      return new Promise(function (ok, no) {
        var t = setTimeout(function () { signal.removeEventListener('abort', stop); ok(inviaAscolto(path, body, signal, (giro || 0) + 1)); }, 700);
        function stop() { clearTimeout(t); var e = new Error('annullato'); e.name = 'AbortError'; no(e); }
        signal.addEventListener('abort', stop);
      });
    });
  }
  window.addEventListener('pagehide', function () { Object.keys(runs).forEach(function (k) { try { runs[k].abort(); } catch (e) { /* closing */ } }); if (ctlLettura) { try { ctlLettura.abort(); } catch (e) { /* closing */ } } });

  // ---------------- v0.4.43.3 (RR-27) · unsaved changes, and the state of the view ----------------
  // A form is DIRTY when its fields differ from what was read or saved (a snapshot of its named fields, taken whenever the program fills the form): typing and then writing the old value again
  // is not a change. The forms of this view: the collection point (f-punto), the new sensor (f-n) and the sensors being changed (f-m0, f-m1, …).
  function istantanea(f) {
    var o = [];
    Array.prototype.forEach.call(f.querySelectorAll('input, select, textarea'), function (x) {
      if (!x.name || x.type === 'button' || x.type === 'submit') return;
      o.push(x.name + '=' + (x.type === 'checkbox' || x.type === 'radio' ? (x.checked ? '1' : '0') : x.value));
    });
    return o.join('\u0001');
  }
  function forme() { return Array.prototype.filter.call(corpo.querySelectorAll('form'), function (f) { return /^f-(punto|n|m\d+)$/.test(f.id); }); }
  function rebase(id) { var f = document.getElementById(id); if (f) base[id] = istantanea(f); }
  function sporca(f) { return base[f.id] !== undefined && istantanea(f) !== base[f.id]; }
  function sporche() { return forme().filter(sporca); }
  function sporco() { return forme().some(sporca); }
  function nomeForma(f) { return f.id === 'f-punto' ? 'il punto di raccolta' : f.id === 'f-n' ? 'il nuovo sensore' : 'un sensore'; }

  // The fields are disabled while the first reading is in progress (nothing can be typed that the answer would then overwrite); the marked ones are enabled again afterwards.
  function bloccaCampi(on) {
    if (on === bloccati) return;
    bloccati = on;
    if (on) {
      if (!built) corpo.setAttribute('inert', '');   // only the first reading blocks the whole body; a re-reading of a view that is already drawn only disables the fields (the buttons «Modifica», «Togli» stay usable)
      Array.prototype.forEach.call(corpo.querySelectorAll('input, select, textarea'), function (x) { if (!x.disabled) { x.disabled = true; x.setAttribute('data-carica', '1'); } });
    } else {
      corpo.removeAttribute('inert');
      Array.prototype.forEach.call(corpo.querySelectorAll('[data-carica]'), function (x) { x.disabled = false; x.removeAttribute('data-carica'); });
    }
  }
  // INITIAL_LOADING (reading in progress, nothing unsaved) > CONFLICT > SAVING > ERROR > DIRTY > SAVED > READY
  function calcolaStato() {
    var dirty = sporco();
    if (inLettura > 0 && !dirty) return 'INITIAL_LOADING';
    if (conflitto) return 'CONFLICT';
    if (busy) return 'SAVING';
    if (ultimoEsito === 'ERROR') return 'ERROR';
    if (dirty) return 'DIRTY';
    return ultimoEsito === 'SAVED' ? 'SAVED' : 'READY';
  }
  function testoVista(st) {
    if (st === 'DIRTY') return 'Modifiche non salvate: restano scritte qui finché non si salva o non si chiude la modifica.' + (notaAltrove ? ' Nel frattempo la configurazione sul programma è cambiata (un\'altra pagina o il file): salvando verrà chiesto come procedere.' : '');
    if (st === 'SAVING') return 'Salvataggio in corso…';
    if (st === 'SAVED') return 'Salvato: nessuna modifica in sospeso.';
    if (st === 'ERROR') return messaggioErrore;
    if (st === 'CONFLICT') return 'Conflitto: la configurazione sul programma è cambiata dopo che questa pagina l\'ha letta. Quanto scritto qui non è stato salvato: scegliere sotto come procedere.';
    return '';
  }
  // Redraws what the state says: the attribute data-stato (for the page and for the tests), aria-busy, the disabled fields, the line of the state, the retry button and the warning that is
  // shown when the view is left with unsaved changes.
  function aggiornaVista() {
    var st = calcolaStato(), dirty = st === 'DIRTY' || ((st === 'ERROR' || st === 'CONFLICT' || st === 'SAVING') && sporco());
    vistaStato = st;
    corpo.setAttribute('data-stato', st); ref.vista.setAttribute('data-stato', st);
    var occupato = st === 'INITIAL_LOADING' || st === 'SAVING';
    corpo.setAttribute('aria-busy', occupato ? 'true' : 'false');
    bloccaCampi(st === 'INITIAL_LOADING');
    var t = testoVista(st);
    if (ref.vista.textContent !== t) ref.vista.textContent = t;
    ref.vista.hidden = t === '';
    ref.riprova.hidden = !(st === 'ERROR' && erroreDiCaricamento);
    ref.conflitto.hidden = st !== 'CONFLICT';
    // the save buttons say they cannot be pressed while a save is in progress, without losing the focus (aria-disabled, not disabled)
    Array.prototype.forEach.call(corpo.querySelectorAll('button[type=submit], #p-salva-lo-stesso, [id$="-insieme-salva"], [id^="togli-si-"]'), function (b) {
      if (st === 'SAVING') b.setAttribute('aria-disabled', 'true'); else b.removeAttribute('aria-disabled');
    });
    // the view is left with unsaved changes: nothing is lost (the view is only hidden), and it is said, on screen and to a screen reader
    var fuori = document.getElementById('vista-impostazioni').hidden, av = document.getElementById('avviso-modifiche');
    if (av) {
      var mostraAvviso = fuori && dirty;
      if (mostraAvviso) av.textContent = 'In «Impostazioni» ci sono modifiche non salvate: restano scritte. Per salvarle tornare a «Impostazioni».';
      av.hidden = !mostraAvviso;
      if (mostraAvviso && !avvisatoFuori) { var an = document.getElementById('annuncio'); if (an) an.textContent = an.textContent + ' Attenzione: in Impostazioni ci sono modifiche non salvate. Restano scritte, ma non sono salvate.'; }   // added to what was said about the view just opened
      avvisatoFuori = mostraAvviso;
    }
    if (!dirty && !conflitto) notaAltrove = false;
  }
  window.addEventListener('beforeunload', function (ev) { if (sporco() || busy) { ev.preventDefault(); ev.returnValue = ''; return ''; } });
  // a new edit ends an old «Salvato» or «Non salvato»: the state is then DIRTY again
  corpo.addEventListener('input', function () { if (ultimoEsito) ultimoEsito = null; aggiornaVista(); });
  corpo.addEventListener('change', function () { if (ultimoEsito) ultimoEsito = null; aggiornaVista(); });
  function occupa(on) { busy = on; aggiornaVista(); }
  function fallito(frase) { ultimoEsito = 'ERROR'; erroreDiCaricamento = false; messaggioErrore = 'Non salvato: ' + frase + ' Quanto scritto resta nella pagina.'; }

  // ---------------- v0.4.43.3 (RR-27) · the configuration changed elsewhere: both versions are shown ----------------
  var ET_PUNTO = { indirizzo: 'Indirizzo', porta: 'Porta', utente: 'Utente', tls: 'Collegamento cifrato (TLS)' };
  var ET_SENSORE = { nome: 'Nome', indirizzo: 'Indirizzo', valore: 'Nome del valore', tipo_di_misura: 'Che cosa misura', unita: 'Unità', tipo: 'Come si legge il valore', locale: 'Locale',
    in_servizio_dal: 'In servizio dal', intervallo_atteso_secondi: 'Intervallo atteso (s)', intervallo_minimo_secondi: 'Distanza minima (s)', silenzio_minuti: 'Silenzio (minuti)', zona: 'Zona',
    limite_orario_min: 'Consumo minimo orario', limite_orario_max: 'Consumo massimo orario', padre: 'Contatore principale', resto_massimo_percento: 'Resto massimo (%)', contatore_associato: 'Contatore dello stesso circuito' };
  function mostrato(x) { return x === true ? 'sì' : x === false ? 'no' : x === undefined || x === null || x === '' ? '(vuoto)' : String(x); }
  function differenze(sul, qui, etichette) {
    var out = [];
    Object.keys(etichette).forEach(function (k) { if (mostrato(sul[k]) !== mostrato(qui[k])) out.push([etichette[k], mostrato(sul[k]), mostrato(qui[k])]); });
    return out;
  }
  function righeConflitto(info) {
    var c = info.conf || { punto: {}, sensori: [] }, r = [];
    if (info.tipo === 'punto') {
      r = differenze(c.punto || {}, info.dati, ET_PUNTO);
      if (info.dati.password_azione === 'sostituisci') r.push(['Password', 'quella salvata sul programma', 'una nuova (non mostrata)']);
      if (info.dati.password_azione === 'togli') r.push(['Password', 'quella salvata sul programma', 'da togliere']);
    } else if (info.tipo === 'sensore') {
      var sul = (c.sensori || []).filter(function (x) { return x.codice === info.dati.codice; })[0];
      if (!sul) r.push(['Sensore «' + (info.dati.nome || info.dati.codice) + '»', info.dati.nuovo ? 'non c\'è (' + (c.sensori || []).length + ' sensori)' : 'non c\'è più', info.dati.nuovo ? 'da aggiungere' : 'da modificare']);
      else r = differenze(sul, info.dati, ET_SENSORE);
    } else if (info.tipo === 'togli') r.push(['Sensore «' + info.nome + '»', (c.sensori || []).some(function (x) { return x.codice === info.dati.codice; }) ? 'c\'è ancora' : 'non c\'è già più', 'da togliere']);
    else r.push(['Sensori', 'sul programma ce ne sono ' + (c.sensori || []).length, 'da aggiungere: ' + (info.dati.sensori || []).length]);
    return r;
  }
  function mostraConflitto(info) {
    conflitto = info; ultimoEsito = null;
    var box = ref.conflitto;
    box.textContent = '';
    box.appendChild(el('p', { id: 'imp-conflitto-t' }, 'Conflitto di configurazione'));
    box.firstChild.className = 'conflitto-titolo';
    box.appendChild(el('p', { id: 'imp-conflitto-frase' }, info.frase));
    var righe = righeConflitto(info), ul = el('ul', { id: 'imp-conflitto-elenco', 'class': 'conflitto-elenco' });
    if (righe.length === 0) ul.appendChild(el('li', null, 'I valori che si volevano salvare sono uguali a quelli che ora ci sono sul programma.'));
    righe.forEach(function (x) { ul.appendChild(el('li', null, x[0] + ': sul programma ora «' + x[1] + '», scritto qui «' + x[2] + '».')); });
    box.appendChild(ul);
    var az = el('div', { 'class': 'azioni-form' });
    az.appendChild(bottone('Ricarica dal programma (le modifiche scritte qui si perdono)', { id: 'imp-conflitto-ricarica' }, function () { ricaricaDopoConflitto(info); }));
    az.appendChild(bottone('Salva lo stesso, sovrascrivendo', { id: 'imp-conflitto-sovrascrivi', 'class': 'azione pericolo' }, function () { var i = info; conflitto = null; aggiornaVista(); i.rifai(i.impronta_attuale); }));
    az.appendChild(bottone('Continua a modificare', { id: 'imp-conflitto-continua' }, function () { conflitto = null; aggiornaVista(); }));
    box.appendChild(az);
    aggiornaVista();
    box.focus();
    C.annuncia('Conflitto: la configurazione sul programma è cambiata. Scegliere come procedere.');
  }
  // a 409 of a write that carried the fingerprint: «conflitto» in the body (a 409 without it is the older refusals, shown as before). True when it was a conflict.
  function eConflitto(r) { return r.stato === 409 && r.corpo && r.corpo.conflitto === true; }
  function conflittoRilevato(tipo, r, dati, rifai, nome) {
    mostraConflitto({ tipo: tipo, dati: dati, nome: nome, frase: r.corpo.frase || r.corpo.errore, conf: r.corpo.configurazione, impronta_attuale: r.corpo.impronta_attuale, rifai: rifai });
  }
  // «Ricarica»: what the program has now replaces what the page shows, and every unsaved change of this view is dropped (the person asked for it, in words).
  function ricaricaDopoConflitto(info) {
    cfg = info.conf; impronta = info.impronta_attuale; invalidaLetture();
    conflitto = null; ultimoEsito = null; notaAltrove = false;
    Array.prototype.forEach.call(corpo.querySelectorAll('.pannello'), function (pan) { if (!pan.hidden) { pan.hidden = true; pan.textContent = ''; } });
    var fn = document.getElementById('f-n'); if (fn) { fn.reimposta(); rebase('f-n'); }
    aggiorna(); riempiPunto();
    stato('Configurazione ricaricata dal programma: le modifiche non salvate sono state scartate.'); C.annuncia('Configurazione ricaricata dal programma. Le modifiche non salvate sono state scartate.');
    aggiornaVista();
    (ref.titoloSensori.hidden ? ref.t2 : ref.titoloSensori).focus();
  }

  // ---------------- small builders ----------------
  function bottone(text, attrs, fn) {
    var a = { type: 'button', 'class': 'azione' };
    if (attrs) for (var k in attrs) a[k] = attrs[k];
    var b = el('button', a, text);
    if (fn) b.addEventListener('click', fn);
    return b;
  }
  // A field of a form: a real <label for>, the help, the input, and the place of the error (tied by aria-describedby).
  function campo(prefix, name, label, o) {
    o = o || {};
    var id = prefix + '-' + name.replace(/\./g, '-');
    var wrap = el('div', { 'class': 'campo' + (o.classe ? ' ' + o.classe : '') });
    var lab = el('label', { 'for': id }, label);
    var desc = [], input;
    if (o.tag === 'select') {
      input = el('select', null);
      (o.opzioni || []).forEach(function (x) { input.appendChild(el('option', { value: x[0] }, x[1])); });
    } else {
      var a = { type: o.type || 'text', autocomplete: 'off', spellcheck: 'false' };
      if (o.numerico) a.inputmode = 'numeric';
      if (o.placeholder) a.placeholder = o.placeholder;
      input = el('input', a);
    }
    input.id = id; input.name = name;
    if (o.valore !== undefined && o.valore !== null) input.value = o.valore;
    if (o.disabilitato) input.disabled = true;
    wrap.appendChild(lab);
    if (o.aiuto) { wrap.appendChild(el('span', { 'class': 'aiuto', id: id + '-aiuto' }, o.aiuto)); desc.push(id + '-aiuto'); }
    wrap.appendChild(input);
    var err = el('span', { 'class': 'errore-campo', id: id + '-err', role: 'alert' });
    desc.push(id + '-err');
    input.setAttribute('aria-describedby', desc.join(' '));
    wrap.appendChild(err);
    input.addEventListener('input', function () { pulisci(input); });
    input.addEventListener('change', function () { pulisci(input); });
    return { wrap: wrap, input: input };
  }
  function casella(prefix, name, label, checked, aiuto) {
    var id = prefix + '-' + name;
    var wrap = el('div', { 'class': 'campo' });
    var l = el('label', { 'class': 'casella', 'for': id });
    var input = el('input', { type: 'checkbox' });
    input.id = id; input.name = name; input.checked = !!checked;
    l.appendChild(input); l.appendChild(el('span', null, label));
    wrap.appendChild(l);
    var desc = [];
    if (aiuto) { wrap.appendChild(el('span', { 'class': 'aiuto', id: id + '-aiuto' }, aiuto)); desc.push(id + '-aiuto'); }
    wrap.appendChild(el('span', { 'class': 'errore-campo', id: id + '-err', role: 'alert' })); desc.push(id + '-err');
    input.setAttribute('aria-describedby', desc.join(' '));
    input.addEventListener('change', function () { pulisci(input); });
    return { wrap: wrap, input: input };
  }
  function pulisci(input) {
    input.removeAttribute('aria-invalid');
    var e = document.getElementById(input.id + '-err');
    if (e) e.textContent = '';
  }
  function v(prefix, name) { var x = document.getElementById(prefix + '-' + name.replace(/\./g, '-')); return x ? x.value : ''; }
  function set(prefix, name, value) { var x = document.getElementById(prefix + '-' + name.replace(/\./g, '-')); if (x) x.value = value; }
  function sel(prefix, name, on) { var x = document.getElementById(prefix + '-' + name); return x ? x.checked : !!on; }

  // The sentence of the program, next to the field it is about; the focus goes to that field (its <details> are opened first). Without a field: to the message of the form.
  function errore(prefix, name, frase) {
    if (prefix !== 'r') { fallito(frase); aggiornaVista(); }   // v0.4.43.3: the state of the view says it too
    var id = prefix + '-' + String(name || '').replace(/\./g, '-');
    var input = name ? document.getElementById(id) : null;
    if (input && !input.disabled) {
      for (var d = input.closest('details'); d; d = d.parentElement ? d.parentElement.closest('details') : null) d.open = true;
      input.setAttribute('aria-invalid', 'true');
      document.getElementById(id + '-err').textContent = 'Attenzione: ' + frase;
      input.focus();
      return;
    }
    var g = document.getElementById(prefix + '-errore');
    g.textContent = 'Attenzione: ' + frase; g.hidden = false; g.focus();
  }
  // v0.4.38 (design 20.H) · a test that did not succeed: the short sentence first, then «Cosa fare» (closed) with the whole explanation; «dopo» (what was not saved, what can be done
  // from here) stays outside, always visible. Both sentences are the program's (frase_breve, frase): nothing is written here.
  function guasto(box, breve, lunga, dopo) {
    box.textContent = '';
    var riga = el('p', { 'class': 'esito-riga' });
    riga.appendChild(C.shape(false)); riga.appendChild(el('span', null, breve || lunga));
    box.appendChild(riga);
    if (breve && lunga && breve !== lunga) {
      var d = el('details', { 'class': 'cosa-fare' });
      d.appendChild(el('summary', null, 'Cosa fare'));
      d.appendChild(el('p', null, lunga));
      box.appendChild(d);
    }
    if (dopo) box.appendChild(el('p', { 'class': 'resta' }, dopo));
  }
  function senzaErrore(prefix) { var g = document.getElementById(prefix + '-errore'); if (g) { g.textContent = ''; g.hidden = true; } }
  function stato(text) { statoP.textContent = text; }

  // ---------------- the collection point ----------------
  function costruisciPunto() {
    var sec = el('section', { 'aria-labelledby': 't-punto', 'class': 'imp-sezione', id: 'sez-punto' });
    ref.titoloPunto = el('h3', { id: 't-punto', tabindex: '-1' }, 'Punto di raccolta');
    sec.appendChild(ref.titoloPunto);
    // v0.4.36 (design 18.7) · a fixed line that says what it is
    sec.appendChild(el('p', { 'class': 'piccolo', id: 'p-cose' }, 'Il punto di raccolta è un broker MQTT, per esempio Mosquitto: il programma a cui i sensori mandano le letture. Il Raccoglitore si collega e ascolta soltanto, non invia mai nulla ai sensori.'));
    var f = el('form', { id: 'f-punto', novalidate: 'novalidate', 'aria-labelledby': 't-punto' });
    var ind = campo('p', 'indirizzo', 'Indirizzo del punto di raccolta', { aiuto: 'localhost se il punto di raccolta è su questo computer; altrimenti l\'indirizzo del computer che lo gestisce.' });
    var por = campo('p', 'porta', 'Porta', { valore: '1883', numerico: true, aiuto: 'Di solito 1883 (8883 con TLS).' });
    f.appendChild(ind.wrap); f.appendChild(por.wrap);
    var det = el('details', { id: 'p-altre' });
    det.appendChild(el('summary', null, 'Utente, password e TLS (solo se il punto di raccolta li chiede)'));
    var ute = campo('p', 'utente', 'Utente', {});
    var pwd = campo('p', 'password', 'Password', { type: 'password', aiuto: 'Non c\'è nessuna password salvata.' }   /* v0.4.35: the help text must exist (it is rewritten below) */);
    ref.pwdAiuto = pwd.wrap.querySelector('.aiuto');
    var tog = casella('p', 'togli-password', 'Togliere la password salvata', false);
    ref.togliPwd = tog;
    var tls = casella('p', 'tls', 'Collegamento cifrato (TLS)', false, 'Da attivare solo se il punto di raccolta lo usa. Senza TLS la password viaggia in chiaro sulla rete.');
    det.appendChild(ute.wrap); det.appendChild(pwd.wrap); det.appendChild(tog.wrap); det.appendChild(tls.wrap);
    f.appendChild(det);
    // v0.4.36 (design 18.6) · one button: it tests, and saves only if the test succeeds. «Salva lo stesso» appears only after a failed test.
    var azioni = el('div', { 'class': 'azioni-form' });
    ref.provaSalva = el('button', { type: 'submit', 'class': 'azione primario', id: 'p-prova-salva' }, 'Prova e salva');
    ref.salvaStesso = bottone('Salva lo stesso', { id: 'p-salva-lo-stesso', hidden: 'hidden', 'aria-describedby': 'p-esito' }, function () { salvaPunto(false); });
    azioni.appendChild(ref.provaSalva); azioni.appendChild(ref.salvaStesso);
    f.appendChild(azioni);
    f.appendChild(el('p', { 'class': 'motivo', id: 'p-motivo' }));
    f.appendChild(el('div', { 'class': 'esito', id: 'p-esito', role: 'status', 'aria-live': 'polite', tabindex: '-1' }));
    f.appendChild(el('p', { 'class': 'errore-form', id: 'p-errore', role: 'alert', tabindex: '-1', hidden: 'hidden' }));
    f.addEventListener('submit', function (ev) { ev.preventDefault(); provaESalva(); });
    ['input', 'change'].forEach(function (n) { f.addEventListener(n, function () { nascondiStesso(); aggiornaPunto(); }); });
    sec.appendChild(f);
    return sec;
  }
  // «Salva lo stesso» is offered for the data that were just tested: as soon as something is changed it goes away (the focus never stays on a button that disappears).
  function nascondiStesso() {
    if (ref.salvaStesso.hidden) return;
    if (document.activeElement === ref.salvaStesso) ref.provaSalva.focus();
    ref.salvaStesso.hidden = true;
  }
  function aggiornaPunto() {
    var ok = v('p', 'indirizzo').trim().length > 0;
    ref.provaSalva.disabled = !ok;
    document.getElementById('p-motivo').textContent = ok ? '' : 'Per provare e salvare scrivere prima l\'indirizzo del punto di raccolta.';
    if (!ok) ref.provaSalva.setAttribute('aria-describedby', 'p-motivo'); else ref.provaSalva.removeAttribute('aria-describedby');
  }
  // v0.4.43.3 (RR-27) · «tieni»: the fields are left as they are (the person typed more after the sending): only what the program says about the saved password is updated
  function riempiPunto(tieni) {
    var p = cfg.punto;
    // v0.4.36 (design 18.5) · nothing set yet: the usual address and port are written as real values (nothing is saved until the person saves)
    if (!tieni) {
      set('p', 'indirizzo', p.impostato ? p.indirizzo : 'localhost'); set('p', 'porta', p.impostato ? String(p.porta) : '1883'); set('p', 'utente', p.utente); set('p', 'password', '');
      document.getElementById('p-tls').checked = p.tls; ref.togliPwd.input.checked = false;
      rebase('f-punto');
    }
    ref.togliPwd.wrap.hidden = !p.password_impostata;
    ref.pwdAiuto.textContent = p.password_impostata ? 'Una password è salvata, ma non si può rileggere. Per cambiarla scriverne una nuova; altrimenti resta quella.' : 'Non c\'è nessuna password salvata.';
    nascondiStesso();
    aggiornaPunto();
  }
  function datiPunto() {
    var togli = ref.togliPwd.input.checked, pwd = v('p', 'password');
    var b = { indirizzo: v('p', 'indirizzo'), porta: v('p', 'porta'), utente: v('p', 'utente'), tls: document.getElementById('p-tls').checked };
    if (togli) b.password_azione = 'togli';
    else if (pwd.length > 0) { b.password_azione = 'sostituisci'; b.password = pwd; }
    else b.password_azione = 'mantieni';
    return b;
  }
  function esitoPunto(ok, text) {
    var e = document.getElementById('p-esito');
    e.textContent = '';
    var riga = el('p', { 'class': 'esito-riga' });
    riga.appendChild(C.shape(ok)); riga.appendChild(el('span', null, text));
    e.appendChild(riga);
  }
  // «Prova e salva»: first the test with what is typed (nothing is written); only if the collection point answers, the saving. A failed test says why and offers «Salva lo stesso».
  function provaESalva() {
    if (busy || runs.punto || ref.provaSalva.disabled) return;
    senzaErrore('p'); ref.salvaStesso.hidden = true;
    var b = datiPunto(), saved = cfg.punto;
    var body = { indirizzo: b.indirizzo, porta: b.porta, utente: b.utente, tls: b.tls, password: b.password || '' };
    if (b.password_azione === 'mantieni' && saved.password_impostata) body.usa_password_salvata = true;
    var ctl = new AbortController(); runs.punto = ctl;
    var e = document.getElementById('p-esito'); e.textContent = 'Prova in corso: al massimo 10 secondi…'; ref.provaSalva.setAttribute('aria-busy', 'true');
    invia(P + '/prova-collegamento', body, ctl.signal).then(function (r) {
      if (r.stato === 200 && r.corpo.riuscita) { delete runs.punto; return salvaPunto(true, b); }   // v0.4.37 (review SP-2): what is saved is what was tested, not what the fields say now
      if (r.stato === 200) {
        guasto(e, r.corpo.frase_breve, r.corpo.frase, 'Non è stato salvato nulla: correggere e riprovare, oppure «Salva lo stesso».');   // v0.4.38 (design 20.H)
        ref.salvaStesso.hidden = false;
      }
      else if (r.corpo && r.corpo.campo) { e.textContent = ''; errore('p', r.corpo.campo, r.corpo.frase); }
      else esitoPunto(false, ((r.corpo && (r.corpo.frase || r.corpo.errore)) || MSG_RISPOSTA) + ' Non è stato salvato nulla.');
    }).catch(function (x) { if (x && x.name === 'AbortError') e.textContent = 'Prova interrotta.'; else esitoPunto(false, x.message + ' Non è stato salvato nulla.'); })
      .then(function () { delete runs.punto; ref.provaSalva.removeAttribute('aria-busy'); });
  }
  // The saving. «provato» true: the test just succeeded. False: «Salva lo stesso», the explicit second action after a failed test. The program validates everything either way.
  // v0.4.37 (review SP-2) · «dati»: the data read from the fields BEFORE the test; the fields may have been changed while the test was running.
  // v0.4.43.3 (RR-27) · «ist»: the fields as they were when the data were read; if the person typed more while the request was on its way, those fields are NOT filled again (they stay, and the
  // state is DIRTY: the sentence says that what was typed after the sending is not saved). «imp»: the fingerprint to send («overwrite on purpose» sends the one the program just gave).
  function salvaPunto(provato, dati, ist, imp) {
    if (busy) return Promise.resolve();
    senzaErrore('p'); ultimoEsito = null; occupa(true);
    var b = dati || datiPunto();
    if (ist === undefined) ist = istantanea(document.getElementById('f-punto'));
    return invia(P + '/punto', b, undefined, { impronta: imp }).then(function (r) {
      if (r.stato === 200) {
        cfg = r.corpo.configurazione;
        var fp = document.getElementById('f-punto'), dopo = fp && istantanea(fp) !== ist;
        if (dopo) base['f-punto'] = ist;   // what was saved is the base: what was typed after the sending is still unsaved
        riempiPunto(dopo);
        ultimoEsito = 'SAVED';
        var text = provato ? 'Collegato e salvato: il punto di raccolta ha risposto. Il programma si collega da solo, senza bisogno di riavviarlo.'
          : 'Salvato senza una prova riuscita: il programma prova a collegarsi da solo e lo stato in alto dice se ci riesce.';
        esitoPunto(provato, text + (dopo ? ' Quanto è stato scritto dopo l\'invio NON è salvato: è ancora nei campi.' : ''));
        C.annuncia(provato ? 'Punto di raccolta provato e salvato.' : 'Punto di raccolta salvato senza una prova riuscita.');
        C.accelera(180000);
        return C.aggiornaStato().then(function () {
          var eraAperto = ref.passi && !ref.passi.hidden;
          aperti = {}; aggiorna(true);
          if (!eraAperto || ref.passi.hidden) return;   // the usual view: the result stays under the button, the focus stays where it is
          stato(text);                                    // the steps: step 1 closes, so the result is said at the top of the view too
          var pp = passiStato(), n = pp.in_corso === 2 ? document.getElementById('n-indirizzo') : null;   // v0.4.38 (design 20.B): the first field of step 2 is the address
          if (n) n.focus(); else if (pp.in_corso !== 1) ref.t1.focus();   // first run: on to step 2
        });
      } else if (eConflitto(r)) conflittoRilevato('punto', r, b, function (i) { return salvaPunto(provato, b, ist, i); });
      else if (r.corpo && r.corpo.campo) errore('p', r.corpo.campo, r.corpo.frase);
      else errore('p', null, (r.corpo && (r.corpo.frase || r.corpo.errore)) || MSG_RISPOSTA);
    }).catch(function (x) { errore('p', null, x.message); }).then(function () { occupa(false); });
  }

  // ---------------- the form of a sensor (to add, or to change) ----------------
  function opzioni(list, key, label) { return list.map(function (x) { return [x[key], x[label]]; }); }
  // «prefix» is «n» for the new sensor, «m3» for the change of the third one. «s» is the sensor (null: new).
  function formSensore(prefix, s) {
    var nuovo = !s;
    var f = el('form', { id: 'f-' + prefix, novalidate: 'novalidate', 'class': 'f-sensore', 'aria-label': nuovo ? 'Aggiungi un sensore' : 'Modifica del sensore ' + s.nome });
    // v0.4.38 (design 20.B) · the order: first the address, then the value (chosen in the result of the listening), then the name, which the program proposes
    var nome = campo(prefix, 'nome', 'Nome del sensore', { valore: nuovo ? '' : s.nome, aiuto: nuovo ? 'Come lo si vuole leggere nella pagina. Il programma lo propone dall\'indirizzo e dal valore scelti: si può cambiare.' : 'Come lo si vuole leggere nella pagina, per esempio «CO₂ sala riunioni».' });
    // v0.4.38 (design 20.G) · one line of help; the rules of an address are shown only as the error of the field, when what is typed breaks them (the program says so: controllaIndirizzo)
    var ind = campo(prefix, 'indirizzo', 'Indirizzo del sensore', { valore: nuovo ? '' : s.indirizzo, aiuto: 'Se non lo si conosce, premere «Ascolta tutto».' });
    var tipo = campo(prefix, 'tipo_di_misura', 'Che cosa misura', { tag: 'select', opzioni: opzioni(cfg.tipi_di_misura, 'id', 'nome') });
    tipo.input.value = nuovo ? 'co2' : s.tipo_di_misura;
    var altro = el('div', { 'class': 'altro-tipo', id: prefix + '-altro', hidden: 'hidden' });
    var uni = campo(prefix, 'unita', 'Unità di misura', { tag: 'select', opzioni: opzioni(cfg.unita, 'codice', 'nome') });
    var tip = campo(prefix, 'tipo', 'Come si legge il valore', { tag: 'select', opzioni: opzioni(cfg.tipi, 'codice', 'nome') });
    uni.input.value = nuovo ? 'ppm' : s.unita; tip.input.value = nuovo ? 'INSTANT' : s.tipo;
    altro.appendChild(uni.wrap); altro.appendChild(tip.wrap);
    function mostraAltro() { altro.hidden = tipo.input.value !== 'altro'; aggiornaStima(); }
    tipo.input.addEventListener('change', mostraAltro);
    // v0.4.36 (design 18.4) · the kind of measure is proposed (from the name of the value or from the address) only for a new sensor and only until the person chooses one
    var tipoScelto = !nuovo;
    tipo.input.addEventListener('change', function () { if (!f.proponendo) tipoScelto = true; });
    f.proponi = function (id) {
      var t = id ? cfg.tipi_di_misura.filter(function (x) { return x.id === id; })[0] : null;
      if (!t || tipoScelto) return null;
      if (tipo.input.value !== id) { f.proponendo = true; tipo.input.value = id; tipo.input.dispatchEvent(new Event('change', { bubbles: true })); f.proponendo = false; }
      return t.nome;
    };
    f.appendChild(ind.wrap);

    // «Ascolta tutto» and «Prova questo indirizzo»: right under the address
    // v0.4.36 (design 18.4) · «Ascolta tutto per 30 secondi» finds the addresses that transmit; the other button listens to the one that is written
    // v0.4.38 (design 20.C) · «Ascolta tutto per 30 secondi» is the emphasised button; the other is «Prova questo indirizzo», not emphasised, and cannot be pressed (it says why) without an address
    var prova = el('div', { 'class': 'prova' });
    var gruppo = el('div', { 'class': 'azioni-form' });
    var bt = bottone('Ascolta tutto per 30 secondi', { id: prefix + '-ascolta', 'class': 'azione primario' }, function () { ascoltaTutto(prefix); });
    var bp = bottone('Prova questo indirizzo', { id: prefix + '-prova' }, function () { provaIndirizzo(prefix); });
    var ba = bottone('Annulla la prova', { id: prefix + '-annulla', hidden: 'hidden' }, function () { if (runs[prefix]) { annullatoIl = Date.now(); runs[prefix].abort(); } });
    gruppo.appendChild(bt); gruppo.appendChild(bp); gruppo.appendChild(ba);
    prova.appendChild(gruppo);
    prova.appendChild(el('p', { 'class': 'motivo', id: prefix + '-prova-motivo' }));
    prova.appendChild(el('div', { 'class': 'esito', id: prefix + '-ascolto-stato', role: 'status', 'aria-live': 'polite' }));
    prova.appendChild(el('p', { 'class': 'motivo', id: prefix + '-ascolto-tempo' }));   // the seconds left: not a live region (a screen reader would read every second)
    prova.appendChild(el('div', { id: prefix + '-elenco', 'class': 'elenco-ascolto', hidden: 'hidden' }));
    prova.appendChild(el('div', { 'class': 'esito', id: prefix + '-esito', role: 'status', 'aria-live': 'polite', tabindex: '-1' }));
    f.appendChild(prova);
    // v0.4.38 (design 20.1) · the place of «Registra entrambi» (the compact list of the sensors to add together); while it is open the fields of ONE sensor below are not shown
    var insieme = el('div', { id: prefix + '-insieme', 'class': 'insieme', role: 'group', 'aria-labelledby': prefix + '-insieme-t', tabindex: '-1', hidden: 'hidden' });
    f.appendChild(insieme);
    var singolo = el('div', { id: prefix + '-singolo' });
    f.appendChild(singolo);
    // everything that follows belongs to the form of ONE sensor
    singolo.appendChild(nome.wrap);
    singolo.appendChild(tipo.wrap); singolo.appendChild(altro);

    // «Altre impostazioni»: already filled with values that are fine for most sensors
    var det = el('details', { 'class': 'altre', id: prefix + '-altre' });
    det.appendChild(el('summary', null, 'Altre impostazioni'));
    var cod = campo(prefix, 'codice', 'Codice del sensore', { valore: nuovo ? '' : s.codice, disabilitato: !nuovo,
      aiuto: nuovo ? 'Proposto dal nome. Si può cambiare ora; dopo la creazione non si cambia più (è l\'identità del sensore nell\'archivio).' : 'Il codice non si cambia: è l\'identità del sensore nell\'archivio. Per averne un altro, togliere il sensore e aggiungerne uno nuovo.' });
    var val = campo(prefix, 'valore', 'Nome del valore nel messaggio', { valore: nuovo ? '' : s.valore, aiuto: 'Lasciare vuoto se il messaggio è solo un numero. Se il messaggio contiene più valori con un nome, il nome di quello da leggere (per esempio co2): l\'ascolto lo propone da solo.' });
    var loc = campo(prefix, 'locale', 'Locale (dove si trova)', { valore: nuovo ? '' : s.locale });
    var dal = campo(prefix, 'in_servizio_dal', 'In servizio dal', { type: 'date', valore: nuovo ? '' : s.in_servizio_dal, aiuto: 'Prima di questa data il sensore non c\'era e il tempo senza letture non conta come buco.' });
    var att = campo(prefix, 'intervallo_atteso_secondi', 'Ogni quanti secondi il sensore trasmette', { valore: nuovo ? '300' : String(s.intervallo_atteso_secondi), numerico: true, aiuto: 'Da 10 a 86\'400. Serve a capire quando un sensore è muto.' });
    var min = campo(prefix, 'intervallo_minimo_secondi', 'Distanza minima fra due letture, in secondi', { valore: nuovo ? '60' : String(s.intervallo_minimo_secondi), numerico: true, aiuto: 'Due letture più vicine di così contano una volta sola.' });
    [cod, val, loc, dal, att, min].forEach(function (x) { det.appendChild(x.wrap); });
    // v0.4.39 (design 21.2, 21.5, 21.7) · the silence limit of the sensor, and for a counter the plausible consumption in one hour. All optional: empty = not set. The rules are the program's.
    var sil = campo(prefix, 'silenzio_minuti', 'Dopo quanti minuti senza letture segnalare un silenzio', { valore: nuovo ? '' : (s.silenzio_minuti || ''), numerico: true,
      aiuto: 'Vuoto: 12 volte l\'intervallo del sensore. Altrimenti da 1 a 10\'080 minuti, almeno il doppio dell\'intervallo.' });
    var lmin = campo(prefix, 'limite_orario_min', 'Consumo minimo plausibile in un\'ora', { valore: nuovo ? '' : (s.limite_orario_min || ''),
      aiuto: 'Solo per un contatore che sale, nella sua unità. Un aumento più lento di così non conta come consumo certo. Vuoto: nessun limite.' });
    var lmax = campo(prefix, 'limite_orario_max', 'Consumo massimo plausibile in un\'ora', { valore: nuovo ? '' : (s.limite_orario_max || ''),
      aiuto: 'Solo per un contatore che sale, nella sua unità. Un aumento più veloce di così (un salto) non conta come consumo certo. Vuoto: nessun limite.' });
    [sil, lmin, lmax].forEach(function (x) { det.appendChild(x.wrap); });
    function eContatore() {
      var t = cfg.tipi_di_misura.filter(function (x) { return x.id === tipo.input.value; })[0];
      return t && t.id !== 'altro' ? t.tipo === 'CUMULATIVE' : tip.input.value === 'CUMULATIVE';
    }
    // v0.4.41 (design 23.4, 23.6, 23.7) · the links between sensors, all optional. The choices offered are the valid ones only, and they are decided by the program (the same rule
    // as the validation): the page shows them. Zone: a free text, with the zones already in use as suggestions.
    var lk = cfg.collegamenti || { padri_per_unita: {}, contatori_liberi: [], zone: [] };
    var zon = campo(prefix, 'zona', 'Zona', { valore: nuovo ? '' : (s.zona || ''), aiuto: 'Facoltativa. Il nome del gruppo a cui il sensore appartiene, per esempio «Piano 2» o «Centrale termica»: serve a raggruppare i sensori in «Adesso» e in «Grafici».' });
    var elencoZone = el('datalist', { id: prefix + '-zone' });
    (lk.zone || []).forEach(function (z) { elencoZone.appendChild(el('option', { value: z })); });
    zon.input.setAttribute('list', prefix + '-zone'); zon.wrap.appendChild(elencoZone);
    var pad = campo(prefix, 'padre', 'Contatore principale', { tag: 'select', opzioni: [['', 'Nessuno']],
      aiuto: 'Solo per un contatore che sale. Il contatore a monte, di cui questo misura una parte: serve al bilancio (principale meno sottocontatori = resto). Sono elencati solo i contatori con la stessa unità che possono esserlo.' });
    var rmx = campo(prefix, 'resto_massimo_percento', 'Resto massimo atteso (%)', { valore: nuovo ? '' : (s.resto_massimo_percento || ''),
      aiuto: 'Solo per un contatore principale. Se la parte non attribuita ai sottocontatori supera questa quota, il bilancio lo segnala come «resto alto». Vuoto: nessuna segnalazione.' });
    var cas = campo(prefix, 'contatore_associato', 'Contatore dello stesso circuito', { tag: 'select', opzioni: [['', 'Nessuno']],
      aiuto: 'Solo per una potenza in kW o W. Il contatore di energia (kWh) che misura lo stesso circuito: il programma confronta l\'energia ricavata dalla potenza con quella del contatore.' });
    [zon, pad, rmx, cas].forEach(function (x) { det.appendChild(x.wrap); });
    function unitaScelta() {
      var t = cfg.tipi_di_misura.filter(function (x) { return x.id === tipo.input.value; })[0];
      return t && t.id !== 'altro' ? t.unita : uni.input.value;
    }
    function ePotenza() {
      var t = cfg.tipi_di_misura.filter(function (x) { return x.id === tipo.input.value; })[0], u = unitaScelta();
      return (t && t.id !== 'altro' ? t.tipo === 'INSTANT' : tip.input.value === 'INSTANT') && (u === 'kW' || u === 'W');
    }
    function riempi(select, lista, tieni) {
      var prima = tieni !== undefined ? tieni : select.value;
      select.textContent = '';
      select.appendChild(el('option', { value: '' }, 'Nessuno'));
      lista.forEach(function (x) { select.appendChild(el('option', { value: x.codice }, x.nome + ' (' + x.codice + ')')); });
      select.value = lista.some(function (x) { return x.codice === prima; }) ? prima : '';
    }
    function riempiLegami(inizio) {
      var u = unitaScelta();
      // an existing counter whose unit is not being changed: the candidates the program computed for IT (no descendant, within the levels); otherwise those of a new counter of that unit
      var padri = !nuovo && u === s.unita ? (s.padri_possibili || []) : ((lk.padri_per_unita || {})[u] || []).filter(function (x) { return nuovo || x.codice !== s.codice; });
      riempi(pad.input, padri, inizio ? (nuovo ? '' : s.padre) : undefined);
      riempi(cas.input, nuovo ? (lk.contatori_liberi || []) : (s.contatori_possibili || []), inizio ? (nuovo ? '' : s.contatore_associato) : undefined);
    }
    function mostraLimiti() { var c = eContatore(); lmin.wrap.hidden = !c; lmax.wrap.hidden = !c; }
    // v0.4.41 · the fields of the links follow the kind of the sensor: main counter and limit of the rest for a counter, associated counter for a power sensor
    function mostraLegami() { var c = eContatore(); pad.wrap.hidden = !c; rmx.wrap.hidden = !c; cas.wrap.hidden = !ePotenza(); riempiLegami(false); }
    f.eContatore = eContatore; f.ePotenza = ePotenza;
    riempiLegami(true);
    tipo.input.addEventListener('change', mostraLimiti); tip.input.addEventListener('change', mostraLimiti);
    [tipo.input, tip.input, uni.input].forEach(function (x) { x.addEventListener('change', mostraLegami); });
    singolo.appendChild(det);

    // thresholds: an openable section
    var soglie = nuovo ? [] : s.soglie.map(function (t) { return { codice: t.codice, nome: t.nome, confronto: t.confronto, valore: String(t.valore), durata_minima_minuti: String(t.durata_minima_minuti),
      pausa_minuti: String(t.pausa_minuti === undefined ? 0 : t.pausa_minuti) }; });   // v0.4.39 (design 21.5)
    var dS = el('details', { 'class': 'sezione-sensore', id: prefix + '-soglie-sez' });
    dS.appendChild(el('summary', null, 'Soglie (un avviso quando il valore è sopra o sotto un limite)'));
    var listaS = el('div', { id: prefix + '-soglie-lista' });
    dS.appendChild(listaS);
    var aggS = bottone('Aggiungi una soglia', { id: prefix + '-soglia-nuova' }, function () {
      soglie.push({ codice: '', nome: '', confronto: 'sopra', valore: '', durata_minima_minuti: '10', pausa_minuti: '0' });
      disegnaSoglie(); var x = document.getElementById(prefix + '-soglie-' + (soglie.length - 1) + '-nome'); if (x) x.focus();
    });
    dS.appendChild(aggS);
    function disegnaSoglie() {
      listaS.textContent = '';
      soglie.forEach(function (t, i) {
        var p2 = prefix + '-soglie-' + i;
        var fs = el('fieldset', { 'class': 'soglia-riga' });
        fs.appendChild(el('legend', null, 'Soglia ' + (i + 1)));
        var n2 = campo(prefix, 'soglie.' + i + '.nome', 'Nome della soglia', { valore: t.nome, aiuto: 'Per esempio «CO₂ sopra 1000 ppm».' });
        var c2 = campo(prefix, 'soglie.' + i + '.confronto', 'Si conta quando il valore è', { tag: 'select', opzioni: [['sopra', 'sopra la soglia'], ['sotto', 'sotto la soglia']] });
        var v2 = campo(prefix, 'soglie.' + i + '.valore', 'Valore della soglia', { valore: t.valore, aiuto: 'Un numero, con il punto per i decimali, nell\'unità del sensore.' });
        var d2 = campo(prefix, 'soglie.' + i + '.durata_minima_minuti', 'Per almeno quanti minuti', { valore: t.durata_minima_minuti, numerico: true, aiuto: 'Un superamento più breve non conta (da 0 a 1\'440).' });
        // v0.4.39 (design 21.5) · the pause: episodes closer than this to the one before are ONE event
        var u2 = campo(prefix, 'soglie.' + i + '.pausa_minuti', 'Pausa fra due eventi, in minuti', { valore: t.pausa_minuti, numerico: true, aiuto: 'Un superamento che ricomincia prima di questa pausa è lo stesso evento (da 0 a 1\'440; 0: ogni superamento è un evento).' });
        c2.input.value = t.confronto;
        [['nome', n2], ['confronto', c2], ['valore', v2], ['durata_minima_minuti', d2], ['pausa_minuti', u2]].forEach(function (x) {
          x[1].input.addEventListener('input', function () { t[x[0]] = x[1].input.value; });
          x[1].input.addEventListener('change', function () { t[x[0]] = x[1].input.value; });
          fs.appendChild(x[1].wrap);
        });
        fs.appendChild(bottone('Togli questa soglia', { 'aria-label': 'Togli la soglia ' + (i + 1) }, function () {
          soglie.splice(i, 1); disegnaSoglie();
          (document.getElementById(prefix + '-soglia-nuova') || dS).focus();
        }));
        listaS.appendChild(fs);
      });
    }
    disegnaSoglie();
    singolo.appendChild(dS);

    // occupancy estimate: an openable section (for a CO₂ sensor)
    var dE = el('details', { 'class': 'sezione-sensore', id: prefix + '-stima-sez' });
    dE.appendChild(el('summary', null, 'Stima delle persone presenti (per un sensore di CO₂)'));
    var usa = casella(prefix, 'stima', 'Stimare le persone presenti da questo sensore', !nuovo && !!s.stima, 'Il numero che ne esce è una stima, non un conteggio. Serve un sensore di CO₂ (ppm, valore del momento).');
    var vol = campo(prefix, 'stima.volume_m3', 'Volume del locale (m³)', { valore: !nuovo && s.stima ? String(s.stima.volume_m3) : '', aiuto: 'Un numero, con il punto per i decimali.' });
    var ric = campo(prefix, 'stima.ricambi_ora', 'Ricambi d\'aria all\'ora', { valore: !nuovo && s.stima ? String(s.stima.ricambi_ora) : '', aiuto: 'Quante volte all\'ora l\'aria del locale si cambia, per esempio 1.5.' });
    dE.appendChild(usa.wrap); dE.appendChild(vol.wrap); dE.appendChild(ric.wrap);
    function aggiornaStima() { var on = usa.input.checked; vol.wrap.hidden = !on; ric.wrap.hidden = !on; }
    usa.input.addEventListener('change', aggiornaStima);
    singolo.appendChild(dE);

    // the buttons: «Aggiungi il sensore» / «Salva le modifiche»; it says why when it cannot be pressed
    var azioni = el('div', { 'class': 'azioni-form' });
    var invio = el('button', { type: 'submit', 'class': 'azione primario', id: prefix + '-invia' }, nuovo ? 'Aggiungi il sensore' : 'Salva le modifiche');
    azioni.appendChild(invio);
    if (!nuovo) azioni.appendChild(bottone('Chiudi senza salvare', { id: prefix + '-chiudi' }, function () { chiudiModifica(prefix); }));
    singolo.appendChild(azioni);
    singolo.appendChild(el('p', { 'class': 'motivo', id: prefix + '-motivo' }));
    singolo.appendChild(el('p', { 'class': 'errore-form', id: prefix + '-errore', role: 'alert', tabindex: '-1', hidden: 'hidden' }));

    var proposto = true;   // the code follows the name until it is changed by hand
    cod.input.addEventListener('input', function () { proposto = false; });
    var seq = 0;
    function proponiCodice() {
      if (!nuovo || !proposto) return;
      var mine = ++seq, q = nome.input.value.trim();
      if (q.length === 0) { cod.input.value = ''; return; }
      C.get(P + '/codice?nome=' + encodeURIComponent(q)).then(function (j) { if (mine === seq && proposto) cod.input.value = j.codice; }).catch(function () { /* the program proposes one when it is empty */ });
    }
    nome.input.addEventListener('input', proponiCodice);
    // v0.4.38 (design 20.B) · the name is written by the program from the address and the value that were chosen, only for a new sensor and only until the person writes one by hand
    var nomeAMano = !nuovo;
    nome.input.addEventListener('input', function () { nomeAMano = nome.input.value.trim().length > 0; });
    f.proponiNome = function (text) {
      if (nomeAMano || !text || nome.input.value === text) return false;
      nome.input.value = text; pulisci(nome.input); proponiCodice(); aggiorna2();
      return true;
    };
    // v0.4.38 (design 20.G) · the rules of an address are the program's: it is asked (a reading) a moment after the person stops typing, and its sentence is shown as the error of the
    // field, without moving the focus. The same answer carries the name proposed for that address.
    var giroInd = 0, attesaInd = null;
    function controllaIndirizzo() {
      var mine = ++giroInd, typed = ind.input.value;
      if (typed.trim().length === 0) return;
      C.get(P + '/controlla-indirizzo?indirizzo=' + encodeURIComponent(typed) + '&valore=' + encodeURIComponent(v(prefix, 'valore'))).then(function (j) {
        if (mine !== giroInd || ind.input.value !== typed) return;
        if (!j.valido) { ind.input.setAttribute('aria-invalid', 'true'); document.getElementById(ind.input.id + '-err').textContent = 'Attenzione: ' + j.frase; }
        else if (j.nome_proposto) f.proponiNome(j.nome_proposto);
      }).catch(function () { /* the program validates again when it saves */ });
    }
    ind.input.addEventListener('input', function () { clearTimeout(attesaInd); giroInd++; attesaInd = setTimeout(controllaIndirizzo, 500); });
    ind.input.addEventListener('change', function () { clearTimeout(attesaInd); controllaIndirizzo(); });
    f.controllaIndirizzo = controllaIndirizzo;

    function aggiorna2() {
      var okNome = !nuovo || v(prefix, 'nome').trim().length > 0, okInd = v(prefix, 'indirizzo').trim().length > 0;
      var m = !okNome && !okInd ? 'Per ' + (nuovo ? 'aggiungere il sensore' : 'salvare') + ' servono l\'indirizzo e il nome.' : !okInd ? 'Per ' + (nuovo ? 'aggiungere il sensore' : 'salvare') + ' scrivere l\'indirizzo.' : !okNome ? 'Per aggiungere il sensore scrivere il nome.' : '';
      invio.disabled = m.length > 0;
      f.querySelector('#' + prefix + '-motivo').textContent = m;   // the form is not in the document yet at the first call: it is looked up inside itself
      if (m) invio.setAttribute('aria-describedby', prefix + '-motivo'); else invio.removeAttribute('aria-describedby');
      var puntoOk = cfg.punto.impostato;
      // one paragraph says why for both buttons: without the collection point neither can listen; without an address only «Prova questo indirizzo» cannot (v0.4.38, design 20.C)
      var pm = !puntoOk ? 'Per ascoltare e per provare serve prima il punto di raccolta (primo passo).' : !okInd ? '«Prova questo indirizzo» si può premere quando l\'indirizzo è scritto. Se non lo si conosce: «Ascolta tutto per 30 secondi».' : '';
      bt.disabled = !puntoOk; bp.disabled = pm.length > 0;
      f.querySelector('#' + prefix + '-prova-motivo').textContent = pm;
      if (bt.disabled) bt.setAttribute('aria-describedby', prefix + '-prova-motivo'); else bt.removeAttribute('aria-describedby');
      if (bp.disabled) bp.setAttribute('aria-describedby', prefix + '-prova-motivo'); else bp.removeAttribute('aria-describedby');
    }
    ['input', 'change'].forEach(function (n) { f.addEventListener(n, aggiorna2); });
    f.addEventListener('submit', function (ev) { ev.preventDefault(); salvaSensore(prefix, nuovo, s, soglie); });
    f.rinfresca = aggiorna2;   // called again when the state of the collection point changes
    f.reimposta = function () {
      ['nome', 'indirizzo', 'valore', 'locale', 'in_servizio_dal', 'codice'].forEach(function (n) { set(prefix, n, ''); pulisci(document.getElementById(prefix + '-' + n)); });
      set(prefix, 'intervallo_atteso_secondi', '300'); set(prefix, 'intervallo_minimo_secondi', '60'); set(prefix, 'tipo_di_misura', 'co2');
      ['silenzio_minuti', 'limite_orario_min', 'limite_orario_max', 'zona', 'padre', 'resto_massimo_percento', 'contatore_associato'].forEach(function (n) { set(prefix, n, ''); pulisci(document.getElementById(prefix + '-' + n)); }); mostraLimiti(); mostraLegami();
      soglie.length = 0; disegnaSoglie(); usa.input.checked = false; set(prefix, 'stima.volume_m3', ''); set(prefix, 'stima.ricambi_ora', '');
      proposto = true; tipoScelto = false; nomeAMano = false; mostraAltro(); senzaErrore(prefix); document.getElementById(prefix + '-esito').textContent = '';
      insieme.textContent = ''; insieme.hidden = true; singolo.hidden = false; document.getElementById(prefix + '-esito').hidden = false;
      document.getElementById(prefix + '-ascolto-stato').textContent = ''; var le = document.getElementById(prefix + '-elenco'); le.textContent = ''; le.hidden = true;
      aggiorna2();
    };
    mostraAltro(); aggiornaStima(); aggiorna2(); mostraLimiti(); mostraLegami();
    return f;
  }

  function datiSensore(prefix, nuovo, s, soglie) {
    var b = {
      nuovo: nuovo, codice: nuovo ? v(prefix, 'codice') : s.codice, nome: v(prefix, 'nome'), indirizzo: v(prefix, 'indirizzo'), valore: v(prefix, 'valore'),
      tipo_di_misura: v(prefix, 'tipo_di_misura'), unita: v(prefix, 'unita'), tipo: v(prefix, 'tipo'),
      intervallo_minimo_secondi: v(prefix, 'intervallo_minimo_secondi'), intervallo_atteso_secondi: v(prefix, 'intervallo_atteso_secondi'),
      locale: v(prefix, 'locale'), in_servizio_dal: v(prefix, 'in_servizio_dal'),
      soglie: soglie.map(function (t) { return { codice: t.codice, nome: t.nome, confronto: t.confronto, valore: t.valore, durata_minima_minuti: t.durata_minima_minuti, pausa_minuti: t.pausa_minuti }; })
    };
    // v0.4.39 (design 21.7) · always sent (empty = taken away). The hourly limits belong to a counter only: for any other sensor they are sent empty, whatever the hidden fields hold.
    var form = document.getElementById('f-' + prefix), contatore = form && form.eContatore ? form.eContatore() : false;
    b.silenzio_minuti = v(prefix, 'silenzio_minuti');
    b.limite_orario_min = contatore ? v(prefix, 'limite_orario_min') : '';
    b.limite_orario_max = contatore ? v(prefix, 'limite_orario_max') : '';
    // v0.4.41 (design 23.7) · the links: always sent (empty = taken away); those of a counter only for a counter, the one of a power sensor only for a power sensor
    b.zona = v(prefix, 'zona');
    b.padre = contatore ? v(prefix, 'padre') : '';
    b.resto_massimo_percento = contatore ? v(prefix, 'resto_massimo_percento') : '';
    b.contatore_associato = form && form.ePotenza && form.ePotenza() ? v(prefix, 'contatore_associato') : '';
    if (sel(prefix, 'stima', false)) b.stima = { volume_m3: v(prefix, 'stima.volume_m3'), ricambi_ora: v(prefix, 'stima.ricambi_ora') };
    return b;
  }
  // After one or more sensors were added: the form is emptied, the steps are drawn again from the state of the program, and the person is told where the readings will show.
  // v0.4.43.3 (RR-27) · «tieni»: the fields of the new-sensor form were changed after the sending: they are not emptied (the snapshot sent is the base, what differs from it is unsaved)
  function dopoAggiunta(primo, quanti, tieni) {
    C.accelera(180000);
    return C.aggiornaStato().then(function () {   // v0.4.36: the steps are decided by the program, so its state is asked before they are drawn again
      if (typeof tieni === 'string') base['f-n'] = tieni;
      else { document.getElementById('f-n').reimposta(); rebase('f-n'); }
      aperti = {}; aggiorna(true);
      if (primo) {   // first sensor(s): on to the third step, «Prima lettura», which is seen in «Adesso»
        C.annuncia(quanti > 1 ? 'Primi ' + quanti + ' sensori aggiunti. Le loro letture compaiono in «Adesso» appena arrivano.' : 'Primo sensore aggiunto. Le sue letture compaiono in «Adesso» appena arrivano.');
        C.mostra('letture'); document.getElementById('b-letture').focus();
      } else {
        stato(quanti > 1 ? quanti + ' sensori aggiunti. Le loro letture compaiono in «Adesso» appena arrivano. Se ne possono aggiungere altri.' : 'Sensore aggiunto. Le sue letture compaiono in «Adesso» appena arrivano. Se ne può aggiungere un altro.');
        C.annuncia(quanti > 1 ? quanti + ' sensori aggiunti.' : 'Sensore aggiunto.');
        document.getElementById('n-indirizzo').focus();   // v0.4.38 (design 20.B): the first field of the form is the address
      }
    });
  }
  function salvaSensore(prefix, nuovo, s, soglie, dati, ist, imp) {
    if (busy) return;
    senzaErrore(prefix); ultimoEsito = null; occupa(true);
    var f0 = document.getElementById('f-' + prefix);
    if (ist === undefined) ist = f0 ? istantanea(f0) : null;
    if (!dati) dati = datiSensore(prefix, nuovo, s, soglie);
    var primo = cfg.sensori.length === 0;
    invia(P + '/sensore', dati, undefined, { impronta: imp }).then(function (r) {
      if (eConflitto(r)) { conflittoRilevato('sensore', r, dati, function (i) { return salvaSensore(prefix, nuovo, s, soglie, dati, ist, i); }); return; }
      if (r.stato !== 200) {
        if (r.corpo && r.corpo.campo) errore(prefix, r.corpo.campo, r.corpo.frase);
        else errore(prefix, null, (r.corpo && (r.corpo.frase || r.corpo.errore)) || MSG_RISPOSTA);
        return;
      }
      cfg = r.corpo.configurazione; ultimoEsito = 'SAVED';
      var f1 = document.getElementById('f-' + prefix), dopo = !!f1 && ist !== null && istantanea(f1) !== ist;   // typed after the sending
      if (nuovo) return dopoAggiunta(primo, 1, dopo ? ist : null);
      if (dopo) base['f-' + prefix] = ist;   // the form stays open with what was typed after the sending (see disegnaLista)
      else delete base['f-' + prefix];       // what was typed is what was saved: the form is no longer unsaved and the list is drawn again
      if (!dopo && f1 && f1.closest('li')) f1.closest('li').setAttribute('data-chiudi', '1');   // saved: the row is drawn again and the form closes
      C.accelera(180000);
      return C.aggiornaStato().then(function () {
        aggiorna();
        stato('Modifiche salvate.' + (dopo ? ' Quanto è stato scritto dopo l\'invio NON è salvato: è ancora nel modulo.' : '')); C.annuncia('Modifiche salvate.');
        var b = document.getElementById('mod-' + prefix.slice(1)); if (b && !dopo) b.focus();
      });
    }).catch(function (x) { errore(prefix, null, x.message); }).then(function () { occupa(false); });
  }

  // v0.4.38 (design 20.1) · «Registra entrambi»: a compact list, one row for each number of the message: the tick (it can be taken away), the name, what it measures and the code, all
  // proposed by the program and all changeable BEFORE saving. Nothing is saved until «Salva»: then ONE request adds all the ticked sensors, or none (the program decides and says the
  // field of the row that is wrong). «j» is the message heard on the address (the answer of the program), «numeri» its numeric values.
  function apriInsieme(prefix, indirizzo, j, numeri) {
    var box = document.getElementById(prefix + '-insieme'), singolo = document.getElementById(prefix + '-singolo'), esito = document.getElementById(prefix + '-esito');
    var righe = [];
    box.textContent = '';
    var t = el('p', { id: prefix + '-insieme-t' }); t.appendChild(el('strong', null, 'Sensori da registrare dall\'indirizzo «' + indirizzo + '»'));
    box.appendChild(t);
    box.appendChild(el('p', { 'class': 'piccolo' }, 'Una riga per ogni numero del messaggio. Togliere la spunta dalle righe che non servono; nome, misura e codice si possono cambiare. Nulla è salvato finché non si preme «Salva». Soglie e altre impostazioni si aggiungono dopo, con «Modifica».'));
    var tipi = [['', 'Scegliere…']].concat(cfg.tipi_di_misura.filter(function (x) { return x.id !== 'altro'; }).map(function (x) { return [x.id, x.nome]; }));
    numeri.forEach(function (n, i) {
      var k = 'sensori.' + i, fs = el('fieldset', { 'class': 'insieme-riga' });
      fs.appendChild(el('legend', null, n.nome + ' = ' + n.testo));
      var sp = casella(prefix, 'sensori-' + i + '-registra', 'Registrare «' + n.nome + '»', true);
      var no = campo(prefix, k + '.nome', 'Nome del sensore', { valore: (j.nomi_proposti && j.nomi_proposti[n.nome]) || n.nome });
      var ti = campo(prefix, k + '.tipo_di_misura', 'Che cosa misura', { tag: 'select', opzioni: tipi });
      ti.input.value = (j.tipi_proposti && j.tipi_proposti[n.nome]) || '';
      var co = campo(prefix, k + '.codice', 'Codice del sensore', { aiuto: 'Proposto dal nome. Dopo la creazione non si cambia più.' });
      var riga = { valore: n.nome, spunta: sp.input, nome: no.input, tipo: ti.input, codice: co.input, aMano: false, giro: 0 };
      function proponi() {
        if (riga.aMano) return;
        var mine = ++riga.giro, q = no.input.value.trim();
        if (q.length === 0) { co.input.value = ''; return; }
        C.get(P + '/codice?nome=' + encodeURIComponent(q)).then(function (x) { if (mine === riga.giro && !riga.aMano) co.input.value = x.codice; }).catch(function () { /* the program proposes one when it is empty */ });
      }
      co.input.addEventListener('input', function () { riga.aMano = co.input.value.trim().length > 0; });
      no.input.addEventListener('input', proponi);
      proponi();
      sp.input.addEventListener('change', function () { [no.input, ti.input, co.input].forEach(function (x) { x.disabled = !sp.input.checked; pulisci(x); }); conta(); });
      [sp, no, ti, co].forEach(function (x) { fs.appendChild(x.wrap); });
      box.appendChild(fs);
      righe.push(riga);
    });
    var azioni = el('div', { 'class': 'azioni-form' });
    var salva = bottone('', { id: prefix + '-insieme-salva', 'class': 'azione primario' }, function () { salvaInsieme(); });
    var annulla = bottone('Annulla', { id: prefix + '-insieme-annulla' }, function () { chiudi(); document.getElementById(prefix + '-esito').focus(); });
    azioni.appendChild(salva); azioni.appendChild(annulla);
    box.appendChild(azioni);
    box.appendChild(el('p', { 'class': 'motivo', id: prefix + '-insieme-motivo' }));
    var err = el('p', { 'class': 'errore-form', id: prefix + '-insieme-errore', role: 'alert', tabindex: '-1', hidden: 'hidden' });
    box.appendChild(err);
    function scelte() { return righe.filter(function (r) { return r.spunta.checked; }); }
    function conta() {
      var n = scelte().length;
      salva.textContent = n === 1 ? 'Salva 1 sensore' : 'Salva i ' + n + ' sensori';
      salva.disabled = n === 0;
      document.getElementById(prefix + '-insieme-motivo').textContent = n === 0 ? 'Per salvare lasciare la spunta ad almeno una riga.' : '';
      if (n === 0) salva.setAttribute('aria-describedby', prefix + '-insieme-motivo'); else salva.removeAttribute('aria-describedby');
    }
    function chiudi() { box.textContent = ''; box.hidden = true; singolo.hidden = false; esito.hidden = false; }
    function sbagliato(frase) { fallito(frase); err.textContent = 'Attenzione: ' + frase; err.hidden = false; err.focus(); }
    function salvaInsieme(imp, bodyFisso, suFisso) {
      if (busy || salva.disabled) return;
      err.textContent = ''; err.hidden = true; ultimoEsito = null; occupa(true);
      var su = suFisso || scelte(), primo = cfg.sensori.length === 0;
      var body = bodyFisso || { indirizzo: indirizzo, sensori: su.map(function (r) { return { nome: r.nome.value, codice: r.codice.value, valore: r.valore, tipo_di_misura: r.tipo.value }; }) };
      invia(P + '/sensori', body, undefined, { impronta: imp }).then(function (r) {
        if (eConflitto(r)) { conflittoRilevato('sensori', r, body, function (i) { return salvaInsieme(i, body, su); }); return; }
        if (r.stato !== 200) {
          var frase = (r.corpo && (r.corpo.frase || r.corpo.errore)) || MSG_RISPOSTA, m = /^sensori\.(\d+)\.(\w+)$/.exec((r.corpo && r.corpo.campo) || '');
          var riga = m ? su[parseInt(m[1], 10)] : null, dove = riga ? (m[2] === 'nome' ? riga.nome : m[2] === 'codice' ? riga.codice : m[2] === 'tipo_di_misura' ? riga.tipo : riga.spunta) : null;
          if (dove) { dove.setAttribute('aria-invalid', 'true'); document.getElementById(dove.id + '-err').textContent = 'Attenzione: ' + frase; dove.focus(); }
          else if (r.corpo && r.corpo.campo === 'indirizzo') { chiudi(); errore(prefix, 'indirizzo', frase); }
          else sbagliato(frase);
          return;
        }
        cfg = r.corpo.configurazione; ultimoEsito = 'SAVED';
        return dopoAggiunta(primo, su.length);
      }).catch(function (x) { sbagliato(x.message); }).then(function () { occupa(false); });
    }
    // Enter in a field of the list saves the list (never the form of ONE sensor underneath)
    box.onkeydown = function (ev) { if (ev.key === 'Enter' && ev.target && ev.target.tagName === 'INPUT' && ev.target.type !== 'checkbox') { ev.preventDefault(); salvaInsieme(); } };
    conta();
    singolo.hidden = true; esito.hidden = true; box.hidden = false;   // while the list is open neither the single choices nor the form of ONE sensor are on screen
    C.annuncia('Preparati ' + numeri.length + ' sensori: controllare e premere «Salva».');
    salva.focus();
  }

  // The result of a message that was heard on an address, the same for «Prova questo indirizzo» and for an address chosen after «Ascolta tutto»: the sentence of the program (v0.4.38,
  // design 20.D: what the sensor sends, in words; the raw message is under «Dettagli»), the names of the values found in it (one is chosen with a button; v0.4.38, design 20.A: or all
  // the numbers together) and, when the name of the value or the address lets it guess, the proposed kind of measure and the proposed name.
  function mostraMessaggio(prefix, j, indirizzo) {
    var esito = document.getElementById(prefix + '-esito'), f = document.getElementById('f-' + prefix);
    esito.textContent = '';
    esito.appendChild(el('p', null, j.frase));
    var nota = el('p', { 'class': 'piccolo', id: prefix + '-tipo-proposto' });
    function proponi(id) {
      var nome = f && f.proponi ? f.proponi(id) : null;
      nota.textContent = nome ? 'Tipo di misura proposto: «' + nome + '». Si può cambiare in «Che cosa misura».' : '';
      return nome;
    }
    var nomi = j.letto ? j.letto.nomi_valori : [];
    if (nomi.length > 0) {
      var g = el('div', { 'class': 'scelte', role: 'group', 'aria-label': 'Nome del valore da leggere nel messaggio' });
      nomi.forEach(function (n) {
        var b = bottone('Il valore si chiama «' + n + '»', { 'data-nome': n, 'aria-pressed': v(prefix, 'valore') === n ? 'true' : 'false' }, function () {
          set(prefix, 'valore', n); pulisci(document.getElementById(prefix + '-valore'));
          Array.prototype.forEach.call(g.querySelectorAll('button'), function (x) { x.setAttribute('aria-pressed', x === b ? 'true' : 'false'); });
          var tipo = proponi(j.tipi_proposti ? j.tipi_proposti[n] : null);
          var scritto = f && f.proponiNome ? f.proponiNome(j.nomi_proposti ? j.nomi_proposti[n] : null) : false;   // v0.4.38 (design 20.B)
          C.annuncia('Scelto il valore «' + n + '».' + (tipo ? ' Tipo di misura proposto: «' + tipo + '».' : '') + (scritto ? ' Nome proposto: «' + v(prefix, 'nome') + '».' : ''));
        });
        g.appendChild(b);
      });
      esito.appendChild(g);
      // a name of the value was already written and the program reads it: its proposals are shown as if it had been chosen here
      var gia = v(prefix, 'valore');
      if (j.letto.leggibile && gia && nomi.indexOf(gia) >= 0) { proponi(j.tipi_proposti ? j.tipi_proposti[gia] : null); if (f && f.proponiNome) f.proponiNome(j.nomi_proposti ? j.nomi_proposti[gia] : null); }
      // v0.4.38 (design 20.A) · two or more numbers (at most 8) and a NEW sensor: one action prepares a sensor for each of them
      var numeri = (j.letto.valori || []).filter(function (x) { return x.numero; });
      if (prefix === 'n' && numeri.length >= 2 && numeri.length <= (j.massimo_insieme || 8)) {
        var gi = el('div', { 'class': 'azioni-form' });
        gi.appendChild(bottone(numeri.length === 2 ? 'Registra entrambi' : 'Registra tutti e ' + numeri.length, { id: prefix + '-registra-insieme', 'aria-describedby': prefix + '-insieme-cosa' }, function () { apriInsieme(prefix, indirizzo, j, numeri); }));
        esito.appendChild(gi);
        esito.appendChild(el('p', { 'class': 'piccolo', id: prefix + '-insieme-cosa' }, 'Prepara un sensore per ogni numero (' + numeri.map(function (x) { return x.nome; }).join(', ') + '): prima di salvare si vedono e si possono cambiare.'));
      }
    } else if (j.letto && j.letto.leggibile) {
      proponi(j.tipo_proposto);
      if (f && f.proponiNome) f.proponiNome(j.nome_proposto);   // v0.4.38 (design 20.B): a message that is only a number: the name comes from the address
    }
    esito.appendChild(nota);
    if (j.contenuto !== null && j.contenuto !== undefined) {
      // v0.4.38 (design 20.D) · the raw message (at most 200 characters made safe by the program) is under «Dettagli», closed
      var d = el('details', { 'class': 'dettagli-messaggio', id: prefix + '-dettagli' });
      d.appendChild(el('summary', null, 'Dettagli'));
      var p = el('p', { 'class': 'piccolo' }, 'Messaggio ricevuto: ');
      p.appendChild(el('code', { 'class': 'messaggio' }, j.contenuto));
      d.appendChild(p);
      esito.appendChild(d);
    }
  }
  function fineAscolto(prefix, bottoneUsato) {
    var ba = document.getElementById(prefix + '-annulla');
    delete runs[prefix]; bottoneUsato.removeAttribute('aria-busy');
    if (document.activeElement === ba || ba.contains(document.activeElement)) bottoneUsato.focus();   // the focus never falls on the body
    ba.hidden = true;
  }
  function chiudiInsieme(prefix) {
    var box = document.getElementById(prefix + '-insieme'), singolo = document.getElementById(prefix + '-singolo');
    if (box) { box.textContent = ''; box.hidden = true; }
    if (singolo) singolo.hidden = false;
    document.getElementById(prefix + '-esito').hidden = false;
  }

  // «Prova questo indirizzo» (v0.4.38: the new name of «Prova»)
  function provaIndirizzo(prefix) {
    if (runs[prefix]) return;   // one test at a time for this form: the button keeps the focus, a second press does nothing
    senzaErrore(prefix); chiudiInsieme(prefix);
    var esito = document.getElementById(prefix + '-esito'), bp = document.getElementById(prefix + '-prova'), ba = document.getElementById(prefix + '-annulla');
    var ctl = new AbortController(); runs[prefix] = ctl;
    var indirizzo = v(prefix, 'indirizzo');
    esito.textContent = 'Ascolto in corso: al massimo 30 secondi. Appena arriva un messaggio lo si vede qui…';
    ba.textContent = 'Annulla la prova'; ba.hidden = false; bp.setAttribute('aria-busy', 'true');
    inviaAscolto(P + '/prova-indirizzo', { indirizzo: indirizzo, valore: v(prefix, 'valore') }, ctl.signal).then(function (r) {
      esito.textContent = '';
      if (r.stato === 400 && r.corpo.campo) { errore(prefix, r.corpo.campo, r.corpo.frase); return; }
      if (r.stato !== 200) { esito.appendChild(el('p', null, (r.corpo && (r.corpo.frase || r.corpo.errore)) || MSG_RISPOSTA)); return; }
      if (r.corpo.esito !== 'messaggio') { guasto(esito, r.corpo.frase_breve, r.corpo.frase); return; }   // v0.4.38 (design 20.H): no connection, or no message: short first
      mostraMessaggio(prefix, r.corpo, indirizzo.trim());
    }).catch(function (x) { esito.textContent = x && x.name === 'AbortError' ? 'Prova annullata.' : x.message; })
      .then(function () { fineAscolto(prefix, bp); });
  }

  // v0.4.36 (design 18.4) · «Ascolta tutto per 30 secondi»: the program listens to every address of the saved collection point and answers with the list of those that transmitted
  // (at most 200). It writes nothing anywhere. Choosing an address writes it in the field and goes on exactly like the result of «Prova questo indirizzo».
  function ascoltaTutto(prefix) {
    if (runs[prefix]) return;
    senzaErrore(prefix); chiudiInsieme(prefix);
    var st = document.getElementById(prefix + '-ascolto-stato'), tempo = document.getElementById(prefix + '-ascolto-tempo'), elenco = document.getElementById(prefix + '-elenco');
    var bt = document.getElementById(prefix + '-ascolta'), ba = document.getElementById(prefix + '-annulla');
    var ctl = new AbortController(); runs[prefix] = ctl;
    elenco.textContent = ''; elenco.hidden = true; document.getElementById(prefix + '-esito').textContent = '';
    st.textContent = 'Ascolto di tutti gli indirizzi in corso: dura 30 secondi, poi qui sotto compare l\'elenco di quelli che hanno trasmesso. Non viene scritto nulla.';
    var fine = Date.now() + 30000;
    function resto() { tempo.textContent = 'Ancora ' + Math.max(0, Math.ceil((fine - Date.now()) / 1000)) + ' secondi.'; }
    resto(); var orologio = setInterval(resto, 1000);
    ba.textContent = 'Annulla l\'ascolto'; ba.hidden = false; bt.setAttribute('aria-busy', 'true');
    inviaAscolto(P + '/ascolta-tutto', {}, ctl.signal).then(function (r) {
      if (r.stato !== 200) { st.textContent = (r.corpo && (r.corpo.frase || r.corpo.errore)) || MSG_RISPOSTA; return; }
      var j = r.corpo;
      if (j.esito !== 'elenco') { guasto(st, j.frase_breve, j.frase); return; }   // v0.4.38 (design 20.H): no connection, or nothing heard: short first, the rest under «Cosa fare»
      st.textContent = j.frase;
      if (!j.indirizzi || j.indirizzi.length === 0) return;
      var ul = el('ul', { 'class': 'indirizzi-sentiti', 'aria-label': 'Indirizzi che hanno trasmesso' });
      j.indirizzi.forEach(function (a, i) {
        var li = el('li', null), d = prefix + '-sentito-' + i;
        var b = bottone(a.indirizzo, { 'data-indirizzo': a.indirizzo, 'aria-label': 'Usa l\'indirizzo ' + a.indirizzo, 'aria-describedby': d }, function () {
          set(prefix, 'indirizzo', a.indirizzo); pulisci(document.getElementById(prefix + '-indirizzo'));
          set(prefix, 'valore', ''); pulisci(document.getElementById(prefix + '-valore'));
          document.getElementById('f-' + prefix).rinfresca();
          // the list has done its work: it goes away, and the focus goes to the result, which is where the form goes on (never to the body)
          elenco.textContent = ''; elenco.hidden = true;
          st.textContent = 'Scelto l\'indirizzo «' + a.indirizzo + '»: è scritto nel campo «Indirizzo del sensore».';
          mostraMessaggio(prefix, a, a.indirizzo);
          document.getElementById(prefix + '-esito').focus();
        });
        li.appendChild(b);
        // v0.4.38 (design 20.D) · next to the address what the message says in words («co2 = 812, temperatura = 21,5»); the raw message only when the program cannot read it
        var leggibile = a.letto && a.letto.riassunto;
        var p = el('span', { 'class': 'piccolo', id: d }, (a.messaggi === 1 ? '1 messaggio' : C.num(a.messaggi, 0) + ' messaggi') + (a.ritenuto ? ' (conservato dal punto di raccolta)' : '') + ' · ultimo: ' + (leggibile ? a.letto.riassunto : ''));
        if (!leggibile) p.appendChild(el('code', { 'class': 'messaggio' }, a.contenuto));
        li.appendChild(p);
        ul.appendChild(li);
      });
      elenco.appendChild(ul); elenco.hidden = false;
    }).catch(function (x) { st.textContent = x && x.name === 'AbortError' ? 'Ascolto annullato: non è stato scritto nulla.' : x.message; })
      .then(function () { clearInterval(orologio); tempo.textContent = ''; fineAscolto(prefix, bt); });
  }

  // ---------------- the list of the sensors ----------------
  function chiudiModifica(prefix) {
    var i = prefix.slice(1), pan = document.getElementById('pan-' + i);
    if (runs[prefix]) { annullatoIl = Date.now(); runs[prefix].abort(); }
    if (pan) { pan.hidden = true; pan.textContent = ''; }
    delete base['f-' + prefix];   // v0.4.43.3: closed on purpose («Chiudi senza salvare»): the unsaved changes are dropped, and the person pressed the button that says so
    var b = document.getElementById('mod-' + i); if (b) { b.setAttribute('aria-expanded', 'false'); b.focus(); }
    aggiornaVista();
  }
  function voce(s, i) {
    var li = el('li', { 'class': 'voce' });
    var testa = el('div', { 'class': 'voce-testa' });
    testa.appendChild(el('strong', null, s.nome));
    var tipo = cfg.tipi_di_misura.filter(function (t) { return t.id === s.tipo_di_misura; })[0];
    testa.appendChild(el('span', { 'class': 'piccolo' }, ' · indirizzo ' + s.indirizzo + (tipo && tipo.id !== 'altro' ? ' · ' + tipo.nome : '')));
    li.appendChild(testa);
    var az = el('div', { 'class': 'azioni-voce' });
    var mod = bottone('Modifica', { id: 'mod-' + i, 'aria-label': 'Modifica ' + s.nome, 'aria-expanded': 'false', 'aria-controls': 'pan-' + i }, function () {
      var pan = document.getElementById('pan-' + i);
      if (!pan.hidden) {
        // v0.4.43.3 (RR-27) · closing a form with unsaved changes is never silent: this button does not close it («Chiudi senza salvare» does, and says so)
        var fm = document.getElementById('f-m' + i);
        if (fm && sporca(fm)) { stato('Ci sono modifiche non salvate in «' + s.nome + '»: salvarle, oppure premere «Chiudi senza salvare» per scartarle.'); C.annuncia('Modifiche non salvate: salvarle o scartarle.'); return; }
        chiudiModifica('m' + i); return;
      }
      pan.textContent = ''; pan.appendChild(formSensore('m' + i, s)); pan.hidden = false; mod.setAttribute('aria-expanded', 'true'); rebase('f-m' + i);
      document.getElementById('m' + i + '-indirizzo').focus();   // v0.4.38 (design 20.B): the first field of the form is the address
    });
    var togli = bottone('Togli', { id: 'togli-' + i, 'aria-label': 'Togli ' + s.nome, 'aria-controls': 'conf-' + i }, function () {
      var c = document.getElementById('conf-' + i); c.hidden = false; c.focus();
    });
    az.appendChild(mod); az.appendChild(togli);
    li.appendChild(az);
    li.appendChild(el('div', { id: 'pan-' + i, 'class': 'pannello', hidden: 'hidden' }));
    var conf = el('div', { id: 'conf-' + i, 'class': 'conferma', role: 'alertdialog', 'aria-labelledby': 'conf-t-' + i, tabindex: '-1', hidden: 'hidden' });
    conf.appendChild(el('p', { id: 'conf-t-' + i }, 'Togliere «' + s.nome + '»? Le letture restano: nell\'archivio e nelle analisi dei periodi passati non si cancella nulla. Il sensore smette solo di essere ascoltato.'));
    var ok = bottone('Sì, togli il sensore', { 'class': 'azione pericolo', id: 'togli-si-' + i }, function () { togliSensore(s, i); });
    var no = bottone('No, tieni il sensore', { id: 'togli-no-' + i }, function () { conf.hidden = true; document.getElementById('togli-' + i).focus(); });
    conf.addEventListener('keydown', function (ev) { if (ev.key === 'Escape') { conf.hidden = true; document.getElementById('togli-' + i).focus(); } });
    conf.appendChild(ok); conf.appendChild(no);
    conf.appendChild(el('p', { 'class': 'errore-form', id: 'conf-e-' + i, role: 'alert', tabindex: '-1', hidden: 'hidden' }));
    li.appendChild(conf);
    return li;
  }
  function togliSensore(s, i, imp) {
    if (busy) return;
    // v0.4.43.3 (RR-27) · taking a sensor away moves the others in the list: the sensors being changed with unsaved changes would be closed. It is said, nothing is sent.
    var altri = sporche().filter(function (f) { return /^f-m\d+$/.test(f.id) && f.id !== 'f-m' + i; });
    if (altri.length > 0) {
      var ee = document.getElementById('conf-e-' + i);
      ee.textContent = 'Attenzione: ci sono modifiche non salvate in un altro sensore: salvarle o chiuderle («Chiudi senza salvare») prima di togliere questo.'; ee.hidden = false; ee.focus();
      return;
    }
    ultimoEsito = null; occupa(true);
    var dati = { codice: s.codice };
    invia(P + '/sensore/togli', dati, undefined, { impronta: imp }).then(function (r) {
      if (eConflitto(r)) { conflittoRilevato('togli', r, dati, function (k) { return togliSensore(s, i, k); }, s.nome); return; }
      if (r.stato === 200) {
        cfg = r.corpo.configurazione; ultimoEsito = 'SAVED';
        stato('Sensore «' + s.nome + '» tolto. Le sue letture restano nell\'archivio.'); C.annuncia('Sensore tolto. Le letture restano.');
        return C.aggiornaStato().then(function () {   // v0.4.36: the steps come back when the last sensor is taken away; the program says so in its state
          aperti[2] = true;   // if the steps come back, the step of the sensors stays open: the person was working in it
          aggiorna();
          (ref.titoloSensori.hidden ? ref.t2 : ref.titoloSensori).focus();   // the item is gone: the focus goes to the title of the list (the line of the step when the steps are shown)
        });
      } else {
        var e = document.getElementById('conf-e-' + i); fallito((r.corpo && (r.corpo.frase || r.corpo.errore)) || MSG_RISPOSTA); e.textContent = 'Attenzione: ' + ((r.corpo && (r.corpo.frase || r.corpo.errore)) || MSG_RISPOSTA); e.hidden = false; e.focus();
      }
    }).catch(function (x) { var e = document.getElementById('conf-e-' + i); fallito(x.message); e.textContent = 'Attenzione: ' + x.message; e.hidden = false; e.focus(); }).then(function () { occupa(false); });
  }
  // v0.4.43.3 (RR-27) · the list is drawn again, but the item of a sensor whose form has unsaved changes (and is still the same sensor at the same place) is kept as it is: the form is never
  // thrown away by a redraw. (A sensor that moved or disappeared cannot be kept: that only happens after a conflict, and «Ricarica» says that the changes are dropped.)
  function disegnaLista() {
    var ul = ref.lista, vecchi = Array.prototype.slice.call(ul.children);
    var nuovi = cfg.sensori.map(function (s, i) {
      var fm = document.getElementById('f-m' + i), old = vecchi[i];
      // a form that is open stays (with or without unsaved changes): a late answer of a reading or of another save must not close the form the person has just opened. It is drawn again only when its own save succeeded («data-chiudi»), the sensor is gone or the list has moved
      if (old && fm && old.contains(fm) && old.getAttribute('data-codice') === s.codice && (sporca(fm) || !old.hasAttribute('data-chiudi'))) return old;
      var li = voce(s, i); li.setAttribute('data-codice', s.codice); return li;
    });
    // the keyboard focus must survive the redraw: a row drawn again would otherwise drop the focused button («Modifica») and the next key press would go nowhere
    var fuoco = document.activeElement, idFuoco = fuoco && fuoco.id && ul.contains(fuoco) ? fuoco.id : null;
    ul.textContent = '';
    nuovi.forEach(function (li) { ul.appendChild(li); });
    if (idFuoco && document.activeElement !== document.getElementById(idFuoco)) { var rif = document.getElementById(idFuoco); if (rif && typeof rif.focus === 'function') rif.focus(); }
    ref.vuota.hidden = cfg.sensori.length > 0;
  }

  // ---------------- the report ----------------
  function ymd(d) { return d.getFullYear() + '-' + C.two(d.getMonth() + 1) + '-' + C.two(d.getDate()); }
  function costruisciRapporto() {
    var sec = el('section', { 'aria-labelledby': 't-rapporto', 'class': 'imp-sezione', id: 'sez-rapporto' });
    sec.appendChild(el('h3', { id: 't-rapporto' }, 'Scarica il rapporto'));
    sec.appendChild(el('p', { 'class': 'piccolo' }, 'Un archivio zip con i file CSV dei giorni scelti (ora svizzera, l\'ultimo giorno compreso): copertura, superamenti, letture escluse, raffronto e confronto con il modello. Al massimo 366 giorni.'));
    var f = el('form', { id: 'f-rapporto', novalidate: 'novalidate', 'aria-labelledby': 't-rapporto' });
    var oggi = new Date(), da = new Date(oggi.getFullYear(), oggi.getMonth(), oggi.getDate() - 29);
    var d1 = campo('r', 'da', 'Dal giorno', { type: 'date', valore: ymd(da) }), d2 = campo('r', 'a', 'Al giorno', { type: 'date', valore: ymd(oggi) });
    f.appendChild(d1.wrap); f.appendChild(d2.wrap);
    var b = el('button', { type: 'submit', 'class': 'azione primario', id: 'r-scarica' }, 'Scarica il rapporto');
    f.appendChild(el('div', { 'class': 'azioni-form' }, null)); f.lastChild.appendChild(b);
    f.appendChild(el('p', { 'class': 'motivo', id: 'r-motivo' }));
    function controlla() {
      var a = f.querySelector('#r-da').value, z = f.querySelector('#r-a').value, m = '';   // read inside the form: it is not in the document at the first call
      if (!/^\d{4}-\d{2}-\d{2}$/.test(a) || !/^\d{4}-\d{2}-\d{2}$/.test(z)) m = 'Per scaricare scegliere il primo e l\'ultimo giorno.';
      else if (z < a) m = 'L\'ultimo giorno non può venire prima del primo.';
      else if ((new Date(z + 'T00:00:00Z') - new Date(a + 'T00:00:00Z')) / 86400000 + 1 > 366) m = 'Il periodo non può essere più lungo di 366 giorni.';
      b.disabled = m.length > 0; f.querySelector('#r-motivo').textContent = m;   // the form is not in the document yet at the first call
      if (m) b.setAttribute('aria-describedby', 'r-motivo'); else b.removeAttribute('aria-describedby');
    }
    ['input', 'change'].forEach(function (n) { f.addEventListener(n, controlla); });
    f.appendChild(el('p', { 'class': 'esito', id: 'r-esito', role: 'status', 'aria-live': 'polite', tabindex: '-1' }));
    f.appendChild(el('p', { 'class': 'errore-form', id: 'r-errore', role: 'alert', tabindex: '-1', hidden: 'hidden' }));
    var scaricando = false;
    f.addEventListener('submit', function (ev) {
      ev.preventDefault();
      if (b.disabled || scaricando) return;
      // v0.4.35 · a GET made with fetch and saved from here: if the program refuses (a period that is too long, too many readings) the sentence is shown next to the button
      // instead of the page being replaced by the text of the answer. Nothing changes in the program.
      var da = v('r', 'da'), a = v('r', 'a'), esito = document.getElementById('r-esito');
      senzaErrore('r'); scaricando = true; b.setAttribute('aria-busy', 'true'); esito.textContent = 'Il rapporto si prepara…';
      fetch('/pagina/rapporto?da=' + encodeURIComponent(da) + '&a=' + encodeURIComponent(a), { cache: 'no-store' }).then(function (r) {
        if (!r.ok) return r.json().then(function (j) { throw new Error(j && j.errore ? j.errore : MSG_RISPOSTA); }, function () { throw new Error(MSG_RISPOSTA); });
        return r.blob().then(function (blob) {
          var link = document.createElement('a'), url = URL.createObjectURL(blob);
          link.href = url; link.download = 'rapporto-' + da.replace(/-/g, '') + '-' + a.replace(/-/g, '') + '.zip';
          document.body.appendChild(link); link.click(); link.remove();
          setTimeout(function () { URL.revokeObjectURL(url); }, 10000);
          esito.textContent = 'Il rapporto è stato scaricato (un file zip con i file CSV dei giorni scelti).';
          C.annuncia('Il rapporto è stato scaricato.');
        });
      }, function () { throw new Error(MSG_RETE); }).catch(function (x) { esito.textContent = ''; errore('r', null, x.message); })
        .then(function () { scaricando = false; b.removeAttribute('aria-busy'); });
    });
    controlla();
    sec.appendChild(f);
    return sec;
  }

  // ---------------- the whole view ----------------
  function costruisci() {
    corpo.textContent = '';
    // v0.4.36 (design 18.8) · the three steps of the first start, compact: each step is one line; only the step in progress is open, with its form inside it. The sections of the
    // collection point and of the sensors live inside their step while the steps are shown, and in «imp-sezioni» afterwards (see sposta).
    ref.passi = el('ol', { 'class': 'passi', id: 'passi', 'aria-label': 'I tre passi per cominciare' });
    [1, 2, 3].forEach(function (n) {
      var li = el('li', { id: 'passo-' + n });
      var riga = el('div', { 'class': 'passo-riga' });
      ref['f' + n] = el('span', { 'class': 'passo-forma' });
      ref['t' + n] = el('strong', { id: 'passo-' + n + '-t', tabindex: '-1' });
      riga.appendChild(ref['f' + n]); riga.appendChild(ref['t' + n]);
      if (n < 3) {
        ref['a' + n] = bottone('Modifica', { id: 'passo-' + n + '-apri', 'aria-expanded': 'false', 'aria-controls': 'passo-' + n + '-corpo', hidden: 'hidden' }, function () {
          var era = ref['c' + n].hidden; aperti[n] = era; disegnaPassi();
          if (era) (n === 1 ? document.getElementById('p-indirizzo') : (ref.lista.querySelector('button') || document.getElementById('n-indirizzo'))).focus();
        });
        riga.appendChild(ref['a' + n]);
      }
      li.appendChild(riga);
      ref['c' + n] = el('div', { id: 'passo-' + n + '-corpo', 'class': 'passo-corpo', hidden: 'hidden' });
      li.appendChild(ref['c' + n]);
      ref.passi.appendChild(li);
    });
    ref.testo3 = el('p', { 'class': 'piccolo' });
    ref.c3.appendChild(ref.testo3);
    corpo.appendChild(ref.passi);
    // v0.4.40 (coordinator, after looking at the first-start screen): the way to try without sensors was only at the very bottom of the page; one line right under the three steps points to it (hidden with the steps)
    var invito = el('p', { 'class': 'invito-finti', id: 'invito-finti' });
    invito.appendChild(document.createTextNode('Nessun sensore e nessun punto di raccolta? '));
    // a button, not a link with «#»: the address of the page decides the view at the start and must not change here
    var vai = el('button', { type: 'button', id: 'invito-finti-vai' }, 'Vai a «Prova con sensori finti»');
    vai.addEventListener('click', function () { var b = document.getElementById('finti-avvia'); if (b) { b.scrollIntoView({ block: 'center' }); b.focus(); } });
    invito.appendChild(vai);
    corpo.appendChild(invito);
    ref.sezioni = el('div', { id: 'imp-sezioni' });
    corpo.appendChild(ref.sezioni);
    ref.sezPunto = costruisciPunto();
    ref.sezioni.appendChild(ref.sezPunto);
    var sec = el('section', { 'aria-labelledby': 't-sensori-imp', 'class': 'imp-sezione', id: 'sez-sensori' });
    ref.sezSensori = sec;
    ref.titoloSensori = el('h3', { id: 't-sensori-imp', tabindex: '-1' }, 'Sensori');
    sec.appendChild(ref.titoloSensori);
    ref.vuota = el('p', { 'class': 'piccolo' }, 'Nessun sensore ancora.');
    ref.lista = el('ul', { 'class': 'lista-sensori' });
    sec.appendChild(ref.vuota); sec.appendChild(ref.lista);
    ref.titoloNuovo = el('h4', { id: 't-nuovo' }, 'Aggiungi un sensore');
    sec.appendChild(ref.titoloNuovo);
    sec.appendChild(el('div', { id: 'nuovo' }));
    ref.sezioni.appendChild(sec);
    corpo.appendChild(costruisciRapporto());
    var av = el('section', { 'aria-labelledby': 't-avvio', 'class': 'imp-sezione', id: 'sez-avvio' });
    av.appendChild(el('h3', { id: 't-avvio' }, 'Avvio automatico (Windows)'));
    // v0.4.38 (design 20.3) · «Avvia con Windows»: a switch, shown only where the program says it is available (Windows, started from its own executable). Only on/off is sent.
    var sw = casella('av', 'attivo', 'Avviare il Raccoglitore quando si accede a Windows', false);
    sw.input.setAttribute('role', 'switch');
    sw.wrap.id = 'av-interruttore'; sw.wrap.hidden = true;
    ref.avvio = sw;
    av.appendChild(sw.wrap);
    ref.avvioStato = el('p', { 'class': 'esito', id: 'av-stato', role: 'status', 'aria-live': 'polite' });
    av.appendChild(ref.avvioStato);
    ref.avvioErrore = el('p', { 'class': 'errore-form', id: 'av-errore', role: 'alert', tabindex: '-1', hidden: 'hidden' });
    av.appendChild(ref.avvioErrore);
    av.appendChild(el('p', { 'class': 'piccolo', id: 'av-cmd' }, 'Lo stesso si può fare senza la pagina: doppio clic su «Avvio_automatico_SI.cmd» nella cartella del programma per attivarlo, su «Avvio_automatico_NO.cmd» per toglierlo. Non è un servizio di Windows: parte quando l\'utente accede, non a computer acceso senza accesso.'));
    sw.input.addEventListener('change', cambiaAvvio);
    corpo.appendChild(av);
    built = true;
  }
  // v0.4.38 (design 20.3) · the state of the automatic start is the program's (read from the disk at each reading): the switch only shows it
  function mostraAvvio(a) {
    if (!ref.avvio) return;
    a = a || { disponibile: false, attivo: false, frase: '' };
    ref.avvio.wrap.hidden = !a.disponibile;
    ref.avvio.input.checked = !!a.attivo;
    ref.avvioStato.textContent = '';
    if (a.disponibile) ref.avvioStato.appendChild(C.shape(a.attivo ? true : 'fare'));
    ref.avvioStato.appendChild(el('span', null, a.frase || ''));
  }
  function cambiaAvvio() {
    var vuole = ref.avvio.input.checked;
    if (avvioInCorso) { ref.avvio.input.checked = !vuole; return; }
    avvioInCorso = true; ref.avvioErrore.textContent = ''; ref.avvioErrore.hidden = true; ref.avvio.input.setAttribute('aria-busy', 'true');
    invia(P + '/avvio-automatico', { attivo: vuole }).then(function (r) {
      if (r.corpo && r.corpo.avvio_automatico) mostraAvvio(r.corpo.avvio_automatico); else ref.avvio.input.checked = !vuole;
      if (r.stato === 200) { C.annuncia(vuole ? 'Avvio con Windows attivato.' : 'Avvio con Windows disattivato.'); return; }
      ref.avvioErrore.textContent = 'Attenzione: ' + ((r.corpo && (r.corpo.frase || r.corpo.errore)) || MSG_RISPOSTA); ref.avvioErrore.hidden = false;
    }).catch(function (x) { ref.avvio.input.checked = !vuole; ref.avvioErrore.textContent = 'Attenzione: ' + x.message; ref.avvioErrore.hidden = false; })
      .then(function () { avvioInCorso = false; ref.avvio.input.removeAttribute('aria-busy'); });
  }
  // v0.4.36 (design 18.10) · the three steps are decided by the program (RiepilogoSensori.PrimiPassi, in the state): the page only shows them. Before the first state arrives: nothing done.
  function passiStato() {
    var st = C.stato();
    return st && st.primi_passi ? st.primi_passi : { punto: false, sensore: false, lettura: false, in_corso: 1 };
  }
  // The two sections are moved inside their step (steps on screen) or back under the steps (usual view). The focus is kept on the element that had it, when it is still on screen.
  function sposta(conPassi) {
    var casaPunto = conPassi ? ref.c1 : ref.sezioni, casaSensori = conPassi ? ref.c2 : ref.sezioni;
    if (ref.sezPunto.parentNode === casaPunto && ref.sezSensori.parentNode === casaSensori) return;
    casaPunto.appendChild(ref.sezPunto); casaSensori.appendChild(ref.sezSensori);
  }
  function riga(n, nome, parola, fatto) {
    var forma = ref['f' + n], text = n + ' · ' + nome + ': ' + parola;
    if (ref['t' + n].textContent !== text) ref['t' + n].textContent = text;
    var kind = fatto ? 'fatto' : 'da-fare';
    if (forma.getAttribute('data-stato') !== kind) { forma.setAttribute('data-stato', kind); forma.textContent = ''; forma.appendChild(C.shape(fatto ? true : 'fare')); }   // v0.4.36 (design 18.2): «da fare» is an empty circle, not a warning
  }
  // «avanza» true: called after a saving, the step that was open may close even if the focus is inside it (the caller then puts the focus where the form goes on).
  function disegnaPassi(avanza) {
    if (!built || !cfg) return;
    var pp = passiStato(), attivo = document.activeElement;
    if (pp.in_corso > 0) mostraPassi = true;   // once all the steps are done they stay on screen (all «fatto») until the view is opened again
    titolo.textContent = pp.in_corso > 0 ? 'Primi passi' : 'Impostazioni';
    sposta(mostraPassi);
    ref.passi.hidden = !mostraPassi;
    ref.titoloPunto.hidden = mostraPassi; ref.titoloSensori.hidden = mostraPassi;   // the line of the step says it already (the hidden title still names the section)
    ref.titoloNuovo.hidden = mostraPassi && cfg.sensori.length === 0;
    ref.vuota.hidden = mostraPassi || cfg.sensori.length > 0;
    if (mostraPassi) {
      riga(1, 'Punto di raccolta', pp.punto ? 'fatto' : 'da fare', pp.punto);
      riga(2, 'Primo sensore', pp.sensore ? 'fatto' : 'da fare', pp.sensore);
      riga(3, 'Prima lettura', pp.lettura ? 'arrivata' : 'in attesa', pp.lettura);   // v0.4.36 (design 18, point 1): the third step has a name of its own
      [[1, pp.punto], [2, pp.sensore]].forEach(function (x) {
        var n = x[0], fatto = x[1], corrente = pp.in_corso === n, c = ref['c' + n], a = ref['a' + n];
        // a step that would close while the person is working inside it stays open
        if (!avanza && !corrente && aperti[n] === undefined && !c.hidden && attivo && c.contains(attivo)) aperti[n] = true;
        var aperto = corrente || (fatto && aperti[n] === true);
        c.hidden = !aperto;
        a.hidden = corrente || !fatto;
        a.textContent = aperto ? 'Chiudi' : 'Modifica';
        a.setAttribute('aria-expanded', aperto ? 'true' : 'false');
        a.setAttribute('aria-label', (aperto ? 'Chiudi: ' : 'Modifica: ') + (n === 1 ? 'punto di raccolta' : 'sensori'));
      });
      ref.c3.hidden = !(pp.in_corso === 3 || pp.in_corso === 0);
      ref.testo3.textContent = pp.in_corso === 0 ? 'Tutto fatto: le letture sono in «Adesso» e arrivano da sole, senza ricaricare la pagina.'
        : 'Appena il sensore trasmette, la lettura compare in «Adesso», senza ricaricare la pagina. Se non arriva nulla, controllare l\'indirizzo del sensore (passo 2, «Modifica»).';
    }
    if (attivo && attivo !== document.activeElement && attivo !== document.body && document.contains(attivo) && attivo.getClientRects().length > 0) attivo.focus();   // moved with its section: the focus goes with it
  }
  function aggiorna(avanza) {
    disegnaLista();
    var nuovo = document.getElementById('nuovo');
    if (!nuovo.firstChild) { nuovo.appendChild(formSensore('n', null)); rebase('f-n'); }
    else document.getElementById('f-n').rinfresca();
    // the forms of the sensors already open are drawn again by disegnaLista (closed): nothing typed in the new-sensor form is lost
    disegnaPassi(avanza);
  }
  // v0.4.43.3 (RR-27) · opening the view. The reading is numbered, the previous one is aborted, and the answer is used ONLY if it is still the latest and the view has no unsaved changes: otherwise
  // it is discarded (the form is not filled again over what was typed; the list is not drawn again over a form that is being changed). While the first reading is in progress the fields
  // are disabled (INITIAL_LOADING); with unsaved changes nothing is disabled and the reading is only a refresh.
  function statoConLimite() {
    return Promise.race([C.aggiornaStato().catch(function () { return null; }), new Promise(function (ok) { setTimeout(ok, TEMPO_MAX_MS); })]);
  }
  function apri() {
    var sp = sporco();
    stato('Caricamento…');
    if (erroreDiCaricamento || (ultimoEsito === 'ERROR' && !sp)) ultimoEsito = null;   // a new opening ends the error of the reading before (an error of a SAVE stays while there are unsaved changes)
    erroreDiCaricamento = false;
    // v0.4.36 · the view is drawn at once from the last state the page has (no steps that are already done flashing on screen), then again from the state of this moment
    if (built && cfg && !sp) { mostraPassi = passiStato().in_corso > 0; aperti = {}; disegnaPassi(true); }
    var lettura = leggiConfigurazione();
    aggiornaVista();
    // the configuration and the state together: the steps are drawn from the state of this moment
    Promise.all([lettura, statoConLimite()]).then(function (x) {
      var r = x[0], j = r.j;
      token = j.gettone;
      if (r.mia !== seqLettura) { if (inLettura === 0) stato(''); aggiornaVista(); return; }   // obsolete: a newer reading or a save came after it
      aggiornaVista();   // the first reading is over: the fields are enabled again before anything is drawn
      if (sporco()) {
        // unsaved changes (written while it was loading, or before): the answer is discarded. If the program's configuration is not the one the page shows, it is said.
        if (j.impronta && impronta && j.impronta !== impronta) notaAltrove = true;
        mostraAvvio(j.avvio_automatico);
        stato(j.avviso_riavvio ? j.avviso_riavvio : '');
        aggiornaVista();
        return;
      }
      cfg = j.configurazione; impronta = j.impronta || null; notaAltrove = false;
      if (!built) costruisci();
      var pp = passiStato();
      mostraPassi = pp.in_corso > 0; aperti = {};   // every time the view is opened: the steps are shown only while one is missing
      aggiorna(); riempiPunto(); mostraAvvio(j.avvio_automatico);
      stato(j.avviso_riavvio ? j.avviso_riavvio : '');
      aggiornaVista();
      // the focus goes to the title of the view (it was on the button of the view)
    }).catch(function (e) {
      if (e && e.obsoleta) { if (inLettura === 0) stato(''); aggiornaVista(); return; }
      erroreDiCaricamento = true; ultimoEsito = 'ERROR';
      messaggioErrore = 'Impostazioni non aggiornate: ' + e.message + (built ? ' Quello che si vede può non essere aggiornato.' : '');
      stato('Le impostazioni non si possono caricare in questo momento: ' + e.message);
      aggiornaVista();
    });
  }
  ref.riprova.addEventListener('click', function () { apri(); });
  C.impostazioni = { apri: apri, aggiornaVista: aggiornaVista, stato: function () { return vistaStato; } };

  // the label of the button of the view and the first view to show: at the first start (no sensor) the page opens on «Primi passi»
  function conStato(st) {
    // v0.4.36 (design 18.10) · «Primi passi» while a step is missing (the program says which), «Impostazioni» afterwards
    var pp = st.primi_passi || null, b = document.getElementById('b-impostazioni');
    var label = pp && pp.in_corso > 0 ? 'Primi passi' : 'Impostazioni';
    if (b.textContent !== label) b.textContent = label;
    if (!built && pp) titolo.textContent = label;   // the title of the view says the same as its button from the first moment (the configuration is read a moment later)
    if (built && cfg && st.punto_impostato !== cfg.punto.impostato) { cfg.punto.impostato = st.punto_impostato; if (document.getElementById('f-n')) document.getElementById('f-n').rinfresca(); }
    var firma = pp ? [pp.punto, pp.sensore, pp.lettura, pp.in_corso].join() : '';
    if (built && cfg && firma !== ref.firmaPassi) {
      var prima = ref.firmaPassi; ref.firmaPassi = firma; disegnaPassi();
      if (prima !== undefined && pp && pp.lettura && !document.getElementById('vista-impostazioni').hidden && mostraPassi) C.annuncia('Prima lettura arrivata: si vede in «Adesso».');
    }
    // at the first start the page opens on «Primi passi» when there is something to DO (steps 1 and 2); when only the first reading is awaited it opens on «Adesso», where it will show
    // v0.4.38 · the decision is taken only when the views can be opened (C.mostra comes from analisi.js, which is loaded after this file: the first state can arrive before it)
    if (!decided && pp && C.mostra) { decided = true; if ((pp.in_corso === 1 || pp.in_corso === 2) && !location.hash) C.mostra('impostazioni'); }
    // v0.4.38 (design 20.2) · while the program does not show the row of the views (no sensor yet) the only view is «Primi passi», whatever view the page was opened on
    if (st.in_alto && !st.in_alto.viste && C.mostra && document.getElementById('vista-impostazioni').hidden) C.mostra('impostazioni');
  }
  C.suStato(conStato);
  // v0.4.38 · the first state can arrive while the last file of the page is still being loaded: once the whole page is there, what the state asked for is done (the page used to stay
  // on «Adesso» at the first start when that happened, until the next state half a minute later)
  document.addEventListener('DOMContentLoaded', function () { var st = C.stato(); if (st) conStato(st); });
})();
