# Equivalente PowerShell de load.sh: carga com k6 (CA-14 e matriz D4) sobre o ambiente do Compose. O k6 roda pela
# imagem grafana/k6 dentro da rede do Compose (docker-compose.load.yml). Evidência em harness/evidence/load-<nome>.log
# e, em harness/evidence/load/, o resumo JSON do k6 e um chave=valor.
#
#   .\load.ps1 read                                      50 consultas/s de saldo diário por 2 min
#   .\load.ps1 write [-Replicas N] [-Dispatch N] [-WorkerOutage S]   50 lançamentos/s por 2 min
#   .\load.ps1 matrix                                    write para réplicas {1, 2} × dispatch {1, 4, 8}
#
# LOAD_RATE (50) e LOAD_DURATION (2m) ajustam o alvo. Ao terminar, o ambiente volta ao padrão (1 Worker com porta).
param(
    [Parameter(Position = 0)][ValidateSet('read', 'write', 'matrix')][string]$Mode = '',
    [int]$Replicas = 1,
    [int]$Dispatch = 4,
    [int]$WorkerOutage = 0
)
. (Join-Path $PSScriptRoot 'demo-lib.ps1')
docker info *> $null
if ($LASTEXITCODE -ne 0) { Write-Error 'Docker não está em execução.'; exit 2 }

$env:CASHFLOW_LOAD = '1'
$script:LoadDir = Join-Path $script:Root 'harness\evidence\load'
New-Item -ItemType Directory -Force $script:LoadDir | Out-Null

function Write-Hardware {
    $mem = [long](docker info --format '{{.MemTotal}}')
    Write-Output "docker: $(docker info --format '{{.NCPU}} CPUs, {{.OperatingSystem}}'), $([int]($mem / 1GB)) GiB"
    Write-Output "host: Windows $([Environment]::OSVersion.Version)"
    Write-Output "cpu: $((Get-CimInstance Win32_Processor).Name)"
    $rate = if ($env:LOAD_RATE) { $env:LOAD_RATE } else { '50' }
    $duration = if ($env:LOAD_DURATION) { $env:LOAD_DURATION } else { '2m' }
    Write-Output "alvo: $rate req/s por $duration"
}

function Get-WorkersHealthy { @(Invoke-Compose ps consolidation-worker --format '{{.Health}}' 2>$null | Where-Object { $_ -match 'healthy' }).Count }

function Get-KvValue([string]$Run, [string]$Key) {
    $file = Join-Path $script:LoadDir "$Run.kv"
    if (-not (Test-Path $file)) { return '' }
    $line = Get-Content $file | Where-Object { $_ -like "$Key=*" } | Select-Object -First 1
    if ($line) { $line.Substring($Key.Length + 1) } else { '' }
}

function Get-ComposeFiles {
    $files = @('-f', 'docker-compose.yml')
    if ((docker ps --format '{{.Names}}' 2>$null) -contains 'cashflow-aspire-dashboard-1') { $files += @('-f', 'docker-compose.observability.yml') }
    $files + @('-f', 'docker-compose.load.yml')
}

# Amostra a fila de trabalho, a Outbox pendente e a DLQ a cada 5 s, em um job, para a evidência.
function Start-Sampler {
    $script:SamplerFile = [IO.Path]::GetTempFileName()
    $script:SamplerJob = Start-Job -ArgumentList $script:SamplerFile, $script:RabbitMqUrl, $script:RabbitMqUser, $script:RabbitMqPassword, $script:ManagementUrl, $script:WorkQueue, $script:DeadLetterQueue -ScriptBlock {
        param($File, $RabbitUrl, $User, $Password, $ManagementUrl, $Work, $Dlq)
        $auth = 'Basic ' + [Convert]::ToBase64String([Text.Encoding]::ASCII.GetBytes("$User`:$Password"))
        function Read-Ready($Queue) {
            try { [int]((Invoke-WebRequest -Uri "$RabbitUrl/api/queues/%2F/$Queue" -Headers @{ Authorization = $auth } -UseBasicParsing -TimeoutSec 5).Content | ConvertFrom-Json).messages_ready } catch { -1 }
        }
        function Read-Outbox {
            try { $h = (Invoke-WebRequest -Uri "$ManagementUrl/health" -UseBasicParsing -TimeoutSec 20).Content | ConvertFrom-Json; [int]($h.checks | Where-Object { $_.name -eq 'outbox-backlog' }).data.pendingMessages } catch { -1 }
        }
        $started = Get-Date
        while ($true) {
            $t = [int]((Get-Date) - $started).TotalSeconds
            Add-Content -Path $File -Value "t=+${t}s fila=$(Read-Ready $Work) outbox_pendentes=$(Read-Outbox) dlq=$(Read-Ready $Dlq)"
            Start-Sleep -Seconds 5
        }
    }
}

