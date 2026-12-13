# Equivalente PowerShell de build.sh para quem não tem bash. Compila em Release e grava a evidência.
$ErrorActionPreference = 'Continue'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$log = Join-Path $root 'harness\evidence\build.log'
Set-Location $root
New-Item -ItemType Directory -Force (Split-Path $log) | Out-Null
"# build`n# data (UTC): $((Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ'))`n# comando: dotnet build CashFlow.slnx -c Release --nologo`n" | Tee-Object -FilePath $log
dotnet build CashFlow.slnx -c Release --nologo | Tee-Object -FilePath $log -Append
"# código de saída: $LASTEXITCODE" | Tee-Object -FilePath $log -Append
exit $LASTEXITCODE
