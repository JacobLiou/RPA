param(
    [switch]$NoShortcuts
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
if ($null -eq $dotnet) {
    throw "dotnet was not found. Install .NET 9 Desktop Runtime and run install.ps1 again."
}

$runtimes = & dotnet --list-runtimes
if ($LASTEXITCODE -ne 0) {
    throw "Unable to read the .NET Runtime list. Exit code: $LASTEXITCODE"
}
if (-not ($runtimes -match 'Microsoft\.WindowsDesktop\.App 9\.')) {
    throw "Microsoft.WindowsDesktop.App 9.x was not found. Install .NET 9 Desktop Runtime and try again."
}

$studio = Join-Path $root "Studio\FlowDesigner.exe"
$runner = Join-Path $root "Runner\FlowRunnerGUI.exe"
$cli = Join-Path $root "Cli\FlowRunnerCli.exe"
foreach ($path in @($studio, $runner, $cli)) {
    if (-not (Test-Path $path -PathType Leaf)) {
        throw "The release bundle is incomplete. Missing file: $path"
    }
}

if (-not $NoShortcuts) {
    $shortcutDirectory = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs\RPA Platform"
    New-Item -ItemType Directory -Force -Path $shortcutDirectory | Out-Null
    $shell = New-Object -ComObject WScript.Shell
    foreach ($item in @(
        @{ Name = "RPA Studio"; Target = $studio; WorkingDirectory = (Split-Path -Parent $studio) },
        @{ Name = "RPA Runner"; Target = $runner; WorkingDirectory = (Split-Path -Parent $runner) }
    )) {
        $shortcut = $shell.CreateShortcut((Join-Path $shortcutDirectory "$($item.Name).lnk"))
        $shortcut.TargetPath = $item.Target
        $shortcut.WorkingDirectory = $item.WorkingDirectory
        $shortcut.Save()
    }
    Write-Host "Start Menu shortcuts created: $shortcutDirectory"
}

Write-Host ".NET Desktop Runtime check passed."
Write-Host "Installation check completed. Runner checks Edge, Python, credentials, and paths per package."
Write-Host "Studio: $studio"
Write-Host "Runner: $runner"
