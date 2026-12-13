# Equivalente PowerShell de audit-packages.sh. Falha se algum pacote, direto ou transitivo, tiver vulnerabilidade conhecida.
$ErrorActionPreference = 'Continue'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$log = Join-Path $root 'harness\evidence\audit-packages.log'
Set-Location $root
New-Item -ItemType Directory -Force (Split-Path $log) | Out-Null
"# audit-packages`n# data (UTC): $((Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ'))`n# comando: dotnet list CashFlow.slnx package --vulnerable --include-transitive`n" | Tee-Object -FilePath $log
dotnet restore CashFlow.slnx --nologo -v q | Tee-Object -FilePath $log -Append
dotnet list CashFlow.slnx package --vulnerable --include-transitive | Tee-Object -FilePath $log -Append
$report = dotnet list CashFlow.slnx package --vulnerable --include-transitive --format json | Out-String
$status = 0
if ($report -match '"vulnerabilities"') { 'FALHA: há pacotes com vulnerabilidades conhecidas (detalhe acima).' | Tee-Object -FilePath $log -Append; $status = 1 }
else { 'AUDITORIA OK: nenhum pacote com vulnerabilidade conhecida.' | Tee-Object -FilePath $log -Append }
"# código de saída: $status" | Tee-Object -FilePath $log -Append
exit $status
