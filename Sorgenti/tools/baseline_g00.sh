#!/usr/bin/env bash
# SWISSFM_REL_BASE (v0.4.43.2): the folder that holds the EARLIER releases' sources, needed by the upgrade tests (REG-002 ... REG-005, REG-017, REG-018 in test_compat_* and test_regressioni_*): rel0441/SwissFM_Geo_v0.4.41,
# rel0442/SwissFM_Geo_v0.4.42, rel0443/SwissFM_Geo_v0.4.43 (unpacked folders) and rel04431/SwissFM_Geo_v0.4.43.1_SORGENTI.zip and (v0.4.43.3, test_compat_v04433: REG-006) rel04432/SwissFM_Geo_v0.4.43.2_SORGENTI.zip (the zips). There is NO default path: if it is not set (or the folders are not there) those suites print
# «NOT_RUN <id> ...» and exit 2 (a NOT_RUN step, never a PASS). Set it to an absolute or relative folder BEFORE running this script; the script makes it absolute (the suites run in a clean copy in /tmp) and passes it on. See docs/RAPPORTO_EVIDENZE.md.
# DOTNET_ROOT_DIR (optional): a folder prepended to PATH for tools/smoke_collector_linux.sh; without it `dotnet` is taken from PATH (and the smoke test says NOT_RUN if there is none).
# v0.4.43.2: also writes ambiente.txt (OS, architecture, .NET SDK, Python, Node, amqtt, paho-mqtt, Chrome: only what is found, nothing invented) read by tools/raccogli_evidenze.py; the lists of suites are in
# the variables marked «LISTA DELLE SUITE» below (the only place to touch to add or remove a suite).
# v0.4.43 audit ST-4 - the whole G00 baseline of the Raccoglitore in ONE command, from a CLEAN COPY of the tree (no bin/obj left from earlier builds).
#   bash tools/baseline_g00.sh <repository root> <output folder>
# Needs: dotnet 10 on PATH, python3 with amqtt and paho-mqtt, node with puppeteer-core (SWISSFM_PUPPETEER = its folder), Chrome for the browser scripts, SWISSFM_REL_BASE (see above) for the upgrade tests.
# Stress run NOT here (tools/stress_v04431.py, separate command). Ports used: 18766, 18885, 18886-18889 (never the forbidden ones; the only exceptions are test_geo_ripristino_v0443.py and test_cybersecurity_v04432.py (which runs tools/test_api_security_v0443.py inside it with --rete-privata): both run Geo inside a private network namespace, need root and are NOT_RUN otherwise).
# Cycle 2 (N-2) · The script NEVER deletes a path it was given. It makes a NEW folder «g00_<date>_XXXXXX» (mktemp -d) INSIDE <output folder> (which is created if it is not there) and writes there; the only
# things it removes are what it made itself (that folder's temporary files and the clean copy in /tmp). It refuses an output folder that is the repository, inside it or above it, and arguments that are not
# a repository root and a path. It stops at the first error of its own preparation (set -euo pipefail).
# Writes in the new folder: evidenze.json (one entry per step: name, status PASS/FAIL/NOT_RUN, seconds, last lines), contract.txt, skip_inventario.txt, log.txt, esiti.tsv (the exit code of every step: «name<TAB>code»),
# tree.hash (aggregate source hash). Correction 1 (F-2): the section «piattaforma» of log.txt captures `uname` and the RID line of `dotnet --info`: the platform is what the log SHOWS, not what anybody declares;
# Correction 2 (G-2, G-3): the run has an identifier (RUN_ID, in run.id and as the first line of EVERY section of log.txt, the «piattaforma» one too) and every section carries the line «HASH_SORGENTE <hash>» (the content of
# tree.hash): the verifier binds the evidence to them. The platform section is captured ONCE, by this script, in this log, at the start of the run.
# the last step «REG431-020 baseline completa» says PASS only if no step before it FAILED. tools/evidenze_da_baseline.py turns this folder into evidence that points to these files WITH their sha256.
# Exit code: 0 only if no step is FAIL; 2 for wrong arguments or a refused output folder. The steps run one after the other (the suites share ports; never run two at once).
# Correction cycle 1 of 0.4.43.2 (audit G-8 ... G-12): (1) the step names below are the ones REGISTERED in tools/roadmap/supplementari_v04433.json (`registro_passi`): which steps may prove each id and which must be there (tools/test_strumenti_v04432.py runs `bash tools/baseline_g00.sh --elenca-passi`, which prints the names this script would run WITHOUT running anything, and compares them with the registry: renaming a step here makes that test fail; a name the script gives to a step that is not in the registry is reported there);
# (2) the last step is «REG431-020 baseline completa» (the 0.4.43.1 scenario under its own id: REG-020 of 0.4.43.2 is the verification from a second machine, proved by the pure tooling suites); (3) no Python bytecode is written
# (PYTHONDONTWRITEBYTECODE, python3 -B: nothing executed may sit outside the source hash); (4) the fixture database fixtures/management_synthetic_2025.sqlite is SOURCE: it is part of the source hash, its sha256 is written in the log
# (FIXTURE_SHA256) and the script stops (exit 2) when it is missing; (5) the run REFUSES to start (exit 2) if one of the environment switches that change what the suites run or replay a saved result is set (listed below);
# (6) forbidden-port watch: at the start and at the end of EVERY step tools/porte_vietate.py reads /proc/net/tcp(6) of the HOST namespace: a listening socket on 18767, 8765 or 8766 makes the step FAIL.
# Correction cycle 2 (H-1 ... H-9): (7) `--elenca-passi` (the only argument it then accepts): prints the step names, one per line, in run order, and exits 0 without running or writing anything; the names live in ONE place (the variables N_* and the lists
# of suites just below), the `step` calls use those variables and never a literal; (8) H-8: besides the reading at the start and the end, a background SAMPLER (python3 tools/porte_vietate.py --campiona) reads /proc/net/tcp and tcp6 about every
# 2 seconds DURING the step and is stopped when the step ends: any forbidden port seen listening makes the step FAIL, and the log says the time and the port (a socket that lives less than the interval can still be missed: it is a sampling);
# (9) H-9: at the end, and in the exit trap, `dotnet build-server shutdown` closes the MSBuild and Roslyn servers that `dotnet build` leaves alive, and the file «processi_dotnet.txt» lists the dotnet processes this run started
# that are still alive afterwards (none is killed by this script: it only says so).
set -euo pipefail
# ===== STEP NAMES (v0.4.43.2 correction cycle 2, H-2): the ONLY place where a step is named; `--elenca-passi` prints them, the `step` calls below use them, tools/roadmap/supplementari_v04433.json (`registro_passi`) registers them =====
N_PIATTAFORMA="piattaforma"; N_BUILD_DEBUG="build Debug -warnaserror"; N_BUILD_RELEASE="build Release -warnaserror"; N_CONTRACT="ContractChecks"; N_SKIP="inventario dei controlli saltati"
# ===== LISTA DELLE SUITE (1/2) · suite pure degli strumenti (nessuna rete, nessuna porta). Aggiornare QUI. =====
PURE_SUITES="test_verifica_roadmap test_strumenti_v04432 test_evidenze_v04432 test_ci_v04432 test_ci_v04433"
SQL_SUITES="test_fm_v030_sql test_telemetry_v031_sql test_alarm_energy_v033_sql"
# ===== LISTA DELLE SUITE (2/2) · suite Python del prodotto, elenco della 0.4.43.3 (+ test_precondizione_v04433, test_compat_v04433; aggiornarlo QUI; tools/test_geo_ripristino_v0443.py e' piu' sotto, in uno spazio di rete privato) =====
PYTHON_SUITES="test_base_v0443 test_correzioni_v0443 test_verdetto_v04431 test_matematica_v04432 test_matematica_v04433 test_precondizione_v04433 test_sqlite_v04431 test_riserve_v04431 test_cybersecurity_v04431 test_cybersecurity_v04432 test_compat_v04431 test_compat_v04432 test_compat_v04433 test_regressioni_v04431 test_regressioni_v04432 test_verdetto_v0442 test_collegare_v0441 test_grafici_v0440 test_analisi_v0439 test_uso_v0438 test_correzioni_v0437 test_uso_v0436 test_uso_v0435 test_correzioni_v0434 test_analisi_v0433 test_analisi_v0432 test_raccoglitore_v0431"
N_GEO="Geo + archivio ripristinato (spazio di rete privato)"
BROWSER_SCRIPTS="browser_impostazioni_v04433 browser_visiva_v04432 browser_verdetto_v0442 browser_collegare_v0441 browser_grafici_v0440 browser_analisi_v0439 browser_uso_v0438 browser_correzioni_v0437 browser_uso_v0436 browser_uso_v0435 browser_raccoglitore_v0434"
N_SMOKE="Smoke Linux (file pubblicato)"; N_REG431="REG431-020 baseline completa"
elenca_passi() {   # the names of every step this script runs, in order (the browser ones are listed even when SWISSFM_PUPPETEER is not set: then they are NOT_RUN)
  local t
  printf '%s\n' "$N_PIATTAFORMA" "$N_BUILD_DEBUG" "$N_BUILD_RELEASE" "$N_CONTRACT" "$N_SKIP"
  for t in $PURE_SUITES; do printf 'Puro %s\n' "$t"; done
  for t in $SQL_SUITES; do printf 'SQL %s\n' "$t"; done
  for t in $PYTHON_SUITES; do printf 'Python %s\n' "$t"; done
  printf '%s\n' "$N_GEO"
  for t in $BROWSER_SCRIPTS; do printf 'Browser %s\n' "$t"; done
  printf '%s\n' "$N_SMOKE" "$N_REG431"
}
if [ "${1:-}" = "--elenca-passi" ]; then
  [ "$#" -eq 1 ] || { echo "--elenca-passi non accetta altri argomenti" >&2; exit 2; }
  elenca_passi; exit 0