function Stop-Sampler {
    Stop-Job $script:SamplerJob | Out-Null; Remove-Job $script:SamplerJob -Force | Out-Null
    Write-Section 'Amostras a cada 5 s (fila de trabalho, Outbox pendente, DLQ)'
    Get-Content $script:SamplerFile
    Remove-Item $script:SamplerFile -Force -ErrorAction SilentlyContinue
}

# Garante N réplicas do Worker saudáveis com o dispatch pedido. O `up` recria o Worker quando o dispatch muda.
function Initialize-Workers([int]$Count, [int]$DispatchConcurrency) {
    $env:CASHFLOW_DISPATCH = "$DispatchConcurrency"
    Invoke-Compose up -d --no-build --wait --wait-timeout 180 --scale "consolidation-worker=$Count" *> $null
    if ($LASTEXITCODE -ne 0) { Write-Output 'aviso: o Compose reportou serviço não saudável; aguardando pelas sondas' }
    Wait-Until 120 'gestão pronta' { (Get-HttpStatus "$script:ManagementUrl/health/ready") -eq 200 }
    Wait-Until 120 'API de consolidação pronta' { (Get-HttpStatus "$script:ConsolidationUrl/health/ready") -eq 200 }
    Wait-Until 120 "$Count Worker(s) saudável(is)" { (Get-WorkersHealthy) -eq $Count }
    Invoke-Compose ps consolidation-worker
    Write-Output "dispatch configurado: $(Invoke-Compose exec -T consolidation-worker printenv Consumer__DispatchConcurrency 2>$null)"
}

function Restore-Environment {
    Remove-Item Env:CASHFLOW_LOAD, Env:CASHFLOW_DISPATCH -ErrorAction SilentlyContinue
    Invoke-Compose up -d --no-build --wait --wait-timeout 120 --scale consolidation-worker=1 *> $null
    if ($LASTEXITCODE -ne 0) { Write-Output 'aviso: o Compose reportou serviço não saudável ao restaurar o ambiente padrão' }
}

function Invoke-Read {
    Write-Section 'Hardware e alvo'; Write-Hardware
    Write-Section 'Ambiente'; Initialize-Workers 1 4
    $date = Get-DemoDate
    Write-Output "data consultada: $date (lançamentos consolidados: $(Get-EntriesCount $date))"
    Write-Section 'k6: leitura'
    Invoke-Compose run --rm --no-deps -e LOAD_RUN=read -e LOAD_DATE=$date k6 run --quiet /scripts/read-balances.js
    if ($LASTEXITCODE -ne 0) { Fail 'k6 terminou com erro ou limiar violado' }
    Restore-Environment
}

