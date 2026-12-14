#!/usr/bin/env python3
"""Create fixtures/management_synthetic_2025.sqlite when it is missing.

The fixture is a small SYNTHETIC database generated from the Python baseline bundled in baseline/. It is not shipped
(.gitignore excludes *.sqlite) and it is deterministic: regenerating it reproduces the committed golden JSON files.
The three SQL tests and the .NET contract checks need it. Usage:  python tools/ensure_fixture.py
"""
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
from pathlib import Path
import importlib.util, subprocess, sys

ROOT = Path(__file__).resolve().parents[1]
FIXTURE = ROOT / 'fixtures' / 'management_synthetic_2025.sqlite'


def main() -> int:
    if FIXTURE.exists():
        print(f'Fixture presente: {FIXTURE}')
        return 0
    if importlib.util.find_spec('pyproj') is None:
        print('Manca il pacchetto Python "pyproj", richiesto dal baseline per generare il fixture sintetico.\n'
              'Eseguire:  python -m pip install -r tools/requirements-fixture.txt\n'
              'e ripetere il comando.', file=sys.stderr)
        return 2
    golden = [ROOT / 'fixtures' / n for n in ('ledger_golden_expected.json', 'portfolio_golden_python.json')]
    before = [p.read_bytes() if p.exists() else None for p in golden]
    done = subprocess.run([sys.executable, str(ROOT / 'tools' / 'make_golden_fixture.py')], capture_output=True, text=True)
    if done.returncode != 0 or not FIXTURE.exists():
        print('Generazione del fixture non riuscita:\n' + (done.stderr or done.stdout)[-2000:], file=sys.stderr)
        return 1
    # Compare text, not bytes: on Windows the generator writes CRLF line endings.
    same = lambda x, y: x.replace(b'\r\n', b'\n') == y.replace(b'\r\n', b'\n')
    changed = [p.name for p, old in zip(golden, before) if old is not None and not same(p.read_bytes(), old)]
    if changed:
        print('ATTENZIONE: il fixture rigenerato non riproduce i file golden: ' + ', '.join(changed), file=sys.stderr)
        return 3
    print(f'Fixture sintetico generato: {FIXTURE}')
    return 0


if __name__ == '__main__':
    sys.exit(main())
