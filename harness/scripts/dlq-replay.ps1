# Equivalente PowerShell de dlq-replay.sh: move as mensagens da DLQ de volta ao exchange cashflow.events com um
# shovel dinâmico do próprio broker (plugin rabbitmq_shovel, ligado sob demanda), que se apaga ao terminar.
#
#   .\dlq-replay.ps1          move o que estiver na DLQ e mostra as contagens antes e depois
#   .\dlq-replay.ps1 -Demo    antes, semeia a DLQ com um evento válido e um inválido, confere o resultado e esvazia a DLQ
#
# A senha do broker entra na URI do shovel; com uma senha fora de [A-Za-z0-9-_.~] no .env, codifique-a para URL antes.
param([switch]$Demo)
. (Join-Path $PSScriptRoot 'demo-lib.ps1')

$script:EventsExchange = 'cashflow.events'
$script:DeadLetterExchange = 'cashflow.dlx'
$script:RoutingKey = 'entry.recorded.v1'
$script:ShovelName = 'dlq-replay'

function Invoke-Broker { Invoke-Compose exec -T rabbitmq @args }

function Publish-Message([string]$Exchange, [string]$RoutingKey, [hashtable]$Properties, [string]$Payload) {
    $body = @{ properties = $Properties; routing_key = $RoutingKey; payload = $Payload; payload_encoding = 'string' } | ConvertTo-Json -Compress
    $headers = @{ Authorization = 'Basic ' + [Convert]::ToBase64String([Text.Encoding]::ASCII.GetBytes("$script:RabbitMqUser`:$script:RabbitMqPassword")) }
    (Invoke-WebRequest -Uri "$script:RabbitMqUrl/api/exchanges/%2F/$Exchange/publish" -Method Post -ContentType 'application/json' -Headers $headers -Body $body -UseBasicParsing -TimeoutSec 10).Content
}

function Get-QueueUnacked([string]$Queue) {
    $q = Get-Json "$script:RabbitMqUrl/api/queues/%2F/$Queue" $script:RabbitMqUser $script:RabbitMqPassword
    if ($q -and $null -ne $q.messages_unacknowledged) { [int]$q.messages_unacknowledged } else { -1 }
}

function Clear-Queue([string]$Queue) {
    $headers = @{ Authorization = 'Basic ' + [Convert]::ToBase64String([Text.Encoding]::ASCII.GetBytes("$script:RabbitMqUser`:$script:RabbitMqPassword")) }
    [int](Invoke-WebRequest -Uri "$script:RabbitMqUrl/api/queues/%2F/$Queue/contents" -Method Delete -Headers $headers -UseBasicParsing -TimeoutSec 10).StatusCode
}

function Test-ShovelGone { -not ((Invoke-Broker rabbitmqctl -q list_parameters 2>$null) -match $script:ShovelName) }

function Get-ShovelDefinition {
    $uri = "amqp://$script:RabbitMqUser`:$script:RabbitMqPassword@localhost/%2F"
    @{
        'src-protocol' = 'amqp091'; 'src-uri' = $uri; 'src-queue' = $script:DeadLetterQueue; 'src-delete-after' = 'queue-length'; 'ack-mode' = 'on-confirm'
        'dest-protocol' = 'amqp091'; 'dest-uri' = $uri; 'dest-exchange' = $script:EventsExchange; 'dest-exchange-key' = $script:RoutingKey
    } | ConvertTo-Json -Compress
}

