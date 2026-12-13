# Equivalente PowerShell de demo-management-down.sh. Exige o ambiente de pé (compose-up).
. (Join-Path $PSScriptRoot 'demo-lib.ps1')

Invoke-Logged 'demo-management-down' {
    $date = Get-DemoDate
    Wait-EnvironmentReady
    $before = Get-EntriesCount $date

    Write-Section 'Parando a gestão'
    Invoke-Compose stop management-api
    Wait-Until 30 'gestão fora' { (Get-HttpStatus "$script:ManagementUrl/health/ready") -eq 0 } | Out-Null
    Write-Output "lançamento com a gestão parada: HTTP $(Post-Entry 'Credit' 1.00 $date) (esperado 0: não há quem responda)"
    $consolidation = Get-HttpStatus "$script:ConsolidationUrl/health/ready"
    $worker = Get-HttpStatus "$script:WorkerUrl/health/ready"
    Write-Output "API de consolidação /health/ready: $consolidation"
    Write-Output "Worker /health/ready: $worker"
    Write-Output "saldo do dia $date segue disponível: $(Get-DailyBalance $date | ConvertTo-Json -Compress)"
    if ($consolidation -ne 200 -or $worker -ne 200) { Fail 'a consolidação deveria seguir pronta' }

    Write-Section 'Religando a gestão'
    Invoke-Compose start management-api
    Wait-Until 60 'gestão pronta' { (Get-HttpStatus "$script:ManagementUrl/health/ready") -eq 200 } | Out-Null
    if ((Post-Entry 'Credit' 7.00 $date) -ne 201) { Fail 'lançamento recusado após religar' }
    Wait-Until 30 'lançamento consolidado' { (Get-EntriesCount $date) -eq ($before + 1) } | Out-Null
    Write-Output "saldo do dia depois: $(Get-DailyBalance $date | ConvertTo-Json -Compress)"

    if (-not $script:Failed) { Write-Output ''; Write-Output 'DEMO OK: a consolidação não depende da gestão, e a gestão volta a operar sem intervenção' }
}
