$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$cli = Join-Path $root "Cli\FlowRunnerCli.exe"
$package = Join-Path $root "Runner\packages\bf2-invoice-clean"
$output = Join-Path $root "verification-output"
$reports = Join-Path $root "verification-reports"
New-Item -ItemType Directory -Force -Path $output, $reports | Out-Null

$csv = Join-Path $output "bf2-clean.csv"
$excel = Join-Path $output "bf2-clean.xlsx"
& $cli run-package $package --report-dir $reports --param "OutputCsv=$csv" --param "OutputExcel=$excel"
if ($LASTEXITCODE -ne 0) {
    throw "BF-2 deployment verification failed with exit code $LASTEXITCODE. See reports in $reports"
}

foreach ($path in @($csv, $excel)) {
    if (-not (Test-Path $path -PathType Leaf)) {
        throw "Deployment verification output is missing: $path"
    }
}

Write-Host "Deployment verification passed: BF-2 generated CSV and Excel outputs."
Write-Host "Output directory: $output"
Write-Host "Report directory: $reports"
