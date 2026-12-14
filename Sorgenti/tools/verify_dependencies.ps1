# Strict local check for the resolved SQLitePCLRaw dependency graph, Windows PowerShell 5+.
# Run from repo root: powershell -ExecutionPolicy Bypass -File tools/verify_dependencies.ps1
$ErrorActionPreference='Stop'
$root=(Resolve-Path (Join-Path $PSScriptRoot '..')).Path
Push-Location $root
try {
    dotnet restore SwissFm.sln
    if($LASTEXITCODE -ne 0){throw 'dotnet restore failed'}
    $projects=@((Join-Path $root 'src'),(Join-Path $root 'tests'))
    $assets=@(Get-ChildItem -Path $projects -Filter 'project.assets.json' -Recurse -File)
    if($assets.Count -eq 0){throw 'NuGet project.assets.json not found after restore'}
    $nativeFound=$false
    foreach($asset in $assets) {
        $graph=Get-Content -Raw -LiteralPath $asset.FullName | ConvertFrom-Json
        foreach($item in $graph.libraries.PSObject.Properties) {
            if($item.Name -match '^SQLitePCLRaw\.lib\.e_sqlite3/(.+)$') {
                $nativeFound=$true
                $version=[version]$Matches[1]
                if($version -lt [version]'2.1.12') {
                    throw "VULNERABLE NATIVE SQLite package $($item.Name) in $($asset.FullName)"
                }
                Write-Host "PASS native SQLite NuGet dependency: $($item.Name)"
            }
        }
    }
    if(-not $nativeFound){throw 'SQLitePCLRaw.lib.e_sqlite3 not resolved in NuGet graph'}
    Write-Host 'PASS no SQLitePCLRaw.lib.e_sqlite3 <= 2.1.11 in resolved graph'
    Write-Host 'Run dotnet list SwissFm.sln package --vulnerable --include-transitive for the full advisory scan.'
}
finally {Pop-Location}
