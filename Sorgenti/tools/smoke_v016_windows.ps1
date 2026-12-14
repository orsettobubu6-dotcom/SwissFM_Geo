# Execute with local ASP.NET Core server already running on 127.0.0.1:8765.
$ErrorActionPreference = 'Stop'
$base = 'http://127.0.0.1:8765'
$bbox = '8.85,45.95,9.05,46.06'
$encoded = [uri]::EscapeDataString($bbox)
$viewport = Invoke-RestMethod -Uri "$base/api/geo/viewport?bbox=$encoded&zoom=10&limit=750"
$area = Invoke-RestMethod -Uri "$base/api/geo/area-summary?bbox=$encoded"
if ($viewport.metadata.total_in_bbox -ne $area.total_buildings) { throw 'Viewport count != area summary count' }
if ($viewport.metadata.represented_buildings -ne $area.total_buildings) { throw 'Viewport lost REA buildings' }
if ($viewport.metadata.truncated) { throw 'Viewport was truncated' }
# PowerShell Measure-Object scriptblock differs by version; sum explicitly for compatibility.
$sum = 0
foreach ($feature in $viewport.features) { $sum += [int64]$feature.properties.count }
if ($sum -ne $area.total_buildings) { throw "Cluster sum $sum differs from area total $($area.total_buildings)" }
$small = Invoke-RestMethod -Uri "$base/api/geo/viewport?bbox=$encoded&zoom=10&limit=1"
if ($small.metadata.truncated -or $small.features.Count -gt 1) { throw 'Grid limit=1 was truncated' }
$home = Invoke-WebRequest -Uri "$base/" -UseBasicParsing
if ($home.Headers['Content-Type'] -notlike 'text/html*') { throw 'Root Content-Type not HTML' }
Write-Host "PASS GEO v0.1.6: viewport/area=$sum, cluster coverage, limit=1, HTML root" -ForegroundColor Green
