param(
    [Parameter(Mandatory=$true)][string] $SourceDb,
    [Parameter(Mandatory=$true)][string] $DestinationDb
)
$ErrorActionPreference = 'Stop'
if (-not (Test-Path -LiteralPath $SourceDb -PathType Leaf)) { throw 'Database v0.3.1 non trovato.' }
if (Test-Path -LiteralPath $DestinationDb) { throw 'Destinazione esistente: non sovrascrivere mai il DB originale.' }
Write-Host 'Creo una copia coerente con SQLite Backup API e applico lo schema v0.3.2.'
dotnet run --project src/SwissFm.Api -- --upgrade-alarm-copy $SourceDb $DestinationDb
if ($LASTEXITCODE -ne 0) { throw 'La migrazione è fallita. NON usare il nuovo DB.' }
Write-Host 'Verifica integrità effettuata nel programma. Mantenere il precedente DB come backup.'
