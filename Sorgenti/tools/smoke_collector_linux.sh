#!/usr/bin/env bash
# v0.4.43 (G00-C06, T7) - start-up smoke test of the PUBLISHED Raccoglitore (self-contained, single file, linux-x64) - not `dotnet <dll>` as the other proofs.
#   bash tools/smoke_collector_linux.sh <repo root> <empty work folder>
# Port 18766 (the page). No MQTT broker: the program starts «da configurare» and makes no connection attempt. Exit code 0: every check passed.
# Checks: publish works; --aiuto names the version; the program starts and answers /pagina/stato with its version; --controlla on a missing file says so; a second copy is refused
# with a readable sentence (exit 4) and the first stays up; --copia-sicurezza / --verifica-copia work from the published file; SIGTERM stops it cleanly (exit 0).
set -u
ROOT="$(cd "$1" && pwd)"; WORK="$2"; PORT=18766
rm -rf "$WORK"; mkdir -p "$WORK/data" "$WORK/pub"
FAILED=0
check() { if [ "$2" = "0" ]; then echo "PASS $1"; else echo "FAIL $1 | $3"; FAILED=$((FAILED+1)); fi; }
# `dotnet` is taken from PATH (no developer path as a default). DOTNET_ROOT_DIR, if the caller sets it, is a folder put in FRONT of PATH; without any dotnet the test is NOT_RUN (exit 2), never a PASS.
export PATH="${DOTNET_ROOT_DIR:+$DOTNET_ROOT_DIR:}$PATH" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
command -v dotnet > /dev/null 2>&1 || { echo "NOT_RUN G00-C06 dotnet non trovato nel PATH: installare .NET 10 (o impostare DOTNET_ROOT_DIR alla cartella che lo contiene) e rilanciare"; exit 2; }
VER="$(sed -n 's:.*<VersionPrefix>\(.*\)</VersionPrefix>.*:\1:p' "$ROOT/src/SwissFm.Collector/SwissFm.Collector.csproj" | head -1)"
dotnet publish "$ROOT/src/SwissFm.Collector" -c Release -r linux-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o "$WORK/pub" > "$WORK/publish.log" 2>&1
check "publish linux-x64 self-contained, single file" $? "$(tail -5 "$WORK/publish.log")"
EXE="$WORK/pub/SwissFm.Raccoglitore"
[ -x "$EXE" ]; check "il file pubblicato esiste ed e' eseguibile" $? "$(ls "$WORK/pub" | head)"
export RACCOGLITORE_CONFIG="$WORK/data/sensori.json" RACCOGLITORE_DB="$WORK/data/sensori.sqlite" RACCOGLITORE_SENZA_BROWSER=1 RACCOGLITORE_PORTA=$PORT NO_PROXY='*'
cd "$WORK"
OUT="$("$EXE" --aiuto 2>&1)"; echo "$OUT" | grep -q "versione $VER"; check "--aiuto dice la versione $VER" $? "$OUT"
echo "$OUT" | grep -q -- "--copia-sicurezza"; check "--aiuto elenca --copia-sicurezza" $? "$OUT"
OUT="$("$EXE" --controlla 2>&1)"; RC=$?; [ $RC -eq 2 ] && echo "$OUT" | grep -q "non esiste"; check "--controlla senza file: uscita 2 e la frase" $? "$RC $OUT"
"$EXE" > "$WORK/run.log" 2>&1 &
PID=$!
UP=1; for i in $(seq 1 80); do if curl -sf --noproxy '*' -m 3 -o "$WORK/stato.json" "http://localhost:$PORT/pagina/stato"; then UP=0; break; fi; sleep 0.5; done
check "il programma pubblicato parte e risponde su /pagina/stato" $UP "$(tail -5 "$WORK/run.log")"
grep -q "\"versione\":\"$VER\"" "$WORK/stato.json"; check "/pagina/stato dice la versione $VER" $? "$(cat "$WORK/stato.json" 2>/dev/null | head -c 300)"
OUT="$("$EXE" 2>&1)"; RC=$?; [ $RC -eq 4 ] && echo "$OUT" | grep -q "porta"; check "una seconda copia e' rifiutata con una frase (uscita 4)" $? "$RC $OUT"
curl -sf --noproxy '*' -m 3 -o /dev/null "http://localhost:$PORT/pagina/stato"; check "la prima copia e' ancora su dopo il rifiuto della seconda" $? ""
OUT="$("$EXE" --copia-sicurezza "$WORK/copia.sqlite" 2>&1)"; RC=$?; [ $RC -eq 0 ] && [ -f "$WORK/copia.sqlite" ]; check "--copia-sicurezza dal file pubblicato, a programma acceso" $? "$RC $OUT"
OUT="$("$EXE" --verifica-copia "$WORK/copia.sqlite" 2>&1)"; RC=$?; [ $RC -eq 0 ]; check "--verifica-copia dal file pubblicato" $? "$RC $OUT"
kill -TERM $PID 2>/dev/null; wait $PID; RC=$?
check "SIGTERM ferma il programma in modo pulito (uscita 0)" $([ $RC -eq 0 ] && echo 0 || echo 1) "uscita $RC: $(tail -3 "$WORK/run.log")"
! grep -qE "Unhandled exception|fail: |   at Swiss" "$WORK/run.log"; check "nessuna eccezione non gestita nel log" $? "$(grep -E 'Unhandled|fail:' "$WORK/run.log" | head -3)"
# v0.4.43 audit cycle 1 (ST-5) · backup, verify and restore from the PUBLISHED file on an archive that really holds readings (the program is stopped now: it released the archive lock)
python3 - "$WORK/data/sensori.sqlite" <<'PY'
import sqlite3, sys, datetime
c = sqlite3.connect(sys.argv[1]); t = datetime.datetime.now(datetime.timezone.utc) - datetime.timedelta(hours=3)
for i in range(5):
    s = (t + datetime.timedelta(minutes=i)).strftime("%Y-%m-%dT%H:%M:%SZ")
    c.execute("INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc,motivo,ora_fonte) VALUES('S1','t/s1','v',?,?,'VALID',?,'','SENSORE')", (s, 20000 + i, s))
