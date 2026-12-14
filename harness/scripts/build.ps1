# Equivalente PowerShell de build.sh para quem não tem bash. Compila em Release e grava a evidência.
$ErrorActionPreference = 'Continue'
. (Join-Path $PSScriptRoot 'lib.ps1')
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$log = Join-Path $root 'harness\evidence\build.log'
Set-Location $root
New-Item -ItemType Directory -Force (Split-Path $log) | Out-Null
"# build`n# data (UTC): $((Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ'))`n# commit: $(Get-GitCommit)`n# comando: dotnet build CashFlow.slnx -c Release --nologo`n" | Tee-Evidence -Path $log
dotnet build CashFlow.slnx -c Release --nologo | Tee-Evidence -Path $log -Append
"# código de saída: $LASTEXITCODE" | Tee-Evidence -Path $log -Append
exit $LASTEXITCODE
