# SwissFM Geo C# -- public API / MapLibre integration smoke test.
# Start the API first with tools/run_local_windows.ps1, then run this script.
param([string]$BaseUrl='http://127.0.0.1:8765')
$ErrorActionPreference='Stop'
$base=$BaseUrl.TrimEnd('/')
try {
    $root=Invoke-WebRequest -Uri "$base/" -UseBasicParsing -TimeoutSec 20
    $type=[string]$root.Headers['Content-Type']
    if($root.StatusCode -ne 200 -or $type -notmatch '^text/html') {
        throw "GET /: expected 200 + text/html, got $($root.StatusCode) / '$type'"
    }
    if($root.Content -notmatch '<html') {throw 'GET /: response does not contain HTML'}
    Write-Host 'PASS GET / is HTML (nosniff compatible)'
    $icon=Invoke-WebRequest -Uri "$base/favicon.svg" -UseBasicParsing -TimeoutSec 15
    if($icon.StatusCode -ne 200 -or [string]$icon.Headers['Content-Type'] -notmatch 'image/svg\+xml') {
        throw "Favicon: expected SVG 200, received $($icon.StatusCode) / $($icon.Headers['Content-Type'])"
    }
    Write-Host 'PASS favicon.svg is served as an icon'
    $anonymousDenied=$false
    try {Invoke-WebRequest -Uri "$base/api/auth/me" -UseBasicParsing -TimeoutSec 15 | Out-Null}
    catch {if([int]$_.Exception.Response.StatusCode -eq 401){$anonymousDenied=$true}else{throw}}
    if(-not $anonymousDenied){throw '/api/auth/me accepted anonymous request'}
    Write-Host 'PASS /api/auth/me requires login (401 expected)'

    $status=Invoke-RestMethod -Uri "$base/api/geo/status" -TimeoutSec 25
    if([long]$status.buildings -ne 197857) {throw "Unexpected building count: $($status.buildings)"}
    Write-Host 'PASS GeoPackage status / expected building count'

    $bbox=[uri]::EscapeDataString('8.85,45.95,9.05,46.06')
    $viewport=Invoke-RestMethod -Uri "$base/api/geo/viewport?bbox=$bbox&zoom=10&limit=750" -TimeoutSec 60
    if($viewport.type -ne 'FeatureCollection' -or $viewport.metadata.aggregation -ne 'GRID') {
        throw 'Geo viewport: expected GeoJSON FeatureCollection GRID'
    }
    if([long]$viewport.metadata.total_in_bbox -le 0 -or $viewport.features.Count -le 0) {
        throw 'Geo viewport: no buildings found'
    }
    if($viewport.metadata.truncated) {throw 'Geo viewport: clusters unexpectedly truncated'}
    $represented=0L
    foreach($feature in $viewport.features) {
        if($feature.properties.kind -ne 'cluster') {throw 'Geo viewport: invalid cluster kind'}
        $represented += [long]$feature.properties.count
    }
    if($represented -ne [long]$viewport.metadata.total_in_bbox) {
        throw "Geo viewport: covered=$represented total=$($viewport.metadata.total_in_bbox)"
    }
    Write-Host "PASS Geo viewport GRID: $($viewport.features.Count) clusters, $represented edifici"

    $search=Invoke-RestMethod -Uri "$base/api/geo/search?q=Lugano&limit=25" -TimeoutSec 30
    if($search.items.Count -le 0) {throw 'REA search returned no items'}
    Write-Host 'PASS REA municipal search'
    # Professional address search (public; does not require credentials).
    $address=Invoke-RestMethod -Uri "$base/api/geo/search-v2?q=Via%20Casoro%2014&page=1&page_size=20" -TimeoutSec 75
    if(-not ($address.items | Where-Object { $_.egid -eq 728736 -and $_.house_number -eq '14' })) {
        throw 'Address search: Via Casoro 14 must resolve to EGID 728736'
    }
    Write-Host 'PASS REA professional search: Via Casoro 14 / 728736'
    $camorino=Invoke-RestMethod -Uri "$base/api/geo/search-v2?q=Via%20Campagna%2015%20Camorino" -TimeoutSec 30
    if(-not ($camorino.items | Where-Object { $_.egid -eq 690099 -and $_.house_number -eq '15' })) {
        throw 'Address search: Via Campagna 15 Camorino must resolve to EGID 690099'
    }
    Write-Host 'PASS REA address with civic number and locality'
    $fuzzy=Invoke-RestMethod -Uri "$base/api/geo/search-v2?q=Lugao&page_size=5" -TimeoutSec 30
    if($fuzzy.did_you_mean -ne 'Lugano' -or [long]$fuzzy.total_addresses -le 0) {
        throw 'Typo tolerance: Lugao should propose Lugano'
    }
    Write-Host 'PASS Municipality typo correction'
    $filters=Invoke-RestMethod -Uri "$base/api/geo/search-filters" -TimeoutSec 30
    if($filters.municipalities.Count -lt 100 -or $filters.categories.Count -lt 1) {
        throw 'Search filters missing municipalities/categories'
    }
    Write-Host 'PASS Combined municipality/category filters catalog'
    Write-Host 'ALL HTTP smoke tests passed'
} catch {
    Write-Error $_
    Write-Host 'If viewport fails, inspect server console log for RequestId and full exception.'
    exit 1
}
