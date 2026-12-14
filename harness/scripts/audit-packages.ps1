# Equivalente PowerShell de audit-packages.sh. Falha se algum pacote, direto ou transitivo, tiver vulnerabilidade conhecida.
$ErrorActionPreference = 'Continue'
. (Join-Path $PSScriptRoot 'lib.ps1')
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$log = Join-Path $root 'harness\evidence\audit-packages.log'
Set-Location $root
New-Item -ItemType Directory -Force (Split-Path $log) | Out-Null
"# audit-packages`n# data (UTC): $((Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ'))`n# commit: $(Get-GitCommit)`n# comando: dotnet list CashFlow.slnx package --vulnerable --include-transitive`n" | Tee-Evidence -Path $log
dotnet restore CashFlow.slnx --nologo -v q | Tee-Evidence -Path $log -Append
dotnet list CashFlow.slnx package --vulnerable --include-transitive | Tee-Evidence -Path $log -Append
$report = dotnet list CashFlow.slnx package --vulnerable --include-transitive --format json | Out-String
$status = 0
if ($report -match '"vulnerabilities"') { 'FALHA: há pacotes com vulnerabilidades conhecidas (detalhe acima).' | Tee-Evidence -Path $log -Append; $status = 1 }
else { 'AUDITORIA OK: nenhum pacote com vulnerabilidade conhecida.' | Tee-Evidence -Path $log -Append }
"# código de saída: $status" | Tee-Evidence -Path $log -Append
exit $status
