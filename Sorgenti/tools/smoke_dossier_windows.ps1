$ErrorActionPreference = "Stop"
$base = "http://127.0.0.1:8765"
Write-Host "SwissFM Geo v0.1.5 - building dossier smoke test"
$dossier = Invoke-RestMethod "$base/api/geo/building-dossier?egid=728736" -TimeoutSec 20
if ($dossier.schema_version -ne 1) { throw "Schema dossier non riconosciuto" }
if ($dossier.building.egid -ne 728736) { throw "EGID errato" }
if ($dossier.building.municipality -ne "Lugano") { throw "Comune errato" }
$address = @($dossier.addresses | Where-Object { $_.street -eq "Via Casoro" -and $_.house_number -eq "14" })
if ($address.Count -lt 1) { throw "Via Casoro 14 mancante" }
$sup = @($dossier.areas | Where-Object { $_.code -eq "SUP" })[0]
if ($sup.evidence_class -ne "ESTIMATED" -or $sup.certified_sia416 -ne $false) { throw "Superficie stimata presentata come misurata" }
$sre = @($dossier.areas | Where-Object { $_.code -eq "SRE" })[0]
if ($null -ne $sre.value_m2) { throw "SRE inesistente valorizzata" }
if ($dossier.geography.has_cadastral_geometry -ne $false) { throw "Sagoma catastale non verificata" }
if ($dossier.provenance.private_fm_data_included -ne $false) { throw "Potenziale divulgazione dati FM" }
if (@($dossier.quality.issues | Where-Object { $_.code -eq "ESTIMATED_AREAS" }).Count -lt 1) { throw "Segnalazione stima assente" }
try {
    Invoke-WebRequest "$base/api/geo/building-dossier?egid=9999999999" -TimeoutSec 20 | Out-Null
    throw "EGID non esistente accettato"
} catch {
    if ($_.Exception.Response -and [int]$_.Exception.Response.StatusCode -eq 404) {
        Write-Host "EGID sconosciuto: 404 corretto"
    } else { throw }
}
Write-Host "PASS: API dossier, indirizzo, superfici, origine, assenza stime arbitrarie, perimetri e privacy"
