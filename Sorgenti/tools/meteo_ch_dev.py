#!/usr/bin/env python3
"""SwissFM DEV: bounded hourly SwissMetNet snapshots, explicit revision selection and climate/counter chain."""
import argparse
import csv
import datetime as dt
import hashlib
import io
import json
import math
import pathlib
import re
import sqlite3
import sys
import urllib.request
from contextlib import closing
from decimal import Decimal, InvalidOperation
from urllib.parse import urlsplit

sys.dont_write_bytecode = True
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
from bilancio_contatore_dev import balance, utc

COLLECTION = 'ch.meteoschweiz.ogd-smn'
HOST = 'data.geo.admin.ch'
STAC = f'https://{HOST}/api/stac/v1/collections/{COLLECTION}/items/'
SOURCE = 'Source: MeteoSwiss'
APP_ID = 0x53464d57
MAX_BYTES = 24 * 1024 * 1024
MAX_ROWS = 100_000
# Bounds are input sanity checks, NOT certified instrument limits.
PARAMETERS = {'tre200h0': ('degC', -100, 80), 'ure200h0': ('%', 0, 100),
              'gre000h0': ('W/m2', 0, 2000), 'rre150h0': ('mm', 0, 1000),
              'prestah0': ('hPa', 100, 1200)}
SCHEMA = '''CREATE TABLE snapshots(id TEXT PRIMARY KEY, sha256 TEXT NOT NULL, station TEXT NOT NULL,
 mode TEXT NOT NULL CHECK(mode IN ('LOCAL_UNVERIFIED','SYNTHETIC','HTTPS_FETCHED')),
 origin TEXT NOT NULL, raw BLOB NOT NULL, imported_utc TEXT NOT NULL);
CREATE TABLE observations(snapshot TEXT NOT NULL REFERENCES snapshots(id), end_utc TEXT NOT NULL,
 parameter TEXT NOT NULL, value TEXT, PRIMARY KEY(snapshot,end_utc,parameter));
CREATE TRIGGER snapshots_no_update BEFORE UPDATE ON snapshots BEGIN SELECT RAISE(ABORT,'immutable snapshot'); END;
CREATE TRIGGER snapshots_no_delete BEFORE DELETE ON snapshots BEGIN SELECT RAISE(ABORT,'immutable snapshot'); END;
CREATE TRIGGER observations_no_update BEFORE UPDATE ON observations BEGIN SELECT RAISE(ABORT,'immutable observation'); END;
CREATE TRIGGER observations_no_delete BEFORE DELETE ON observations BEGIN SELECT RAISE(ABORT,'immutable observation'); END;'''


def station_code(s):
    if not isinstance(s, str) or not re.fullmatch('[A-Za-z0-9]{3}', s):
        raise ValueError('codice stazione (3 caratteri ASCII) richiesto')
    return s.lower()


def asset_url(station, url):
    """Only the fixed federal host and the selected station's hourly CSV assets."""
    s = station_code(station)
    p = urlsplit(url)
    pattern = rf'/{re.escape(COLLECTION)}/{s}/ogd-smn_{s}_h_(?:now|recent|historical(?:_[0-9]{{4}}-[0-9]{{4}})?)\.csv'
    if p.scheme != 'https' or p.netloc != HOST or p.query or p.fragment or not re.fullmatch(pattern, p.path):
        raise ValueError('asset STAC non consentito')
    return url


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        raise ValueError('redirect HTTP rifiutato')


def fetch(url, maximum):
    # No external URLs or system proxy configuration; standard TLS verification.
    opener = urllib.request.build_opener(NoRedirect(), urllib.request.ProxyHandler({}))
    req = urllib.request.Request(url, headers={'User-Agent':'SwissFM-DEV/0.4.44.9','Accept-Encoding':'identity'})
    with opener.open(req, timeout=20) as resp:
        if resp.status != 200 or resp.geturl() != url or resp.headers.get('Content-Encoding','identity') != 'identity':
            raise ValueError('risposta HTTP non supportata')
        if resp.headers.get('Content-Length') and int(resp.headers['Content-Length']) > maximum:
            raise ValueError('risorsa troppo grande')
        data = resp.read(maximum + 1)
        if len(data) > maximum:
            raise ValueError('risorsa troppo grande')
        return data


