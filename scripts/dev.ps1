param([ValidateSet('build','test','run','ui-smoke')][string]$Action = 'build', [string]$DataDirectory)
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path $PSScriptRoot -Parent
Set-Location -LiteralPath $taskRoot
$taskDotnet = Join-Path $taskRoot '.tools\dotnet\dotnet.exe'
if (-not (Test-Path -LiteralPath $taskDotnet)) { throw 'Project SDK is not ready. See docs/acceptance/M1.md.' }
$env:DOTNET_ROOT = Split-Path $taskDotnet -Parent
$env:DOTNET_CLI_HOME = Join-Path $taskRoot '.tools\cli'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:NUGET_PACKAGES = Join-Path $taskRoot '.nuget\packages'
$env:NUGET_HTTP_CACHE_PATH = Join-Path $taskRoot '.nuget\http-cache'
$env:NUGET_PLUGINS_CACHE_PATH = Join-Path $taskRoot '.nuget\plugins-cache'
$taskTemp = Join-Path $taskRoot '.tools\temp'
New-Item -ItemType Directory -Force -Path $taskTemp | Out-Null
$env:TEMP = $taskTemp
$env:TMP = $taskTemp
switch ($Action) {
    'build' { & $taskDotnet build TimeFlow.sln -c Debug }
    # Keep this script ASCII-only for Windows PowerShell 5.1 without a UTF-8 BOM.
    'test' {
        & $taskDotnet run --project tests/TimeFlow.Infrastructure.Tests
        if ($LASTEXITCODE -ne 0) { throw "Infrastructure checks failed: $LASTEXITCODE" }
        & $taskDotnet test tests/TimeFlow.Core.Tests/TimeFlow.Core.Tests.csproj
    }
    'run' {
        $taskRunArgs = @()
        if ($DataDirectory) { $taskRunArgs = @('--data-dir', $DataDirectory) }
        & $taskDotnet run --project src/TimeFlow.App -- @taskRunArgs
    }
    'ui-smoke' { & $taskDotnet run --project src/TimeFlow.App -- --ui-smoke }
}
if ($LASTEXITCODE -ne 0) { throw "dotnet failed with exit code: $LASTEXITCODE" }
