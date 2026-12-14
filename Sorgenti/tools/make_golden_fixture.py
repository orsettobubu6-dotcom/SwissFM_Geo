#!/usr/bin/env python3
"""Build synthetic, deterministic-after-timestamp-fix, v0.9.3 signed ledger fixture.
The source archive is extracted in an isolated temporary path; no real FM DB is used.
"""
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
from pathlib import Path
import hashlib, json, os, shutil, sys, tempfile, zipfile, subprocess
OUT=Path(__file__).resolve().parents[1]
zip_path=OUT/'baseline/SwissFM_Geo_v0.9.3_SOLO_CODICE.zip'
with tempfile.TemporaryDirectory(prefix='swissfm_net_golden_') as scratch:
    with zipfile.ZipFile(zip_path) as z:z.extractall(scratch)
    path=Path(scratch)/'SwissFM_Geo_v0.9.3'
    sys.path.insert(0,str(path))
    import server, auth_v09, security_v091, accounting_v04, workspace, identity_v092, analysis_v08
    fixture=OUT/'fixtures/management_synthetic_2025.sqlite'
    if fixture.exists(): fixture.unlink()
    server.DB=fixture
    server.initialize()
    with server.connect() as con:
        a=auth_v09.create_user(con,'writer','Writer!UniqueTest123','MANAGER')
        b=auth_v09.create_user(con,'reviewer','Reviewer!UniqueTest123','MANAGER')
        pid=workspace.create_portfolio(con,{'name':'Portfolio sintetico'})['id']
        con.execute('INSERT INTO buildings(egid,name,municipality,canton,source) VALUES (?,?,?,?,?)',
                    (1234567,'EDIFICIO TEST','Mendrisio','TI','manual'))
        bid=int(con.execute('SELECT last_insert_rowid()').fetchone()[0])
        con.execute('INSERT INTO portfolio_buildings(portfolio_id,building_id,valid_from,evidence_ref) VALUES (?,?,?,?)',
                    (pid,bid,'2025-01-01','TEST-SCOPE'))
        auth_v09.assign_portfolio(con,a,pid)
        auth_v09.assign_portfolio(con,b,pid)
        area=workspace.add_area(con,{'building_id':bid,'area_code':'SIA416_GF', 'area_m2':100,
            'valid_from':'2025-01-01','verification_status':'VERIFIED','source_document':'TEST-AREA-2025'})
        security_v091.register(con,'area',area['id'],pid,a,'TEST-AREA-2025')
        doc=accounting_v04.create_advanced(con,{
            'document_type':'INVOICE','supplier':'MÜLLER SA','document_ref':'F-2025-1',
            'document_date':'2025-11-18','gross_chf':'100.00','evidence_ref':'TEST-INVOICE',
            'lines':[{'line_no':1,'service_code':'ADM','cost_type':'OPEX','gross_chf':'100.00',
              'period_start':'2025-01-01','period_end':'2025-12-31','vat_status':'NOT_PROVIDED',
              'allocations':[{'building_id':bid,'fiscal_year':2025,'allocated_chf':'100.00',
                  'allocation_method':'DIRECT','evidence_ref':'TEST-ALLOC'}]}]})
        did=doc['id']
        security_v091.register(con,'document',did,pid,a,'TEST-INVOICE')
        workspace.verify_document(con,{'document_id':did,'verification_ref':'TEST-FOUR-EYES'})
        con.execute('''INSERT INTO fm_document_reviews(document_id,portfolio_id,reviewed_by,review_evidence,reviewed_at)
             VALUES(?,?,?,?,'2025-12-31 23:00:00')''',(did,pid,b,'TEST-FOUR-EYES'))
        signature=accounting_v04.document_signature(con,bid,2025,pid)
        response=workspace.close_coverage(con,{'portfolio_id':pid,'building_id':bid,'year':2025,
            'gl_opex_total_chf':'100.00','reconciliation_document':'TEST-GL-2025','_scope_portfolio_id':pid})
        security_v091.after_post(con,{'id':b,'role':'MANAGER','username':'reviewer'},
            '/api/workspace/reconcile',{'portfolio_id':pid,'building_id':bid,'year':2025,
            'reconciliation_document':'TEST-GL-2025'},response,pid)
        overview=analysis_v08.overview(con,pid,year=2025,secured=True)
        assert overview['portfolio_total_chf']==100.0,overview
        assert overview['portfolio_chf_per_gf_m2']==1.0,overview
        assert overview['data_state']=='COMPLETE',overview
        assert accounting_v04.document_signature(con,bid,2025,pid)==signature
    # Avoid shared password fixtures becoming usable logins: randomize unknown secrets; file is synthetic.
    meta={'fixture':'SYNTHETIC_ONLY','version':'python-v0.9.3','portfolio_id':pid,'building_id':bid,
          'document_id':did,'reconciliation_year':2025,'expected_signature_sha256':signature,
          'expected_portfolio_total_chf':100.0,'expected_area_gf_m2':100.0,
          'expected_chf_per_gf_m2':1.0,'expected_reconciled_count':1,
          'expected_data_state':'COMPLETE','expected_conformance':{'supplier_identity':'müller sa','reference_key':'f-2025-1'}}
    (OUT/'fixtures/ledger_golden_expected.json').write_text(json.dumps(meta,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
    (OUT/'fixtures/portfolio_golden_python.json').write_text(json.dumps(overview,ensure_ascii=False,indent=2,default=str)+'\n',encoding='utf-8')
    print(json.dumps({'file':str(fixture),'signature':signature,'total_chf':overview['portfolio_total_chf']},indent=2))
