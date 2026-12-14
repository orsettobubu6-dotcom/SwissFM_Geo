param([string]$Base = 'http://127.0.0.1:8765')
$ErrorActionPreference = 'Stop'
$bbox = '8.85,45.95,9.05,46.06'
$cases = @(
  '',
  'category=1030',
  'year_min=1900&year_max=2026',
  'sup_min=50&sup_max=500',
  'category=1030&year_min=1900&year_max=2026&sup_min=50&sup_max=3000'
)
foreach ($filters in $cases) {
  $encoded = [uri]::EscapeDataString($bbox)
  $suffix = if($filters) { '&' + $filters } else { '' }
  $v = Invoke-RestMethod "$Base/api/geo/viewport?bbox=$encoded&zoom=10&limit=300$suffix"
  $a = Invoke-RestMethod "$Base/api/geo/area-summary?bbox=$encoded$suffix"
  if($v.metadata.total_in_bbox -ne $a.total_buildings) { throw "DIFFERENZA viewport/area: $filters" }
  if($v.metadata.represented_buildings -ne $v.metadata.total_in_bbox) { throw "CLUSTER INCOMPLETI: $filters" }
  $represented = 0
  foreach($f in $v.features) {
    if($f.properties.kind -eq 'cluster'){$represented += [long]$f.properties.count}
    else{$represented += 1}
  }
  if($represented -ne $v.metadata.total_in_bbox) { throw "CLUSTER NON QUADRATI: $filters" }
  Write-Host "PASS $filters | edifici=$represented" -ForegroundColor Green
}
Write-Host 'PASS: filtri REA e conteggi coerenti' -ForegroundColor Green
