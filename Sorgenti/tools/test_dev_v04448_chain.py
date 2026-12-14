import copy
import json
import pathlib
import subprocess
import sys
sys.dont_write_bytecode = True
import unittest
import xml.etree.ElementTree as ET
from decimal import Decimal
sys.path.insert(0,str(pathlib.Path(__file__).resolve().parent))
from catena_energia_dev import chain, svg, topology
ROOT=pathlib.Path(__file__).resolve().parents[1]
FIX=ROOT/'fixtures/catena_dev/centro_commerciale.json'

class ChainTests(unittest.TestCase):
    def setUp(self): self.p=json.loads(FIX.read_text())
    def test_chain(self):
        r=chain(self.p); self.assertEqual(r['loc_iniziale']['loc_fisico'],Decimal('.25'));self.assertEqual(r['loc_previsto']['loc_fisico'],Decimal('.55'));self.assertEqual(r['costo_rappen'],45000);self.assertEqual(r['piano'][0]['id'],'M2')
    def test_balance(self): self.assertEqual(chain(self.p)['bilancio']['intervallo'],[485,515])
    def test_budget_zero(self): self.p['budget_rappen']=0; self.assertEqual(chain(self.p)['piano'],[])
    def test_budget_both(self): self.p['budget_rappen']=80000; self.assertEqual(chain(self.p)['loc_previsto']['loc_fisico'],Decimal('.75'))
    def test_budget_boolean(self): self.p['budget_rappen']=True; self.assertRaises(ValueError,chain,self.p)
    def test_cycle(self): self.p['nodi'][1]['parent']='a'; self.assertRaises(ValueError,chain,self.p)
    def test_duplicate(self): self.p['nodi'].append(self.p['nodi'][0]); self.assertRaises(ValueError,chain,self.p)
    def test_missing_parent(self): self.p['nodi'][1]['parent']='absent'; self.assertRaises(ValueError,chain,self.p)
    def test_two_roots(self): self.p['nodi'][1]['parent']=None; self.assertRaises(ValueError,chain,self.p)
    def test_wrong_leaf(self): self.p['rami'][0]['id']='missing'; self.assertRaises(ValueError,chain,self.p)
    def test_overlap_meter(self): self.p['misuratori'].append({'id':'x','node':'a','evidenza':'DEMO'}); self.assertRaises(ValueError,chain,self.p)
    def test_overlap_candidate(self): self.p['candidati'][0]['node']='a'; self.assertEqual(chain(self.p)['piano'][0]['id'],'M3')
    def test_generation_rejected(self): self.p['generazione']=True; self.assertRaises(ValueError,chain,self.p)
    def test_reverse_rejected(self): self.p['flussi_bidirezionali']=True; self.assertRaises(ValueError,chain,self.p)
    def test_storage_rejected(self): self.p['accumulo']=True; self.assertRaises(ValueError,chain,self.p)
    def test_incomplete(self): self.p['bilancio']['figli'][0]['completo']=False; self.assertIsNone(chain(self.p)['bilancio']['residuo'])
    def test_unknown_error(self): self.p['bilancio']['figli'][0]['limite_errore']=None; self.assertIsNone(chain(self.p)['bilancio']['intervallo'])
    def test_negative(self): self.p['bilancio']['figli'][0]['energia']=1100; self.assertEqual(chain(self.p)['bilancio']['stato'],'NEGATIVO_OLTRE_LIMITE')
    def test_sign_unknown(self): self.p['bilancio']['figli'][0]['energia']=1001; self.assertEqual(chain(self.p)['bilancio']['stato'],'SEGNO_INCERTO')
    def test_wrong_unit(self): self.p['bilancio']['figli'][0]['unita']='Wh'; self.assertRaises(ValueError,chain,self.p)
    def test_wrong_period(self): self.p['bilancio']['figli'][0]['a_utc']='2026-12-03T00:00:00Z'; self.assertRaises(ValueError,chain,self.p)
    def test_balance_overlap(self): m=copy.deepcopy(self.p['bilancio']['figli'][0]);m.update(id='other',node='a');self.p['bilancio']['figli'].append(m);self.assertRaises(ValueError,chain,self.p)
    def test_negative_cost(self): self.p['candidati'][0]['costo_rappen']=-1; self.assertRaises(ValueError,chain,self.p)
    def test_deterministic(self): self.assertEqual(chain(self.p),chain(copy.deepcopy(self.p)))
    def test_svg(self): r=chain(self.p); s=svg(r); self.assertEqual(ET.fromstring(s).tag,'{http://www.w3.org/2000/svg}svg'); self.assertIn('[proposto]',s)
    def test_svg_injection(self): self.p['nodi'][0]['id']='<script>'; [n.update(parent='<script>') for n in self.p['nodi'] if n['parent']=='POD']; self.p['bilancio']=None; s=svg(chain(self.p));self.assertNotIn('<script>',s);self.assertIn('&lt;script&gt;',s); ET.fromstring(s)
    def test_invalid_xml_id(self): self.p['nodi'][0]['id']='\x00'; self.assertRaises(ValueError,chain,self.p)
    def test_svg_limit(self): self.assertRaises(ValueError,svg,{'ordine':list(range(81))})
    def test_deep_tree(self): self.assertEqual(topology([{'id':str(i),'parent':str(i-1) if i else None} for i in range(1500)])[2]['0'],('1499',))
    def test_templates(self):
        for name in ('piscina','campus'):
            with self.subTest(name=name):
                r=chain(json.loads((FIX.parent/(name+'.json')).read_text())); self.assertGreater(r['loc_previsto']['loc_fisico'],r['loc_iniziale']['loc_fisico']);ET.fromstring(svg(r))
    def test_cli(self): p=subprocess.run([sys.executable,'-B','-I',str(ROOT/'tools/catena_energia_dev.py'),str(FIX)],capture_output=True,text=True);self.assertEqual(p.returncode,0,p.stderr);self.assertEqual(json.loads(p.stdout)['costo_rappen'],45000)

if __name__=='__main__': unittest.main()
