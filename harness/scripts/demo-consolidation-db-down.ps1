# Equivalente PowerShell de demo-consolidation-db-down.sh (T7 em ambiente real). Exige o ambiente de pé (compose-up).
. (Join-Path $PSScriptRoot 'demo-lib.ps1')
$count = 20

Invoke-Logged 'demo-consolidation-db-down' {
    $date = Get-DemoDate
    Wait-EnvironmentReady
    $before = Get-EntriesCount $date
    $readyBefore = Get-QueueReady $script:WorkQueue
    Write-Output "saldo do dia $date antes: $(Get-DailyBalance $date | ConvertTo-Json -Compress)"

    Write-Section 'Parando o PostgreSQL da consolidação'
    Invoke-Compose stop postgres-consolidation
    Write-Output "API de consolidação /health/ready: $(Get-HttpStatus "$script:ConsolidationUrl/health/ready") (sem banco não há saldo para ler)"

    Write-Section "Registrando $count créditos de 3.00 com o banco da consolidação parado"
    Post-Entries $count 'Credit' 3.00 $date
    Write-Output "gestão /health/ready: $(Get-HttpStatus "$script:ManagementUrl/health/ready")"
    Wait-Until 60 'Worker em pausa (Paused)' { (Get-WorkerState) -eq 'Paused' } | Out-Null
    $consumer = Get-WorkerConsumer
    Write-Output "Worker /health/ready: $(Get-HttpStatus "$script:WorkerUrl/health/ready"); estado=$($consumer.data.state); motivo=$($consumer.data.pauseReason)"
    Wait-Until 60 "$count mensagens devolvidas à fila, prontas" { (Get-QueueReady $script:WorkQueue) -eq ($readyBefore + $count) } | Out-Null
    $dlq = Get-QueueReady $script:DeadLetterQueue
    Write-Output "DLQ: $dlq (banco fora nunca gera DLQ)"
    if ($dlq -ne 0) { Fail 'DLQ deveria estar vazia' }

    Write-Section 'Religando o PostgreSQL da consolidação'
    Invoke-Compose start postgres-consolidation
    Wait-Until 90 'Worker pronto de novo (retomada automática)' { (Get-HttpStatus "$script:WorkerUrl/health/ready") -eq 200 } | Out-Null
    Wait-Until 60 "$count lançamentos a mais no saldo" { (Get-EntriesCount $date) -eq ($before + $count) } | Out-Null
    Write-Output "saldo do dia depois: $(Get-DailyBalance $date | ConvertTo-Json -Compress)"
    Get-WorkerConsumer | ConvertTo-Json -Compress -Depth 4
    Wait-Until 30 'fila de trabalho vazia' { (Get-QueueReady $script:WorkQueue) -eq 0 } | Out-Null
    Write-Output "DLQ: $(Get-QueueReady $script:DeadLetterQueue)"

    if (-not $script:Failed) { Write-Output ''; Write-Output 'DEMO OK: Worker pausou com o banco fora, nada foi perdido nem foi à DLQ, e retomou sozinho' }
}