function Invoke-Write([int]$Count, [int]$DispatchConcurrency, [int]$Outage) {
    $run = "write-r$Count-d$DispatchConcurrency"; if ($Outage -gt 0) { $run = "$run-outage$Outage" }
    Write-Section 'Hardware e alvo'; Write-Hardware
    Write-Section "Ambiente: $Count réplica(s) do Worker, dispatch $DispatchConcurrency"
    Initialize-Workers $Count $DispatchConcurrency
    $date = Get-DemoDate; $initial = Get-EntriesCount $date
    Write-Output "data dos lançamentos: $date (já consolidados antes da carga: $initial)"

    Start-Sampler
    $outageJob = $null
    if ($Outage -gt 0) {
        $outageJob = Start-Job -ArgumentList $script:Root, (Get-ComposeFiles), $Outage -ScriptBlock {
            param($Root, $Files, $Seconds)
            Set-Location $Root
            Start-Sleep -Seconds 30
            "[falha injetada] t=+30s: parando o Worker por ${Seconds}s"
            docker compose @Files stop consolidation-worker *> $null
            Start-Sleep -Seconds $Seconds
            "[falha injetada] t=+$(30 + $Seconds)s: religando o Worker"
            docker compose @Files start consolidation-worker *> $null
        }
    }

    Write-Section 'k6: escrita'
    Invoke-Compose run --rm --no-deps -e LOAD_RUN=$run -e LOAD_DATE=$date k6 run --quiet /scripts/write-entries.js
    if ($LASTEXITCODE -ne 0) { Fail 'k6 terminou com erro ou limiar violado' }
    $finished = Get-Date
    if ($outageJob) { Receive-Job $outageJob -Wait; Remove-Job $outageJob -Force | Out-Null }

    Write-Section 'Consolidação de tudo o que foi aceito'
    $accepted = [int](Get-KvValue $run 'accepted'); $expected = $initial + $accepted
    Write-Output "aceitos pelo k6: $accepted; esperado no saldo: $expected"
    $failedBefore = [bool]$script:Failed
    Wait-Until 300 "100% consolidados ($expected no saldo de $date)" { (Get-EntriesCount $date) -eq $expected }
    if ($script:Failed -and -not $failedBefore) {
        Write-Output "saldo parou em $(Get-EntriesCount $date)"
    } else {
        $drain = [int]((Get-Date) - $finished).TotalSeconds
        Write-Output "drenagem após o fim do k6: ${drain}s"
        Add-Content -Path (Join-Path $script:LoadDir "$run.kv") -Value "drain_seconds=$drain"
    }
    Write-Output "DLQ: $(Get-QueueReady $script:DeadLetterQueue) mensagem(ns)"
    Stop-Sampler
    Restore-Environment
}

function Write-Matrix {
    Write-Output '| Réplicas | Dispatch | Aceitos | POST p95 (ms) | Lag p50 (ms) | Lag p95 (ms) | Lag p99 (ms) | Sondas | Drenagem (s) |'
    Write-Output '|---|---|---|---|---|---|---|---|---|'
    foreach ($r in 1, 2) {
        foreach ($d in 1, 4, 8) {
            $run = "write-r$r-d$d"
            Write-Output "| $r | $d | $(Get-KvValue $run accepted) | $(Get-KvValue $run post_p95_ms) | $(Get-KvValue $run lag_p50_ms) | $(Get-KvValue $run lag_p95_ms) | $(Get-KvValue $run lag_p99_ms) | $(Get-KvValue $run probes) | $(Get-KvValue $run drain_seconds) |"
        }
    }
}

switch ($Mode) {
    'read' { Invoke-Logged 'load-read' { Invoke-Read } }
    'write' {
        $name = "load-write-r$Replicas-d$Dispatch"; if ($WorkerOutage -gt 0) { $name = "$name-outage$WorkerOutage" }
        Invoke-Logged $name { Invoke-Write $Replicas $Dispatch $WorkerOutage }
    }
    'matrix' {
        $status = 0
        foreach ($r in 1, 2) {
            foreach ($d in 1, 4, 8) {
                & $PSCommandPath write -Replicas $r -Dispatch $d
                if ($LASTEXITCODE -ne 0) { $status = 1 }
            }
        }
        Invoke-Logged 'load-matrix' { Write-Matrix; if ($status -ne 0) { Fail 'alguma execução da matriz falhou' } }
    }
    default { Write-Error 'uso: load.ps1 read | write [-Replicas N] [-Dispatch N] [-WorkerOutage S] | matrix'; exit 2 }
}
