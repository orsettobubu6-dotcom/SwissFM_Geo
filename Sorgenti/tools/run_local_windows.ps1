$ErrorActionPreference='Stop'
Set-Location (Resolve-Path (Join-Path $PSScriptRoot '..'))
if (-not (Test-Path 'web/dist/index.html')) { throw 'Eseguire tools/setup_windows.ps1 prima dell’avvio.' }
if (-not $env:SWISSFM_DB) { $env:SWISSFM_DB = Join-Path (Get-Location) 'data/swissfm.sqlite' }
if (-not (Test-Path $env:SWISSFM_DB)) {throw 'DB assente: inizializzare un nuovo database o migrare una copia, secondo README.'}
& dotnet run -c Release --no-build --project src/SwissFm.Api