def discover(station, item):
    s = station_code(station)
    if not isinstance(item, dict) or item.get('id') != s or item.get('collection') != COLLECTION or not isinstance(item.get('assets'),dict):
        raise ValueError('item STAC inatteso')
    urls = []
    for asset in item['assets'].values():
        if not isinstance(asset,dict) or not isinstance(asset.get('href'),str):
            continue
        try:
            urls.append(asset_url(s,asset['href']))
        except ValueError:
            continue
    return sorted(set(urls))


def load_hourly(raw, station):
    s = station_code(station)
    if not isinstance(raw,bytes) or not 0 < len(raw) <= MAX_BYTES:
        raise ValueError('dimensione CSV non valida')
    # Official encoding is Windows-1252. Accept UTF-8 BOM explicitly; never guess.
    txt = raw.decode('utf-8-sig' if raw.startswith(b'\xef\xbb\xbf') else 'cp1252')
    if '\x00' in txt:
        raise ValueError('NUL nel CSV')
    reader = csv.reader(io.StringIO(txt, newline=''), delimiter=';', strict=True)
    header = next(reader, [])
    if len(header) != len(set(header)) or len(header)>500 or not {'station_abbr','reference_timestamp','tre200h0'} <= set(header):
        raise ValueError('schema SwissMetNet orario non riconosciuto')
    params = sorted(set(header) & PARAMETERS.keys())
    index = {k:header.index(k) for k in ['station_abbr','reference_timestamp',*params]}
    rows = {}
    for count, row in enumerate(reader,1):
        if count > MAX_ROWS or len(row) != len(header):
            raise ValueError('limite righe o struttura CSV non valida')
        if station_code(row[index['station_abbr']]) != s:
            raise ValueError('stazione discordante')
        stamp = row[index['reference_timestamp']]
        t = dt.datetime.strptime(stamp,'%d.%m.%Y %H:%M').replace(tzinfo=dt.timezone.utc)
        if t.strftime('%d.%m.%Y %H:%M') != stamp or t.minute or t.year < 2018:
            raise ValueError('intervallo orario non supportato (UTC, dal 2018)')
        key = t.strftime('%Y-%m-%dT%H:%M:%SZ')
        if key in rows:
            raise ValueError('timestamp duplicato nello snapshot')
        values = {}
        for p in params:
            token = row[index[p]]
            if token == '':
                values[p] = None
                continue
            if len(token)>30 or not re.fullmatch(r'[+-]?[0-9]+(?:\.[0-9]+)?',token):
                raise ValueError(f'numero CSV non valido: {p}')
            n = Decimal(token)
            if not PARAMETERS[p][1] <= n <= PARAMETERS[p][2]:
                raise ValueError(f'valore fuori dominio: {p}')
            values[p] = format(n, 'f') if n else '0'
        rows[key] = values
    if not rows:
        raise ValueError('CSV senza dati')
    return rows


def init_db(path):
    path = pathlib.Path(path)
    # Exclusive creation, never initialize a Collector/Geo database.
    with path.open('xb'):
        pass
    try:
        with closing(sqlite3.connect(path)) as c:
            c.executescript(f'PRAGMA application_id={APP_ID}; PRAGMA user_version=1;'+SCHEMA)
            c.commit()
    except BaseException:
        # Leave the failed file for inspection, not silently delete it.
        raise


def connect(path, write=False):
    uri = pathlib.Path(path).resolve(strict=True).as_uri() + ('?mode=rw' if write else '?mode=ro')
    c = sqlite3.connect(uri,uri=True,timeout=5)
    try:
        if c.execute('PRAGMA application_id').fetchone()[0]!=APP_ID or c.execute('PRAGMA user_version').fetchone()[0]!=1:
            raise ValueError('archivio meteo DEV incompatibile')
        c.execute('PRAGMA foreign_keys=ON');c.execute('PRAGMA recursive_triggers=ON')
        if not write: c.execute('PRAGMA query_only=ON')
        return c
    except BaseException:
        c.close(); raise


def snapshot_id(digest, station, mode, origin):
    return hashlib.sha256(json.dumps([digest,station,mode,origin],separators=(',',':')).encode()).hexdigest()


