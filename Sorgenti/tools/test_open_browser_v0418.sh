#!/bin/bash
# v0.4.18 · the program opens the browser itself, when it answers. A stand-in for the browser notes when it is called.
# Linux only. Use: tools/test_open_browser_v0418.sh <folder with SwissFm.Api, appsettings.json, db/, web/dist and a prepared data/>
# Nothing else may be listening on port 8765.
# v0.4.19: the programs started here are stopped by their PID (no pkill: it would also stop other copies of the program).
D=$(cd "${1:?folder of the published program}" && pwd); cd "$D";
mkdir -p fake; cat > fake/xdg-open <<XDG
#!/bin/sh
code=\$(curl -s --noproxy '*' -o /dev/null -w '%{http_code}' --max-time 3 http://localhost:8765/api/health)
page=\$(curl -s --noproxy '*' -o /dev/null -w '%{http_code}' --max-time 3 "\$1")
echo "url=\$1 health=\$code page=\$page" >> "$D/browser.log"
XDG
chmod +x fake/xdg-open; bad=0; P=
[ "$(curl -s --noproxy '*' -o /dev/null -w '%{http_code}' --max-time 2 http://localhost:8765/api/health)" = 000 ] || { echo "la porta 8765 e' occupata: fermare l'altro programma"; exit 2; }
stop(){ [ -n "$P" ] && { kill $P 2>/dev/null; wait $P 2>/dev/null; }; P=; sleep 1; }
trap stop EXIT
ok(){ if [ "$1" = 1 ]; then echo "  ok   $2"; else echo "  FAIL $2"; bad=$((bad+1)); fi; }
h(){ curl -s --noproxy '*' -o /dev/null -w '%{http_code}' --max-time 3 http://localhost:8765/api/health; }
REAL=$PATH; export PATH=$D/fake:$PATH
rm -f browser.log; setsid nohup ./SwissFm.Api --open > a.log 2>&1 < /dev/null & P=$!; sleep 6
ok $([ "$(wc -l < browser.log 2>/dev/null)" = 1 ] && grep -q 'url=http://localhost:8765/ health=200 page=200' browser.log && echo 1 || echo 0) "A  --open: il browser è chiamato una volta sola, e in quel momento il programma risponde (stato 200, pagina 200)"
ok $(awk '/è pronto/{p=NR} /Il browser si apre/{b=NR} END{exit !(p&&b&&p<b)}' a.log && echo 1 || echo 0) "A  «SwissFM Geo è pronto» è scritto prima di aprire il browser"
ok $(grep -qE "Now listening|Application started|Hosting environment|Content root" a.log && echo 0 || echo 1) "A  niente righe in inglese del sistema all'avvio"
rm -f browser.log; ./SwissFm.Api --open > c.log 2>&1; ec=$?; sleep 1
ok $([ $ec = 0 ] && grep -q "già avviato in un'altra finestra" c.log && [ "$(wc -l < browser.log)" = 1 ] && echo 1 || echo 0) "C  seconda finestra con --open: dice che è già avviato, apre il browser su quello, esce senza errore (codice $ec)"
ok $(grep -qE "Hosting failed|SocketException|   at " c.log && echo 0 || echo 1) "C  senza le trenta righe di errore tecnico ($(wc -l < c.log) righe in tutto)"
rm -f browser.log; ./SwissFm.Api > d.log 2>&1; ec=$?
ok $([ $ec = 2 ] && grep -q "la porta 8765 è già in uso" d.log && [ ! -f browser.log ] && ! grep -qE "Hosting failed|   at " d.log && echo 1 || echo 0) "D  seconda finestra senza --open: una frase sola, nessun browser (codice $ec)"
stop
rm -f browser.log; setsid nohup ./SwissFm.Api > b.log 2>&1 < /dev/null & P=$!; sleep 5
ok $(grep -q "SwissFM Geo è pronto: http://localhost:8765/" b.log && [ ! -f browser.log ] && [ "$(h)" = 200 ] && echo 1 || echo 0) "B  senza --open: «è pronto», nessun browser"
stop
(cd /tmp && exec setsid python3 -m http.server 8765 --bind 127.0.0.1 > /dev/null 2>&1 < /dev/null) & P=$!; sleep 2
rm -f browser.log; ./SwissFm.Api --open > e.log 2>&1; ec=$?
ok $([ $ec = 2 ] && grep -q "la porta 8765 è già in uso" e.log && [ ! -f browser.log ] && echo 1 || echo 0) "E  porta occupata da un altro programma: nessun browser, messaggio di porta in uso (codice $ec)"
stop
mkdir -p empty; rm -f browser.log; setsid nohup env PATH=$D/empty ./SwissFm.Api --open > f.log 2>&1 < /dev/null & P=$!; sleep 6
ok $([ "$(h)" = 200 ] && grep -q "Non è stato possibile aprire il browser da solo: aprire http://localhost:8765/ a mano" f.log && echo 1 || echo 0) "F  nessun modo di aprire un browser: il programma resta avviato e scrive l'indirizzo da aprire a mano"
stop
printf '#!/bin/sh\nexit 3\n' > empty/xdg-open; chmod +x empty/xdg-open; setsid nohup env PATH=$D/empty ./SwissFm.Api --open > f2.log 2>&1 < /dev/null & P=$!; sleep 6
ok $([ "$(h)" = 200 ] && grep -q "Se non compare, aprire http://localhost:8765/" f2.log && echo 1 || echo 0) "F  il browser risponde con un errore: il programma resta avviato, l'indirizzo è scritto"
stop; rm -f empty/xdg-open
./SwissFm.Api --open altro > g.log 2>&1; ec=$?; ok $([ $ec != 0 ] && grep -q "si usa da solo" g.log && echo 1 || echo 0) "G  --open con altro: spiegato, non avviato"
mv data data.off; mkdir data; rm -f browser.log; ./SwissFm.Api --open > h.log 2>&1; ec=$?; ok $([ $ec = 1 ] && grep -q "manca la banca dati" h.log && [ ! -f browser.log ] && echo 1 || echo 0) "H  banca dati assente con --open: messaggio di prima, nessun browser"; rmdir data; mv data.off data
# v0.4.19 - I: a database of zero bytes is refused like an absent one, also with --open (no browser)
mv data data.off; mkdir data; : > data/swissfm.sqlite; rm -f browser.log; ./SwissFm.Api --open > i.log 2>&1; ec=$?
ok $([ $ec = 1 ] && grep -q "manca la banca dati" i.log && grep -q "1_Primo_avvio" i.log && [ ! -f browser.log ] && echo 1 || echo 0) "I  banca dati di zero byte con --open: stesso rifiuto della banca dati assente, nessun browser (codice $ec)"; rm -f data/swissfm.sqlite; rmdir data; mv data.off data
# v0.4.19 - J: /api/health is READY only while the database is there: 503 and a sentence without it, 200 again when it is back
setsid nohup ./SwissFm.Api > j.log 2>&1 < /dev/null & P=$!; sleep 5
ok $([ "$(h)" = 200 ] && curl -s --noproxy '*' http://localhost:8765/api/health | grep -q '"status":"READY"' && echo 1 || echo 0) "J  programma sano: /api/health risponde 200 e READY"
mv data/swissfm.sqlite data/swissfm.sqlite.off; sleep 1
ok $([ "$(h)" = 503 ] && ! curl -s --noproxy '*' http://localhost:8765/api/health | grep -q '"status":"READY"' && echo 1 || echo 0) "J  banca dati sparita a programma avviato: /api/health risponde 503, non READY"
mv data/swissfm.sqlite.off data/swissfm.sqlite; sleep 1
ok $([ "$(h)" = 200 ] && echo 1 || echo 0) "J  banca dati tornata: /api/health risponde di nuovo 200"
stop
export PATH=$REAL; [ $bad = 0 ] && echo "tutti superati" || echo "FALLITI $bad"
