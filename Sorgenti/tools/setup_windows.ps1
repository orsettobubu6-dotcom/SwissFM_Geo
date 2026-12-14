# Windows 11 local setup: execute from project root in PowerShell 7 or Windows PowerShell.
$ErrorActionPreference = 'Stop'
Set-Location (Resolve-Path (Join-Path $PSScriptRoot '..'))
$dotnet = Get-Command dotnet -ErrorAction Stop
$sdks = & dotnet --list-sdks
if (-not ($sdks | Select-String '^10\.')) { throw 'Installare SDK .NET 10 LTS da Microsoft prima di continuare.' }
if (-not (Test-Path 'data/gestionale_fm_ticino.gpkg')) { Write-Warning 'GeoPackage non presente: dati pubblici disattivati fino alla copia locale.' }
& dotnet restore SwissFm.sln
if ($LASTEXITCODE) {throw 'NuGet restore fallito'}
& dotnet build SwissFm.sln -c Release --no-restore
if ($LASTEXITCODE) {throw 'Build .NET fallita'}
& dotnet run -c Release --no-build --project tests/SwissFm.ContractChecks
if ($LASTEXITCODE) {throw 'Test C# falliti; nessun rilascio possibile'}
Push-Location web
try {
    if (-not (Get-Command npm -ErrorAction SilentlyContinue)) {throw 'Node.js/npm richiesto per MapLibre/TypeScript'}
    if (Test-Path 'package-lock.json') { & npm ci --no-audit --no-fund }
    else { & npm install --no-audit --no-fund; Write-Warning 'Revisionare e versionare package-lock.json prima del rilascio.' }
    if ($LASTEXITCODE) {throw 'Installazione npm fallita'}
    & npm run build
    if ($LASTEXITCODE) {throw 'Build MapLibre fallita'}
} finally {Pop-Location}
Write-Host 'Build completata; eseguire comunque verifica Windows/browser e checklist M7.'