def import_snapshot(path, raw, station, mode, origin):
    s = station_code(station)
    if mode not in ('LOCAL_UNVERIFIED','SYNTHETIC','HTTPS_FETCHED') or not isinstance(origin,str) or not origin or len(origin)>2048 or any(ord(x)<32 for x in origin):
        raise ValueError('provenienza non valida')
    if mode=='HTTPS_FETCHED': asset_url(s,origin)
    rows=load_hourly(raw,s); digest=hashlib.sha256(raw).hexdigest(); sid=snapshot_id(digest,s,mode,origin)
    with closing(connect(path,True)) as c, c:
        c.execute('BEGIN IMMEDIATE')
        old=c.execute('SELECT id FROM snapshots WHERE id=?',(sid,)).fetchone()
        if old:
            read_snapshot(c,sid)  # no silent acceptance of inconsistent archive
        else:
            c.execute('INSERT INTO snapshots VALUES(?,?,?,?,?,?,?)',(sid,digest,s,mode,origin,raw,dt.datetime.now(dt.timezone.utc).strftime('%Y-%m-%dT%H:%M:%SZ')))
            c.executemany('INSERT INTO observations VALUES(?,?,?,?)',((sid,t,p,v) for t,vs in rows.items() for p,v in vs.items()))
    return {'snapshot':sid,'sha256':digest,'station':s,'rows':len(rows),'mode':mode,'origin':origin}


def read_snapshot(c,sid):
    row=c.execute('SELECT sha256,station,mode,origin,raw FROM snapshots WHERE id=?',(sid,)).fetchone()
    if not row: raise ValueError('snapshot assente')
    digest,s,mode,origin,raw=row
    if mode not in ('LOCAL_UNVERIFIED','SYNTHETIC','HTTPS_FETCHED') or hashlib.sha256(raw).hexdigest()!=digest or snapshot_id(digest,s,mode,origin)!=sid:
        raise ValueError('snapshot alterato')
    rows=load_hourly(raw,s)
    expected=sorted((t,p,v) for t,vs in rows.items() for p,v in vs.items())
    actual=c.execute('SELECT end_utc,parameter,value FROM observations WHERE snapshot=? ORDER BY end_utc,parameter',(sid,)).fetchall()
    if expected!=actual: raise ValueError('indice osservazioni incoerente con CSV')
    return rows,{'snapshot':sid,'sha256':digest,'station':s,'mode':mode,'origin':origin,'attribution':{'HTTPS_FETCHED':SOURCE,'LOCAL_UNVERIFIED':'Local file, declared SwissMetNet format; source unverified','SYNTHETIC':'Synthetic fixture (not MeteoSwiss observations)'}[mode]}