fi
export PYTHONDONTWRITEBYTECODE=1
# the switches that change WHAT is run or REPLAY a saved result (G-12): any of them set = the run is refused. They are for the developer's own trials, never for a run that is evidence.
for v in SEC_GEO_REGISTRO SWISSFM_DLL SWISSFM_BASELINE_OUT REG_ONLY SWISSFM_OLD_CACHE SWISSFM_SALVA_CONFRONTO SWISSFM_PORTA_GEO SWISSFM_TEST_COLLECTOR_PORT SWISSFM_BROKER_PORT SWISSFM_CORSA_PRECEDENTE SWISSFM_RILASCIO_PRECEDENTE; do
  if [ -n "${!v:-}" ]; then echo "Rifiutato: la variabile d'ambiente $v e' impostata. Cambia cio' che le prove eseguono o ripete un risultato salvato: una corsa che e' evidenza non la usa (toglierla e ripetere)." >&2; exit 2; fi
done
if [ "$#" -ne 2 ] || [ -z "$1" ] || [ -z "$2" ]; then echo "Uso: bash tools/baseline_g00.sh <radice del repository> <cartella d'uscita>" >&2; exit 2; fi
[ -d "$1" ] || { echo "La radice del repository non esiste o non e' una cartella: $1" >&2; exit 2; }
ROOT="$(cd "$1" && pwd -P)" || { echo "Non riesco ad entrare nella radice: $1" >&2; exit 2; }
[ -f "$ROOT/SwissFm.sln" ] || { echo "Non e' la radice del repository (manca SwissFm.sln): $ROOT" >&2; exit 2; }
OUTBASE="$(realpath -m -- "$2")"
if [ -e "$OUTBASE" ] && [ ! -d "$OUTBASE" ]; then echo "La cartella d'uscita e' un file: $OUTBASE" >&2; exit 2; fi
# (with the trailing «/» taken off, so that «/» itself is the empty prefix and matches everything: the output folder «/» is above every repository)
ROOTP="${ROOT%/}"; OUTP="${OUTBASE%/}"
case "$OUTBASE/" in
  "$ROOTP"/*) echo "Rifiutato: la cartella d'uscita e' il repository o sta dentro di esso ($OUTBASE)." >&2; exit 2;;
esac
case "$ROOT/" in
  "$OUTP"/*) echo "Rifiutato: la cartella d'uscita contiene il repository ($OUTBASE)." >&2; exit 2;;
esac
# SWISSFM_REL_BASE: made absolute (the suites run from a clean copy elsewhere) and exported; a path that is set but is not a folder is a wrong use of the script
if [ -n "${SWISSFM_REL_BASE:-}" ]; then
  [ -d "$SWISSFM_REL_BASE" ] || { echo "SWISSFM_REL_BASE non e' una cartella: $SWISSFM_REL_BASE" >&2; exit 2; }
  SWISSFM_REL_BASE="$(cd "$SWISSFM_REL_BASE" && pwd -P)"; export SWISSFM_REL_BASE
else
  unset SWISSFM_REL_BASE
fi
mkdir -p -- "$OUTBASE"
OUT="$(mktemp -d "$OUTBASE/g00_$(date +%Y%m%d_%H%M%S)_XXXXXX")"   # a NEW folder made here: it is the only one this script writes in and removes things from
RUN_ID="$(basename "$OUT")"; printf '%s\n' "$RUN_ID" > "$OUT/run.id"   # the identifier of this run (correction 2)
COPY="$(mktemp -d /tmp/g00_base_XXXXXX)"
# H-9 (correction cycle 2): `dotnet build` leaves the MSBuild and Roslyn servers alive. The processes of the user that are already running BEFORE this run are noted, so that only the ones this run started are reported.
DOTNET_PRIMA="$(pgrep -u "$(id -u)" -f 'dotnet|VBCSCompiler|MSBuild' 2>/dev/null | sort || true)"
SMP=""
chiudi_dotnet() {   # asks the build servers to stop and says which dotnet processes started by this run are still alive; never kills anything, never fails
  dotnet build-server shutdown >/dev/null 2>&1 || true
  sleep 1
  local dopo rimasti
  dopo="$(pgrep -u "$(id -u)" -f 'dotnet|VBCSCompiler|MSBuild' 2>/dev/null | sort || true)"
  rimasti="$(comm -13 <(printf '%s\n' "$DOTNET_PRIMA") <(printf '%s\n' "$dopo") | grep -v '^$' | tr '\n' ' ' || true)"
  if [ -n "${OUT:-}" ] && [ -d "${OUT:-/nonexistent}" ]; then
    if [ -n "$rimasti" ]; then echo "PROCESSI dotnet avviati da questa corsa e ancora vivi dopo build-server shutdown: $rimasti" | tee "$OUT/processi_dotnet.txt" >&2; else echo "dotnet build-server shutdown eseguito: nessun processo dotnet avviato da questa corsa e' rimasto vivo" > "$OUT/processi_dotnet.txt"; fi
  fi
}
uscita_pulita() { [ -n "$SMP" ] && kill "$SMP" 2>/dev/null || true; chiudi_dotnet; rm -rf -- "$COPY"; }
trap uscita_pulita EXIT
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 NO_PROXY='*'
echo "Cartella dei risultati: $OUT"
if [ -z "${SWISSFM_REL_BASE:-}" ]; then echo "NOTA: SWISSFM_REL_BASE non impostata: le prove di aggiornamento (REG-002 ... REG-005, REG-017, REG-018) escono NOT_RUN; servono le sorgenti delle quattro versioni precedenti (docs/RAPPORTO_EVIDENZE.md)" | tee -a "$OUT/log.txt"; fi
# v0.4.43.3 correction cycle 1 (H-3): inside a GitHub Actions run (GITHUB_RUN_ID set) the line «CI_ENV K=V ...» below is written in EVERY section of log.txt (the header of the log): the verifier compares it with the provenance of the run
CI_ENV=""
if [ -n "${GITHUB_RUN_ID:-}" ]; then
  ci_v() { local v="${!1:-}"; printf '%s' "${v//[[:space:]]/_}"; }
  CI_ENV="CI_ENV GITHUB_RUN_ID=$(ci_v GITHUB_RUN_ID) GITHUB_RUN_ATTEMPT=$(ci_v GITHUB_RUN_ATTEMPT) GITHUB_SHA=$(ci_v GITHUB_SHA) GITHUB_WORKFLOW_REF=$(ci_v GITHUB_WORKFLOW_REF) RUNNER_OS=$(ci_v RUNNER_OS) RUNNER_NAME=$(ci_v RUNNER_NAME)"
fi
EV="$OUT/evidenze.jsonl"; : > "$EV"; FAILED=0; : > "$OUT/esiti.tsv"
PORTE="$ROOT/tools/porte_vietate.py"   # the watch of the forbidden ports (tools/porte_vietate.py: /proc/net/tcp and tcp6 of this, the HOST, namespace)
step() {  # step <name> <command...>
  local name="$1"; shift; local t0; t0=$(date +%s); echo "== $(date +%H:%M:%S) $name" | tee -a "$OUT/log.txt"
  printf 'RUN_ID %s\nHASH_SORGENTE %s\n' "$RUN_ID" "$TREE_HASH" >> "$OUT/log.txt"
  if [ -n "${CI_ENV:-}" ]; then printf '%s\n' "$CI_ENV" >> "$OUT/log.txt"; fi   # v0.4.43.3 (H-3): in a GitHub run every section names the run (same format as evidenze_portabili.riga_ci_env)
  local rc=0 pv0=0 pv1=0 pvs=0 l0 l1 stopf="$OUT/campione.stop" hitsf="$OUT/campione.hits"
  rm -f "$stopf" "$hitsf"
  l0="$(python3 -B "$PORTE" 2>&1)" || pv0=1
  python3 -B "$PORTE" --campiona "$stopf" "$hitsf" >/dev/null 2>&1 & SMP=$!   # H-8: samples /proc/net/tcp(6) about every 2 s while the step runs
  "$@" > "$OUT/step.tmp" 2>&1 || rc=$?
  : > "$stopf"; wait "$SMP" 2>/dev/null || true; SMP=""
  l1="$(python3 -B "$PORTE" 2>&1)" || pv1=1
  { echo "inizio del passo: $l0"; echo "fine del passo: $l1"; } >> "$OUT/step.tmp"
  if [ -s "$hitsf" ]; then pvs=1; while IFS= read -r h; do echo "campionamento durante il passo: PORTA VIETATA IN ASCOLTO alle $h"; done < "$hitsf" >> "$OUT/step.tmp"; fi
  rm -f "$stopf" "$hitsf"
  if [ "$pv0" -ne 0 ] || [ "$pv1" -ne 0 ] || [ "$pvs" -ne 0 ]; then echo "FAIL del passo: una porta vietata e' in ascolto nello spazio di rete del computer (vedi sopra)" >> "$OUT/step.tmp"; if [ "$rc" -eq 0 ] || [ "$rc" -eq 2 ]; then rc=1; fi; fi
  local dt=$(( $(date +%s) - t0 ))
  cat "$OUT/step.tmp" >> "$OUT/log.txt"
  printf '%s\t%d\n' "$name" "$rc" >> "$OUT/esiti.tsv"
  local st=PASS
  if [ "$rc" -eq 2 ]; then st=NOT_RUN; elif [ "$rc" -ne 0 ]; then st=FAIL; FAILED=$((FAILED+1)); fi
  python3 -B - "$name" "$st" "$dt" "$OUT/step.tmp" >> "$EV" <<'PY'
import json, sys
t = open(sys.argv[4], errors="replace").read().strip().split("\n")[-3:]
print(json.dumps({"passo": sys.argv[1], "esito": sys.argv[2], "secondi": int(sys.argv[3]), "ultime_righe": t}, ensure_ascii=False))
PY
  echo "   -> $st (${dt}s)" | tee -a "$OUT/log.txt"
}
# the clean copy (the same exclusions as tools/verifica_pacchetto.py)
(cd "$ROOT" && tar --exclude=bin --exclude=obj --exclude=node_modules --exclude=.git --exclude=dist --exclude=__pycache__ --exclude='*.sqlite' --exclude='*.sqlite-wal' --exclude='*.sqlite-shm' -cf - .) | (cd "$COPY" && tar -xf -)
# the fixture database (v0.4.43.2 correction, G-10): it is SOURCE, not a generated file. fixtures/management_synthetic_2025.sqlite is counted in the source hash (tools/verifica_pacchetto.py) and travels in the package; the clean copy
# takes it from the tree, its sha256 is written in the log, and without it the run stops (exit 2): the SQL regressions of G00-C03 never run on a file the hash does not cover. tools/ensure_fixture.py only REPORTS that it is there.
FIX="fixtures/management_synthetic_2025.sqlite"
[ -f "$ROOT/$FIX" ] || { echo "Manca $FIX: il fixture e' un sorgente (fa parte dell'hash sorgente) e va nell'albero; non si genera qui." >&2; exit 2; }
mkdir -p "$COPY/fixtures"; cp -- "$ROOT/$FIX" "$COPY/$FIX"
FIXTURE_SHA="$(sha256sum "$COPY/$FIX" | cut -d' ' -f1)"; printf '%s  %s\n' "$FIXTURE_SHA" "$FIX" > "$OUT/fixture.sha256"
echo "FIXTURE_SHA256 $FIXTURE_SHA $FIX"
python3 -B "$ROOT/tools/manifest_sorgente.py" "$COPY" > "$OUT/tree.hash"
TREE_HASH="$(tail -n 1 "$OUT/tree.hash" | tr -d '[:space:]')"
cd "$COPY" || exit 2
# the environment of the run (v0.4.43.2): a key is written ONLY if the tool answered; a missing key stays missing (the collector records it as null WITH a reason)
{
  echo "# ambiente della corsa $RUN_ID (scritto da tools/baseline_g00.sh)"
  echo "sistema_operativo=$(uname -sr 2>/dev/null)"; echo "architettura=$(uname -m 2>/dev/null)"
  v="$(dotnet --version 2>/dev/null | head -n 1)"; [ -n "$v" ] && echo "dotnet=$v"
  v="$(python3 -B --version 2>&1 | head -n 1)"; [ -n "$v" ] && echo "python=$v"
  v="$(node --version 2>/dev/null | head -n 1)"; [ -n "$v" ] && echo "node=$v"
  v="$(python3 -B -c 'import importlib.metadata as m;print(m.version("amqtt"))' 2>/dev/null)"; [ -n "$v" ] && echo "amqtt=$v"
  v="$(python3 -B -c 'import importlib.metadata as m;print(m.version("paho-mqtt"))' 2>/dev/null)"; [ -n "$v" ] && echo "paho-mqtt=$v"
  v="$(${CHROME_BIN:-google-chrome} --version 2>/dev/null | head -n 1)"; [ -n "$v" ] && echo "chrome=$v"
  v="$(python3 -B "$ROOT/tools/evidenze_portabili.py" --host-hash 2>/dev/null | head -n 1)"; [ -n "$v" ] && echo "host_hash=$v"   # H-3: sha256 of hostname + machine-id: the collector compares it with its own (EVD-001, REG-020: another machine)
} > "$OUT/ambiente.txt" 2>/dev/null || true
step "$N_PIATTAFORMA" bash -c 'uname -srm; dotnet --info | grep -E "^ *(RID|OS Name|OS Version)"; echo "FIXTURE_SHA256 $0  $1 (parte dell hash sorgente)"' "$FIXTURE_SHA" "$FIX"
step "$N_BUILD_DEBUG" dotnet build SwissFm.sln -c Debug -warnaserror
step "$N_BUILD_RELEASE" dotnet build SwissFm.sln -c Release -warnaserror
step "$N_CONTRACT" bash -c "dotnet run -c Release --no-build --project tests/SwissFm.ContractChecks | tee '$OUT/contract.txt'; exit \${PIPESTATUS[0]}"
step "$N_SKIP" python3 -B tools/inventario_skip.py "$OUT/contract.txt" "$OUT/skip_inventario.txt" --solo-problemi
for t in $PURE_SUITES; do step "Puro $t" python3 -B tools/$t.py; done
for f in $SQL_SUITES; do step "SQL $f" python3 -B tools/$f.py; done
# v0.4.43.3 (QUA-004): the suites that run Geo in a private network namespace (`unshare -n`) need root. PRIV is empty when we are root already, `sudo -n -E env PATH=...` when passwordless sudo works (the
# environment and PATH are kept: dotnet and python3 are found), and EMPTY (with a visible line in the log) otherwise: the suite then exits 2 = NOT_RUN by itself, never a PASS. Files written as root are handed back to the user.
PRIV=""
if [ "$(id -u)" -ne 0 ]; then
  if sudo -n true >/dev/null 2>&1; then PRIV="sudo -n -E env PATH=$PATH"; echo "PREREQUISITO privilegi: sudo senza password disponibile: i passi con spazio di rete privato girano con '$PRIV'" | tee -a "$OUT/log.txt"
  else echo "PREREQUISITO privilegi: ne' root ne' sudo senza password: i passi con spazio di rete privato (Geo + archivio ripristinato, SEC Geo) escono NOT_RUN (esterno: serve root o sudo -n)" | tee -a "$OUT/log.txt"; fi
else echo "PREREQUISITO privilegi: eseguito come root: i passi con spazio di rete privato girano senza sudo" | tee -a "$OUT/log.txt"; fi
restituisci() { [ -n "$PRIV" ] && [ -e "$1" ] && $PRIV chown -R "$(id -u):$(id -g)" "$1" 2>/dev/null || true; }
for t in $PYTHON_SUITES; do
  case "$t" in
    test_cybersecurity_v04432) step "Python $t" $PRIV python3 -B tools/$t.py "$COPY" "$OUT/w_$t"; restituisci "$OUT/w_$t";;
    *) step "Python $t" python3 -B tools/$t.py "$COPY" "$OUT/w_$t";;
  esac
  rm -rf "$OUT/w_$t"
done
step "$N_GEO" $PRIV python3 -B tools/test_geo_ripristino_v0443.py "$COPY" "$OUT/w_geo"; restituisci "$OUT/w_geo"; rm -rf "$OUT/w_geo"
if [ -n "${SWISSFM_PUPPETEER:-}" ]; then
  # browser_visiva_v04432 is run as it is: NEVER with --aggiorna (that option rewrites the reference images of tests/riferimenti_visivi/ and is for the owner only)
  for t in $BROWSER_SCRIPTS; do
    mkdir -p "$OUT/shots_$t"; step "Browser $t" env SWISSFM_SHOTS="$OUT/shots_$t" SWISSFM_WORK="$OUT/bw_$t" node tools/$t.mjs; rm -rf "$OUT/bw_$t"
  done
else echo "NOT_RUN browser: SWISSFM_PUPPETEER non impostata" | tee -a "$OUT/log.txt"; echo '{"passo":"Browser (tutti)","esito":"NOT_RUN","secondi":0,"ultime_righe":["SWISSFM_PUPPETEER non impostata"]}' >> "$EV"; fi
step "$N_SMOKE" bash tools/smoke_collector_linux.sh "$COPY" "$OUT/smoke"; rm -rf "$OUT/smoke"
# tools/test_api_security_v0443.py has NO step of its own any more (v0.4.43.2): tools/test_cybersecurity_v04432.py RUNS it for real in a private network namespace (`--rete-privata`, the real port of Geo is never touched)
# and prints its lines as «  PASS|FAIL SEC-nnn [Geo] ...» preceded by «(suite di Geo: uscita N in S s ...)»: tools/derivazione_log.py (suite_geo, stato_id) attributes them inside that step's log section.
# REG431-020 (the 0.4.43.1 scenario «verification after every correction»): the complete baseline, every step above, with no FAIL (the NOT_RUN steps stay NOT_RUN in their own checks). It is NOT REG-020 of 0.4.43.2 («verification from a second machine»).
step "$N_REG431" bash -c "if [ $FAILED -eq 0 ]; then echo 'REG431-020 PASS (baseline completa: nessun passo fallito prima di questo; i passi NOT_RUN restano NOT_RUN nei loro controlli)'; else echo 'REG431-020 FAIL ($FAILED passi falliti prima di questo)'; exit 1; fi"
python3 -B -c "import json,sys;print(json.dumps([json.loads(l) for l in open(sys.argv[1])],ensure_ascii=False,indent=1))" "$EV" > "$OUT/evidenze.json"; rm -f "$EV" "$OUT/step.tmp"
chiudi_dotnet
echo "PASSI FALLITI: $FAILED" | tee -a "$OUT/log.txt"
exit $((FAILED>0))
