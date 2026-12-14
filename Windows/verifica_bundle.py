from pathlib import Path
import hashlib, json, struct, sys, zlib, io, shutil, os, subprocess, tempfile, sqlite3
def ensure(ok,msg):
    if not ok:raise ValueError(msg)
def sha(b):return hashlib.sha256(b).hexdigest()
def exe(buf):
    h=struct.unpack_from('<I',buf,60)[0]
    ensure(buf[:2]==b'MZ' and buf[h:h+6]==b'PE\0\0\x64\x86' and buf[h+24:h+26]==b'\x0b\x02','PE32+ x64')
def contents(path):
    raw=path.read_bytes()
    exe(raw)
    sig=bytes.fromhex('8b1202b96a612038727b930214d7a03213f5b9e6efae3318ee3b2dce24b36aae')
    ensure(raw.count(sig)==1,'identificatore bundle')
    pos=struct.unpack_from('<Q',raw,raw.index(sig)-8)[0]
    reader=io.BytesIO(raw[pos:])
    def readfmt(fmt):return struct.unpack(fmt,reader.read(struct.calcsize(fmt)))
    def string():
        length=shift=0
        while True:
            val=readfmt('B')[0]
            length|=(val&127)<<shift
            if val<128:break
            shift+=7
        return reader.read(length).decode()
    major,minor,n=readfmt('<III')
    ensure(major==6 and minor==0,'versione formato bundle')
    bundle_id=string()
    dh,ds,rh,rs,flags=readfmt('<QQQQQ')
    out={}
    for _ in range(n):
        off,size,compressed,kind=readfmt('<QQQB')
        name=string()
        ensure(name not in out and off+(compressed or size)<=pos,'Indici '+name)
        content=raw[off:off+(compressed or size)]
        if compressed:content=zlib.decompress(content,-15)
        ensure(len(content)==size,name)
        out[name]=content
    ensure(not reader.read(),'codice estraneo')
    stem=path.stem
    ensure(raw[dh:dh+ds]==out[stem+'.deps.json'] and raw[rh:rh+rs]==out[stem+'.runtimeconfig.json'],'manifest')
    ensure(json.loads(out[stem+'.deps.json'])['runtimeTarget']['name'].endswith('/win-x64'),'RID')
    config=json.loads(out[stem+'.runtimeconfig.json'])['runtimeOptions']['includedFrameworks']
    ensure({r['name'] for r in config}=={'Microsoft.NETCore.App','Microsoft.AspNetCore.App'} and all(r['version']=='10.0.0' for r in config),'runtime incluso')
    ensure(out['System.Private.CoreLib.dll'][:2]==b'MZ','corelib')
    for fname in ('e_sqlite3.dll','aspnetcorev2_inprocess.dll'):
        exe(out[fname])
    print(stem,'PE32+ x64',n,'elementi verificati, incluso SQLite x64',sha(raw))
    return out
base=Path.cwd()
for proj,stem in [('Api','SwissFm.Api'),('Collector','SwissFm.Raccoglitore')]:
    path=base/('publish-'+proj)/(stem+'.exe')
    data=contents(path)
    build=base/'src/src'/('SwissFm.'+proj)/'bin/Release/net10.0/win-x64'
    product=[k for k in data if k.startswith('SwissFm.') and k.endswith('.dll')]
    ensure(stem+'.dll' in product and len(product)>=4,'librerie applicazione')
    for name in product:ensure(data[name]==(build/name).read_bytes(),name)
    print('DLL applicative identiche alla build',product)