def climate(path,sid,start,end,base):
    a,b=utc(start),utc(end)
    seconds=(b-a).total_seconds()
    if a.minute or a.second or b.minute or b.second or a.year<2018 or not 0<seconds<=366*86400:
        raise ValueError('periodo UTC orario, massimo 366 giorni, dal 2018')
    if not isinstance(base,Decimal) or not base.is_finite() or not -20<=base<=40:
        raise ValueError('temperatura base non valida')
    with closing(connect(path)) as c:
        c.execute('BEGIN');rows,source=read_snapshot(c,sid)
    hours=int(seconds//3600); degree=Decimal(0); observed=0
    for i in range(1,hours+1):
        key=(a+dt.timedelta(hours=i)).strftime('%Y-%m-%dT%H:%M:%SZ')
        value=rows.get(key,{}).get('tre200h0')
        if value is not None:
            observed+=1; degree+=max(Decimal(0),base-Decimal(value))
    return {'method':'hourly_heating_degree_hours_dev_v1','start':start,'end':end,'base_c':str(base),
            'hours':hours,'observed_hours':observed,'missing_hours':hours-observed,
            'degree_hours_partial':str(degree) if observed else None,'degree_hours_total':str(degree) if observed==hours else None,
            'source':source,'limitations':['hourly mean, interval ending UTC; not official SIA HDD','no interpolation, no climate adjustment or causal inference','station representativeness requires approval']}


def climate_counter(weather_db,sid,collector,config,start,end,base):
    w=climate(weather_db,sid,start,end,base)
    if config.get('unita')!='kWh': raise ValueError('solo energia cumulativa kWh')
    e=balance(collector,config,start,end)
    dh=w['degree_hours_total']; total=e['total_milli']
    ratio=None
    if dh is not None and Decimal(dh)>0 and total is not None:
        ratio=str((Decimal(total)/1000/Decimal(dh)).quantize(Decimal('.000001')))
    return {'method':'weather_counter_chain_dev_v1','climate':w,'energy':e,'kwh_per_degree_hour':ratio,
            'limitations':['diagnostic ratio only, not weather-normalized savings; no base load separation','operator must confirm station/building and energy end use','no data written to Collector']}


def select_stations(site, stations, max_distance, max_altitude):
    """Explicit LV95 and elevation, no transform or automatic binding."""
    def point(p):
        v=tuple(p[k] for k in ('e','n','altitude'))
        if any(type(x) not in (int,float) or not math.isfinite(x) for x in v) or not (2400000<=v[0]<=2900000 and 1000000<=v[1]<=1400000 and -100<=v[2]<=5000):
            raise ValueError('coordinate LV95/quota non valide')
        return v
    if any(type(x) not in (int,float) or not math.isfinite(x) or x<0 for x in (max_distance,max_altitude)) or len(stations)>10000:
        raise ValueError('limiti non validi')
    e,n,z=point(site); result=[];seen=set()
    for st in stations:
        code=station_code(st['station'])
        if code in seen: raise ValueError('stazione duplicata')
        seen.add(code);se,sn,sz=point(st);d=math.hypot(e-se,n-sn);h=abs(z-sz)
        if d<=max_distance and h<=max_altitude: result.append({'station':code,'distance_m':d,'altitude_difference_m':h})
    return sorted(result,key=lambda r:(r['distance_m'],r['altitude_difference_m'],r['station']))


def local_bytes(path):
    with open(path,'rb') as f: return f.read(MAX_BYTES+1)


def main():
    p=argparse.ArgumentParser(description=__doc__); sub=p.add_subparsers(dest='cmd',required=True)
    q=sub.add_parser('init');q.add_argument('db')
    q=sub.add_parser('import');q.add_argument('db');q.add_argument('csv');q.add_argument('station');q.add_argument('--synthetic',action='store_true')
    q=sub.add_parser('discover');q.add_argument('station')
    q=sub.add_parser('stations');q.add_argument('registry',type=pathlib.Path);q.add_argument('--max-distance',required=True,type=float);q.add_argument('--max-altitude',required=True,type=float)
    q=sub.add_parser('fetch');q.add_argument('db');q.add_argument('station');q.add_argument('url')
    for name in ('climate','counter'):
        q=sub.add_parser(name);q.add_argument('db');q.add_argument('snapshot');q.add_argument('--start',required=True);q.add_argument('--end',required=True);q.add_argument('--base',required=True,type=Decimal)
        if name=='counter':q.add_argument('--collector',required=True);q.add_argument('--config',required=True,type=pathlib.Path)
    a=p.parse_args()
    try:
        if a.cmd=='init': init_db(a.db);r={'created':True}
        elif a.cmd=='import': r=import_snapshot(a.db,local_bytes(a.csv),a.station,'SYNTHETIC' if a.synthetic else 'LOCAL_UNVERIFIED',pathlib.Path(a.csv).name)
        elif a.cmd=='stations':
            registry=json.loads(a.registry.read_text(encoding='utf-8'));r=select_stations(registry['site'],registry['stations'],a.max_distance,a.max_altitude)
        elif a.cmd=='discover': r=discover(a.station,json.loads(fetch(STAC+station_code(a.station),2*1024*1024)))
        elif a.cmd=='fetch':
            url=asset_url(a.station,a.url);available=discover(a.station,json.loads(fetch(STAC+station_code(a.station),2*1024*1024)))
            if url not in available: raise ValueError('asset non presente nello STAC')
            r=import_snapshot(a.db,fetch(url,MAX_BYTES),a.station,'HTTPS_FETCHED',url)
        elif a.cmd=='climate': r=climate(a.db,a.snapshot,a.start,a.end,a.base)
        else: r=climate_counter(a.db,a.snapshot,a.collector,json.loads(a.config.read_text(encoding='utf-8')),a.start,a.end,a.base)
        print(json.dumps(r,ensure_ascii=False,indent=2,allow_nan=False));return 0
    except (OSError, ValueError, TypeError, KeyError, sqlite3.Error, csv.Error, InvalidOperation) as e:
        print(f'NO-GO: {e}',file=sys.stderr);return 1
if __name__=='__main__':sys.exit(main())
