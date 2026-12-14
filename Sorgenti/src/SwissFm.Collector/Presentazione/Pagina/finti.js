// v0.4.40 (design 22.3) - the invented sensors («sensori di prova») in the page: the banner «DATI INVENTATI» at the top of every view while they exist, «Prova con sensori finti»,
// and «Togli i sensori finti» with a confirmation written IN the page (no dialog of the browser). The two writes are POSTs of the page with its token, like every other write;
// the body carries nothing but the confirmation. What exists is decided by the program (sensori_di_prova in the state): this file only shows it.
'use strict';
(function () {
  var C = window.PaginaComune, el = C.el;
  var P = '/pagina/configurazione';
  var banner = document.getElementById('banner-finti'), bannerTesto = document.getElementById('banner-finti-testo'), bannerTogli = document.getElementById('banner-togli');
  var bannerConferma = document.getElementById('banner-conferma'), avvia = document.getElementById('finti-avvia'), togli = document.getElementById('finti-togli');
  var riquadroConferma = document.getElementById('finti-conferma'), testo = document.getElementById('finti-testo'), esito = document.getElementById('finti-esito'), rapporto = document.getElementById('finti-rapporto');
  var attivi = null, occupato = false;

  function invia(path, body) {
    // the token of the page is read right before the write (the same reading the view «Impostazioni» makes)
    return C.get(P).then(function (j) {
      return fetch(P + path, { method: 'POST', headers: { 'Content-Type': 'application/json', 'X-Gettone': j.gettone || '' }, body: JSON.stringify(body), cache: 'no-store' });
    }).then(function (r) {
      return r.json().then(function (j) { return { stato: r.status, corpo: j }; }, function () { throw new Error('Il programma non ha risposto come previsto: riprovare fra poco.'); });
    });
  }
  function giorno(d) { return d.getFullYear() + '-' + C.two(d.getMonth() + 1) + '-' + C.two(d.getDate()); }
  function mostra(s) {
    var on = !!(s && s.attivi), avviso = s && s.avviso ? s.avviso : '';
    banner.hidden = !(on || avviso);
    var frase = on ? 'DATI INVENTATI: sensori di prova attivi.' : 'Sensori di prova: ' + avviso;
    if (bannerTesto.getAttribute('data-testo') !== frase) {
      bannerTesto.setAttribute('data-testo', frase); bannerTesto.textContent = '';
      bannerTesto.appendChild(el('strong', null, frase));
      if (on) bannerTesto.appendChild(document.createTextNode(' Le loro letture sono generate dal programma, non sono misure. ' + s.sensori + ' sensori finti.'));
    }
    avvia.hidden = on;
    togli.hidden = !(on || avviso);
    rapporto.hidden = !on;
    if (on) {
      var oggi = new Date(), ieri = new Date(oggi.getTime() - 86400000);
      rapporto.setAttribute('href', '/pagina/rapporto?finti=si&da=' + giorno(ieri) + '&a=' + giorno(oggi));
    }
    testo.textContent = on
      ? 'I sensori finti sono attivi: ' + s.sensori + ' sensori inventati, una lettura ogni 5 secondi, in un archivio separato. Le letture vere e il file dei sensori non sono toccati.'
        // v0.4.41 (design 23.5) · the small circuit and its two declared oddities
        + ' I contatori trasmettono ogni minuto, i tre sottocontatori ogni 5 minuti. Stranezze volute: ogni giorno dalle 13 alle 16 (ora solare) il sottocontatore del clima segna il 12 % in meno, e il resto del bilancio sale; nei giorni pari, dalle 10 alle 11, la potenza segna il 60 % in più e non è coerente con il contatore.'
      : 'Non ci sono ancora sensori, o si vuole solo vedere come lavora il programma? Si può provare con sette sensori finti (CO₂, temperatura, potenza, un contatore di energia con il suo modello e tre sottocontatori, in tre zone): '
        + 'le loro letture sono inventate dal programma, stanno in un archivio separato e si tolgono con un pulsante. Non serve nessun punto di raccolta.';
    if (attivi !== null && attivi !== on && C.grafici) C.grafici.ricarica();
    attivi = on;
  }
  C.sensoriFinti = mostra;
  C.suStato(function (st) { mostra(st.sensori_di_prova); });

  function chiudiConferme() { bannerConferma.hidden = true; riquadroConferma.hidden = true; bannerConferma.textContent = ''; riquadroConferma.textContent = ''; }
  // the confirmation, written in the page next to the button that was pressed
  function chiedi(dove, bottone) {
    chiudiConferme();
    dove.appendChild(el('p', null, 'Le letture finte vengono cancellate. Le letture vere non vengono toccate.'));
    var si = el('button', { type: 'button', 'class': 'conferma-si' }, 'Sì, togli i sensori finti'), no = el('button', { type: 'button', 'class': 'conferma-no' }, 'Annulla');
    dove.appendChild(si); dove.appendChild(no);
    dove.hidden = false;
    si.focus();
    no.addEventListener('click', function () { chiudiConferme(); bottone.focus(); });
    si.addEventListener('click', function () {
      if (occupato) return;
      occupato = true; si.disabled = true; no.disabled = true;
      invia('/sensori-finti/togli', { conferma: true }).then(function (r) {
        occupato = false; chiudiConferme();
        esito.textContent = r.corpo.frase || r.corpo.errore || '';
        C.sensoriFinti(r.corpo.sensori_di_prova);
        return C.aggiornaStato().then(function () {
          var st = C.stato();
          // without any sensor left the row of the views is gone: the page goes back to «Primi passi»
          if (st && st.in_alto && !st.in_alto.viste) C.mostra('impostazioni');
          else if (C.vistaAperta() === 'grafici' && C.grafici) C.grafici.ricarica();
          var t = document.getElementById('t-impostazioni');
          if (!avvia.hidden && !document.getElementById('vista-impostazioni').hidden) avvia.focus(); else if (t && !document.getElementById('vista-impostazioni').hidden) t.focus();
          else { var h = document.querySelector('h1'); h.setAttribute('tabindex', '-1'); h.focus(); }
        });
      }).catch(function (e) { occupato = false; chiudiConferme(); esito.textContent = e.message; bottone.focus(); });
    });
  }
  bannerTogli.addEventListener('click', function () { chiedi(bannerConferma, bannerTogli); });
  togli.addEventListener('click', function () { chiedi(riquadroConferma, togli); });
  avvia.addEventListener('click', function () {
    if (occupato) return;
    occupato = true; avvia.disabled = true;
    esito.textContent = 'Avvio dei sensori finti…';
    invia('/sensori-finti/avvia', {}).then(function (r) {
      occupato = false; avvia.disabled = false;
      esito.textContent = r.stato === 200 ? 'Sensori finti avviati: i grafici si muovono nella vista «Grafici».' : (r.corpo.frase || r.corpo.errore || 'I sensori finti non si sono potuti avviare.');
      C.sensoriFinti(r.corpo.sensori_di_prova);
      if (r.stato !== 200) return;
      // the state first (the row of the views appears with the first sensor, real or invented), then the view «Grafici», with the focus on its title
      return C.aggiornaStato().then(function () {
        C.mostra('grafici');
        var t = document.getElementById('t-grafici'); if (t) t.focus();
      });
    }).catch(function (e) { occupato = false; avvia.disabled = false; esito.textContent = e.message; });
  });
})();
