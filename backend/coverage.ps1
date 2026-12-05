# Coverage for both stacks (CLAUDE.md): xUnit + coverlet + ReportGenerator,
# and vitest --coverage on the frontend.
param(
    [string]$ReportsDir = "$PSScriptRoot/../artifacts/coverage"
)

$ErrorActionPreference = 'Stop'
$root = Resolve-Path "$PSScriptRoot/.."
$reports = Join-Path $root 'artifacts/coverage'

Push-Location $root
try {
    # backend: xUnit via coverlet.collector
    Write-Host '== backend: xUnit coverage ==' -ForegroundColor Cyan
    dotnet test VectorZeroCombat.slnx --collect:"XPlat Code Coverage" --results-directory "$reports/collector"

    # frontend: vitest coverage
    Write-Host '== frontend: vitest coverage ==' -ForegroundColor Cyan
    Push-Location frontend
    npm test -- --coverage --coverage.reporter=text --coverage.reportsDirectory="$reports/vitest"
    Pop-Location

    # merge into browsable HTML (cobertura xmls from both stacks)
    dotnet tool restore | Out-Null
    dotnet reportgenerator `
        "-reports:$reports/collector/**/coverage.cobertura.xml;$reports/vitest/cobertura-coverage.xml" `
        "-targetdir:$reports/report" `
        "-reporttypes:HtmlInline_AzurePipelines;TextSummary" | Out-Null
    Get-Content "$reports/report/Summary.txt"
    Write-Host "HTML report: $reports/report/index.html" -ForegroundColor Green
}
finally {
    Pop-Location
}
