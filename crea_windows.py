"""Controlla i sorgenti o crea il pacchetto di SwissFM per Windows x64."""
import argparse
import hashlib
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import zipfile

BASE = Path(__file__).resolve().parent
SOURCE = BASE / 'Sorgenti'
WIN = BASE / 'Windows'
STEM = 'SwissFM_Geo_0.4.44.24_DEV_R0_REV11_Windows_x64'
TREE = '6aff313c4aabb17e5df031a3bc818ccd79571727686cc3f5a43cc07719575aa8'

def digest(path):
    with path.open('rb') as f:
        return hashlib.file_digest(f, 'sha256').hexdigest()

def run(cwd, *cmd):
    print('>', *cmd, flush=True)
    subprocess.run(cmd, cwd=cwd, check=True)

def verify():
    for row in (BASE/'SHA256SUMS').read_text(encoding='utf-8').splitlines():
        expected, name = row.split('  ',1)
        if digest(BASE/name) != expected:
            raise ValueError('File diverso dalla consegna originale — '+name)
    manifest=[sys.executable,'-B','-I','tools/manifest_sorgente.py','.']
    run(SOURCE,*manifest,'--verifica','MANIFEST_V044424.txt')
    if subprocess.check_output(manifest,cwd=SOURCE,text=True).strip()!=TREE:
        raise ValueError('Impronta dei sorgenti diversa')
    print('Impronta verificata',TREE)

def package(work, dest, makensis):
    run(work,sys.executable,'-B',WIN/'verifica_bundle.py')
    run(work,sys.executable,'-B',WIN/'prepara.py')
    shutil.copy2(WIN/'SwissFM.nsi',work)
    prefix='/' if os.name=='nt' else '-'
    run(work,makensis,prefix+'INPUTCHARSET','UTF8',prefix+'V3','SwissFM.nsi')
    exe=dest/(STEM+'.exe')
    shutil.copy2(work/exe.name,exe)
    portable=dest/(STEM+'_Portatile.zip')
    root=work/'contenuto'
    with zipfile.ZipFile(portable,'x') as z:
        for f in sorted(root.rglob('*')):
            if f.is_file():
                z.write(f,'SwissFM-Geo-0.4.44.24-DEV-R0-REV11/'+f.relative_to(root).as_posix(),
                        compress_type=zipfile.ZIP_STORED if f.suffix=='.exe' else zipfile.ZIP_DEFLATED)
    with zipfile.ZipFile(portable) as z:
        if z.testzip() is not None:raise ValueError('CRC ZIP non valido')
    (dest/'SHA256.txt').write_text(''.join(digest(f)+'  '+f.name+'\n' for f in (exe,portable)),encoding='utf-8')
    print('Pacchetti creati in',dest)

def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--crea',type=Path,metavar='CARTELLA_NUOVA')
    p.add_argument('--modificati',action='store_true',help='Per una copia di sviluppo modificata localmente')
    args=p.parse_args()
    if not args.modificati:verify()
    elif not args.crea:p.error('--modificati richiede --crea')
    else:print('Copia di sviluppo locale. Controllo delle impronte originali omesso.')
    if args.crea is None:return
    dest=args.crea.resolve()
    if dest.is_relative_to(SOURCE) or dest.is_relative_to(WIN):
        raise ValueError('Usare una destinazione separata dai sorgenti')
    npm=shutil.which('npm.cmd' if os.name=='nt' else 'npm')
    nsis=shutil.which('makensis')
    if not (shutil.which('dotnet') and npm and nsis):
        raise ValueError('Servono dotnet, npm e makensis nel PATH')
    dest.mkdir(parents=True,exist_ok=False)
    with tempfile.TemporaryDirectory(prefix='sfm_',dir=dest) as tmp:
        work=Path(tmp)
        ignore=shutil.ignore_patterns('node_modules','bin','obj','.git','__pycache__')
        shutil.copytree(SOURCE,work/'src',ignore=ignore)
        shutil.copytree(SOURCE/'web',work/'web',ignore=shutil.ignore_patterns('node_modules','dist'))
        run(work/'web',npm,'ci','--no-audit','--no-fund')
        run(work/'web',npm,'run','build')
        for project in ['Api','Collector']:
            run(work/'src','dotnet','publish','src/SwissFm.'+project,
                '-m:1','--disable-build-servers','-c','Release','-r','win-x64',
                '--self-contained','true','-p:PublishSingleFile=true',
                '-p:IncludeNativeLibrariesForSelfExtract=true','-p:EnableCompressionInSingleFile=true',
                '-p:DebugType=none','-warnaserror','-o',str(work/('publish-'+project)))
        package(work,dest,nsis)

if __name__=='__main__':
    try:main()
    except (OSError,ValueError,subprocess.CalledProcessError) as e:
        sys.exit('Operazione interrotta. '+str(e))
