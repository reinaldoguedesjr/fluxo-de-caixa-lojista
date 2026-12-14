# Equivalente PowerShell de test-integration.sh. Exige Docker em execução.
$ErrorActionPreference = 'Continue'
. (Join-Path $PSScriptRoot 'lib.ps1')
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
Set-Location $root
docker info *> $null
if ($LASTEXITCODE -ne 0) { Write-Error 'Docker não está em execução.'; exit 2 }

# As duas suítes rodam em sequência porque cada uma sobe os próprios containers.
$suites = @(
    @{ Name = 'test-integration'; Project = 'tests/CashFlow.IntegrationTests' },
    @{ Name = 'test-e2e'; Project = 'tests/CashFlow.EndToEndTests' }
)
foreach ($suite in $suites) {
    $log = Join-Path $root "harness\evidence\$($suite.Name).log"
    New-Item -ItemType Directory -Force (Split-Path $log) | Out-Null
    "# $($suite.Name)`n# data (UTC): $((Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ'))`n# commit: $(Get-GitCommit)`n# comando: dotnet test $($suite.Project) -c Release --nologo`n" | Tee-Evidence -Path $log
    dotnet test $suite.Project -c Release --nologo | Tee-Evidence -Path $log -Append
    "# código de saída: $LASTEXITCODE" | Tee-Evidence -Path $log -Append
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}
