# Equivalente PowerShell de demo-worker-down.sh (CA-07). Exige o ambiente de pé (compose-up).
. (Join-Path $PSScriptRoot 'demo-lib.ps1')
$count = 20

Invoke-Logged 'demo-worker-down' {
    $date = Get-DemoDate
    Wait-EnvironmentReady
    $before = Get-EntriesCount $date
    $readyBefore = Get-QueueReady $script:WorkQueue
    Write-Output "saldo do dia $date antes: $(Get-DailyBalance $date | ConvertTo-Json -Compress)"

    Write-Section 'Parando o Worker'
    Invoke-Compose stop consolidation-worker
    Wait-Until 30 'sonda do Worker fora' { (Get-HttpStatus "$script:WorkerUrl/health/ready") -eq 0 } | Out-Null

    Write-Section "Registrando $count créditos de 2.50 com o Worker parado"
    Post-Entries $count 'Credit' 2.50 $date
    Write-Output "gestão /health/ready: $(Get-HttpStatus "$script:ManagementUrl/health/ready") (RNF-1: a gestão não depende da consolidação)"
    Wait-Until 30 "$count eventos aguardando na fila" { (Get-QueueReady $script:WorkQueue) -eq ($readyBefore + $count) } | Out-Null
    Write-Output "saldo do dia ainda o anterior: entriesCount=$(Get-EntriesCount $date) (último saldo conhecido)"

    Write-Section 'Religando o Worker'
    Invoke-Compose start consolidation-worker
    Wait-Until 60 'Worker pronto' { (Get-HttpStatus "$script:WorkerUrl/health/ready") -eq 200 } | Out-Null
    Wait-Until 60 "$count lançamentos a mais no saldo" { (Get-EntriesCount $date) -eq ($before + $count) } | Out-Null
    Write-Output "saldo do dia depois: $(Get-DailyBalance $date | ConvertTo-Json -Compress)"
    Wait-Until 30 'fila de trabalho vazia (as estatísticas do broker atualizam a cada 5 s)' { (Get-QueueReady $script:WorkQueue) -eq 0 } | Out-Null
    $dlq = Get-QueueReady $script:DeadLetterQueue
    Write-Output "DLQ: $dlq"
    if ($dlq -ne 0) { Fail 'DLQ deveria estar vazia' }
    Get-WorkerConsumer | ConvertTo-Json -Compress -Depth 4

    if (-not $script:Failed) { Write-Output ''; Write-Output "DEMO OK: $count lançamentos aceitos com o Worker parado e consolidados uma vez ao religar" }
}
