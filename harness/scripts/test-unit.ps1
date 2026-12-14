# Equivalente PowerShell de test-unit.sh. Testes unitários, de arquitetura e de contrato; não precisa de Docker.
$ErrorActionPreference = 'Continue'
. (Join-Path $PSScriptRoot 'lib.ps1')
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$log = Join-Path $root 'harness\evidence\test-unit.log'
Set-Location $root
New-Item -ItemType Directory -Force (Split-Path $log) | Out-Null
"# test-unit`n# data (UTC): $((Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ'))`n# commit: $(Get-GitCommit)`n# comando: dotnet test tests/CashFlow.UnitTests -c Release --nologo`n" | Tee-Evidence -Path $log
dotnet test tests/CashFlow.UnitTests -c Release --nologo | Tee-Evidence -Path $log -Append
"# código de saída: $LASTEXITCODE" | Tee-Evidence -Path $log -Append
exit $LASTEXITCODE