function Invoke-Replay {
    $before = Get-QueueReady $script:DeadLetterQueue
    Write-Output "mensagens na DLQ antes: $before"
    if ($before -eq 0) { Write-Output 'DLQ vazia: nada a reprocessar'; return }

    Invoke-Broker rabbitmq-plugins enable --quiet rabbitmq_shovel | Out-Null
    if ($LASTEXITCODE -ne 0) { Fail 'não foi possível ligar o plugin rabbitmq_shovel'; return }
    # O PowerShell 5.1 não escapa aspas internas ao chamar um executável; sem o \" o docker receberia o JSON sem aspas.
    Invoke-Broker rabbitmqctl -q set_parameter shovel $script:ShovelName ((Get-ShovelDefinition) -replace '"', '\"')
    if ($LASTEXITCODE -ne 0) { Fail 'não foi possível criar o shovel'; return }
    Write-Output "shovel '$script:ShovelName' criado: $script:DeadLetterQueue -> $script:EventsExchange ($script:RoutingKey), apaga-se após $before mensagens"
    Wait-Until 120 'shovel concluído e apagado pelo broker' { Test-ShovelGone }; if ($script:Failed) { return }
    Wait-Until 60 'fila de trabalho drenada pelo Worker' { (Get-QueueReady $script:WorkQueue) -eq 0 -and (Get-QueueUnacked $script:WorkQueue) -eq 0 }; if ($script:Failed) { return }
    # As estatísticas da API de gerenciamento atrasam alguns segundos em relação à fila.
    Start-Sleep -Seconds 6
    Write-Output "mensagens na DLQ depois (as que continuam inválidas voltaram): $(Get-QueueReady $script:DeadLetterQueue)"
}

Invoke-Logged 'dlq-replay' {
    Write-Section 'Prontidão dos três hosts'
    Wait-EnvironmentReady

    if ($Demo) {
        $date = Get-DemoDate
        $beforeEntries = Get-EntriesCount $date
        $dlqBefore = Get-QueueReady $script:DeadLetterQueue
        $now = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')

        Write-Section 'Semeando a DLQ: um evento válido publicado direto no DLX (morreu antes de uma correção) e um inválido pelo caminho normal'
        $validId = [guid]::NewGuid().ToString(); $entryId = [guid]::NewGuid().ToString(); $poisonId = [guid]::NewGuid().ToString()
        Publish-Message $script:DeadLetterExchange $script:DeadLetterQueue @{ message_id = $validId; type = $script:RoutingKey; content_type = 'application/json'; delivery_mode = 2 } `
            "{""eventId"":""$validId"",""entryId"":""$entryId"",""type"":""Credit"",""amount"":1.00,""entryDate"":""$date"",""occurredAt"":""$now""}"
        Publish-Message $script:EventsExchange $script:RoutingKey @{ message_id = $poisonId; type = $script:RoutingKey; content_type = 'application/json'; delivery_mode = 2 } `
            "{""eventId"":""$poisonId"",""type"":""Bonus""}"
        Wait-Until 30 "DLQ com $($dlqBefore + 2) mensagens" { (Get-QueueReady $script:DeadLetterQueue) -eq ($dlqBefore + 2) }; if ($script:Failed) { return }
        Write-Output "lançamentos consolidados em $date antes do replay: $beforeEntries"
    }

    Write-Section 'Replay da DLQ pelo shovel dinâmico'
    Invoke-Replay

    if ($Demo -and -not $script:Failed) {
        Write-Section 'Conferência: o evento válido chegou ao saldo e só o inválido voltou à DLQ'
        Wait-Until 30 "um lançamento a mais no saldo de $date" { (Get-EntriesCount $date) -eq ($beforeEntries + 1) }; if ($script:Failed) { return }
        Wait-Until 30 "DLQ com $($dlqBefore + 1) mensagem (o inválido voltou; o válido não)" { (Get-QueueReady $script:DeadLetterQueue) -eq ($dlqBefore + 1) }; if ($script:Failed) { return }
        $consumer = Get-WorkerConsumer
        if ($consumer) { Write-Output "consumidor: $($consumer.data | ConvertTo-Json -Compress)" }

        Write-Section 'Limpeza: a mensagem inválida da demonstração sai da DLQ, para o smoke e as outras demonstrações continuarem válidos'
        Write-Output "purge da DLQ: HTTP $(Clear-Queue $script:DeadLetterQueue)"
        Wait-Until 30 'DLQ vazia' { (Get-QueueReady $script:DeadLetterQueue) -eq 0 }; if ($script:Failed) { return }
        if (-not $script:Failed) { Write-Output ''; Write-Output 'DLQ REPLAY OK' }
    }
}
