<#
  v0.4.43 (G00-C06) - start-up smoke test of the PUBLISHED Raccoglitore on Windows. NOT RUN by the author (no Windows available): its first real execution is the CI job
  "collector-windows" or a manual run:   pwsh -File tools\smoke_collector_windows.ps1 -Exe <path to SwissFm.Raccoglitore.exe>
  It works in a temporary folder, with its own configuration path and its own archive (RACCOGLITORE_CONFIG, RACCOGLITORE_DB), on port 18766, and touches nothing else.
  Checks: --aiuto names the version and the backup commands; --controlla without a file says so (exit 2); the program starts «da configurare» and answers /pagina/stato with its
  version; a second copy is refused with a sentence (exit 4) and the first stays up; --copia-sicurezza and --verifica-copia work on the running program; the program stops.
  Cycle 2 (v0.4.43): «the archive is free after the stop» is proven by something that FAILS while the program runs: --ripristina of a copy is refused with exit 4 while the program runs (the lock on the archive
  is held) and accepted (exit 0) after the stop; the arguments of Start-Process are quoted (a work folder with spaces); the exit code is read only if it is not null.
  Correction cycle 1 (F-2b): the script CAPTURES THE PLATFORM into its output («== hh:mm:ss piattaforma»: `ver`, the OS description and the runtime identifier, e.g. «RID: win-x64») and, with -LogDir <folder>, writes
  the log in the format of tools/derivazione_log.py (log.txt with the sections «piattaforma» and «Smoke Windows», esiti.tsv with the exit codes): the verifier derives «windows» from THOSE lines, never from a declaration.
  STATUS: NOT_RUN (no Windows machine here): read, never executed. Not covered: the .cmd files, the automatic start at sign-in, a real MQTT broker.
