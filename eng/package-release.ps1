param(
    [string]$Version = "0.3.0",
    [string]$Runtime = "win-x64",
    [string]$OutputRoot = ""
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutputRoot)) {
    $OutputRoot = Join-Path $repoRoot "artifacts\release"
}

$stage = Join-Path $OutputRoot "RpaPlatform-$Version-$Runtime"
$zip = "$stage.zip"
if ((Test-Path $stage) -or (Test-Path $zip)) {
    throw "Release output already exists: $stage. Choose a new OutputRoot or remove the old artifact explicitly."
}

New-Item -ItemType Directory -Force -Path $stage | Out-Null

function Invoke-DotNet {
    param([string[]]$Arguments)
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet $($Arguments -join ' ') failed with exit code $LASTEXITCODE"
    }
}

$hosts = @(
    @{ Project = "src\FlowDesigner\FlowDesigner.csproj"; Destination = "Studio" },
    @{ Project = "src\FlowRunnerGUI\FlowRunnerGUI.csproj"; Destination = "Runner" },
    @{ Project = "src\FlowRunnerCli\FlowRunnerCli.csproj"; Destination = "Cli" }
)

foreach ($hostProject in $hosts) {
    $destination = Join-Path $stage $hostProject.Destination
    New-Item -ItemType Directory -Force -Path $destination | Out-Null
    Invoke-DotNet @(
        "publish", (Join-Path $repoRoot $hostProject.Project),
        "-c", "Release",
        "-r", $Runtime,
        "--self-contained", "false",
        "-p:Version=$Version",
        "-o", $destination
    )
}

Copy-Item (Join-Path $repoRoot "samples\packages") (Join-Path $stage "Runner\packages") -Recurse -Force

$engineeringSamples = Join-Path $stage "Engineering\samples"
New-Item -ItemType Directory -Force -Path $engineeringSamples | Out-Null
Copy-Item (Join-Path $repoRoot "samples\bf1") (Join-Path $engineeringSamples "bf1") -Recurse -Force
Copy-Item (Join-Path $repoRoot "samples\bf2") (Join-Path $engineeringSamples "bf2") -Recurse -Force
New-Item -ItemType Directory -Force -Path (Join-Path $engineeringSamples "bf3") | Out-Null
Copy-Item (Join-Path $repoRoot "samples\bf3\flow.json") (Join-Path $engineeringSamples "bf3\flow.json") -Force

$clientOutput = Join-Path $engineeringSamples "bf3\Bf3Client\bin\Debug\net9.0-windows"
New-Item -ItemType Directory -Force -Path $clientOutput | Out-Null
Invoke-DotNet @(
    "publish", (Join-Path $repoRoot "samples\bf3\Bf3Client\Bf3Client.csproj"),
    "-c", "Release",
    "-r", $Runtime,
    "--self-contained", "false",
    "-p:Version=$Version",
    "-o", $clientOutput
)

$desktopAssets = Join-Path $stage "Runner\packages\bf3-desktop-entry\assets"
foreach ($suffix in @(".exe", ".dll", ".deps.json", ".runtimeconfig.json")) {
    Copy-Item (Join-Path $clientOutput "Bf3Client$suffix") (Join-Path $desktopAssets "Bf3Client$suffix") -Force
}

Copy-Item (Join-Path $repoRoot "eng\install.ps1") (Join-Path $stage "install.ps1") -Force
Copy-Item (Join-Path $repoRoot "eng\verify-install.ps1") (Join-Path $stage "verify-install.ps1") -Force
Copy-Item (Join-Path $repoRoot "docs\release\deployment.md") (Join-Path $stage "README.md") -Force
Copy-Item (Join-Path $repoRoot "docs\release\v0.3.0.md") (Join-Path $stage "RELEASE-NOTES.md") -Force
Copy-Item (Join-Path $repoRoot "docs\release\upgrade-v0.2-v0.3.md") (Join-Path $stage "UPGRADE.md") -Force
Copy-Item (Join-Path $repoRoot "docs\release\known-issues.md") (Join-Path $stage "KNOWN-ISSUES.md") -Force
Copy-Item (Join-Path $repoRoot "docs\verification\deployment.md") (Join-Path $stage "VERIFICATION.md") -Force
Copy-Item (Join-Path $repoRoot "docs\verification\v0.3.0-release-gate.md") (Join-Path $stage "RELEASE-GATE.md") -Force
Set-Content -Path (Join-Path $stage "VERSION.txt") -Value $Version -Encoding ascii

Compress-Archive -LiteralPath $stage -DestinationPath $zip -CompressionLevel Optimal
$hash = Get-FileHash -Algorithm SHA256 $zip
"$($hash.Hash)  $([IO.Path]::GetFileName($zip))" | Set-Content -Path "$zip.sha256" -Encoding ascii

Write-Host "Release directory: $stage"
Write-Host "Release archive: $zip"
Write-Host "SHA256: $($hash.Hash)"
