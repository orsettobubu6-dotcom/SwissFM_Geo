#!/usr/bin/env python3
"""Offline LoC-B demonstrator, independent Python implementation. No DB or device writes."""
import argparse
import json
import sys
sys.dont_write_bytecode = True
from datetime import datetime, timedelta
from decimal import Decimal, localcontext
from pathlib import Path

UNITS = {'Wh','kWh','MWh','J','MJ','GJ'}
MAX = Decimal(10)**18

def amount(v):
    if isinstance(v, bool) or not isinstance(v, (str, int, Decimal)):
        raise ValueError('energia decimale attesa')
    n = Decimal(v)
    if not n.is_finite() or not 0 <= n <= MAX or n % Decimal('0.001'):
        raise ValueError('energia fuori dominio o oltre tre decimali')
    return n

def label(v):
    if not isinstance(v,str) or not v or v.strip()!=v:
        raise ValueError('identificativo/evidenza non valido')
    return v

def utc(v):
    t = datetime.fromisoformat(v.replace('Z','+00:00'))
    if t.utcoffset()!=timedelta(0):
        raise ValueError('periodo UTC obbligatorio')
    return t

def calculate(p):
    with localcontext() as ctx:
        ctx.prec=50
        ref=amount(p['riferimento'])
        if not ref or p['unita'] not in UNITS or utc(p['a_utc'])<=utc(p['da_utc']):
            raise ValueError('riferimento, unità o periodo non valido')
        if not 0<len(p['rami'])<=100000 or len(p['gruppi'])>len(p['rami']):
            raise ValueError('dimensione piano non valida')
        branches={}
        for r in p['rami']:
            k=label(r['id']); use=label(r['uso']); label(r['evidenza']); e=amount(r['energia'])
            if k in branches or r['origine'] not in ('misurato','stimato'):
                raise ValueError('ramo duplicato o origine non valida')
            branches[k]=(use,e,r['origine'])
        if sum(v[1] for v in branches.values())!=ref:
            raise ValueError('pesi non riconciliati: dichiarare il residuo')
        seen=set(); ids=set(); rows=[]; phys=total=lf=lt=Decimal(0)
        for g in sorted(p['gruppi'],key=lambda g:g['id']):
            k=label(g['id']); label(g['evidenza']); kind=g['tipo']; members=g['rami']
            if k in ids or kind not in ('fisico','virtuale') or not isinstance(members,list) or not members:
                raise ValueError('gruppo non valido')
            ids.add(k); uses={}
            for m in members:
                if m in seen or m not in branches: raise ValueError('ramo sconosciuto o sovrapposto')
                seen.add(m); u,e,_=branches[m];uses[u]=uses.get(u,Decimal(0))+e
            e=sum(uses.values()); top=max(uses.values())
            c=Decimal(0) if not e or 2*top<=e else Decimal(1) if top==e else Decimal('0.25') if 4*top<=3*e else Decimal('0.5')
            total+=e;lt+=e*c
            if kind=='fisico': phys+=e;lf+=e*c
            rows.append({'id':k,'tipo':kind,'energia':e,'quota_dominante':top/e if e else Decimal(0),'coefficiente_b':c})
        return {'metodo':'SwissFM LoC-B partizione v1 DEV (Python)','unita':p['unita'],'da_utc':p['da_utc'],'a_utc':p['a_utc'],
                'riferimento':ref,'energia_stimata':sum(v[1] for v in branches.values() if v[2]=='stimato'),
                'quota_fisica':phys/ref,'quota_con_virtuali':total/ref,'loc_fisico':lf/ref,'loc_con_virtuali':lt/ref,
                'gruppi':rows,'rami_non_coperti':sorted(set(branches)-seen),
                'limite':'Piano dichiarato, non verifica delle misure, della topologia reale o della conformità.'}

def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('piano',type=Path);a=p.parse_args()
    try:
        if a.piano.stat().st_size>32*1024*1024: raise ValueError('piano oltre 32 MiB')
        data=json.loads(a.piano.read_text(encoding='utf-8'),parse_float=Decimal)
        print(json.dumps(calculate(data),default=str,ensure_ascii=False,indent=2,allow_nan=False));return 0
    except (OSError,ValueError,ArithmeticError,TypeError,KeyError,AttributeError) as e:
        print(f'Piano rifiutato: {e}',file=sys.stderr);return 2
if __name__=='__main__':sys.exit(main())