c.commit(); c.close()
PY
OUT="$("$EXE" --copia-sicurezza "$WORK/copia2.sqlite" 2>&1)"; RC=$?; [ $RC -eq 0 ] && [ -f "$WORK/copia2.sqlite.verifica.json" ]; check "--copia-sicurezza di un archivio con 5 letture: copia e file di riferimento" $? "$RC $OUT"
OUT="$("$EXE" --verifica-copia "$WORK/copia2.sqlite" 2>&1)"; RC=$?; [ $RC -eq 0 ]; check "--verifica-copia della copia con letture" $? "$RC $OUT"
cp "$WORK/copia2.sqlite" "$WORK/senza_rif.sqlite"
OUT="$("$EXE" --verifica-copia "$WORK/senza_rif.sqlite" 2>&1)"; RC=$?; [ $RC -eq 1 ]; check "--verifica-copia di una copia SENZA file di riferimento: rifiutata (uscita 1)" $? "$RC $OUT"
OUT="$(RACCOGLITORE_DB="$WORK/data/altro.sqlite" "$EXE" --ripristina "$WORK/copia2.sqlite" 2>&1)"; RC=$?; [ $RC -eq 0 ]; check "--ripristina su un archivio nuovo: uscita 0" $? "$RC $OUT"
N="$(python3 -c "import sqlite3,sys;print(sqlite3.connect(sys.argv[1]).execute('select count(*) from letture').fetchone()[0])" "$WORK/data/altro.sqlite" 2>&1)"; [ "$N" = "5" ]; check "l'archivio ripristinato ha le 5 letture" $? "$N"
echo "TOTALE FALLITI=$FAILED"
exit $FAILED
