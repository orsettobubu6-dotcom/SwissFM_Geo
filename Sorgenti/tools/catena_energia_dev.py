#!/usr/bin/env python3
"""DEV chain: radial topology -> LoC -> balance bounds -> placement -> static SVG.
Read-only planner; not live metering, not billing or a normative compliance check.
"""
import argparse
import json
import sys
sys.dont_write_bytecode = True
from decimal import Decimal, localcontext
from pathlib import Path
from xml.sax.saxutils import escape

sys.path.insert(0, str(Path(__file__).resolve().parent))
from copertura_energetica_dev import calculate, amount, label, utc, UNITS

MAX_NODES = 2000
MAX_CANDIDATES = 100
MAX_STEPS = 20


def unique_map(items, limit):
    if not isinstance(items, list) or not 0 < len(items) <= limit:
        raise ValueError('dimensione elenco non valida')
    result = {}
    for row in items:
        key = label(row['id'])
        if len(key) > 128 or key in result or any(ord(c)<32 or 0xD800<=ord(c)<=0xDFFF or ord(c) in (0xFFFE,0xFFFF) for c in key):
            raise ValueError('ID troppo lungo o duplicato')
        result[key] = row
    return result


def topology(nodes):
    by = unique_map(nodes, MAX_NODES)
    children = {k: [] for k in by}
    roots = []
    for k, row in by.items():
        parent = row['parent']
        if parent is None:
            roots.append(k)
        elif parent not in by or parent == k:
            raise ValueError('padre inesistente o autoreferenziale')
        else:
            children[parent].append(k)
    if len(roots) != 1:
        raise ValueError('richiesta una sola radice')
    order = []
    pending = roots[:]
    while pending:
        key = pending.pop()
        order.append(key)
        pending.extend(sorted(children[key], reverse=True))
    if len(order) != len(by):
        raise ValueError('ciclo o componente scollegata')
    leaves = {}
    for key in reversed(order):
        leaves[key] = tuple(sorted(x for ch in children[key] for x in leaves[ch])) if children[key] else (key,)
    return roots[0], children, leaves, order


def groups(meters, leaves):
    result = []
    for key, m in (unique_map(meters, MAX_NODES).items() if meters else []):
        if m['node'] not in leaves:
            raise ValueError('nodo misuratore sconosciuto')
        result.append({'id': key, 'tipo': 'fisico', 'rami': list(leaves[m['node']]), 'evidenza': label(m['evidenza'])})
    return result


def balance(p, leaves, root):
    # Explicit bounds, not standard/expanded uncertainty. No independence assumed.
    b = p.get('bilancio')
    if b is None:
        return None
    all_m = unique_map([b['principale'], *b['figli']], MAX_NODES)
    main = b['principale']
    if main['node'] != root or not b['figli']:
        raise ValueError('bilancio limitato alla radice con almeno un figlio')
    seen = set()
    complete = True
    for m in all_m.values():
        if m['node'] not in leaves or m['unita'] != p['unita'] or utc(m['da_utc']) != utc(p['da_utc']) or utc(m['a_utc']) != utc(p['a_utc']):
            raise ValueError('bilancio con nodo, unità o periodo incompatibile')
        label(m['evidenza'])
        if type(m['completo']) is not bool:
            raise ValueError('stato completezza non valido')
        if not m['completo']:
            complete = False
        else:
            amount(m['energia'])
            if m.get('limite_errore') is not None:
                amount(m['limite_errore'])
        if m is not main:
            footprint = set(leaves[m['node']])
            if seen & footprint or m['node'] == root:
                raise ValueError('figli sovrapposti o coincidenti con radice')
            seen |= footprint
    result = {'fonti': sorted(all_m), 'rami_non_attribuiti': sorted(set(leaves[root])-seen), 'residuo': None, 'intervallo': None,
              'limite': 'Residuo non attribuito; limiti assoluti dichiarati, non incertezza standard. Non fatturabile.'}
    if not complete:
        return {**result, 'stato': 'INCOMPLETO'}
    r = amount(main['energia']) - sum(amount(m['energia']) for m in b['figli'])
    result['residuo'] = r
    if any(m.get('limite_errore') is None for m in all_m.values()):
        return {**result, 'stato': 'LIMITI_IGNOTI'}
    bound = sum(amount(m['limite_errore']) for m in all_m.values())
    result['intervallo'] = [r-bound, r+bound]
    return {**result, 'stato': 'NEGATIVO_OLTRE_LIMITE' if r+bound < 0 else 'SEGNO_INCERTO' if r-bound <= 0 <= r+bound else 'POSITIVO'}


