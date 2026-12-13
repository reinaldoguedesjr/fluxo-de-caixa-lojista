# Equivalente PowerShell de test-unit.sh. Testes unitários, de arquitetura e de contrato; não precisa de Docker.
$ErrorActionPreference = 'Continue'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$log = Join-Path $root 'harness\evidence\test-unit.log'
Set-Location $root
New-Item -ItemType Directory -Force (Split-Path $log) | Out-Null
"# test-unit`n# data (UTC): $((Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ'))`n# comando: dotnet test tests/CashFlow.UnitTests -c Release --nologo`n" | Tee-Object -FilePath $log
dotnet test tests/CashFlow.UnitTests -c Release --nologo | Tee-Object -FilePath $log -Append
"# código de saída: $LASTEXITCODE" | Tee-Object -FilePath $log -Append
exit $LASTEXITCODE
