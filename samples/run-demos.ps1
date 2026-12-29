param(
    [ValidateSet("all", "core", "benchmark", "ui")]
    [string]$Suite = "all",
    [int]$Repeat = 1
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

dotnet build RpaPlatform.sln --nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

New-Item -ItemType Directory -Force -Path (Join-Path $root "demo-output") | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $root "demo-output\reports") | Out-Null

$core = @(
    "samples/demos/d01-control-flow/flow.json",
    "samples/demos/d02-script-summary/flow.json",
    "samples/demos/d03-expense-reconcile/flow.json"
)
$ui = @(
    "samples/demos/d04-web-portal/flow.json",
    "samples/demos/d05-desktop-batch/flow.json",
    "samples/demos/d06-cross-channel/flow.json",
    "samples/demos/d07-parameterized-query/flow.json"
)
$benchmark = @(
    "samples/bf1/flow.json",
    "samples/bf2/flow.json",
    "samples/bf3/flow.json"
)

$flows = switch ($Suite) {
    "core" { $core }
    "ui" { $ui }
    "benchmark" { $benchmark }
    default { $core + $ui + $benchmark }
}

$cli = "src/FlowRunnerCli"
$failed = @()

for ($round = 1; $round -le $Repeat; $round++) {
    Write-Host "=== Demo round $round / $Repeat ==="
    foreach ($flow in $flows) {
        Write-Host "RUN $flow"
        $args = @("run", "--project", $cli, "--", "run", $flow, "--report-dir", "demo-output/reports")
        if ($flow -match "bf1|d04|d06|d07") {
            $args += @("--param", "Headless=true")
        }
        if ($flow -match "bf1") {
            $site = Join-Path $root "samples\bf1\site\index.html"
            $app = Join-Path $root "samples\bf1\site\app.html"
            $args += @("--param", "SiteUrl=$site")
            $args += @("--param", "AppUrl=$app")
        }
        if ($flow -match "d04|d06|d07") {
            $site = Join-Path $root "samples\demos\site\index.html"
            $args += @("--param", "SiteUrl=$site")
        }
        if ($flow -match "bf2") {
            $csv = Join-Path $root "samples\bf2\invoices.csv"
            $args += @("--param", "InputCsv=$csv")
        }
        if ($flow -match "bf3|d05") {
            $client = Join-Path $root "samples\bf3\Bf3Client\bin\Debug\net9.0-windows\Bf3Client.exe"
            $args += @("--param", "ClientPath=$client")
        }
        if ($flow -match "d05") {
            $csv = Join-Path $root "samples\demos\d05-desktop-batch\entries.csv"
            $args += @("--param", "InputCsv=$csv")
        }
        if ($flow -match "d06") {
            $csv = Join-Path $root "samples\bf2\invoices.csv"
            $args += @("--param", "InputCsv=$csv")
        }

        & dotnet @args
        if ($LASTEXITCODE -ne 0) {
            $failed += "$flow (round $round, exit $LASTEXITCODE)"
        }
    }
}

Write-Host ""
Write-Host "D08 is a diagnostics sample and is expected to fail:"
Write-Host "dotnet run --project src/FlowRunnerCli -- run samples/demos/d08-failure-diagnostics/flow.json --param Headless=true"

if ($failed.Count -gt 0) {
    Write-Host "FAILED:"
    $failed | ForEach-Object { Write-Host " - $_" }
    exit 2
}

Write-Host "All selected demos succeeded."
