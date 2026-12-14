#!/usr/bin/env python3
"""v0.4.44.14: isolated Chromium harness for the actual report UI, not the full SwissFM app."""
import sys
sys.dont_write_bytecode = True
import hashlib
import mimetypes
import json
import pathlib
import re
import subprocess
import tempfile
from playwright.sync_api import sync_playwright, expect

ROOT=pathlib.Path(__file__).resolve().parents[1]


def main():
    with tempfile.TemporaryDirectory() as folder:
        target=pathlib.Path(folder)
        subprocess.run(['tsc','--strict','--target','ES2022','--module','ESNext','--moduleResolution','Bundler','--lib','ES2022,DOM,DOM.Iterable','--outDir',folder,'web/src/energy-report-ui.ts'],cwd=ROOT,check=True)
        markup=re.search(r'<details id="en-report".*?</details>',(ROOT/'web/index.html').read_text(),re.S).group(0)
        (target/'index.html').write_text('<!doctype html><html lang="it"><head><meta charset="utf-8"><link rel="stylesheet" href="/report.css"></head><body>'+markup+'<script type="module" src="/harness.js"></script></body></html>')
        (target/'report.css').write_text((ROOT/'web/src/energy-report.css').read_text())
        (target/'harness.js').write_text("import {initEnergyReport,energyReportContext,clearEnergyReport} from './energy-report-ui.js';initEnergyReport();energyReportContext(1,2);window.setContext=energyReportContext;window.clearReport=clearEnergyReport;")
        with sync_playwright() as pw:
            browser=pw.chromium.launch(executable_path='/usr/bin/chromium',args=['--no-sandbox'])
            page=browser.new_page(viewport={'width':390,'height':800});errors=[];requests=[]
            page.on('pageerror',lambda e:errors.append(str(e)));page.on('request',lambda r:requests.append((r.method,r.url)))
            # Fulfil from local files only: no network or HTTP server is needed.
            origin='https://swissfm.test'
            def serve(route):
                from urllib.parse import urlsplit
                path=urlsplit(route.request.url).path
                files={'/':'index.html','/report.css':'report.css','/harness.js':'harness.js','/energy-report-ui.js':'energy-report-ui.js','/energy-report-model':'energy-report-model.js','/ui-format':'ui-format.js'}
                if not route.request.url.startswith(origin+'/') or path not in files or route.request.method!='GET':
                    route.abort();return
                name=files[path];route.fulfill(status=200,body=(target/name).read_bytes(),content_type=mimetypes.guess_type(name)[0],headers={'Content-Security-Policy':"default-src 'none'; script-src 'self'; style-src 'self'; connect-src 'none'; img-src 'none'; base-uri 'none'; form-action 'none'"})
            page.route('**/*',serve)
            page.goto(origin+'/');page.wait_for_function('typeof window.setContext === "function"');page.locator('#en-report summary').click()
            before=len(requests)
            file=ROOT/'fixtures/consolidamento_dev/report_synthetic.json'
            status=page.locator('#en-report-status');output=page.locator('#en-report-output');input_=page.locator('#en-report-file')
            input_.set_input_files(str(file));expect(status).to_contain_text('Integrità del file verificata');expect(output).to_contain_text('CHF 117.83');expect(output).to_contain_text('36 kg');expect(output).to_contain_text('Sintetici');print('ok 1: actual Python file, local browser rendering')
            page.locator('#en-report-clear').click();expect(output).to_be_empty();expect(status).to_contain_text('Nessun rapporto');print('ok 2: clear')
            original=json.loads(file.read_text());bad={**original,'payload':original['payload']+' '}
            def upload(value):input_.set_input_files({'name':'report.json','mimeType':'application/json','buffer':json.dumps(value).encode()})
            upload(bad);expect(status).to_contain_text('SHA-256 non corrispondente');expect(output).to_be_empty();print('ok 3: altered file rejected')
            payload=json.loads(original['payload']);payload['summary']['site_id']='<img src=x onerror=alert(1)>';payload['reports']['joint']['cost']['identity']['site_id']=payload['summary']['site_id'];raw=json.dumps(payload,ensure_ascii=False,separators=(',',':'));upload({'format':original['format'],'payload':raw,'sha256':hashlib.sha256(raw.encode()).hexdigest()});expect(output).to_contain_text('<img src=x onerror=alert(1)>');assert output.locator('img').count()==0;print('ok 4: text only; no injected markup')
            page.evaluate('window.setContext(1,3)');expect(output).to_be_empty();expect(status).to_contain_text('Nessun rapporto');print('ok 5: change of building clears report')
            input_.set_input_files(str(file));expect(output).to_contain_text('CHF 117.83');page.evaluate('window.setContext(null,null)');expect(page.locator('#en-report')).to_be_hidden();expect(output).to_be_empty();print('ok 6: no portfolio clears and hides')
            assert len(requests)==before,requests[before:];assert not errors,errors;print('ok 7: no network requests during import, no JavaScript errors')
            browser.close()

if __name__=='__main__': main()
