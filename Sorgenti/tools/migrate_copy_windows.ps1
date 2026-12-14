# Migrazione NON distruttiva: crea una copia consistente, con tabelle .NET aggiuntive.
param(
  [Parameter(Mandatory=$true)][string]$SourcePythonSqlite,
  [Parameter(Mandatory=$true)][string]$TargetNetSqlite,
  [Parameter(Mandatory=$true)][string]$GeoPackage
)
$ErrorActionPreference='Stop'
Set-Location (Resolve-Path (Join-Path $PSScriptRoot '..'))
$source=(Resolve-Path $SourcePythonSqlite).Path
$gpkg=(Resolve-Path $GeoPackage).Path
$target=[IO.Path]::GetFullPath($TargetNetSqlite)
if ([IO.File]::Exists($target)) {throw 'Il file di destinazione esiste: nessuna sovrascrittura consentita.'}
$before=(Get-FileHash $source -Algorithm SHA256).Hash
$env:SWISSFM_GPKG=$gpkg
& dotnet run --project src/SwissFm.Api -- --migrate-copy $source $target
if ($LASTEXITCODE) {throw 'Migrazione fallita; non avviare il cutover'}
$after=(Get-FileHash $source -Algorithm SHA256).Hash
if ($before -ne $after) {throw 'Hash sorgente cambiato: interrompere immediatamente.'}
Write-Host 'Originale invariato. SHA256 sorgente:' $after
Write-Host 'Copia privata creata in:' $target
Write-Warning 'Gli account Python scrypt NON funzionano finche non si esegue --reset-user su copia .NET.'
Write-Warning 'Le chiusure annuali .NET sono disabilitate fino alla parita dei sigilli.'
