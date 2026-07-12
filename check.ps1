# Lokalna bramka jakości — uruchamiaj przed każdym pushem.
# Zastępuje zdalne CI (GitHub Actions pominięte decyzją 2026-07-11, patrz ToDo.md):
# odpala oba zestawy testów, w tym test kontraktu schematu po obu stronach
# (docs/twin-schema.examples.json). Niezerowy kod wyjścia = nie pushuj.
#
#   ./check.ps1

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot

Write-Host "== edge: python -m unittest (greenhouse-edge) ==" -ForegroundColor Cyan
Push-Location (Join-Path $root "greenhouse-edge")
python -m unittest discover -s tests
$edgeExit = $LASTEXITCODE
Pop-Location
if ($edgeExit -ne 0) {
    Write-Host "`n== BRAMKA CZERWONA: testy krawędzi padły ==" -ForegroundColor Red
    exit 1
}

Write-Host "`n== server: dotnet test (greenhouse-server) ==" -ForegroundColor Cyan
Push-Location (Join-Path $root "greenhouse-server")
dotnet test --nologo -v q
$serverExit = $LASTEXITCODE
Pop-Location
if ($serverExit -ne 0) {
    Write-Host "`n== BRAMKA CZERWONA: testy serwera padły ==" -ForegroundColor Red
    exit 1
}

Write-Host "`n== BRAMKA ZIELONA: krawedz + serwer, mozna pushowac ==" -ForegroundColor Green
exit 0