#>
param([Parameter(Mandatory=$true)][string]$Exe,[string]$Version='',[string]$LogDir='')
$ErrorActionPreference='Stop'
$exePath=(Resolve-Path $Exe).Path
$repo=Split-Path -Parent $PSScriptRoot
if(-not $Version){ $Version=([regex]::Match((Get-Content (Join-Path $repo 'src\SwissFm.Collector\SwissFm.Collector.csproj') -Raw),'<VersionPrefix>(.*?)</VersionPrefix>')).Groups[1].Value }
$work=Join-Path ([IO.Path]::GetTempPath()) ("raccoglitore-smoke-"+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $work,"$work\data" | Out-Null
Copy-Item $exePath "$work\SwissFm.Raccoglitore.exe"
$env:RACCOGLITORE_CONFIG="$work\data\sensori.json"; $env:RACCOGLITORE_DB="$work\data\sensori.sqlite"; $env:RACCOGLITORE_SENZA_BROWSER='1'; $env:RACCOGLITORE_PORTA='18766'
$failed=0; $total=0; $righe=New-Object System.Collections.Generic.List[string]
function Check([string]$name,[bool]$ok,[string]$detail=''){ $script:total++; if($ok){$l="PASS $name"}else{$l="FAIL $name | $detail";$script:failed++}; Write-Host $l; $script:righe.Add($l) }
# the platform, as the machine says it (what the verifier reads: «Microsoft Windows [Version ...]» and «RID: win-x64»)
$t0=Get-Date
$plat=New-Object System.Collections.Generic.List[string]
$plat.Add((cmd /c ver | Where-Object { $_ -ne '' } | Select-Object -First 1))
$plat.Add('OS: ' + [System.Runtime.InteropServices.RuntimeInformation]::OSDescription)
$plat.Add('RID: ' + [System.Runtime.InteropServices.RuntimeInformation]::RuntimeIdentifier)
Write-Host ('== ' + $t0.ToString('HH:mm:ss') + ' piattaforma'); $plat | ForEach-Object { Write-Host $_ }
# v0.4.43 audit ST-5 · every command has a TIMEOUT (60 s): a second copy that is wrongly NOT refused would start a server and wait for ever. On timeout the process is killed and the check FAILS.
# Start-Process -ArgumentList with an ARRAY joins the elements with spaces and does NOT quote them: an element with spaces (a work folder «C:\Users\Mario Rossi\...») would become several arguments. Each element is quoted here.
function Quote([string[]]$a){ ($a | ForEach-Object { if($_ -match '[\s"]' -or $_ -eq ''){ '"' + ($_ -replace '"','\"') + '"' } else { $_ } }) -join ' ' }
function Run([string[]]$a,[int]$TimeoutSeconds=60){
  $o="$work\run_out_$([Guid]::NewGuid().ToString('N')).txt"; $e="$work\run_err_$([Guid]::NewGuid().ToString('N')).txt"
  $sp=@{FilePath="$work\SwissFm.Raccoglitore.exe";WorkingDirectory=$work;PassThru=$true;NoNewWindow=$true;RedirectStandardOutput=$o;RedirectStandardError=$e}
  if($a -and $a.Count -gt 0){ $sp.ArgumentList=(Quote $a) }   # an empty argument list is an error of Start-Process
  $q=Start-Process @sp
  $null=$q.Handle   # known problem of PowerShell: without the handle in hand the exit code may be read as empty after the process ended
  # no -Wait: it would wait for ever on a second copy that is wrongly NOT refused; the timeout below is the protection (ST-5)
  if(-not $q.WaitForExit($TimeoutSeconds*1000)){ Stop-Process -Id $q.Id -Force -ErrorAction SilentlyContinue; $q.WaitForExit(5000) | Out-Null; return @{Code=-999;Text="TIMEOUT dopo $TimeoutSeconds secondi"} }
  $q.WaitForExit()
  if($null -eq $q.ExitCode){ return @{Code=-998;Text="codice di uscita non letto (ExitCode nullo)"} }   # a false FAIL, never a false PASS
  return @{Code=$q.ExitCode;Text=((Get-Content $o -Raw -ErrorAction SilentlyContinue)+(Get-Content $e -Raw -ErrorAction SilentlyContinue))}
}
Push-Location $work
$p=$null
try{
  $r=Run @('--aiuto');     Check "--aiuto dice la versione $Version e --copia-sicurezza" ($r.Code -eq 0 -and $r.Text -match [regex]::Escape("versione $Version") -and $r.Text -match '--copia-sicurezza') $r.Text
  $r=Run @('--controlla'); Check '--controlla senza file: uscita 2 e la frase' ($r.Code -eq 2 -and $r.Text -match 'non esiste') $r.Text
  $p=Start-Process -FilePath "$work\SwissFm.Raccoglitore.exe" -WorkingDirectory $work -PassThru -RedirectStandardOutput "$work\out.log" -RedirectStandardError "$work\err.log"
  $null=$p.Handle
  $up=$false; $stato=$null
  for($i=0;$i -lt 80 -and -not $up;$i++){ Start-Sleep -Milliseconds 500; try{ $stato=Invoke-RestMethod -TimeoutSec 3 'http://localhost:18766/pagina/stato'; $up=$true }catch{} }
  Check 'il programma pubblicato parte e risponde su /pagina/stato' $up (Get-Content "$work\err.log" -Raw -ErrorAction SilentlyContinue)
  if($up){
    Check "/pagina/stato dice la versione $Version" ($stato.versione -eq $Version) ($stato | ConvertTo-Json -Compress)
    $second=Run @(); Check 'una seconda copia e'' rifiutata con una frase (uscita 4)' ($second.Code -eq 4 -and $second.Text -match 'porta') $second.Text
    $again=$false; try{ Invoke-RestMethod -TimeoutSec 3 'http://localhost:18766/pagina/stato' | Out-Null; $again=$true }catch{}
    Check 'la prima copia e'' ancora su dopo il rifiuto della seconda' $again ''
    $r=Run @('--copia-sicurezza',"$work\copia.sqlite"); Check '--copia-sicurezza a programma acceso' ($r.Code -eq 0 -and (Test-Path "$work\copia.sqlite")) $r.Text
    $r=Run @('--verifica-copia',"$work\copia.sqlite");  Check '--verifica-copia' ($r.Code -eq 0) $r.Text
    # the archive is HELD while the program runs: a restore must be refused (exit 4) and touch nothing; this is what fails if the lock does not work on Windows
    $r=Run @('--ripristina',"$work\copia.sqlite",'--sovrascrivi'); Check '--ripristina a programma acceso: rifiutato con uscita 4 (l''archivio e'' tenuto dal programma)' ($r.Code -eq 4) $r.Text
    Check '--ripristina rifiutato: nessuna copia prima-del-ripristino e nessun file provvisorio' (-not (Get-ChildItem "$work\data" -Filter 'sensori.sqlite.prima-del-ripristino-*' -ErrorAction SilentlyContinue) -and -not (Get-ChildItem "$work\data" -Filter 'sensori.sqlite.ripristino-*' -ErrorAction SilentlyContinue)) ''
    $lockHeld=$false; try{ $fs=[IO.File]::Open("$work\data\sensori.sqlite.lock",'Open','ReadWrite','None'); $fs.Dispose() }catch{ $lockHeld=$true }
    Check 'il file .lock e'' tenuto aperto dal programma (un''altra apertura senza condivisione fallisce)' $lockHeld ''
  }
  # a real stop check: the process is gone AND the page no longer answers AND the archive can be opened by another process (the lock was released)
  if($p -and -not $p.HasExited){ Stop-Process -Id $p.Id -Force; $p.WaitForExit(10000) | Out-Null }
  Check 'il programma si ferma (processo terminato)' ($p.HasExited) ''
  $still=$false; try{ Invoke-RestMethod -TimeoutSec 3 'http://localhost:18766/pagina/stato' | Out-Null; $still=$true }catch{}
  Check 'dopo l''arresto la pagina non risponde piu''' (-not $still) ''
  # (the old check «--copia-sicurezza succeeds after the stop» proved nothing: a backup does not take the lock and succeeds while the program runs too)
  $r=Run @('--ripristina',"$work\copia.sqlite",'--sovrascrivi'); Check 'dopo l''arresto l''archivio e'' libero: lo stesso --ripristina che era rifiutato ora riesce (uscita 0)' ($r.Code -eq 0) $r.Text
  $r=Run @('--copia-sicurezza',"$work\copia_dopo.sqlite"); Check '--copia-sicurezza dopo il ripristino' ($r.Code -eq 0) $r.Text
  $r=Run @('--verifica-copia',"$work\copia_dopo.sqlite"); Check '--verifica-copia della copia fatta dopo l''arresto' ($r.Code -eq 0) $r.Text
  $nr="$work\senza_rif.sqlite"; Copy-Item "$work\copia_dopo.sqlite" $nr
  $r=Run @('--verifica-copia',$nr); Check '--verifica-copia di una copia senza file di riferimento: rifiutata (uscita 1)' ($r.Code -eq 1) $r.Text
}
finally{ Pop-Location; if($p -and -not $p.HasExited){ Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }; Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue }
Write-Host "TOTALE FALLITI=$failed"
if($LogDir){
  New-Item -ItemType Directory -Force -Path $LogDir | Out-Null
  $secs=[int]((Get-Date)-$t0).TotalSeconds
  $nl="`n"
  $s1='== ' + $t0.ToString('HH:mm:ss') + ' piattaforma' + $nl + (($plat | ForEach-Object { $_ }) -join $nl) + $nl + '   -> PASS (0s)' + $nl
  $st=$(if($failed -eq 0){'PASS'}else{'FAIL'})
  $s2='== ' + (Get-Date).ToString('HH:mm:ss') + ' Smoke Windows' + $nl + (($righe | ForEach-Object { $_ }) -join $nl) + $nl + "TOTALE: $total controlli, $($total-$failed) riusciti, $failed FAIL" + $nl + "   -> $st (${secs}s)" + $nl
  [IO.File]::WriteAllText((Join-Path $LogDir 'log.txt'),$s1+$s2,(New-Object System.Text.UTF8Encoding($false)))
  [IO.File]::WriteAllText((Join-Path $LogDir 'esiti.tsv'),("piattaforma`t0" + $nl + "Smoke Windows`t$([int]($failed -ne 0))" + $nl),(New-Object System.Text.UTF8Encoding($false)))
}
exit $failed
