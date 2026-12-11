# Optional longer soak: runs only the concurrent-investigation soak with a
# larger job count than the CI default. The soak test reads STM_SOAK_JOBS.
# Run from the repository root:  .\scripts\soak.ps1
# Optional overrides:  .\scripts\soak.ps1 -Jobs 500
param(
    [int]$Jobs = 500
)
Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

$env:STM_SOAK_JOBS = "$Jobs"
Write-Host "==> soak: $Jobs concurrent investigations"
dotnet test backend/StockTimeMachine.Tests/StockTimeMachine.Tests.csproj --nologo -v minimal /m:1 `
    --filter "FullyQualifiedName~Soak_FiftyConcurrentInvestigations"
