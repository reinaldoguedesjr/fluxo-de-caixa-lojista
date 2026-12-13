# Equivalente PowerShell de smoke.sh. Exige o ambiente de pé (compose-up).
. (Join-Path $PSScriptRoot 'demo-lib.ps1')

Invoke-Logged 'smoke' {
    $date = Get-DemoDate

    Write-Section 'Prontidão dos três hosts'
    Wait-EnvironmentReady

    Write-Section 'Policy efetiva da fila de trabalho (ADR-0009): a fila não pode existir sem DLX'
    Wait-Until 60 'policy efetiva visível na API de gerenciamento' {
        $q = Get-Json "$script:RabbitMqUrl/api/queues/%2F/$script:WorkQueue" $script:RabbitMqUser $script:RabbitMqPassword
        $q -and $q.effective_policy_definition.'dead-letter-exchange' -eq 'cashflow.dlx'
    } | Out-Null
    (Get-Json "$script:RabbitMqUrl/api/queues/%2F/$script:WorkQueue" $script:RabbitMqUser $script:RabbitMqPassword).effective_policy_definition | ConvertTo-Json -Compress

    Write-Section "Crédito de 1000.00 e débito de 300.00 em $date"
    $before = Get-EntriesCount $date
    Write-Output "lançamentos já consolidados no dia: $before"
    if ((Post-Entry 'Credit' 1000.00 $date) -ne 201) { Fail 'crédito recusado' }
    if ((Post-Entry 'Debit' 300.00 $date) -ne 201) { Fail 'débito recusado' }
    Wait-Until 15 'dois lançamentos a mais no saldo do dia' { (Get-EntriesCount $date) -eq ($before + 2) } | Out-Null
    Get-DailyBalance $date | ConvertTo-Json -Compress

    Write-Section 'DLQ'
    $dlq = Get-QueueReady $script:DeadLetterQueue
    Write-Output "mensagens na DLQ: $dlq"
    if ($dlq -ne 0) { Fail 'DLQ deveria estar vazia' }

    if (-not $script:Failed) { Write-Output ''; Write-Output 'SMOKE OK' }
}
