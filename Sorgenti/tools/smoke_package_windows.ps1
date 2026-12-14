<#
  v0.4.4.1 - start-up smoke test of the published program on Windows. NOT yet run by the author (no Windows available):
  its first real execution is the CI job "windows" or a manual run:   pwsh -File tools\smoke_package_windows.ps1 -Exe <path to SwissFm.Api.exe>
  It works in a temporary folder with the package layout (exe, web\dist, db\schema, data) and touches no existing database.
  Checks: --help, --status without a database, --prepare creates it, --status says up to date, --backup, a second start refused
  with a readable sentence, the program answers /api/health and serves the interface, and it stops.
  Not covered: bootstrap of the administrator (needs a real console), sign-in, the .cmd files.
#>
param([Parameter(Mandatory=$true)][string]$Exe)
$ErrorActionPreference='Stop'
$exePath=(Resolve-Path $Exe).Path
$repo=Split-Path -Parent $PSScriptRoot
$work=Join-Path ([IO.Path]::GetTempPath()) ("swissfm-smoke-"+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $work,"$work\data","$work\web","$work\db" | Out-Null
Copy-Item $exePath "$work\SwissFm.Api.exe"
Copy-Item (Join-Path (Split-Path -Parent $exePath) 'appsettings.json') "$work\appsettings.json"
Copy-Item -Recurse (Join-Path $repo 'web\dist') "$work\web\dist"
Copy-Item -Recurse (Join-Path $repo 'db\schema') "$work\db\schema"
$failed=0
function Check([string]$name,[bool]$ok,[string]$detail=''){ if($ok){Write-Host "PASS $name"}else{Write-Host "FAIL $name | $detail";$script:failed++} }
function Run([string[]]$a){ $old=$ErrorActionPreference; $ErrorActionPreference='Continue'; try{ $out=& "$work\SwissFm.Api.exe" @a 2>&1 | Out-String; return @{Code=$LASTEXITCODE;Text=$out} } finally{ $ErrorActionPreference=$old } }
Push-Location $work
try{
  $r=Run @('--help');            Check '--help elenca i comandi' ($r.Code -eq 0 -and $r.Text -match '--prepare') $r.Text
  $r=Run @('--status');          Check '--status senza banca dati' ($r.Text -match 'ASSENTE') $r.Text
  $r=Run @('--prepare');         Check '--prepare crea la banca dati' ($r.Code -eq 0 -and (Test-Path "$work\data\swissfm.sqlite")) $r.Text
  $r=Run @('--status');          Check '--status: aggiornata' ($r.Text -match 'AGGIORNATO') $r.Text
  $r=Run @('--prepare');         Check '--prepare ripetuto non cambia nulla' ($r.Text -match 'nessuna modifica') $r.Text
  $r=Run @('--backup',"$work\copia.sqlite"); Check '--backup scrive la copia' ($r.Code -eq 0 -and (Test-Path "$work\copia.sqlite")) $r.Text
  $r=Run @('--comando-inesistente'); Check 'comando sconosciuto: codice d''uscita diverso da zero' ($r.Code -ne 0) $r.Text
  $p=Start-Process -FilePath "$work\SwissFm.Api.exe" -WorkingDirectory $work -PassThru -RedirectStandardOutput "$work\out.log" -RedirectStandardError "$work\err.log"
  $up=$false
  for($i=0;$i -lt 40 -and -not $up;$i++){ Start-Sleep -Milliseconds 500; try{ $h=Invoke-WebRequest -UseBasicParsing -TimeoutSec 3 'http://localhost:8765/api/health'; $up=($h.StatusCode -eq 200) }catch{} }
  Check 'il programma parte e risponde su /api/health' $up (Get-Content "$work\err.log" -Raw -ErrorAction SilentlyContinue)
  if($up){
    $page=Invoke-WebRequest -UseBasicParsing -TimeoutSec 10 'http://localhost:8765/'
    Check 'serve l''interfaccia' ($page.StatusCode -eq 200 -and $page.Content -match 'SwissFM') ''
    $mode=Invoke-RestMethod -TimeoutSec 10 'http://localhost:8765/api/registry/mode'
    Check 'senza GeoPackage: registro online' ($mode.local -eq $false) ($mode | ConvertTo-Json -Compress)
    $code=0; try{ Invoke-WebRequest -UseBasicParsing -TimeoutSec 10 'http://localhost:8765/api/portfolios' | Out-Null }catch{ $code=[int]$_.Exception.Response.StatusCode }
    Check 'senza accesso: 401' ($code -eq 401) "codice $code"
    $second=Run @()
    Check 'secondo avvio rifiutato con una frase' ($second.Code -ne 0 -and $second.Text -match 'porta 8765') $second.Text
  }
  if($p -and -not $p.HasExited){ Stop-Process -Id $p.Id -Force; $p.WaitForExit(5000) | Out-Null }
  Check 'il programma si ferma' ($p.HasExited) ''
  Check 'avviso: un solo utente o nessuno puo'' approvare' ((Get-Content "$work\out.log" -Raw) -match 'ATTENZIONE') (Get-Content "$work\out.log" -Raw)
}
finally{ Pop-Location; Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue }
Write-Host "TOTALE FALLITI=$failed"
exit $failed
