#!/usr/bin/env python3
"""Read-only preflight: captures source counts/quality before C# cutover.
No user records are printed, no original files are altered.
"""
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import hashlib,json,sqlite3,argparse,pathlib
ap=argparse.ArgumentParser()
ap.add_argument('--sqlite',type=pathlib.Path,required=True)
ap.add_argument('--gpkg',type=pathlib.Path,required=True)
ap.add_argument('--output',type=pathlib.Path,required=True)
a=ap.parse_args()
result={}
for name,path in [('management',a.sqlite),('geopackage',a.gpkg)]:
 if not path.is_file():raise FileNotFoundError(path)
 with path.open('rb') as stream:
  h=hashlib.file_digest(stream,'sha256').hexdigest()
 con=sqlite3.connect(path.resolve().as_uri()+'?mode=ro',uri=True)
 con.execute('PRAGMA query_only=ON')
 result[name]={'sha256':h,'integrity':con.execute('PRAGMA quick_check').fetchone()[0]}
 if name=='geopackage':
  result[name]['buildings']=con.execute('SELECT COUNT(*) FROM edificio').fetchone()[0]
  result[name]['egid_duplicates']=con.execute('SELECT COUNT(*) FROM (SELECT egid FROM edificio GROUP BY egid HAVING COUNT(*)>1)').fetchone()[0]
 else:
  for table in ('fm_users','portfolios','fm_documents','fm_resource_scopes','fm_cost_allocations','fm_ledger_coverage','fm_invoice_identity_conflicts'):
   try:result[name][table]=con.execute('SELECT COUNT(*) FROM '+table).fetchone()[0]
   except sqlite3.OperationalError:result[name][table]='UNAVAILABLE'
  result[name]['scope_missing_documents']=con.execute("""SELECT count(*) FROM fm_documents d WHERE NOT EXISTS (SELECT 1 FROM fm_resource_scopes s WHERE s.resource_type='document' AND s.resource_id=d.id)""").fetchone()[0]
 con.close()
a.output.parent.mkdir(parents=True,exist_ok=True)
a.output.write_text(json.dumps(result,indent=2)+'\n',encoding='utf8')
print('Written',a.output)
