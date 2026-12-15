from pathlib import Path
from shutil import copy2,copytree
import json,hashlib,re,os
root=Path('contenuto')
src=Path('src')
collector=root/'Raccoglitore'
def doc(path,s):
    path.parent.mkdir(exist_ok=True,parents=True)
    path.write_bytes(s.strip().replace('\r\n','\n').replace('\n','\r\n').encode('utf-8-sig')+b'\r\n')
def sha(p):
    with p.open('rb') as f:return hashlib.file_digest(f,'sha256').hexdigest()
copytree(src/'packaging/windows',root,dirs_exist_ok=True)
copytree(src/'packaging/raccoglitore',collector,dirs_exist_ok=True)
copytree(src/'db/schema',root/'db/schema',dirs_exist_ok=True)
copytree('web/dist',root/'web/dist',dirs_exist_ok=True)
for name in ['SwissFm.Api.exe','appsettings.json','SwissFm.Api.staticwebassets.endpoints.json']:copy2(Path('publish-Api')/name,root/name)
for name in ['SwissFm.Raccoglitore.exe','SwissFm.Raccoglitore.staticwebassets.endpoints.json']:copy2(Path('publish-Collector')/name,collector/name)
doc(root/'0_INIZIA_QUI.txt',r'''
SwissFM Geo 0.4.44.24 DEV · R0 REV10 · Windows x64
=================================================

Versione di collaudo. Usare solo dati di prova in una cartella locale nuova.
La compilazione include .NET 10. Non servono Node.js, Python o l'SDK .NET.
Non sono inclusi dati personali, credenziali o un amministratore predefinito.

PRIMO AVVIO DI SWISSFM GEO

1. Fare doppio clic su 1_Primo_avvio.cmd per inizializzare l'archivio.
   Creare l'utente amministratore. Scegliere un nome di 3–40 caratteri
   che inizi con una lettera minuscola e una password di 12–128 caratteri.
   Quando si digita la password la finestra non mostra alcun carattere.
2. Al termine aprire 2_Avvia_SwissFM.cmd. Usare questo file anche in seguito.
   Lasciare aperta la finestra durante il lavoro.
3. Se il browser non si apre, visitare http://localhost:8765/
   Accedere con l'utente appena creato. Per fermare il programma,
   premere Ctrl+C nella finestra del programma.

Il programma usa data\swissfm.sqlite. Il GeoPackage del Ticino non è incluso.
La ricerca federale degli edifici senza archivio locale richiede Internet.
Il collaudo della cartografia locale resta aperto.

RACCOGLITORE DEI SENSORI · FACOLTATIVO

Aprire Raccoglitore\Avvia_Raccoglitore.cmd per il primo avvio.
La pagina locale è http://localhost:8766/ e può essere usata anche senza Geo.
Si possono provare le impostazioni senza collegare dispositivi reali.
Non è incluso un broker MQTT. L'avvio automatico è disattivato di default.

DATI E LIMITI

Tenere insieme eseguibili, script e cartelle. Non copiare i soli file .exe.
Gli archivi locali sono separati e si trovano nelle due cartelle data.
Prima di qualsiasi ripristino chiudere tutti i client SQLite, anche inattivi.
Per altre istruzioni consultare LEGGIMI.txt e Raccoglitore\LEGGIMI.txt.
SHA256.txt elenca le impronte dei file iniziali del pacchetto.

Questo pacchetto è compilato da Linux per Windows x64. Il collaudo nativo
Windows è ancora da eseguire. I file non sono firmati digitalmente.
G00 resta NO-GO. Non usare in produzione.
Dalla REV5 le ricevute sono nella transazione SQLite prima della conferma.
Con il registro delle ricevute all'80 % la pagina avvisa; se è pieno le
conferme restano sospese senza riconnessioni (vedi CHANGELOG_R0_REV6, REV7, REV8 e REV9).
Usare sempre cartelle e archivi nuovi. Non cambiare modalità sullo stesso
archivio. Limite ordinario di 100.000 identità, senza scadenza automatica.
La riconsegna senza identificativo resta condizionata alla sessione del broker.
La coda persistente resta sperimentale e disattivata. Usare un broker di
prova con sessione persistente e capienza adeguata. Non collegare impianti.
Usare letture sintetiche con ora del sensore e identificativi univoci.

Impronta SHA-256 dei sorgenti R0 REV10
da30039a8878edfd52fafb4fcb8cb674e542bb727d747ff07a75932d5e82aad4
''')
doc(root/'data/LEGGIMI.txt',r'''SwissFM Geo · Archivio locale di prova

Avviare 1_Primo_avvio.cmd dalla cartella principale per creare swissfm.sqlite.
La cartella richiede accesso in scrittura. Tenere la banca dati su disco locale.
Il file facoltativo gestionale_fm_ticino.gpkg non è distribuito nel pacchetto.
''')
doc(collector/'data/LEGGIMI.txt',r'''Il Raccoglitore conserva qui la configurazione sensori.json e l'archivio sensori.sqlite.
Mantenere privata la cartella. Non è necessario preparare a mano questi file.
''')
licenses=root/'Licenze'
licenses.mkdir(exist_ok=True)
copytree(Path(__file__).resolve().parent/'Licenze',licenses,dirs_exist_ok=True)
notice=[]
lock=json.loads(Path('web/package-lock.json').read_text())
for path,meta in sorted(lock['packages'].items()):
    if not path or meta.get('dev'):continue
    d=Path('web')/path
    if not d.is_dir():continue
    n=path.split('node_modules/')[-1]
    notice.append('\n'+'-'*75+'\n'+n+' '+meta.get('version','')+' · '+meta.get('license','')+'\nhttps://www.npmjs.com/package/'+n+'\n')
    for f in sorted(d.iterdir()):
        if f.is_file() and f.name.lower().startswith(('license','licence','notice','copying')):notice.append(f.read_text(encoding='utf-8-sig',errors='replace')+'\n')
doc(licenses/'Componenti_web.txt','SwissFM Geo · Dipendenze web\n'+''.join(notice))
files=[f for f in sorted(root.rglob('*')) if f.is_file() and f!=root/'SHA256.txt']
assert len(set(str(f).casefold() for f in files))==len(files)
assert all(f.suffix.lower() not in ['.sqlite','.db','.gpkg','.pdb','.key','.pem','.pfx','.log'] and not f.is_symlink() for f in files)
(root/'SHA256.txt').write_bytes(''.join(sha(f)+'  '+f.relative_to(root).as_posix()+'\n' for f in files).encode('utf-8'))
print('File',len(files)+1,'byte',sum(f.stat().st_size for f in files))