def chain(p):
    with localcontext() as ctx:
        ctx.prec = 50
        if p.get('modello') != 'radiale_consumo_v1' or p.get('flussi_bidirezionali') is not False or p.get('accumulo') is not False or p.get('generazione') is not False:
            raise ValueError('solo consumo radiale senza generazione, accumulo o flussi inversi')
        root, children, leaves, order = topology(p['nodi'])
        branches = unique_map(p['rami'], MAX_NODES)
        if set(branches) != set(leaves[root]):
            raise ValueError('rami energetici devono coincidere con foglie topologiche')
        base = {k:p[k] for k in ('unita','da_utc','a_utc','riferimento','rami')}
        current = groups(p['misuratori'], leaves)
        loc = calculate({**base, 'gruppi':current})
        bilan = balance(p, leaves, root)
        candidates = unique_map(p['candidati'], MAX_CANDIDATES) if p['candidati'] else {}
        budget = p['budget_rappen']
        if type(budget) is not int or not 0 <= budget <= 10**12:
            raise ValueError('budget in rappen non valido')
        for key, c in candidates.items():
            if key in {g['id'] for g in current} or c['node'] not in leaves or type(c['costo_rappen']) is not int or not 0 < c['costo_rappen'] <= 10**12:
                raise ValueError('candidato non valido')
            label(c['evidenza'])
        initial = loc
        chosen = []
        spent = 0
        # Only add disjoint groups; no assumption that an existing upstream meter can
        # be turned into a validated residual. Recompute objective after every step.
        for _ in range(MAX_STEPS):
            covered = {x for g in current for x in g['rami']}
            best = None
            for key, c in sorted(candidates.items()):
                if c['costo_rappen'] > budget-spent or covered.intersection(leaves[c['node']]):
                    continue
                group = groups([c], leaves)[0]
                proposal = calculate({**base, 'gruppi':[*current, group]})
                gain = proposal['loc_fisico']-loc['loc_fisico']
                if gain <= 0:
                    continue
                score = (gain/c['costo_rappen'], gain)
                if best is None or score > best[0]:
                    best = (score, key, group, proposal, gain)
            if best is None:
                break
            _, key, group, loc, gain = best
            c = candidates.pop(key)
            spent += c['costo_rappen']
            current.append(group)
            chosen.append({'id':key,'node':c['node'],'costo_rappen':c['costo_rappen'],'incremento_loc':gain,'loc_dopo':loc['loc_fisico']})
        return {'versione':'catena radiale v1 DEV','radice':root,'ordine':order,'figli':children,
                'loc_iniziale':initial,'bilancio':bilan,'piano':chosen,'costo_rappen':spent,'loc_previsto':loc,
                'limite':'Piano dichiarato e scenario ipotetico. Greedy, solo gruppi disgiunti, non ottimo globale; nessun comando o certificazione.'}


def svg(report):
    # Small accessible read-only overview; reject oversized diagrams instead of silently truncating.
    order = report['ordine']
    if len(order) > 80:
        raise ValueError('sinottico DEV limitato a 80 nodi')
    children = report['figli']
    depth = {report['radice']:0}
    for k in order:
        for ch in children[k]:
            depth[ch] = depth[k]+1
    w = max(600, 90+max(depth.values())*28+240)
    h = 65+len(order)*28
    pos = {k:(25+depth[k]*28,45+i*28) for i,k in enumerate(order)}
    lines = [f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {w} {h}" role="img" aria-label="Topologia dichiarata, scenario DEV">', '<title>Topologia energetica radiale (non misure live)</title>', '<rect width="100%" height="100%" fill="#fff"/>']
    for k in order:
        x,y=pos[k]
        for ch in children[k]:
            xx,yy=pos[ch]
            lines.append(f'<path d="M{x} {y+3} V{yy} H{xx}" fill="none" stroke="#64748b"/>')
    proposed={c['node'] for c in report['piano']}
    for k in order:
        x,y=pos[k]
        name=escape(k[:80])
        lines.append(f'<circle cx="{x}" cy="{y}" r="4" fill="#334155"/><text x="{x+10}" y="{y+4}" font-family="sans-serif" font-size="12" fill="#172033">{name}{" [proposto]" if k in proposed else ""}</text>')
    return '\n'.join(lines+['</svg>'])+'\n'


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('piano',type=Path)
    parser.add_argument('--svg',action='store_true',help='emit SVG instead of JSON')
    a=parser.parse_args()
    try:
        if a.piano.stat().st_size>4*1024*1024:
            raise ValueError('piano oltre 4 MiB')
        p=json.loads(a.piano.read_text(encoding='utf-8'),parse_float=Decimal)
        r=chain(p)
        print(svg(r) if a.svg else json.dumps(r,default=str,ensure_ascii=False,indent=2,allow_nan=False))
        return 0
    except (OSError,ValueError,ArithmeticError,TypeError,KeyError,AttributeError) as e:
        print(f'Piano rifiutato: {e}',file=sys.stderr)
        return 2

if __name__=='__main__':
    sys.exit(main())
