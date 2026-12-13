# Equivalente PowerShell de demo-broker-down.sh (CA-08). Exige o ambiente de pé (compose-up).
. (Join-Path $PSScriptRoot 'demo-lib.ps1')
$count = 20

Invoke-Logged 'demo-broker-down' {
    $date = Get-DemoDate
    Wait-EnvironmentReady
    $before = Get-EntriesCount $date
    Write-Output "saldo do dia $date antes: $(Get-DailyBalance $date | ConvertTo-Json -Compress)"

    Write-Section 'Parando o RabbitMQ'
    Invoke-Compose stop rabbitmq
    Wait-Until 30 'API de gerenciamento do broker fora' { (Get-HttpStatus "$script:RabbitMqUrl/api/overview") -eq 0 } | Out-Null

    Write-Section "Registrando $count débitos de 1.25 com o broker parado"
    Post-Entries $count 'Debit' 1.25 $date
    Write-Output "gestão /health/ready: $(Get-HttpStatus "$script:ManagementUrl/health/ready") (prontidão depende só do PostgreSQL da gestão)"
    Wait-Until 30 'gestão Degraded com eventos pendentes' { (Get-ManagementHealth).status -eq 'Degraded' } | Out-Null
    Write-Output "gestão /health: status=$((Get-ManagementHealth).status) pendingMessages=$(Get-OutboxPending)"
    Write-Output "Worker /health/ready: $(Get-HttpStatus "$script:WorkerUrl/health/ready") (sem broker o Worker não consome, logo não está pronto)"

    Write-Section 'Religando o RabbitMQ'
    Invoke-Compose start rabbitmq
    Wait-Until 90 'gestão saudável de novo' { (Get-ManagementHealth).status -eq 'Healthy' } | Out-Null
    Write-Output "Outbox pendente: $(Get-OutboxPending)"
    Wait-Until 60 "$count lançamentos a mais no saldo" { (Get-EntriesCount $date) -eq ($before + $count) } | Out-Null
    Wait-Until 60 'Worker pronto' { (Get-HttpStatus "$script:WorkerUrl/health/ready") -eq 200 } | Out-Null
    Write-Output "saldo do dia depois: $(Get-DailyBalance $date | ConvertTo-Json -Compress)"
    Wait-Until 30 'fila de trabalho vazia' { (Get-QueueReady $script:WorkQueue) -eq 0 } | Out-Null
    Write-Output "DLQ: $(Get-QueueReady $script:DeadLetterQueue)"

    if (-not $script:Failed) { Write-Output ''; Write-Output "DEMO OK: $count lançamentos aceitos com o broker parado, publicados e consolidados ao religar" }
}
