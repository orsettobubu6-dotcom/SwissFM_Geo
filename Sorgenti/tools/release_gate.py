#!/usr/bin/env python3
"""Fail-closed production gate. Checks explicit evidence supplied after real Windows build."""
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import argparse,json,pathlib,sys
required=("dotnet_compiled","csharp_contracts_passed","ledger_sha256_parity",
  "maplibre_webgl_real","federal_live_verified","migration_backup_restore",
  "windows_installer_tested","independent_security_review","privacy_review","signed_release_manifest")
p=argparse.ArgumentParser()
p.add_argument('evidence',type=pathlib.Path)
a=p.parse_args()
if not a.evidence.is_file():print('BLOCKED: evidence missing');sys.exit(2)
obj=json.loads(a.evidence.read_text())
blocked=[x for x in required if obj.get(x) is not True]
for key in required:print(('PASS ' if key not in blocked else 'BLOCKED ')+key)
if blocked:sys.exit(2)
print('ALL GATES RECORDED: verify sign-off independently')
